using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Codex.Core.Book;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// The deterministic book: a <see cref="BookSource"/> laid out as chapters of Markdown, with no model involved. It reads nothing but
/// the source, so a party book can say nothing the party source does not hold, and it takes the DM's own words only from the DM
/// source (<see cref="BookSource.Audience"/> is checked where a DM-only field is used). Names and titles are written into headings
/// escaped, so a character called <c>**Bob** [[actor:x]]</c> is a name, not markup. Free text (a biography, a recap) is already
/// the campaign's Markdown and goes in as written.
/// </summary>
public static partial class BookCompiler
{
    public static BookDocument Compile(BookSource source, string language, BookLabels? labels = null) =>
        Compile(source, language, labels, out _);

    /// <summary>As <see cref="Compile(BookSource, string, BookLabels?)"/>, and says where each entry that can carry a picture has its heading:
    /// the line, counted in the chapter's own Markdown, written at the moment the heading is written. A picture is placed from this and
    /// not by looking for the heading's text again, because a body line that reads like the heading would be found first.
    /// <para>The chapters are laid out as <see cref="BookSource.Template"/> says (docs/BOOK_EXPORT.md 57). An entry's key is the same in every
    /// template, so its picture and the GM's edits find it wherever it is printed.</para></summary>
    public static BookDocument Compile(BookSource source, string language, BookLabels? labels, out IReadOnlyList<BookEntryPosition> entries)
    {
        var book = new Draft(source, labels ?? new BookLabels(), language);
        if (source.Template is BookTemplates.World or BookTemplates.Adventure or BookTemplates.Investigation or BookTemplates.Intrigue) World(book);
        else if (source.Template == BookTemplates.OneShot) OneShot(book);
        else Classic(book);
        entries = book.Positions;
        return new BookDocument(source.Campaign.Name, source.Campaign.Tagline, language, book.Chapters, book.Labels);
    }

    // The book being written: its chapters so far, where each entry's heading is, and what every template asks of the source.
    private sealed class Draft(BookSource source, BookLabels labels, string language)
    {
        private string current = string.Empty;
        // How far into the chapter's text its lines are counted, and how many there are: text is only ever added, and counting from the top
        // at every heading made the work grow with the square of the campaign.
        private int counted;
        private int lines;
        private int appendix;

        public BookSource Source { get; } = source;
        public BookLabels Labels { get; } = labels;
        public string Language { get; } = language;
        public Func<string, string> Links { get; } = PageLinks(source);
        public Dictionary<string, WikiPageDocument> About { get; } = PagesOfEntries(source);
        public List<BookSection> Chapters { get; } = [];
        public List<BookEntryPosition> Positions { get; } = [];

        // The creatures and hazards whose numbers stand beside a fight already (a one-shot prints each once, by its key).
        public HashSet<string> Printed { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>The clues of every mystery by the key of where they are (<see cref="MysteryClue.Where"/>), with what each points to. The GM's only.</summary>
        public ILookup<string, (MysteryClue Clue, MysteryConclusion Conclusion, WikiPageDocument Page)> Clues { get; } = source.Wiki.Where(p => IsMystery(source, p))
            .SelectMany(p => p.Mystery!.Conclusions.SelectMany(c => c.Clues.Select(k => (k, c, p)))).Where(x => x.k.Where.Length > 0).ToLookup(x => x.k.Where, StringComparer.Ordinal);

        /// <summary>What the factions' plans say of someone, by the key of who it is about: their part in one, or what one holds over them. The GM's only.</summary>
        public ILookup<string, (WikiPageDocument Page, FactionMember? Member, string Holds)> Stands { get; } = source.Wiki.Where(p => HasPlans(source, p))
            .SelectMany(p => p.Faction!.People.Select(m => (Key: m.Who, Said: (p, (FactionMember?)m, string.Empty)))
                .Concat(p.Faction.Ties.Where(t => t.Holds.Length > 0).Select(t => (Key: t.With, Said: (p, (FactionMember?)null, t.Holds)))))
            .ToLookup(x => x.Key, x => x.Said, StringComparer.Ordinal);

        /// <summary>Where everything goes, in a layout that places people and pages; null in the Classic one.</summary>
        public WorldPlan? World { get; set; }

        /// <summary>Whether a table of all the factions' aims stands before them (<see cref="Intrigue"/>).</summary>
        public bool FactionsTold { get; set; }

        // The heading of an entry, and its position. The chapter is "# title", a blank line, then this builder's text: two lines in.
        // Level 0 is the entry its chapter is about: the chapter's title is its heading, so only its place is noted, on an empty line.
        public void Head(StringBuilder sb, int level, string name, string kind, string owner, string sub = "", bool hasArt = false, string placement = "", string subject = "",
            IReadOnlyList<BookMergedEntry>? merged = null)
        {
            lines += sb.ToString(counted, sb.Length - counted).Count(c => c == '\n');
            counted = sb.Length;
            var line = 2 + lines;
            var heading = level == 0 ? string.Empty : new string('#', level) + " " + Escape(name);
            sb.Append(heading).Append("\n\n");
            Positions.Add(new BookEntryPosition(current, heading, line, kind, owner, sub, name, placement, hasArt, subject, Source.Audience) { Merged = merged ?? [] });
        }

        // A group of entries inside a chapter (a region, a kind of page, a type of homebrew): a heading with a marker and an anchor of its
        // own, so a merge or an AI edit takes it as a unit and the contents can point at it, but no picture's place (BookSlots.For).
        public void Group(StringBuilder sb, int level, string label, string kind, string owner, string subject) =>
            Head(sb, level, label, kind, owner, subject: subject);

        public void Text(StringBuilder sb, string? markdown) => Paragraph(sb, Links, markdown);

        public bool Add(string id, Func<string> title, Action<StringBuilder> body)
        {
            var sb = new StringBuilder();
            current = id;
            (counted, lines) = (0, 0);
            body(sb);
            if (sb.Length == 0) return false;
            Chapters.Add(new BookSection(id, "# " + Escape(title()) + "\n\n" + sb));
            return true;
        }

        // What a part of a chapter would come to, with nothing written.
        public T Try<T>(Action<StringBuilder> body, Func<StringBuilder, IReadOnlyList<BookEntryPosition>, T> measure)
        {
            var sb = new StringBuilder();
            var before = Positions.Count;
            var printed = Printed.ToHashSet(StringComparer.Ordinal);
            (counted, lines) = (0, 0);
            body(sb);
            var result = measure(sb, Positions.GetRange(before, Positions.Count - before));
            Positions.RemoveRange(before, Positions.Count - before);
            Printed = printed;
            return result;
        }

        // The appendices are lettered in the order they are in the book: a campaign with no cast to print has its homebrew as the first.
        public void Appendix(string id, string title, Action<StringBuilder> body)
        {
            if (Add(id, () => appendix < Labels.AppendixLetters.Length
                    ? string.Format(CultureInfo.InvariantCulture, Labels.Appendix, Labels.AppendixLetters[appendix], title) : title, body))
            {
                appendix++;
            }
        }
    }

    // The first shape (docs/BOOK_EXPORT.md 51), one chapter for each kind of thing: what the book is, what has happened, the world, and the
    // people and the homebrew as appendices at the back.
    private static void Classic(Draft book)
    {
        var (source, labels) = (book.Source, book.Labels);
        book.Add("overview", () => labels.Overview, sb => Opening(book, sb));
        book.Add("chronicle", () => labels.Chronicle, sb => Sessions(book, sb));
        book.Add("gazetteer", () => labels.Gazetteer, sb =>
        {
            foreach (var region in source.Regions.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                book.Group(sb, 2, region.Name, BookEntryPosition.Region, region.Id, BookSlots.RegionSubject(region.Id));
                foreach (var place in region.Locations) Place(book, sb, 3, region, place);
            }
        });

        book.Add("lore", () => labels.Lore, sb => Lore(book, sb, source.Facts));
        book.Add("pages", () => labels.Pages, sb => Pages(book, sb, 2, "pages", source.Wiki));
        book.Appendix("cast", labels.Cast, sb =>
        {
            foreach (var one in Cast(source)) Person(book, sb, 2, one);
        });
        Homebrew(book);
    }

    // What the campaign says of itself. The tagline is on the cover: here it only stands in for a description nobody wrote.
    private static void Opening(Draft book, StringBuilder sb)
    {
        var campaign = book.Source.Campaign;
        book.Text(sb, !string.IsNullOrWhiteSpace(campaign.Description) ? campaign.Description : campaign.Tagline.Length > 0 ? "*" + Escape(campaign.Tagline) + "*" : null);
    }

    // Each session is an entry, so it has a scene picture's place (28.3, step 7) and is a unit of its own for AI edits.
    private static void Sessions(Draft book, StringBuilder sb, int level = 2)
    {
        foreach (var session in book.Source.Sessions)
        {
            book.Head(sb, level, session.Title, "scene", session.Id, placement: BookArtPlacement.Place, subject: BookSlots.SessionSubject(session.Id));
            book.Text(sb, session.Recap);
            if (book.Source.Audience == BookAudience.Dm && !string.IsNullOrWhiteSpace(session.DmSummary))
            {
                sb.Append(":::dm\n").Append(session.DmSummary.Trim()).Append("\n:::\n\n");
            }
        }
    }

    private static void Place(Draft book, StringBuilder sb, int level, RegionDocument region, LocationDocument place)
    {
        var page = book.About.GetValueOrDefault(place.Id);
        book.Head(sb, level, place.Name, "location", region.Id, place.Id, place.HasArt, BookArtPlacement.Place, BookSlots.LocationSubject(region.Id, place.Id), Merged(page));
        foreach (var text in Texts(place.Name, place.Description, page?.Body)) book.Text(sb, text);
        CluesHere(book, sb, [WikiChapter.Place(place.Id), .. Keys(page)]);
    }

    // Each fact is a paragraph and its details follow as they were written: a secret block inside them must keep its own lines, or its marker
    // stops being a marker and prints. A fact with no details is a sentence, not a heading: one of many is a line of a list, a lone one is text.
    private static void Lore(Draft book, StringBuilder sb, IReadOnlyCollection<FactDocument> facts)
    {
        foreach (var fact in facts)
        {
            if (string.IsNullOrWhiteSpace(fact.Details))
            {
                book.Text(sb, (facts.Count > 1 ? "- " : string.Empty) + Escape(fact.Summary));
                continue;
            }

            book.Text(sb, "**" + Escape(fact.Summary) + "**");
            book.Text(sb, fact.Details);
        }
    }

    // Wiki pages by the wiki's kinds, what the party is to do first: quests, who is behind them, who and where, and the rest.
    private static void Pages(Draft book, StringBuilder sb, int level, string group, IEnumerable<WikiPageDocument> among, Action<WikiPageDocument>? after = null)
    {
        var labels = book.Labels;
        (WikiPageKind Kind, string Label)[] kinds =
        [
            (WikiPageKind.Chapter, labels.Chapters), (WikiPageKind.Quest, labels.Quests), (WikiPageKind.Faction, labels.Factions), (WikiPageKind.Person, labels.People),
            (WikiPageKind.Place, labels.Places), (WikiPageKind.General, labels.OtherPages)
        ];
        var told = book.About.Values.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var given = among.Where(p => !told.Contains(p.Id)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var (kind, label) in kinds)
        {
            var pages = kind == WikiPageKind.Chapter ? WikiChapter.InOrder(given) : given.Where(p => p.Kind == kind).ToList();
            if (pages.Count == 0) continue;
            book.Group(sb, level, label, BookEntryPosition.Group, group + "/" + kind, BookSlots.GroupSubject(group, kind.ToString()));
            foreach (var page in pages)
            {
                Page(book, sb, level + 1, page);
                after?.Invoke(page);
            }
        }
    }

    private static void Page(Draft book, StringBuilder sb, int level, WikiPageDocument page)
    {
        book.Head(sb, level, page.Title, "wiki", page.Id, hasArt: page.HasArt, placement: BookArtPlacement.Place, subject: BookSlots.WikiSubject(page.Id));
        PageText(book, sb, page);
    }

    private static IEnumerable<string> Keys(WikiPageDocument? page) => page == null ? [] : [WikiChapter.Page(page.Id)];

    private static void Person(Draft book, StringBuilder sb, int level, (ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies) one)
    {
        var (actor, name, copies) = one;
        var source = book.Source;
        var page = book.About.GetValueOrDefault(actor.Id);
        book.Head(sb, level, name, "portrait", actor.Id, hasArt: actor.HasPortrait, placement: BookArtPlacement.Portrait, subject: BookSlots.ActorSubject(source.Audience, actor),
            merged: [.. copies.Select(c => new BookMergedEntry("portrait", c.Id, BookSlots.ActorSubject(source.Audience, c))), .. Merged(page)]);
        // What players see of them, said to the GM as such (the draft boxes it); the party's own book just says it.
        var seen = actor.PublicDescription?.Trim();
        foreach (var text in Texts(name, seen, actor.Biography, page?.Body))
        {
            book.Text(sb, source.Audience == BookAudience.Dm && text == seen && !text.Contains(":::", StringComparison.Ordinal) ? ":::players\n" + text + "\n:::" : text);
        }

        string[] keys = [WikiMystery.Person(actor.Id), .. copies.Select(c => WikiMystery.Person(c.Id)), .. Keys(page)];
        Stands(book, sb, keys);
        CluesHere(book, sb, keys);
    }

    // By the system's types (its creatures, its items), each under the name the system gives it.
    private static void Homebrew(Draft book) => book.Appendix("homebrew", book.Labels.Homebrew, sb => Homebrew(book, sb));

    private static void Homebrew(Draft book, StringBuilder sb)
    {
        var types = book.Source.Homebrew.Where(e => !book.Printed.Contains(BookSlots.HomebrewSubject(e.Id))).GroupBy(e => e.Type.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Type: g.Key, Label: TypeLabel(book.Labels, g.Key), Entries: g.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .OrderBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Type, StringComparer.Ordinal);
        foreach (var (type, label, list) in types)
        {
            book.Group(sb, 2, label, BookEntryPosition.Group, "homebrew/" + type, BookSlots.GroupSubject("homebrew", type.ToLowerInvariant()));
            foreach (var entry in list) Homebrew(book, sb, 3, entry);
        }
    }

    private static void Homebrew(Draft book, StringBuilder sb, int level, HomebrewEntryDocument entry)
    {
        book.Head(sb, level, entry.Name, "homebrew", entry.Id, hasArt: entry.HasArt, placement: BookArtPlacement.Portrait, subject: BookSlots.HomebrewSubject(entry.Id));
        book.Text(sb, entry.Description);
    }

    /// <summary>
    /// The pictures this audience has, matched to the entries <see cref="Compile(BookSource, string, BookLabels?, out IReadOnlyList{BookEntryPosition})"/>
    /// wrote (so the entries are the audience's own, and the picture flag is the one its source holds: a stranger's mask has none).
    /// <paramref name="art"/> was read from the same source; an entry it has no picture for is simply not listed.
    /// </summary>
    public static IReadOnlyList<BookArtAnchor> ArtAnchors(IReadOnlyList<BookEntryPosition> entries, BookArt art)
    {
        var anchors = new List<BookArtAnchor>();
        foreach (var entry in entries)
        {
            // A picture the GM put in this entry's slot for the book comes first; it is looked up for the audience the entry was
            // compiled for, so a GM-edition picture cannot come back for a party entry even from the GM's map.
            var asset = art.Slot(entry.SlotKey, entry.Audience) ?? (!entry.HasArt ? null : entry.Kind switch
            {
                "portrait" => art.Portrait(entry.Owner),
                "location" => art.Location(entry.Owner, entry.Sub),
                "wiki" => art.Wiki(entry.Owner),
                "homebrew" => art.Homebrew(entry.Owner),
                BookEntryPosition.Map => art.Map(entry.Owner),
                _ => null
            });
            if (asset != null) anchors.Add(new BookArtAnchor(entry, asset));
        }

        return anchors;
    }

    /// <summary>
    /// The names a reader of this book may be given for a stored mention. They come from the source, which was read for the same
    /// audience, so a stranger's mention of a hidden character resolves to nothing and a masked one to its mask. Items resolve to nothing.
    /// </summary>
    public static Func<string, string, string?> Mentions(BookSource source)
    {
        var actors = source.Actors.ToDictionary(a => a.Id, a => a.Name, StringComparer.Ordinal);
        var places = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var region in source.Regions)
        {
            places[region.Id] = region.Name;
            foreach (var place in region.Locations)
            {
                places[place.Id] = place.Name;
            }
        }

        return (kind, id) => kind switch
        {
            "actor" => actors.GetValueOrDefault(id),
            "place" => places.GetValueOrDefault(id),
            _ => null
        };
    }

    /// <summary>
    /// The names this edition gives its people, places, pages and homebrew, for the facts check of an AI edit (docs/BOOK_EXPORT.md 42). They
    /// come from the source, read for the same audience, so the party edition's are what the party may read (a masked character's mask);
    /// a party edit is never checked against the GM's names.
    /// </summary>
    public static IReadOnlyList<string> Names(BookSource source) =>
        source.Actors.Select(a => a.Name)
            .Concat(source.Regions.SelectMany(r => r.Locations.Select(l => l.Name).Prepend(r.Name)))
            .Concat(source.Wiki.Select(w => w.Title))
            .Concat(source.Homebrew.Select(h => h.Name))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The page that is about a place or a character this book has an entry for, by the place's or character's id: its text is printed in that
    /// entry, once, and it has none of its own among the pages. A page about someone the party knows only as a stranger is left where it is, or
    /// the book would say whose mask it is; so is one about a player's character, who has no entry.
    /// </summary>
    private static Dictionary<string, WikiPageDocument> PagesOfEntries(BookSource source)
    {
        var entries = source.Regions.SelectMany(r => r.Locations).Select(l => l.Id)
            .Concat(source.Actors.Where(a => InCast(source, a) && (source.Audience == BookAudience.Dm || a.Visibility == ActorVisibility.Known)).Select(a => a.Id))
            .ToHashSet(StringComparer.Ordinal);
        var about = new Dictionary<string, WikiPageDocument>(StringComparer.Ordinal);
        foreach (var page in source.Wiki.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = !string.IsNullOrEmpty(page.PlaceId) ? page.PlaceId : page.ActorId;
            if (!string.IsNullOrEmpty(id) && entries.Contains(id)) about.TryAdd(id, page);
        }

        return about;
    }

    private static IReadOnlyList<BookMergedEntry> Merged(WikiPageDocument? page) =>
        page == null ? [] : [new BookMergedEntry("wiki", page.Id, BookSlots.WikiSubject(page.Id))];

    // The people the party meets, not the party: the book is the adventure as a source book, for a table that brings its own characters.
    // A player's own copy (BookSource.OwnedActorIds) still has that player's characters, which is where what only they were told is.
    private static bool InCast(BookSource source, ActorDocument actor) => actor.Kind != ActorKind.PlayerCharacter || source.OwnedActorIds.Contains(actor.Id);

    private static readonly Regex Numbered = new(@"^(?<name>.*\S)\s+#?\d{1,3}$", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    /// <summary>
    /// The cast by name. Copies of one creature ("Drowned Sailor 1", "2", "3", with the same words about each) are one entry under the name without
    /// its number: the first of them that has a portrait, or the first. Two people of one name are two people: only a number makes a copy. A
    /// stranger is never one with someone the party knows.
    /// </summary>
    private static IEnumerable<(ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies)> Cast(BookSource source)
    {
        static string? Base(string name) => Numbered.Match(name.Trim()) is { Success: true } m ? m.Groups["name"].Value : null;
        var entries = new List<(ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies)>();
        foreach (var group in source.Actors.Where(a => InCast(source, a)).GroupBy(a => a.Kind == ActorKind.PlayerCharacter || Base(a.Name) is not { } name ? a.Id
                     : string.Join('\u0001', name.ToUpperInvariant(), a.Kind, source.Audience == BookAudience.Party ? a.Visibility : null, a.PublicDescription?.Trim(), a.Biography?.Trim())))
        {
            var all = group.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var shown = all.FirstOrDefault(a => a.HasPortrait) ?? all[0];
            entries.Add((shown, all.Count > 1 ? Base(shown.Name)! : shown.Name, all.Where(a => a != shown).ToList()));
        }

        return entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private static readonly Regex OwnHeading = new(@"^\s*#{1,6}[ \t]+(?<name>[^\n]+?)[ \t#]*(\n|$)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>An entry's texts, each said once: a description its page was started from (or that was copied from the page) is not printed beside
    /// it, and a text that opens with the entry's own name as a heading starts after it.</summary>
    private static List<string> Texts(string name, params string?[] texts)
    {
        var kept = new List<string>();
        foreach (var given in texts)
        {
            var text = (given ?? string.Empty).ReplaceLineEndings("\n").Trim();
            if (OwnHeading.Match(text) is { Success: true } h && string.Equals(h.Groups["name"].Value.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase)) text = text[h.Length..].Trim();
            // By whole lines: "Tall" is not said by "Taller than the door".
            static bool Says(string longer, string shorter) => ("\n" + longer + "\n").Contains("\n" + shorter + "\n", StringComparison.Ordinal);
            if (text.Length == 0 || kept.Any(k => Says(k, text))) continue;
            kept.RemoveAll(k => Says(text, k));
            kept.Add(text);
        }

        return kept;
    }

    private static string TypeLabel(BookLabels labels, string type) =>
        labels.HomebrewType?.Invoke(type) is { } label && !string.IsNullOrWhiteSpace(label) ? label.Trim() : type.Length > 0 ? type : labels.Homebrew;

    private static void Paragraph(StringBuilder sb, Func<string, string> links, string? markdown)
    {
        if (!string.IsNullOrWhiteSpace(markdown))
        {
            sb.Append(links(markdown).Trim()).Append("\n\n");
        }
    }

    // Anything the renderer would read as [[inner]] (BookMarkdownRenderer.Bracket: up to the first "]]", no "[" and no line break inside),
    // and the longer ones it would not, which are rewritten too: this errs toward rewriting.
    private static readonly Regex PageLink = new(@"\[\[(?<inner>[^\[\n]*?)\]\]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    // Anything either reader takes for a stored mention (BookWork.Prepare reads one in any case, with spaces before the colon) is left to them:
    // both fail closed, and a mention's label is never printed. Reading "[[Actor:x|Name]]" as a page link here would print the label.
    private static readonly Regex StoredMention = new(@"^\s*(actor|place|item)\s*:", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

    /// <summary>
    /// What a <c>[[Page]]</c> or <c>[[Page|shown]]</c> link in free text may say in this edition. The GM edition keeps every link. The party
    /// edition keeps a link to a page its source holds (the party may open it); a link to any other page, one the party may not see or one that
    /// does not exist (the party source cannot tell them apart), prints its <c>|shown</c> words as plain text, the GM's own words for the
    /// reader, or nothing when it has none: the page's title is never printed, and so never reaches a model either, since the chapter a
    /// model is shown and the director's outline are both cut from this text. Stored mentions are left to the mention resolver.
    /// </summary>
    private static Func<string, string> PageLinks(BookSource source)
    {
        if (source.Audience == BookAudience.Dm) return text => text;
        var pages = source.Wiki;
        return text => !text.Contains("[[", StringComparison.Ordinal) ? text : PageLink.Replace(text, m =>
        {
            var inner = m.Groups["inner"].Value;
            var pipe = inner.IndexOf('|');
            var target = (pipe < 0 ? inner : inner[..pipe]).Trim();
            if (StoredMention.IsMatch(target)) return m.Value;
            if (target.Length > 0 && WikiLinks.TargetOfTitle(target, pages) != null) return m.Value;
            var shown = pipe < 0 ? string.Empty : inner[(pipe + 1)..].Trim();
            return shown.Length == 0 ? string.Empty : Escape(shown);
        });
    }

    /// <summary>A name or title as literal text: every character the dialect treats as markup is escaped, ":" too, so no title can
    /// open a secret block.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 4);
        foreach (var c in text.ReplaceLineEndings(" "))
        {
            if (c is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '<' or '>' or '(' or ')' or '#' or '+' or '-' or '.' or '!' or '|' or '~' or ':' or '"' or '\'' or '&')
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }
}

/// <summary>The block class a picture is laid out with (see the theme's <c>.art-portrait</c> and <c>.art-place</c>).</summary>
public static class BookArtPlacement
{
    /// <summary>Narrow, beside the entry's first lines.</summary>
    public const string Portrait = "art-portrait";

    /// <summary>Full width of the column, under the heading.</summary>
    public const string Place = "art-place";

    /// <summary>Across both columns, under the chapter title.</summary>
    public const string Header = "art-header";
}

/// <summary>An entry of the compiled book that has a heading of its own, and where that heading is: <paramref name="Line"/> counts lines of the
/// chapter's Markdown from zero. <paramref name="HasArt"/> is the picture flag the audience's source holds for it. <paramref name="Subject"/> is
/// what its picture slot is about as <paramref name="Audience"/> sees it (<see cref="BookSlots"/>).</summary>
public sealed record BookEntryPosition(string Section, string Heading, int Line, string Kind, string Owner, string Sub, string Alt, string Placement, bool HasArt, string Subject, BookAudience Audience)
{
    /// <summary>The kind of a region of the gazetteer: a group whose entries are its places.</summary>
    public const string Region = "region";

    /// <summary>The kind of any other group (a kind of page, a type of homebrew).</summary>
    public const string Group = "group";

    /// <summary>The kind of a map: its picture is the map itself, so nothing else may be put there.</summary>
    public const string Map = "map";

    /// <summary>The kind of a prepared encounter, in the GM edition only.</summary>
    public const string Encounter = "encounter";

    /// <summary>The kind of a pack's creature or hazard beside a fight that has it, in the GM's one-shot only.</summary>
    public const string Creature = "creature";

    /// <summary>The entry's key: its picture slot's, and the anchor of its marker in the draft (<c>#e-KEY</c>).</summary>
    public string SlotKey => BookSlots.KeyFor(Subject);

    /// <summary>A heading that groups entries (docs/BOOK_EXPORT.md 51): it has a marker and an anchor, and no picture's place.</summary>
    public bool IsGroup => Kind is Region or Group;

    /// <summary>Whether a picture may be suggested, drawn or uploaded for it: not for a group, a map, an encounter or a pack's creature.</summary>
    public bool TakesPicture => !IsGroup && Kind is not (Map or Encounter or Creature);

    /// <summary>The entry its chapter is about: the chapter's title is its heading (docs/BOOK_EXPORT.md 59).</summary>
    public bool OpensChapter => Heading.Length == 0;

    /// <summary>The level of its heading: 2 for <c>##</c>, 1 when that is the chapter's title.</summary>
    public int Level => OpensChapter ? 1 : Heading.TakeWhile(c => c == '#').Count();

    /// <summary>What this entry stands for besides its owner: the page whose text it prints, the copies of a creature it is one of. A link to
    /// one of them leads here, and so does a picture the GM put in its place in the book before they were one entry.</summary>
    public IReadOnlyList<BookMergedEntry> Merged { get; init; } = [];

    /// <summary>Listed in the contents: every entry and every region (what is in it one level under it), but not a group of pages or
    /// homebrew (its entries are listed), nor a map, an encounter or its creatures.</summary>
    public bool InContents => Kind == Region || TakesPicture;
}

/// <summary>Something an entry of another subject was made to speak for (<see cref="BookEntryPosition.Merged"/>).</summary>
public sealed record BookMergedEntry(string Kind, string Owner, string Subject);

/// <summary>One existing picture and the entry whose heading it follows.</summary>
public sealed record BookArtAnchor(BookEntryPosition Entry, string Asset);
