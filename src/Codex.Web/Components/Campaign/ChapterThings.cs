using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Web.Components.Campaign;

/// <summary>Something a chapter or a mystery names, as the GM sees it: its key (<see cref="WikiChapter.Contents"/>), its name and where it opens.</summary>
public sealed record ChapterThing(string Key, string Name, string Icon, string Href);

/// <summary>What a chapter of the campaign can hold and where a mystery can have a clue, by its key: the places and regions, the prepared encounters, the
/// pages that are not printed as part of a place or a character. The GM's only: the names here may be ones the players have not heard.</summary>
public sealed class ChapterThings
{
    private readonly Dictionary<string, ChapterThing> _all = new(StringComparer.Ordinal);

    /// <summary>In groups for a list to choose from: each region with its places, then the encounters, then the pages.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<(ChapterThing Thing, string Shown)> Things)> Groups { get; }

    /// <summary>The same with the cast first, for a mystery: a chapter lists no people, who stand in the book where their place is.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<(ChapterThing Thing, string Shown)> Things)> WithCast { get; }

    /// <summary>The people among them: the cast, and the pages about a person.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<(ChapterThing Thing, string Shown)> Things)> People { get; }

    /// <summary>Whom a faction can stand with: the factions, then the people.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<(ChapterThing Thing, string Shown)> Things)> Parties { get; }

    public ChapterThings(Localizer l, string basePath, IEnumerable<RegionDocument> regions, IEnumerable<PreparedEncounterDocument> encounters, IEnumerable<WikiPageDocument> pages,
        IEnumerable<ActorDocument>? cast = null)
    {
        var groups = new List<(string, IReadOnlyList<(ChapterThing, string)>)>();
        var people = new List<(string, IReadOnlyList<(ChapterThing, string)>)>();
        ChapterThing Keep(string key, string name, string icon, string href) => _all[key] = new ChapterThing(key, name, icon, basePath + href);
        void Group(string label, IEnumerable<(ChapterThing, string)> things, bool who = false)
        {
            if (things.ToList() is not { Count: > 0 } list) return;
            groups.Add((label, list));
            if (who) people.Add((label, list));
        }

        if ((cast ?? []).Where(a => a.Kind != ActorKind.PlayerCharacter && !a.Retired).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => Keep(WikiMystery.Person(a.Id), a.Name, "user", "/actors/" + a.Id)).Select(t => (t, t.Name)).ToList() is { Count: > 0 } met)
        {
            people.Add((l["Page.Campaign.Section.Cast"], met));
        }

        var actors = people.ToList();

        foreach (var region in regions.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var whole = Keep(WikiChapter.Place(region.Id), l["Campaign.Wiki.Chapter.Region", region.Name], "globe", "/world#region-" + region.Id);
            Group(region.Name, PlaceTree.Ordered(region.Locations)
                .Select(p => (Keep(WikiChapter.Place(p.Place.Id), p.Place.Name, "map-pin", "/world#place-" + p.Place.Id), new string('\u2003', p.Depth) + p.Place.Name)).Prepend((whole, whole.Name)));
        }

        Group(l["Encounters.Title"], encounters.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => Keep(WikiChapter.Encounter(e.Id), e.Name, "swords", "/encounters/" + Uri.EscapeDataString(PreparedEncounterService.RouteOf(e.Id)))).Select(t => (t, t.Name)));
        foreach (var kind in pages.Where(p => p.Kind != WikiPageKind.Chapter && string.IsNullOrEmpty(p.PlaceId) && string.IsNullOrEmpty(p.ActorId)).GroupBy(p => p.Kind).OrderByDescending(g => g.Key))
        {
            Group(WikiPageText.KindLabel(l, kind.Key), kind.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => Keep(WikiChapter.Page(p.Id), p.Title, WikiPageText.KindIcon(p.Kind), "/wiki/" + p.Slug)).Select(t => (t, t.Name)), who: kind.Key == WikiPageKind.Person);
        }

        var factions = pages.Where(p => p.Kind == WikiPageKind.Faction).Select(p => WikiChapter.Page(p.Id)).ToHashSet(StringComparer.Ordinal);
        Groups = groups;
        WithCast = [.. actors, .. groups];
        People = people;
        Parties = [.. groups.Where(g => g.Item2.All(t => factions.Contains(t.Item1.Key))), .. people];
    }

    public ChapterThing? Of(string key) => _all.GetValueOrDefault(key);

    /// <summary>What <paramref name="keys"/> stand for, in their order; one whose subject is gone is left out.</summary>
    public IReadOnlyList<ChapterThing> Of(IEnumerable<string> keys) => [.. keys.Distinct(StringComparer.Ordinal).Select(_all.GetValueOrDefault).OfType<ChapterThing>()];
}
