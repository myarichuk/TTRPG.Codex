using System.Collections;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The multiple attack penalty (<c>sheetRules.multipleAttack</c>): what the Nth attack of a turn adds to the attack bonus. One function for
/// the Actions panel and for a roll definition's <c>attackPenalty(attackNumber)</c>, so the two cannot disagree.
/// </summary>
public static class MultipleAttack
{
    /// <summary>The number the <paramref name="attackNumber"/>th attack (1 is the first) adds. <paramref name="weaponProperty"/> reads a
    /// property of the weapon (null for no weapon), to find a trait that lowers it. Zero when the system has no such rule.</summary>
    public static int Penalty(MultipleAttackRules? rules, int attackNumber, Func<string, object?>? weaponProperty = null)
    {
        if (rules == null) return 0;
        var steps = rules.Penalties;
        if (weaponProperty != null)
        {
            // An opt-in variant is the player's to tick (the Actions panel); the always-on penalty never reads it.
            foreach (var variant in rules.Variants.Where(v => v.Penalties.Count > 0 && v.OptIn == null))
            {
                if (Words(weaponProperty(variant.Property)).Contains(variant.Has, StringComparer.OrdinalIgnoreCase))
                {
                    steps = variant.Penalties;
                    break;
                }
            }
        }

        return At(steps, attackNumber);
    }

    /// <summary>The number of <paramref name="steps"/> for the <paramref name="attackNumber"/>th attack: the last holds for every later one; zero for none.</summary>
    public static int At(IReadOnlyList<int> steps, int attackNumber) =>
        steps.Count == 0 ? 0 : steps[Math.Clamp(attackNumber, 1, steps.Count) - 1];

    /// <summary>The traits a property holds: a list's members, or one text split at commas.</summary>
    private static IEnumerable<string> Words(object? value) => value switch
    {
        null => Array.Empty<string>(),
        string text => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        IDictionary => Array.Empty<string>(),
        IEnumerable items => items.Cast<object?>().Select(i => i?.ToString()?.Trim() ?? string.Empty).Where(w => w.Length > 0),
        _ => new[] { value.ToString() ?? string.Empty }
    };

    /// <summary>What is wrong with the rule as written, for the loader.</summary>
    public static IEnumerable<string> Problems(MultipleAttackRules rules)
    {
        if (rules.Penalties.Count == 0) yield return "sheetRules.multipleAttack needs penalties (one number per attack, the last for every later one).";
        if (rules.Penalties.Any(p => p > 0)) yield return "sheetRules.multipleAttack penalties are numbers to add, zero or less.";
        foreach (var variant in rules.Variants)
        {
            if (variant.OptIn == null)
            {
                if (variant.Property.Trim().Length == 0 || variant.Has.Trim().Length == 0) yield return "A sheetRules.multipleAttack variant needs a property and a trait (has).";
                if (variant.Penalties.Count == 0) yield return $"The multipleAttack variant for \"{variant.Has}\" needs penalties.";
                if (variant.Feature != null || variant.Source != null || variant.WhenChoice != null || variant.MinRank != null)
                {
                    yield return $"The multipleAttack variant for \"{variant.Has}\" names a feature, a choice or a rank, which only a variant with an optIn reads; give it an optIn or remove them.";
                }

                continue;
            }

            var named = variant.OptIn.Label ?? variant.Feature ?? variant.Has;
            if (variant.Penalties.Count == 0) yield return $"The opt-in multipleAttack variant \"{named}\" needs penalties.";
            if (variant.Penalties.Any(p => p > 0)) yield return $"The opt-in multipleAttack variant \"{named}\" penalties are numbers to add, zero or less.";
            if ((variant.Property.Trim().Length == 0) != (variant.Has.Trim().Length == 0)) yield return $"The opt-in multipleAttack variant \"{named}\" needs both a property and a trait (has), or neither (it then fits every weapon).";
            if (variant.OptIn.Spends != null) yield return $"The opt-in multipleAttack variant \"{named}\": optIn.spends is not read here; the tick box costs nothing.";
            if (variant.OptIn.Ends) yield return $"The opt-in multipleAttack variant \"{named}\": optIn.ends only works on a condition's effect.";
            if (variant.Feature != null && string.IsNullOrWhiteSpace(variant.Feature)) yield return $"The opt-in multipleAttack variant \"{named}\": feature is empty; leave it out for no feature.";
            if (variant.Source != null && string.IsNullOrWhiteSpace(variant.Feature)) yield return $"The opt-in multipleAttack variant \"{named}\": source needs the feature that the entry carries.";
        }
    }
}
