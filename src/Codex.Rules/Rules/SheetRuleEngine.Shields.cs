using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A shield's wear (<see cref="ArmorClassRules.Block"/>). <see cref="Max"/> is 0 for a shield that prints no hit points: it never wears out.</summary>
public sealed record ShieldState(InventoryItem Item, int Hardness, int HitPoints, int Max, int BrokenAt)
{
    /// <summary>It gives no armor class and blocks nothing until it is repaired.</summary>
    public bool Broken => Max > 0 && HitPoints <= BrokenAt;
    public bool Destroyed => Max > 0 && HitPoints == 0;
}

public sealed partial class SheetRuleEngine
{
    /// <summary>The pick's choice with the hit points an item has lost: <c>"steel-shield|equipped:1,damage:7"</c>.</summary>
    public const string DamageChoice = "damage";

    /// <summary>One of many like it: no rune and no damage of its own, so copies may share its line.</summary>
    public static bool IsPlain(IReadOnlyDictionary<string, int> choices) => RuneIds(choices).Count == 0 && choices.GetValueOrDefault(DamageChoice) == 0;

    /// <summary>The pick with this many hit points lost; everything else about it is kept.</summary>
    public static string WithDamage(string raw, int damage)
    {
        var (id, choices) = ParsePick(raw);
        choices[DamageChoice] = damage;
        return FormatPick(id, choices);
    }

    /// <summary>The wear of an item that is a shield, on a system whose shields block; null for anything else.</summary>
    public static ShieldState? ShieldOf(InventoryItem item, ArmorClassRules rules)
    {
        if (rules.Block is not { } block || !IsShield(item.Entry, rules)) return null;
        var max = NumberOf(block.HitPointsProperty);
        var lost = ParsePick(item.Raw).Choices.GetValueOrDefault(DamageChoice);
        return new ShieldState(item, NumberOf(block.HardnessProperty), Math.Clamp(max - lost, 0, max), max, NumberOf(block.BrokenProperty));

        int NumberOf(string property) => Math.Max((int)(ToDouble(Property(item.Entry, property)) ?? 0), 0);
    }

    /// <summary>Whether damage of this type can be blocked; damage of no named type can, as the GM says.</summary>
    public static bool Blocks(ShieldBlockRules rules, string? damageType) =>
        rules.DamageTypes.Count == 0 || string.IsNullOrWhiteSpace(damageType) || rules.DamageTypes.Contains(damageType, StringComparer.OrdinalIgnoreCase);
}
