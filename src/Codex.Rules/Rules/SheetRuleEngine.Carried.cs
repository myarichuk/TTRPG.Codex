using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Core.Rules;

public sealed partial class SheetRuleEngine
{
    /// <summary>
    /// What a load weighs (<see cref="InventoryRules"/>). Without <see cref="InventoryRules.Weight"/> it is the sum of the numeric <see cref="InventoryRules.WeightProperty"/> times
    /// each quantity, as it has always been. With it, the weight is printed text: a number counts as that many; the light word counts as one light item, and the light items of the
    /// <b>whole load</b> (quantities counted) are divided by <see cref="InventoryLight.Per"/>, rounding down, so 9 light items are 0, 10 are 1 and 11 are 1; a negligible word, an
    /// empty value and a missing one count nothing; any other value counts nothing and is reported in <paramref name="warnings"/> (when given), by item. Four Degrees rules entries
    /// <c>bulk-values</c> and <c>bulk-limit</c>.
    /// </summary>
    internal double CarriedWeightOf(InventoryRules rules, IEnumerable<InventoryItem> items, List<RuleViolation>? warnings)
    {
        if (rules.Weight is not { } weight)
        {
            return items.Sum(i => (ToDouble(i.Entry.Properties.GetValueOrDefault(rules.WeightProperty)) ?? 0) * i.Quantity);
        }

        double numbers = 0;
        long light = 0;
        var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // one warning per item, however many rows of the inventory it is on
        foreach (var item in items)
        {
            var raw = item.Entry.Properties.GetValueOrDefault(weight.Property);
            var text = raw is null ? string.Empty : Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
            if (text.Length == 0 || weight.Negligible.Any(n => string.Equals(n?.Trim(), text, StringComparison.OrdinalIgnoreCase))) continue;
            if (weight.Light is { } word && string.Equals(word.Value.Trim(), text, StringComparison.OrdinalIgnoreCase))
            {
                light += item.Quantity;
                continue;
            }

            if (ToDouble(raw) is { } number && double.IsFinite(number) && number >= 0) numbers += number * item.Quantity;
            else if (warned.Add(item.Entry.Id)) warnings?.Add(new RuleViolation(rules.Key, $"{rules.Label}: the {weight.Property} of {item.Entry.Name} is \"{text}\", which cannot be added up, so it counts as nothing.",
                "Actor.Rule.UnreadableWeight", new object?[] { rules.Label, item.Entry, text }));
        }

        return numbers + (weight.Light is { } per ? Math.Floor((double)light / Math.Max(per.Per, 1)) : 0);
    }

    /// <summary>A copy of <paramref name="sheet"/> whose attribute scores are the totals the attribute rules work out (base, bonuses, boosts and increases): what a formula's
    /// <c>mod(str)</c> must read on a sheet the totals were not yet written onto. After a full <see cref="Recompute"/> the stored score is exactly this total: features grant
    /// Number fields, and the loader refuses an actor field that shares an attribute's key, so nothing is ever granted onto an attribute. Never saved.</summary>
    private Dictionary<string, object> WithAttributeTotals(IReadOnlyDictionary<string, object> sheet)
    {
        var copy = new Dictionary<string, object>(sheet, StringComparer.Ordinal);
        ApplyAttributeTotals(copy);
        return copy;
    }

    /// <summary>Works out again what a sheet derives from what it carries, for a host that changed the items outside the sheet page (handing an item over): the carried conditions, and
    /// what the conditions then grant. A host with no library leaves the sheet as it is.</summary>
    public static void SettleCarried(SystemDefinition system, IEntryResolver resolver, Dictionary<string, object> sheet)
    {
        if (resolver is NullEntryResolver) return;
        try
        {
            var engine = new SheetRuleEngine(system, resolver);
            if (!engine.ApplyCarriedConditions(sheet)) return;
            engine.StripGranted(sheet);
            engine.ApplyGranted(sheet);
        }
        catch (Exception ex) when (ex is FormulaException or InvalidOperationException)
        {
            // A sheet the rules cannot work out is left as it is.
        }
    }

    /// <summary>
    /// Works out whether the load is over the limit of <see cref="InventoryRules.Encumbered"/> and records the condition it brings under
    /// <see cref="SheetModel.DerivedConditionsKey"/> (removed when the load is at or below the limit, or the system names no such limit). A working copy of what the rules derive,
    /// not a record: <see cref="SheetConditions.Holding"/> reads it as a condition that holds by itself, so every host that works conditions out (armor class, saves, Speed, the
    /// table card, rolls) sees it, including those that hold no library. Run by <see cref="Recompute"/> after the attribute totals and before the grants, so one recompute is enough. Nothing is written for a system that names no limit
    /// and a sheet that has no stale key. Returns whether the stored key changed.
    /// </summary>
    public bool ApplyCarriedConditions(Dictionary<string, object> sheet)
    {
        if (Apart(sheet) != null) return false;
        var before = string.Join("|", RawList(sheet, SheetModel.DerivedConditionsKey));
        if (Rules?.Inventory is not { Encumbered: { Condition.Length: > 0, Above.Length: > 0 } limit } rules)
        {
            sheet.Remove(SheetModel.DerivedConditionsKey);
            return before.Length > 0;
        }

        var over = false;
        try
        {
            var items = new List<InventoryItem>();
            var raw = RawList(sheet, rules.Key);
            for (var index = 0; index < raw.Count; index++)
            {
                var (id, choices) = ParsePick(raw[index]);
                var entry = rules.Types.Select(type => resolver.Resolve(type, id)).FirstOrDefault(e => e != null);
                if (entry == null) continue;
                items.Add(new InventoryItem(index, raw[index], entry, choices.TryGetValue(rules.QuantityChoice, out var q) ? Math.Max(q, 1) : 1, false));
            }

            var totals = WithAttributeTotals(sheet);
            over = CarriedWeightOf(rules, items, null) > EvaluateFormula(totals, FormulaContext(totals), limit.Above);
        }
        catch (Exception)
        {
            // A formula the system wrote badly is reported by the evaluation; here it only means the condition does not hold.
        }

        if (over) sheet[SheetModel.DerivedConditionsKey] = new List<object> { limit.Condition };
        else sheet.Remove(SheetModel.DerivedConditionsKey);
        return before != string.Join("|", RawList(sheet, SheetModel.DerivedConditionsKey));
    }
}
