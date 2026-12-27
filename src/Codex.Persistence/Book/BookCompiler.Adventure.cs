using System.Globalization;
using System.Text;
using Codex.Core.Book;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// The Adventure path (docs/BOOK_EXPORT.md 61): the World book with the campaign's own chapters in front, each a wiki page of kind
/// <see cref="WikiPageKind.Chapter"/> with what it lists printed in it. What no chapter lists is in the gazetteer, the pages and the appendices,
/// so nothing goes missing for want of a chapter.
/// <para>What a chapter lists is the GM's plan: the repository hands a player the page without it. So a chapter the party may read is its text in
/// their book, and their places stand in the gazetteer, where nothing says which chapter they belong to.</para>
/// </summary>
public static partial class BookCompiler
{
    private static void Adventure(Draft book, WorldPlan world, ChapterPlan plan)
    {
        var labels = book.Labels;
        foreach (var page in plan.Pages)
        {
            book.Add(BookSlots.ChapterSection(page.Id), () => plan.TitleOf(page), sb =>
            {
                book.Head(sb, 0, page.Title, "wiki", page.Id, hasArt: page.HasArt, placement: BookArtPlacement.Place, subject: BookSlots.WikiSubject(page.Id));
                // The opening paragraph, the panel, then the rest: a chapter that begins with a table reads like a form.
                var text = string.Join("\n\n", Texts(page.Title, page.Body));
                var lead = Lead(text);
                book.Text(sb, text[..lead]);
                ChapterGlance(book, plan, sb, page);
                book.Text(sb, text[lead..]);
                Lore(book, sb, world.FactsOf(WorldPlan.Key(page)));

                foreach (var (region, place) in plan.PlacesOf(page))
                {
                    if (place != null)
                    {
                        PlaceAndAll(book, world, sb, 2, region, place);
                        continue;
                    }

                    book.Group(sb, 2, region.Name, BookEntryPosition.Region, region.Id, BookSlots.RegionSubject(region.Id));
                    Region(book, world, sb, 3, region);
                }

                foreach (var one in plan.PagesOf(page)) PageAndLore(book, world, sb, 2, one);
                Encounters(book, sb, 2, "chapter/" + page.Id, plan.EncountersOf(page));
            });
        }
    }

    // What the GM needs before running it, in one table: a row for each thing the chapter has, and no table when it has none.
    private static void ChapterGlance(Draft book, ChapterPlan plan, StringBuilder sb, WikiPageDocument page)
    {
        if (book.Source.Audience != BookAudience.Dm) return;
        var labels = book.Labels;
        var rows = new List<string>();
        void Row(string label, IEnumerable<string> what)
        {
            if (string.Join(" · ", what) is { Length: > 0 } said) rows.Add("| **" + Escape(label) + "** | " + said + " |");
        }

        string Chapter(WikiPageDocument p) => Link(plan.TitleOf(p), BookSlots.WikiSubject(p.Id));
        string Linked(WikiPageDocument p) => Link(p.Title, BookSlots.WikiSubject(p.Id));
        var listed = (page.Chapter?.Contents ?? []).Distinct(StringComparer.Ordinal).ToList();
        var pages = listed.Select(plan.PageOf).OfType<WikiPageDocument>().ToList();
        Row(labels.Levels, page.Chapter?.Levels is { } levels ? [levels] : []);
        Row(labels.ComesAfter, plan.Pages.Where(p => p != page && p.Chapter?.LeadsTo.Contains(page.Id) == true).Select(Chapter));
        Row(labels.Places, listed.Select(plan.PlaceOf).OfType<string>().Select(id => "[[place:" + id + "]]"));
        Row(labels.Quests, pages.Where(p => p.Kind == WikiPageKind.Quest).Select(Linked));
        Row(labels.OtherPages, pages.Where(p => p.Kind != WikiPageKind.Quest).Select(Linked));
        Row(labels.Encounters, listed.Select(plan.EncounterOf).OfType<PreparedEncounterDocument>().Select(e => Link(e.Name, BookSlots.EncounterSubject(e.Id))));
        Row(labels.LeadsTo, plan.Pages.Where(p => p != page && page.Chapter?.LeadsTo.Contains(p.Id) == true).Select(Chapter));
        if (rows.Count == 0) return;
        book.Text(sb, "{{glance,wide\n**" + Escape(labels.ChapterGlance) + "**\n\n| | |\n|:---|:---|\n" + string.Join('\n', rows) + "\n}}");
    }

    // How far the text's first paragraph goes; 0 when the text opens with anything else (a heading, a list, a secret, a block).
    private static int Lead(string text)
    {
        if (text.Length < 2 || !(char.IsLetter(text[0]) || text[0] is '"' or '“' or '„' or '«' or '\'' or '‘' or '[' || text[0] is '*' or '_' && !char.IsWhiteSpace(text[1]))) return 0;
        var end = text.IndexOf("\n\n", StringComparison.Ordinal);
        var first = end < 0 ? text : text[..end];
        return first.Contains("\n:::", StringComparison.Ordinal) || first.Contains("\n#", StringComparison.Ordinal) ? 0 : first.Length;
    }

    /// <summary>
    /// The chapters in their order, and what stands in each. A thing is printed once, in the first chapter that lists it; the others name it and
    /// link to it. A place inside one its chapter has already is printed there, inside it, and so is an encounter prepared for such a place.
    /// </summary>
    private sealed class ChapterPlan
    {
        private readonly Dictionary<string, WikiPageDocument> _held = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (RegionDocument Region, LocationDocument? Place)> _places = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WikiPageDocument> _pages;
        private readonly Dictionary<string, PreparedEncounterDocument> _encounters;
        private readonly string _title;

        public IReadOnlyList<WikiPageDocument> Pages { get; }

        public ChapterPlan(Draft book)
        {
            var source = book.Source;
            _title = book.Labels.Chapter;
            // A page about a place or a character is printed as part of them, wherever they stand.
            var told = book.About.Values.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            Pages = [.. WikiChapter.InOrder(source.Wiki).Where(p => !told.Contains(p.Id))];
            foreach (var region in source.Regions)
            {
                _places[WikiChapter.Place(region.Id)] = (region, null);
                foreach (var place in region.Locations) _places[WikiChapter.Place(place.Id)] = (region, place);
            }

            _pages = source.Wiki.Where(p => p.Kind != WikiPageKind.Chapter && !told.Contains(p.Id)).ToDictionary(p => WikiChapter.Page(p.Id), StringComparer.Ordinal);
            _encounters = source.Prepared.ToDictionary(p => WikiChapter.Encounter(p.Id), StringComparer.Ordinal);
            foreach (var page in Pages)
            {
                foreach (var key in (page.Chapter?.Contents ?? []).Where(k => _places.ContainsKey(k) || _pages.ContainsKey(k) || _encounters.ContainsKey(k))) _held.TryAdd(key, page);
            }

            var inside = _held.Where(h => _places.TryGetValue(h.Key, out var at) ? at.Place != null && HolderOf(Above(at.Region, at.Place)) == h.Value
                : _encounters.TryGetValue(h.Key, out var plan) && HolderOf(Around(plan)) == h.Value).Select(h => h.Key).ToList();
            inside.ForEach(key => _held.Remove(key));
        }

        public bool Holds(string key) => _held.ContainsKey(key);

        /// <summary>"Chapter 2: The Bell Below"; the page's own title when that says which chapter it is.</summary>
        public string TitleOf(WikiPageDocument page)
        {
            var word = _title[..Math.Max(0, _title.IndexOf("{0}", StringComparison.Ordinal))].Trim();
            return word.Length > 0 && page.Title.TrimStart().StartsWith(word, StringComparison.CurrentCultureIgnoreCase) ? page.Title
                : string.Format(CultureInfo.InvariantCulture, _title, Pages.ToList().IndexOf(page) + 1, page.Title);
        }

        public IEnumerable<(RegionDocument Region, LocationDocument? Place)> PlacesOf(WikiPageDocument page) => Held(page).Where(_places.ContainsKey).Select(k => _places[k]);

        public IEnumerable<WikiPageDocument> PagesOf(WikiPageDocument page) => Held(page).Select(PageOf).OfType<WikiPageDocument>();

        public IReadOnlyList<PreparedEncounterDocument> EncountersOf(WikiPageDocument page) => [.. Held(page).Select(EncounterOf).OfType<PreparedEncounterDocument>()];

        /// <summary>What a key a chapter lists is about, in this edition: the id of a place or region, a page, an encounter; null for anything else.</summary>
        public string? PlaceOf(string key) => _places.TryGetValue(key, out var at) ? at.Place?.Id ?? at.Region.Id : null;

        public WikiPageDocument? PageOf(string key) => _pages.GetValueOrDefault(key);

        public PreparedEncounterDocument? EncounterOf(string key) => _encounters.GetValueOrDefault(key);

        private IEnumerable<string> Held(WikiPageDocument page) => (page.Chapter?.Contents ?? []).Distinct(StringComparer.Ordinal).Where(k => _held.GetValueOrDefault(k) == page).ToList();

        // The chapter of the nearest of these that has one.
        private WikiPageDocument? HolderOf(IEnumerable<string> keys) => keys.Select(_held.GetValueOrDefault).FirstOrDefault(p => p != null);

        // What a place stands in, the nearest first and its region last.
        private static IEnumerable<string> Above(RegionDocument region, LocationDocument place)
        {
            for (var parent = WorldPlan.ParentOf(region, place); parent != null; parent = WorldPlan.ParentOf(region, parent)) yield return WikiChapter.Place(parent.Id);
            yield return WikiChapter.Place(region.Id);
        }

        private IEnumerable<string> Around(PreparedEncounterDocument plan)
        {
            var at = WikiChapter.Place(!string.IsNullOrEmpty(plan.PlaceId) ? plan.PlaceId : plan.RegionId ?? string.Empty);
            if (!_places.TryGetValue(at, out var stands)) return [];
            return stands.Place == null ? [at] : Above(stands.Region, stands.Place).Prepend(at);
        }
    }
}
