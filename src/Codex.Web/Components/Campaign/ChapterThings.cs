using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Web.Components.Campaign;

/// <summary>Something a chapter lists, as the GM sees it: its key (<see cref="WikiChapter.Contents"/>), its name and where it opens.</summary>
public sealed record ChapterThing(string Key, string Name, string Icon, string Href);

/// <summary>What a chapter of the campaign can hold, by its key: the places and regions, the prepared encounters, and the pages that are not printed
/// as part of a place or a character. The GM's only: the names here may be ones the players have not heard.</summary>
public sealed class ChapterThings
{
    private readonly Dictionary<string, ChapterThing> _all = new(StringComparer.Ordinal);

    /// <summary>In groups for a list to choose from: each region with its places, then the encounters, then the pages.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<(ChapterThing Thing, string Shown)> Things)> Groups { get; }

    public ChapterThings(Localizer l, string basePath, IEnumerable<RegionDocument> regions, IEnumerable<PreparedEncounterDocument> encounters, IEnumerable<WikiPageDocument> pages)
    {
        var groups = new List<(string, IReadOnlyList<(ChapterThing, string)>)>();
        ChapterThing Keep(string key, string name, string icon, string href) => _all[key] = new ChapterThing(key, name, icon, basePath + href);
        void Group(string label, IEnumerable<(ChapterThing, string)> things)
        {
            if (things.ToList() is { Count: > 0 } list) groups.Add((label, list));
        }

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
                .Select(p => Keep(WikiChapter.Page(p.Id), p.Title, WikiPageText.KindIcon(p.Kind), "/wiki/" + p.Slug)).Select(t => (t, t.Name)));
        }

        Groups = groups;
    }

    /// <summary>What <paramref name="keys"/> stand for, in their order; one whose subject is gone is left out.</summary>
    public IReadOnlyList<ChapterThing> Of(IEnumerable<string> keys) => [.. keys.Distinct(StringComparer.Ordinal).Select(_all.GetValueOrDefault).OfType<ChapterThing>()];
}
