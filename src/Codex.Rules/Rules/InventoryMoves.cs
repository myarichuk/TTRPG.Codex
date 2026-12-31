using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// Takes items off one sheet's inventory list and puts them on another's, in the stored form
/// (<c>"item-id|qty:2,equipped:1"</c>, see <see cref="InventoryRules"/>). Pure, so the repository can apply both halves to two
/// documents in one save and the rules are unit-tested without a database.
/// </summary>
public static class InventoryMoves
{
    /// <summary>How many of <paramref name="itemId"/> the list holds, over every line that names it.</summary>
    public static int Count(IReadOnlyList<string> raw, InventoryRules rules, string itemId) =>
        raw.Select(SheetRuleEngine.ParsePick).Where(p => SameItem(p.Id, itemId)).Sum(p => QuantityOf(p.Choices, rules));

    /// <summary>
    /// Takes <paramref name="quantity"/> of <paramref name="itemId"/> off <paramref name="raw"/>: loose ones first, so handing over
    /// a spare dagger leaves the one in hand. A line that runs out is removed. False, with the list unchanged, when it holds fewer.
    /// </summary>
    public static bool Take(List<string> raw, InventoryRules rules, string itemId, int quantity)
    {
        if (quantity < 1 || Count(raw, rules, itemId) < quantity) return false;

        var lines = raw.Select((line, index) => (Pick: SheetRuleEngine.ParsePick(line), Index: index))
            .Where(l => SameItem(l.Pick.Id, itemId))
            .OrderBy(l => l.Pick.Choices.GetValueOrDefault(rules.EquippedChoice) > 0)
            .ThenBy(l => !SheetRuleEngine.IsPlain(l.Pick.Choices)) // plain copies go first; a copy with runes or damage keeps them
            .ToList();
        var left = quantity;
        var emptied = new List<int>();
        foreach (var (pick, index) in lines)
        {
            if (left == 0) break;
            var have = QuantityOf(pick.Choices, rules);
            var taken = Math.Min(have, left);
            left -= taken;
            if (taken == have) emptied.Add(index);
            else raw[index] = SheetRuleEngine.FormatItem(rules, pick.Id, have - taken, pick.Choices.GetValueOrDefault(rules.EquippedChoice) > 0, raw[index]);
        }

        foreach (var index in emptied.OrderByDescending(i => i)) raw.RemoveAt(index);
        return true;
    }

    /// <summary>Puts <paramref name="quantity"/> of <paramref name="itemId"/> on <paramref name="raw"/>, onto a loose line of the same
    /// item when there is one (a given item is never worn until its new owner puts it on).</summary>
    public static void Add(List<string> raw, InventoryRules rules, string itemId, int quantity)
    {
        if (quantity < 1) return;
        for (var index = 0; index < raw.Count; index++)
        {
            var (id, choices) = SheetRuleEngine.ParsePick(raw[index]);
            // A line with runes or damage is one particular item: loose copies never join it.
            if (!SameItem(id, itemId) || choices.GetValueOrDefault(rules.EquippedChoice) > 0 || !SheetRuleEngine.IsPlain(choices)) continue;
            raw[index] = SheetRuleEngine.FormatItem(rules, id, QuantityOf(choices, rules) + quantity, false);
            return;
        }

        raw.Add(SheetRuleEngine.FormatItem(rules, itemId, quantity, false));
    }

    /// <summary>How many coins the sheet holds under <paramref name="field"/> (<see cref="InventoryRules.Coins"/>); a missing or unreadable count is 0.</summary>
    public static int Coins(IReadOnlyDictionary<string, object> sheet, string field) => Math.Max(YamlValues.GetInt(sheet, field) ?? 0, 0);

    /// <summary>Puts coins on a sheet, or takes them off it (below zero). False, with the sheet unchanged, when it holds fewer.</summary>
    public static bool ChangeCoins(Dictionary<string, object> sheet, string field, int count)
    {
        var total = (long)Coins(sheet, field) + count;
        if (total is < 0 or > int.MaxValue) return false;
        sheet[field] = total;
        return true;
    }

    /// <summary>Puts a carried item on, or takes it off. Of a stack, all of it, as the sheet's own box does. Putting on armor or a shield takes off the one worn
    /// (<paramref name="replaces"/> says which items that is). False when the list holds no such line to change.</summary>
    public static bool Equip(List<string> raw, InventoryRules rules, string itemId, bool on, Func<string, bool>? replaces = null)
    {
        var at = raw.FindIndex(line => SheetRuleEngine.ParsePick(line) is var pick && SameItem(pick.Id, itemId) && pick.Choices.GetValueOrDefault(rules.EquippedChoice) > 0 != on);
        if (at < 0) return false;
        for (var i = 0; on && replaces != null && i < raw.Count; i++)
        {
            var (id, choices) = SheetRuleEngine.ParsePick(raw[i]);
            if (choices.GetValueOrDefault(rules.EquippedChoice) > 0 && replaces(id)) raw[i] = SheetRuleEngine.FormatItem(rules, id, QuantityOf(choices, rules), false, raw[i]);
        }

        var (itself, held) = SheetRuleEngine.ParsePick(raw[at]);
        raw[at] = SheetRuleEngine.FormatItem(rules, itself, QuantityOf(held, rules), on, raw[at]);
        return true;
    }

    // Item ids are matched as the inventory panel matches them.
    private static bool SameItem(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // A line with no quantity holds one, as SheetRuleEngine reads it.
    private static int QuantityOf(Dictionary<string, int> choices, InventoryRules rules) =>
        choices.TryGetValue(rules.QuantityChoice, out var q) ? Math.Max(q, 1) : 1;
}
