using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A rest taken on the sheet, away from the table: the same rules as the table's rest (<see cref="VitalsHandlers.Rest"/>), written to the sheet.</summary>
public static class SheetRest
{
    /// <summary>Refills the slot pools named by <paramref name="slotPools"/>, then does what the system's rest of that name says: hit points, hit dice, temporary hit points,
    /// conditions, and the valued conditions that fall with it (Exhaustion). Counters of features have rules of their own (<see cref="FeatureRecovery"/>).</summary>
    public static void Take(SystemDefinition system, IEntryResolver resolver, Dictionary<string, object> sheet, string rest, IReadOnlyCollection<string> slotPools, bool isPlayer, ILinkedSheets? linked = null)
    {
        var pools = sheet.Keys.Select(k => (Key: k, Value: YamlValues.GetInt(sheet, k))).Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value!.Value, StringComparer.Ordinal);
        var view = new VitalsView(pools, SheetRuleEngine.RawList(sheet, SheetModel.ConditionsKey), isPlayer, sheet, true);
        var left = SheetIntents.Apply(system, resolver, sheet, VitalsHandlers.Rest(system, view, rest, slotPools).Intents, linked: linked).Left;
        // The table's own counters (death saves): the sheet keeps the numbers the table left on it.
        foreach (var fields in left.Where(i => i.Kind == VitalsHandlers.CounterKind).Select(i => i.Fields))
        {
            if (fields.GetValueOrDefault("key")?.ToString() is not { } key) continue;
            if (fields.GetValueOrDefault("to") is double to) sheet[key] = (long)to;
            else sheet.Remove(key);
        }

        // A campaign's own condition that lasts until this rest leaves the list; one that lasts through several is the table's to count.
        var over = system.CampaignConditions.Where(c => c.Ends is { Moment: { } moment } && (c.Ends.Times ?? 1) <= 1 && string.Equals(moment, rest, StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var held = SheetRuleEngine.RawList(sheet, SheetModel.ConditionsKey);
        if (held.RemoveAll(over.Contains) > 0)
        {
            foreach (var name in over) SheetConditions.ClearReason(sheet, name);
            if (held.Count == 0) sheet.Remove(SheetModel.ConditionsKey);
            else sheet[SheetModel.ConditionsKey] = held.Cast<object>().ToList();
        }

        if (SheetConditions.IsDropMoment(system, rest)) SheetConditions.Drop(system, sheet, rest);
    }
}
