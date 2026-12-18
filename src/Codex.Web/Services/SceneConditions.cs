using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Web.Services;

/// <summary>What the running scene lists, for the table's "Suggested here" row: <see cref="Label"/> names the prepared encounter when there is one, else the place; <see cref="Items"/> are the stored list
/// items of the encounter's plan, then its place, then the places around it, without repeats. Plain data, GM only: it is built for the GM's console and never put in the runtime's state or a snapshot.</summary>
public sealed record SceneSource(string Label, IReadOnlyList<string> Items);

/// <summary>One button of the "Suggested here" row: the name the rules and the table's commands use, how the reader sees it, and whether it is a valued condition (a press raises it by 1).</summary>
public sealed record SceneSuggestion(string Name, string Shown, bool Valued);

/// <summary>
/// Scene suggestions (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 6.2 and 7.1). The scene is the running encounter: the prepared encounter it was started from, its place and the places that place is inside,
/// walking up (a curse on the whole wood also applies in a clearing of it; hazards walk the other way). With no encounter running there is no scene. Nothing here reads or changes the table.
/// </summary>
public static class SceneConditions
{
    /// <summary>The lists of the scene: null when no encounter runs. <paramref name="plan"/> is the prepared encounter the fight was started from (null when it has none, or it is gone);
    /// <paramref name="regions"/> are the campaign's places, as the GM may read them.</summary>
    public static SceneSource? Gather(EncounterSnapshot? encounter, IEnumerable<RegionDocument> regions, PreparedEncounterDocument? plan)
    {
        if (encounter == null) return null;
        var items = new List<string>();
        if (plan != null) items.AddRange(plan.Conditions ?? new List<string>());

        LocationDocument? place = null;
        if (!string.IsNullOrEmpty(encounter.LocationId))
        {
            var home = regions.FirstOrDefault(r => r.Locations.Any(l => l.Id == encounter.LocationId));
            place = home?.Locations.FirstOrDefault(l => l.Id == encounter.LocationId);
            // Nearest first, and a loop of parents is walked once.
            if (home != null && place != null)
            {
                foreach (var at in PlaceTree.Chain(home, place)) items.AddRange(at.Conditions ?? new List<string>());
            }
        }

        var label = plan != null && !string.IsNullOrWhiteSpace(plan.Name) ? plan.Name : place?.Name ?? string.Empty;
        // Repeats go, but the cap does not apply yet: a dead item must not push a live one of a parent place out. Suggest caps what survives.
        return new SceneSource(label, ConditionLists.Tidy(items, int.MaxValue));
    }

    /// <summary>The buttons the scene offers against <paramref name="system"/> (the merged definition in the reader's language): each item that still resolves, in order, once. One that no longer
    /// resolves (a condition deleted, a book condition the system dropped) is skipped.</summary>
    public static IReadOnlyList<SceneSuggestion> Suggest(SystemDefinition? system, SceneSource? scene)
    {
        if (scene == null || system == null) return Array.Empty<SceneSuggestion>();
        var found = new List<SceneSuggestion>();
        foreach (var item in scene.Items)
        {
            var resolved = ConditionLists.Resolve(system, item);
            if (!resolved.Resolves || resolved.RulesName is not { } name || found.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            found.Add(new SceneSuggestion(name, resolved.Shown, ConditionLines.ValuedNamed(system, null, name) != null));
            if (found.Count >= ConditionLists.MaxItems) break;
        }

        return found;
    }
}
