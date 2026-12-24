using System.Collections;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>
/// The sheet's lists that two people may add to at the same time: the inventory, the picks of a list (spells, feats) and a slot track (harm).
/// When the sheet page and someone else both changed one since the page was opened, what each added and took away counts, instead of the last save
/// putting its whole list over the other's.
/// </summary>
internal static class SheetLists
{
    public static bool Merges(SystemDefinition? system, IReadOnlyDictionary<string, object> sheet, string key) =>
        system != null
        && (system.SheetRules?.Inventory?.Key == key
            || system.SheetRules?.Lists.Any(l => l.Key == key) == true
            || (system.SheetKinds.Count > 0 && SheetLayout.KindOf(system, sheet)?.Tracks.Any(t => t.Key == key && t.Each == null && t.Holds != null) == true));

    /// <summary><paramref name="live"/> with what the editor changed from <paramref name="baseline"/> to <paramref name="edited"/>. A map (harm by level) is merged
    /// key by key. An item both changed (the quantity of one thing) is the editor's.</summary>
    public static object Merge(object? baseline, object edited, object live)
    {
        if (edited is IDictionary editedMap && live is IDictionary liveMap)
        {
            var before = baseline as IDictionary;
            var map = liveMap.Keys.Cast<object>().Concat(editedMap.Keys.Cast<object>()).Distinct();
            var result = new Dictionary<string, object>();
            foreach (var key in map)
            {
                var was = before?.Contains(key) == true ? before[key] : null;
                var mine = editedMap.Contains(key) ? editedMap[key] : null;
                var theirs = liveMap.Contains(key) ? liveMap[key] : null;
                var value = YamlValues.SameValue(was, mine) ? theirs : theirs == null || mine == null || YamlValues.SameValue(was, theirs) ? mine : Merge(was, mine, theirs);
                if (value != null) result[key.ToString()!] = value;
            }

            return result;
        }

        if (edited is string or IDictionary || live is string or IDictionary || edited is not IEnumerable editedItems || live is not IEnumerable liveItems) return edited;

        var added = editedItems.Cast<object>().ToList();
        var removed = new List<object>();
        foreach (var item in baseline is IEnumerable items and not string ? items.Cast<object>() : Enumerable.Empty<object>())
        {
            if (!Take(added, item)) removed.Add(item);
        }

        var merged = liveItems.Cast<object>().ToList();
        // What the editor changed or took away and is no longer there as it was: the other person changed the same item.
        var both = removed.Where(item => !Take(merged, item)).Select(Name).ToHashSet(StringComparer.Ordinal);
        foreach (var item in added)
        {
            if (both.Contains(Name(item)) && merged.FindIndex(m => Name(m) == Name(item)) is >= 0 and var at) merged[at] = item;
            else merged.Add(item);
        }

        return merged;
    }

    private static bool Take(List<object> list, object item)
    {
        var at = list.FindIndex(i => YamlValues.SameValue(i, item));
        if (at >= 0) list.RemoveAt(at);
        return at >= 0;
    }

    // An inventory line is "id|qty:2|equipped:1": the same thing whatever its quantity.
    private static string Name(object item) => item is string text ? text.Split('|')[0] : string.Empty;
}
