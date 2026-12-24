using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>
/// The sheet's counters: values both the sheet and the table move (current hit points, a resource pool, spell slots left).
/// A sheet saved while the table is live merges these by how much the editor moved them, not by what the editor last saw
/// (review D3): opened at 30/30, dropped to 12 at the table, Con raised for +5 maximum on the sheet, the save leaves 17/35,
/// not 35/35; a slot used on the sheet and another at the table leave two used, not one.
/// </summary>
internal static class SheetCounters
{
    /// <summary>Each counter's key, with the key of its maximum (null when it has none).</summary>
    public static IEnumerable<(string Key, string? MaxKey)> Of(SystemDefinition? system, IEnumerable<string> sheetKeys, IReadOnlyDictionary<string, object>? sheet = null)
    {
        if (system == null)
        {
            // The table's own default pool (TableRules.PrimaryKey).
            yield return ("HP", "HP_Max");
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var resource in system.Resources)
        {
            if (seen.Add(resource.Key)) yield return (resource.Key, resource.MaxKey);
        }

        if (system.SheetRules?.HitPoints is { } hp && seen.Add(hp.CurrentKey))
        {
            yield return (hp.CurrentKey, hp.Key);
        }

        foreach (var pool in system.SheetRules?.SlotPools ?? new List<SlotPoolRule>())
        {
            foreach (var key in sheetKeys.Where(k => pool.Owns(k) && !k.EndsWith("_Max", StringComparison.Ordinal)))
            {
                if (seen.Add(key)) yield return (key, key + "_Max");
            }
        }

        // A sheet kind's numeric tracks (stress, armor boxes, heat): the table mirrors them in its pool, so a sheet edit merges by how much
        // it moved them. Slot tracks hold what the player writes and are not counters; neither are tracks an `each` makes. A track whose
        // minimum can go below 0 is left out, since the merge keeps a counter between 0 and its maximum.
        if (sheet != null && system.SheetKinds.Count > 0 && Codex.Rules.SheetLayout.KindOf(system, sheet) is { } kind)
        {
            foreach (var track in kind.Tracks.Where(IsCounterTrack))
            {
                if (seen.Add(track.Key)) yield return (track.Key, track.Max == null ? null : track.Key + Codex.Rules.SheetModel.MaxSuffix);
            }
        }

        // A feature's uses left, moved on the sheet and at the table alike.
        foreach (var key in sheetKeys.Where(Codex.Rules.SheetRuleEngine.IsUsesKey))
        {
            if (seen.Add(key)) yield return (key, key + Codex.Rules.SheetRuleEngine.UsesMaxSuffix);
        }

        // A valued condition's value (Exhaustion 3, frightened 2) is a counter too: the table raises it, the sheet page may move it, and the two merge
        // by delta. It has no maximum key: its `max` is the table's to enforce (docs/SHEET_CONDITIONS_DESIGN.md, "Storage").
        foreach (var (_, key, _) in Codex.Rules.SheetConditions.Valued(system))
        {
            if (seen.Add(key)) yield return (key, null);
        }
    }

    private static bool IsCounterTrack(TrackDefinition track) =>
        track.Each == null && track.Holds == null && !track.Display.Equals("slots", StringComparison.OrdinalIgnoreCase)
        && (track.Min == null || (double.TryParse(track.Min, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var min) && min >= 0));

    /// <summary>Sets each counter in <paramref name="merged"/> to its <paramref name="live"/> value moved by what the editor
    /// moved it (<paramref name="edited"/> less <paramref name="baseline"/>), within 0 and its maximum in <paramref name="merged"/>.
    /// A counter the editor left alone keeps its live value; one missing from any of the three is left as it is, except a track not yet marked when the editor opened the sheet, which stood at 0.</summary>
    public static void MergeByDelta(Dictionary<string, object> merged, IReadOnlyDictionary<string, object> edited,
        IReadOnlyDictionary<string, object> baseline, IReadOnlyDictionary<string, object> live, SystemDefinition? system)
    {
        var fromZero = system is { SheetKinds.Count: > 0 } && Codex.Rules.SheetLayout.KindOf(system, edited) is { } kind
            ? kind.Tracks.Where(t => IsCounterTrack(t) && t.Start == null).Select(t => t.Key).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>();
        foreach (var (key, maxKey) in Of(system, edited.Keys, edited).ToList())
        {
            // A track nobody has touched yet is not on the sheet: it stood at 0.
            var before = YamlValues.GetInt(baseline, key) ?? (fromZero.Contains(key) && !baseline.ContainsKey(key) ? 0 : null);
            if (YamlValues.GetInt(edited, key) is not { } now || before is not { } was || YamlValues.GetInt(live, key) is not { } atTable)
            {
                continue;
            }

            var next = atTable + (now - was);
            var max = maxKey == null ? null : YamlValues.GetInt(merged, maxKey);

            // A feature's uses the editor moved to full or to none - a refill or an emptying by a changed pick, or the last use spent on
            // the sheet - say where the counter ends, not by how much it moved: the table's value is put aside, not added to.
            if (Codex.Rules.SheetRuleEngine.IsUsesKey(key) && now != was && (now <= 0 || now == max))
            {
                merged[key] = (long)Math.Max(0, now);
                continue;
            }

            merged[key] = (long)Math.Clamp(next, 0, Math.Max(0, max ?? int.MaxValue));
        }

        // A level whose slots are prepared one by one counts the unspent ones: the same slot spent on the sheet and at the table is one slot spent, not two.
        foreach (var pool in system?.SheetRules?.SlotPools ?? new List<SlotPoolRule>())
        {
            foreach (var level in merged.Keys.Where(k => !k.EndsWith("_Max", StringComparison.Ordinal) && pool.TryPrepared(k, out _, out _)).Select(k => { pool.TryPrepared(k, out var l, out _); return l; }).Distinct().ToList())
            {
                var unspent = merged.Where(m => !m.Key.EndsWith("_Max", StringComparison.Ordinal) && pool.TryPrepared(m.Key, out var l, out _) && l == level).Sum(m => Math.Clamp(YamlValues.GetInt(merged, m.Key) ?? 0, 0, 1));
                merged[pool.KeyFor(level)] = (long)unspent;
            }
        }
    }
}
