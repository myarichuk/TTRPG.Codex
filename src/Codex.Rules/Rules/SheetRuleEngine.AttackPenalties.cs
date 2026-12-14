using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    // ---- Opt-in variants of the multiple attack penalty (sheetRules.multipleAttack.variants[].optIn) ----
    //
    // A variant with an optIn is a tick box the Actions panel offers on an attack it applies to: its penalties replace the normal ones while it is ticked. It applies when the sheet has its feature,
    // its pick of a feature choice is the word asked for, the Strike's own rank is high enough and the weapon has its trait; each part that is left out always holds. Variants of one label that apply
    // together are one box with the most favourable penalty per attack number, so a weapon that fits a general variant and a trait's own gets the better.

    /// <summary>The tick boxes of the system's opt-in multiple attack variants that apply to <paramref name="entry"/>, one per label.</summary>
    private IReadOnlyList<AttackPenaltyOffer> AttackPenaltyOffers(ActionSource source, ContentEntry entry, string attack, int rankIndex, SheetEvaluation result)
    {
        if (Rules?.MultipleAttack is not { Penalties.Count: > 0 } map || !map.Variants.Any(v => v.OptIn != null)) return Array.Empty<AttackPenaltyOffer>();
        var applying = new List<MultipleAttackVariant>();
        foreach (var variant in map.Variants.Where(v => v.OptIn != null && v.Penalties.Count > 0))
        {
            if (!string.IsNullOrWhiteSpace(variant.Feature) && !result.Features.Any(f => IsNamedFeature(f, variant.Feature!, variant.Source))) continue;
            if (variant.WhenChoice is { } gate && !ChoiceHolds(gate, variant.Feature ?? string.Empty, variant.Source, result)) continue;
            if (variant.MinRank != null)
            {
                if (source.Rank == null) continue;
                var needed = result.RankValues.FirstOrDefault(r => r.Target.Equals(source.Rank.List, StringComparison.OrdinalIgnoreCase) && r.Key.Equals(variant.MinRank, StringComparison.OrdinalIgnoreCase));
                if (needed == null || rankIndex < needed.Rank) continue;
            }

            if (variant.Has.Length > 0 && !Names(Property(entry, variant.Property)).Contains(variant.Has)) continue;
            applying.Add(variant);
        }

        return applying.GroupBy(v => string.IsNullOrWhiteSpace(v.OptIn!.Label) ? v.Feature ?? string.Empty : v.OptIn!.Label!, StringComparer.Ordinal)
            .Select(g => new AttackPenaltyOffer(g.Key, Enumerable.Range(1, map.Penalties.Count).Select(n => g.Max(v => MultipleAttack.At(v.Penalties, n))).ToList()))
            .ToList();
    }
}
