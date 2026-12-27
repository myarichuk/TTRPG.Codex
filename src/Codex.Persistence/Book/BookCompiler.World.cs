using System.Globalization;
using System.Text;
using Codex.Core.Book;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// The World book (docs/BOOK_EXPORT.md 57): a chapter for each region, with what is going on there first and then its places, each with its lore,
/// its map, the people met there and the fights prepared for it. What belongs to no one place is in chapters of its own after them.
/// <para>What belongs where is read from the source's own texts (who and what they mention), never from the ids stored beside them: those were
/// collected from the whole text, secret blocks included, so in the party edition a placement made from them would tell what a secret says.</para>
/// </summary>
public static partial class BookCompiler
{
    /// <summary>The most regions with a chapter of their own; the smaller ones beyond it share one.</summary>
    public const int MaxRegionChapters = 24;

    /// <summary>A region or a chapter with less text than this gets no banner of its own: a page that opens with a title over one sentence is
    /// what makes a book look unfinished.</summary>
    private const int Slight = 400;

    /// <summary>In a book of one region, a place that comes to this much with everything in it is a chapter: most of a page. Fewer than two such
    /// places leave the region one chapter.</summary>
    private const int Large = 1500;

    private const int Deepest = 6;

    private static void World(Draft book)
    {
        var (source, labels) = (book.Source, book.Labels);
        var adventure = source.Template == BookTemplates.Adventure;
        var investigation = source.Template == BookTemplates.Investigation;
        var world = book.World = new WorldPlan(book, adventure ? new ChapterPlan(book) : null, investigation ? Mysteries(book) : [],
            source.Template == BookTemplates.Intrigue ? Factions(book) : []);
        var regions = source.Regions.Where(r => !world.Listed(r)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => (Region: r, Size: Size(book, sb => Region(book, world, sb, 2, r))))
            .Where(r => r.Size > 0).ToList();
        // The adventure's chapters are the campaign's own: the rest of the world is one chapter after them, to look things up in.
        var own = (adventure ? [] : regions.Count == 1 ? regions : regions.Where(r => r.Size >= Slight || r.Region == world.Only).OrderByDescending(r => r.Size).Take(MaxRegionChapters))
            .Select(r => r.Region.Id).ToHashSet(StringComparer.Ordinal);
        // A chapter for each region would make a book of one long chapter when there is one region: its large places are the chapters then.
        var large = (adventure || world.Only == null ? [] : world.PlacesUnder(world.Only, null))
            .Select(p => (Place: p, Size: Size(book, sb => PlaceAndAll(book, world, sb, 2, world.Only!, p)))).Where(p => p.Size >= Large).ToList();
        var chapters = (large.Count < 2 ? [] : large.OrderByDescending(p => p.Size).Take(MaxRegionChapters)).Select(p => p.Place.Id).ToHashSet(StringComparer.Ordinal);
        var lore = world.FactsOf(WorldPlan.Nowhere);
        var slightLore = Size(book, sb => Lore(book, sb, lore)) is > 0 and < Slight;
        var slightStory = Size(book, sb => Sessions(book, sb)) is > 0 and < Slight;

        book.Add("overview", () => labels.Overview, sb =>
        {
            Opening(book, sb);
            // The regions the chapters take their places from are the book's too.
            Introduction(book, sb, adventure ? [.. source.Regions.Where(r => r.Locations.Count > 0).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)] : [.. regions.Select(r => r.Region)]);
            if (slightStory)
            {
                book.Group(sb, 2, labels.Chronicle, BookEntryPosition.Group, "overview/chronicle", BookSlots.GroupSubject("overview", "chronicle"));
                Sessions(book, sb, 3);
            }

            if (slightLore)
            {
                book.Group(sb, 2, labels.Lore, BookEntryPosition.Group, "overview/lore", BookSlots.GroupSubject("overview", "lore"));
                Lore(book, sb, lore);
            }
        });

        if (world.Chapters is { } plan) Adventure(book, world, plan);
        Investigation(book, world);
        Intrigue(book, world);
        foreach (var (region, _) in regions.Where(r => own.Contains(r.Region.Id)))
        {
            book.Add(BookSlots.RegionSection(region.Id), () => region.Name, sb => Region(book, world, sb, 2, region, chapters));
            foreach (var place in world.PlacesUnder(region, null).Where(p => chapters.Contains(p.Id)))
            {
                book.Add(BookSlots.PlaceSection(region.Id, place.Id), () => place.Name, sb => PlaceAndAll(book, world, sb, 1, region, place));
            }
        }

        book.Add("gazetteer", () => own.Count > 0 ? labels.Elsewhere : labels.Gazetteer, sb =>
        {
            foreach (var (region, _) in regions.Where(r => !own.Contains(r.Region.Id)))
            {
                book.Group(sb, 2, region.Name, BookEntryPosition.Region, region.Id, BookSlots.RegionSubject(region.Id));
                Region(book, world, sb, 3, region);
            }
        });

        book.Add("pages", () => labels.Pages, sb =>
        {
            Pages(book, sb, 2, "pages", source.Wiki.Where(p => world.HomeOf(p) == null && !world.Listed(p)), page => Lore(book, sb, world.FactsOf(WorldPlan.Key(page))));
            Encounters(book, sb, 2, "pages", world.EncountersAt(WorldPlan.Nowhere));
        });
        if (!slightLore) book.Add("lore", () => labels.Lore, sb => Lore(book, sb, lore));
        if (!slightStory) book.Add("chronicle", () => labels.Chronicle, sb => Sessions(book, sb));
        book.Appendix("cast", labels.Cast, sb =>
        {
            foreach (var one in world.PeopleAt(WorldPlan.Nowhere)) PersonAndLore(book, world, sb, 2, one);
        });
        Homebrew(book);
    }

    // How much a part of the book comes to, without writing it: a picture counts as the text it takes the room of.
    private static int Size(Draft book, Action<StringBuilder> body) =>
        book.Try(body, (text, entries) => text.Length == 0 ? 0 : Math.Max(1, text.Length - entries.Sum(e => e.Heading.Length + 2) + entries.Count(e => e.HasArt) * Slight));

    // What the book holds, in a sentence or two. Not in a player's own copy: their counts differ from the party's, and the paragraph would be
    // taken for something only they may read (BookPlayerBook).
    private static void Introduction(Draft book, StringBuilder sb, IReadOnlyList<RegionDocument> regions)
    {
        var source = book.Source;
        if (book.Labels.Introduction is not { } write || source.OwnedActorIds.Count > 0) return;
        var quests = source.Wiki.Where(p => p.Kind == WikiPageKind.Quest).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => p.Title.IndexOfAny(['[', ']', '|', '\n', '\r']) < 0 && WikiLinks.TargetOfTitle(p.Title, source.Wiki) == p ? "[[" + p.Title + "]]" : Escape(p.Title));
        var contents = new BookContents([.. regions.Select(r => "[[place:" + r.Id + "]]")], regions.Sum(r => r.Locations.Count),
            Cast(source).Count(c => c.Actor.Kind == ActorKind.NonPlayerCharacter), [.. quests]);
        if (contents.Regions.Count + contents.People + contents.Quests.Count > 0) book.Text(sb, write(contents));
    }

    private static void Region(Draft book, WorldPlan world, StringBuilder sb, int level, RegionDocument region, IReadOnlySet<string>? elsewhere = null, bool goingOn = true)
    {
        var labels = book.Labels;
        CluesHere(book, sb, [WikiChapter.Place(region.Id)]);
        Lore(book, sb, world.FactsOf(region.Id));
        Map(book, sb, level, region, null);
        FoundHere(book, sb, world, region.Id);

        // What the party can take up here, then who is behind it, wherever in the region each of them is.
        var afoot = world.PagesIn(region).Where(p => goingOn && p.Kind is WikiPageKind.Quest or WikiPageKind.Faction).OrderBy(p => p.Kind == WikiPageKind.Quest ? 0 : 1).ToList();
        if (afoot.Count > 0)
        {
            Titled(labels.GoingOn, "afoot");
            foreach (var page in afoot) PageAndLore(book, world, sb, level + 1, page);
        }

        foreach (var place in world.PlacesUnder(region, null).Where(p => elsewhere?.Contains(p.Id) != true)) PlaceAndAll(book, world, sb, level, region, place);

        // Met in more than one of its places, or somewhere in it that nothing says.
        var people = world.PeopleAt(region.Id);
        var about = world.PagesAt(region.Id);
        var written = about.Where(p => p.Kind == WikiPageKind.Person).ToList();
        if (people.Count + written.Count > 0)
        {
            Titled(labels.People, "people");
            foreach (var one in people) PersonAndLore(book, world, sb, level + 1, one);
            foreach (var page in written) PageAndLore(book, world, sb, level + 1, page);
        }

        var others = about.Where(p => p.Kind != WikiPageKind.Person).ToList();
        if (others.Count > 0)
        {
            Titled(labels.OtherPages, "pages");
            foreach (var page in others) PageAndLore(book, world, sb, level + 1, page);
        }

        Encounters(book, sb, level, region.Id, world.EncountersAt(region.Id));

        void Titled(string label, string group) => book.Group(sb, level, label, BookEntryPosition.Group, region.Id + "/" + group, BookSlots.GroupSubject(region.Id, group));
    }

    // At level 1 the place is the chapter, and has no heading beside its title.
    private static void PlaceAndAll(Draft book, WorldPlan world, StringBuilder sb, int level, RegionDocument region, LocationDocument place)
    {
        var inner = Math.Min(Deepest, level + 1);
        Place(book, sb, level == 1 ? 0 : level, region, place);
        Lore(book, sb, world.FactsOf(place.Id));
        Map(book, sb, inner, region, place);
        FoundHere(book, sb, world, place.Id);
        foreach (var one in world.PeopleAt(place.Id)) PersonAndLore(book, world, sb, inner, one);
        foreach (var page in world.PagesAt(place.Id)) PageAndLore(book, world, sb, inner, page);
        foreach (var plan in world.EncountersAt(place.Id)) Encounter(book, sb, inner, plan);
        foreach (var child in world.PlacesUnder(region, place)) PlaceAndAll(book, world, sb, inner, region, child);
    }

    private static void PersonAndLore(Draft book, WorldPlan world, StringBuilder sb, int level, (ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies) one)
    {
        Person(book, sb, level, one);
        Lore(book, sb, world.FactsOf(WorldPlan.Key(one.Actor)));
    }

    private static void PageAndLore(Draft book, WorldPlan world, StringBuilder sb, int level, WikiPageDocument page)
    {
        Page(book, sb, level, page);
        Lore(book, sb, world.FactsOf(WorldPlan.Key(page)));
    }

    private static void Map(Draft book, StringBuilder sb, int level, RegionDocument region, LocationDocument? place)
    {
        if (book.Source.Maps.FirstOrDefault(m => m.RegionId == region.Id && (place == null ? string.IsNullOrEmpty(m.LocationId) : m.LocationId == place.Id)) is not { } map) return;
        var name = !string.IsNullOrWhiteSpace(map.Name) ? map.Name : place?.Name ?? region.Name;
        book.Head(sb, level, string.Format(CultureInfo.InvariantCulture, book.Labels.Map, name), BookEntryPosition.Map, map.Id, hasArt: true, placement: BookArtPlacement.Place,
            subject: BookSlots.MapSubject(map.Id));
    }

    private static void Encounters(Draft book, StringBuilder sb, int level, string group, IReadOnlyList<PreparedEncounterDocument> plans)
    {
        if (plans.Count == 0) return;
        book.Group(sb, level, book.Labels.Encounters, BookEntryPosition.Group, group + "/encounters", BookSlots.GroupSubject(group, "encounters"));
        foreach (var plan in plans) Encounter(book, sb, level + 1, plan);
    }

    // Who is in it, what else is asked of the party, and the GM's notes. Only the GM's source holds any.
    private static void Encounter(Draft book, StringBuilder sb, int level, PreparedEncounterDocument plan)
    {
        var source = book.Source;
        book.Head(sb, level, plan.Name, BookEntryPosition.Encounter, plan.Id, subject: BookSlots.EncounterSubject(plan.Id));
        var lines = plan.Lines.Select(line =>
        {
            var name = line.ActorId is { Length: > 0 } actor && source.Actors.Any(a => a.Id == actor) ? "[[actor:" + actor + "]]"
                : Brewed(source, line) is { } own ? Link(line.Name, BookSlots.HomebrewSubject(own.Id))
                : Packed(source, line) is { } pack ? Link(pack.In(book.Language).Name, BookSlots.CreatureSubject(pack.Type, pack.Id))
                : Escape(line.Name);
            return "- " + (line.Count > 1 ? line.Count.ToString(CultureInfo.InvariantCulture) + " × " : string.Empty) + name + (string.IsNullOrWhiteSpace(line.Note) ? string.Empty : " (" + Escape(line.Note) + ")");
        }).Concat(plan.Challenges.Where(c => !string.IsNullOrWhiteSpace(c.Name)).Select(c => "- " + Escape(c.Name)));
        book.Text(sb, string.Join('\n', lines));
        book.Text(sb, plan.Notes);
        CluesHere(book, sb, [WikiChapter.Encounter(plan.Id)]);
        if (source.Template == BookTemplates.OneShot) Numbers(book, sb, Math.Min(Deepest, level + 1), plan);
    }

    private static string Link(string name, string subject) => "[" + Escape(name) + "](#e-" + BookSlots.KeyFor(subject) + ")";

    private static HomebrewEntryDocument? Brewed(BookSource source, PreparedLine line) => !line.IsHomebrew ? null
        : source.Homebrew.FirstOrDefault(h => h.EntryId == line.EntryId && string.Equals(h.Type, line.EntryType, StringComparison.OrdinalIgnoreCase));

    private static BookCreature? Packed(BookSource source, PreparedLine line) => line.IsHomebrew ? null
        : source.Creatures.FirstOrDefault(c => c.Id == line.EntryId && string.Equals(c.Type, line.EntryType, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Where everything goes. A person, a page or a fact has one home: the place it belongs to, the region when it belongs to several places of
    /// it, or nowhere (its own chapter at the back) when it belongs to several regions or to none. A place that names someone settles it; only when
    /// none does is it read from what is written about them, because a life story names many places its owner is not in.
    /// </summary>
    private sealed class WorldPlan
    {
        public const string Nowhere = "";

        private readonly Dictionary<string, (RegionDocument Region, LocationDocument? Place)> _places = new(StringComparer.Ordinal);
        private readonly ILookup<(string Region, string Parent), LocationDocument> _under;
        private readonly ILookup<string, (ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies)> _people;
        private readonly Dictionary<string, string> _pageHomes = new(StringComparer.Ordinal);
        private readonly ILookup<string, WikiPageDocument> _pages;
        private readonly ILookup<string, FactDocument> _facts;
        private readonly ILookup<string, PreparedEncounterDocument> _encounters;
        private readonly Dictionary<string, string?> _links = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sameAs = new(StringComparer.Ordinal);
        private readonly BookSource _source;

        /// <summary>The region the book is about, when it is about one (docs/BOOK_EXPORT.md 59).</summary>
        public RegionDocument? Only { get; }

        /// <summary>The campaign's chapters and what each lists, in an Adventure path; what is listed stands there and nowhere else.</summary>
        public ChapterPlan? Chapters { get; }

        /// <summary>The mysteries an Investigation opens with, each a chapter of its own and printed nowhere else.</summary>
        public IReadOnlyList<WikiPageDocument> Mysteries { get; }

        /// <summary>The factions an Intrigue opens with, printed nowhere else, each with its people.</summary>
        public IReadOnlyList<WikiPageDocument> Factions { get; }

        // Who is printed with a faction, by their key: the first of the factions that names them.
        private readonly Dictionary<string, string> _factionOf = new(StringComparer.Ordinal);

        /// <summary>The one region of a one-shot, which everything with no place of its own stands in (docs/BOOK_EXPORT.md 60).</summary>
        public RegionDocument? Scene { get; }

        public WorldPlan(Draft book, ChapterPlan? chapters = null, IReadOnlyList<WikiPageDocument>? mysteries = null, IReadOnlyList<WikiPageDocument>? factions = null)
        {
            _source = book.Source;
            Chapters = chapters;
            Mysteries = mysteries ?? [];
            Factions = factions ?? [];
            foreach (var region in _source.Regions)
            {
                _places[region.Id] = (region, null);
                foreach (var place in region.Locations) _places[place.Id] = (region, place);
            }

            _under = _source.Regions.SelectMany(r => r.Locations.Select(l => (Region: r, Place: l))).ToLookup(x => (x.Region.Id, ParentOf(x.Region, x.Place)?.Id ?? Nowhere), x => x.Place);

            // A page printed inside a place or a person is that place or person; a copy of a creature is the one it is printed as.
            var cast = Cast(_source).ToList();
            foreach (var one in cast)
            {
                foreach (var copy in one.Copies) _sameAs[Key(copy)] = Key(one.Actor);
            }

            foreach (var (id, page) in book.About) _sameAs[Key(page)] = _places.ContainsKey(id) ? "place:" + id : Same("actor:" + id);
            var printed = cast.Select(c => Key(c.Actor)).Concat(_source.Wiki.Where(p => !_sameAs.ContainsKey(Key(p))).Select(Key)).ToHashSet(StringComparer.Ordinal);

            var namedAt = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var saidOf = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            static void Note(Dictionary<string, HashSet<string>> to, string key, IEnumerable<string> places)
            {
                if (!to.TryGetValue(key, out var set)) to[key] = set = new(StringComparer.Ordinal);
                set.UnionWith(places);
            }

            foreach (var place in _source.Regions.SelectMany(r => r.Locations))
            {
                foreach (var key in Named(place.Description, book.About.GetValueOrDefault(place.Id)?.Body)) Note(namedAt, key, [place.Id]);
            }

            foreach (var plan in _source.Prepared)
            {
                if (PlaceOf(plan) is not { Length: > 0 } at) continue;
                foreach (var line in plan.Lines.Where(l => !string.IsNullOrEmpty(l.ActorId))) Note(namedAt, Same("actor:" + line.ActorId), [at]);
            }

            foreach (var one in cast) Note(saidOf, Key(one.Actor), PlacesIn(Named(one.Actor.PublicDescription, one.Actor.Biography, book.About.GetValueOrDefault(one.Actor.Id)?.Body)));
            foreach (var page in _source.Wiki) Note(saidOf, Same(Key(page)), PlacesIn(Named(page.Body)));

            var facts = new List<(string Home, FactDocument Fact)>();
            foreach (var fact in _source.Facts)
            {
                var named = Named(fact.Summary, fact.Details);
                var places = PlacesIn(named).ToList();
                var subjects = named.Where(printed.Contains).ToList();
                foreach (var subject in subjects) Note(saidOf, subject, places);
                facts.Add((places.Count > 0 ? Home(places) ?? Nowhere : subjects.Count == 1 ? subjects[0] : Nowhere, fact));
            }

            // A second region with a name or two in it is no second one yet: a stub does not lay a whole book out anew.
            var written = _source.Regions.Where(r => r.Locations.Sum(l => (l.Description?.Length ?? 0) + (book.About.GetValueOrDefault(l.Id)?.Body.Length ?? 0)) >= Slight).ToList();
            Only = _source.Regions.Count == 1 ? _source.Regions[0] : written.Count == 1 ? written[0] : null;
            // A one-shot in one region is all of it there, whoever and whatever no place names included.
            Scene = _source.Template == BookTemplates.OneShot && _source.Regions.Count == 1 ? Only : null;
            var rest = Scene?.Id ?? Nowhere;
            string Settled(string key) => namedAt.TryGetValue(key, out var at) ? Home(at) ?? Nowhere : Home(saidOf.GetValueOrDefault(key) ?? []) ?? Nowhere;
            _people = cast.ToLookup(c => Settled(Key(c.Actor)) is { Length: > 0 } home ? home : rest);
            foreach (var page in _source.Wiki.Where(p => !_sameAs.ContainsKey(Key(p))))
            {
                // A page about someone this edition gives another name stays among the pages: beside them it would say who they are.
                _pageHomes[page.Id] = !string.IsNullOrEmpty(page.PlaceId) && _places.ContainsKey(page.PlaceId) ? page.PlaceId
                    : _source.Audience == BookAudience.Party && !string.IsNullOrEmpty(page.ActorId) ? Nowhere
                    // A chapter names many places, and is about none of them.
                    : page.Kind == WikiPageKind.Chapter ? Nowhere
                    : Settled(Key(page)) is { Length: > 0 } home ? home
                    // In a book of one region, what is going on is going on there.
                    : page.Kind is WikiPageKind.Quest or WikiPageKind.Faction && Only != null ? Only.Id
                    : rest;
            }

            _pages = _source.Wiki.Where(p => _pageHomes.ContainsKey(p.Id)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToLookup(p => _pageHomes[p.Id]);
            foreach (var faction in Factions.Where(f => HasPlans(_source, f)))
            {
                foreach (var member in faction.Faction!.People.Select(m => Same(m.Who)).Where(printed.Contains)) _factionOf.TryAdd(member, faction.Id);
            }

            _facts = facts.ToLookup(f => f.Home, f => f.Fact);
            _encounters = _source.Prepared.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToLookup(p => PlaceOf(p) is { Length: > 0 } home ? home : rest);
        }

        public static string Key(ActorDocument actor) => "actor:" + actor.Id;

        public static string Key(WikiPageDocument page) => "page:" + page.Id;

        /// <summary>The region or the place a page is printed under; null when it is among the pages of no region.</summary>
        public string? HomeOf(WikiPageDocument page) => _pageHomes.GetValueOrDefault(page.Id) is { Length: > 0 } home ? home : null;

        public IReadOnlyList<FactDocument> FactsOf(string home) => [.. _facts[home]];

        public IReadOnlyList<(ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies)> PeopleAt(string home) => [.. _people[home].Where(p => !_factionOf.ContainsKey(Key(p.Actor)))];

        /// <summary>The faction someone is printed with, by their key; null when they stand where they are found.</summary>
        public string? FactionOf(string key) => _factionOf.GetValueOrDefault(Same(key));

        /// <summary>Who is printed with a faction, in the GM's order: characters, and pages about a person.</summary>
        public IEnumerable<((ActorDocument Actor, string Name, IReadOnlyList<ActorDocument> Copies)? Person, WikiPageDocument? Page)> MembersOf(WikiPageDocument faction)
        {
            foreach (var key in _factionOf.Where(m => m.Value == faction.Id).Select(m => m.Key))
            {
                if (_source.Wiki.FirstOrDefault(p => Key(p) == key) is { } page) yield return (null, page);
                else yield return (_people.SelectMany(g => g).First(p => Key(p.Actor) == key), null);
            }
        }

        /// <summary>The place or region someone is found at, by their key; empty when nothing says.</summary>
        public string FoundAt(string key)
        {
            key = Same(key);
            return _people.FirstOrDefault(g => g.Any(p => Key(p.Actor) == key))?.Key ?? _pageHomes.FirstOrDefault(p => "page:" + p.Key == key).Value ?? Nowhere;
        }

        /// <summary>The keys of those found at a place or a region who are printed with their faction.</summary>
        public IEnumerable<string> ElsewhereFrom(string home) => _factionOf.Keys.Where(k => FoundAt(k) == home);

        /// <summary>The pages printed at a place or a region's end; its quests and factions are printed first (<see cref="PagesIn"/>).</summary>
        public IReadOnlyList<WikiPageDocument> PagesAt(string home) => [.. _pages[home].Where(p => p.Kind is not (WikiPageKind.Quest or WikiPageKind.Faction) && !Listed(p))];

        /// <summary>Every page of a region, its places' included.</summary>
        public IEnumerable<WikiPageDocument> PagesIn(RegionDocument region) =>
            _pages.Where(g => g.Key.Length > 0 && _places[g.Key].Region.Id == region.Id).SelectMany(g => g).Where(p => !Listed(p)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase);

        public IReadOnlyList<PreparedEncounterDocument> EncountersAt(string home) => [.. _encounters[home].Where(p => !Listed(p))];

        /// <summary>The places inside one, or at the top of a region: not those a chapter of an Adventure path lists.</summary>
        public IEnumerable<LocationDocument> PlacesUnder(RegionDocument region, LocationDocument? place) => _under[(region.Id, place?.Id ?? Nowhere)].Where(p => Chapters?.Holds(WikiChapter.Place(p.Id)) != true);

        /// <summary>Whether it is printed in a chapter of an Adventure path or by an Investigation or an Intrigue in front, and so nowhere else.</summary>
        public bool Listed(RegionDocument region) => Chapters?.Holds(WikiChapter.Place(region.Id)) == true;

        public bool Listed(WikiPageDocument page) => Mysteries.Contains(page) || Factions.Contains(page) || _factionOf.ContainsKey(Key(page)) || Chapters != null && (Chapters.Pages.Contains(page) || Chapters.Holds(WikiChapter.Page(page.Id)));

        public bool Listed(PreparedEncounterDocument plan) => Chapters?.Holds(WikiChapter.Encounter(plan.Id)) == true;

        private string PlaceOf(PreparedEncounterDocument plan) =>
            !string.IsNullOrEmpty(plan.PlaceId) && _places.ContainsKey(plan.PlaceId) ? plan.PlaceId
            : !string.IsNullOrEmpty(plan.RegionId) && _places.ContainsKey(plan.RegionId) ? plan.RegionId : Nowhere;

        private string Same(string key) => _sameAs.GetValueOrDefault(key, key);

        private static IEnumerable<string> PlacesIn(IEnumerable<string> named) => named.Where(k => k.StartsWith("place:", StringComparison.Ordinal)).Select(k => k["place:".Length..]);

        // Who, where and what a text names, as this edition's entries.
        private HashSet<string> Named(params string?[] texts)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            foreach (var link in FactLinks.Of(texts))
            {
                if (!link.StartsWith("wiki:", StringComparison.Ordinal))
                {
                    if (!link.StartsWith("place:", StringComparison.Ordinal) || _places.ContainsKey(link["place:".Length..])) named.Add(Same(link));
                    continue;
                }

                if (!_links.TryGetValue(link, out var key)) _links[link] = key = WikiLinks.Target(link["wiki:".Length..], _source.Wiki) is { } page ? Same(Key(page)) : null;
                if (key != null) named.Add(key);
            }

            return named;
        }

        // The one place, or the region of several; null for several regions, and for none.
        private string? Home(IReadOnlyCollection<string> ids)
        {
            var at = ids.Select(id => _places[id]).ToList();
            if (at.Select(a => a.Region.Id).Distinct(StringComparer.Ordinal).Count() != 1) return null;
            var places = at.Select(a => a.Place).OfType<LocationDocument>().ToList();
            // A room and the house it is in are one place: the room.
            var around = places.SelectMany(p => Around(at[0].Region, p)).ToHashSet(StringComparer.Ordinal);
            var exact = places.Where(p => !around.Contains(p.Id)).ToList();
            return exact.Count == 1 ? exact[0].Id : at[0].Region.Id;
        }

        private static IEnumerable<string> Around(RegionDocument region, LocationDocument place)
        {
            for (var parent = ParentOf(region, place); parent != null; parent = ParentOf(region, parent)) yield return parent.Id;
        }

        // The place it stands in, or null for one straight in the region: also when what it stands in is not in this edition, or when following the
        // parents leads round in a circle.
        public static LocationDocument? ParentOf(RegionDocument region, LocationDocument place)
        {
            LocationDocument? Up(LocationDocument p) => string.IsNullOrEmpty(p.ParentId) ? null : region.Locations.FirstOrDefault(l => l.Id == p.ParentId);
            var parent = Up(place);
            var steps = 0;
            for (var above = parent; above != null; above = Up(above))
            {
                if (above.Id == place.Id || ++steps > region.Locations.Count) return null;
            }

            return parent;
        }
    }
}
