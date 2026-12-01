using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Core.Rules;

/// <summary>One penalty a worn item puts on a modifier target (<see cref="ArmorPenaltyRules"/>): <see cref="Amount"/> is already negative and already eased.</summary>
internal sealed record WornPenalty(ContentEntry Item, string Target, int Amount);

public sealed partial class SheetRuleEngine
{
    /// <summary>
    /// What the worn items take away (<see cref="ArmorClassRules.Penalties"/>): for each equipped item, its check penalty on each skill that reads one of the
    /// configured check targets (as that skill's own target, <c>check.skill.{key}</c>, so a trait can leave one out), and its speed penalty on the speed
    /// target. A check penalty goes when the wearer's modifier meets the item's strength value, except on the targets a keep-trait names; a skip-trait removes
    /// it from the targets it names; a speed penalty is eased by <see cref="ArmorPenaltyRules.SpeedEase"/> (never past none), and only on an item that has a strength value.
    /// </summary>
    /// <param name="modifierOf">The wearer's modifier of an attribute, by key.</param>
    internal IReadOnlyList<WornPenalty> WornPenalties(IReadOnlyDictionary<string, object> sheet, Func<string, int> modifierOf)
    {
        if (Rules?.ArmorClass?.Penalties is not { } rules || Rules.Inventory is not { } inventory) return Array.Empty<WornPenalty>();
        var found = new List<WornPenalty>();
        var skills = Rules.Skills?.List ?? new List<SkillDefinition>();
        foreach (var raw in RawList(sheet, inventory.Key))
        {
            var (id, choices) = ParsePick(raw);
            if (!(choices.TryGetValue(inventory.EquippedChoice, out var worn) && worn > 0)) continue;
            var item = inventory.Types.Select(type => resolver.Resolve(type, id)).FirstOrDefault(e => e != null);
            if (item == null) continue;

            var required = ToDouble(Property(item, rules.StrengthProperty));
            var met = required.HasValue && modifierOf(rules.StrengthAttribute) >= required.Value;
            var traits = Names(Property(item, rules.TraitsProperty));

            if (ToDouble(Property(item, rules.CheckProperty)) is { } check && check != 0)
            {
                foreach (var skill in skills)
                {
                    var target = $"{RollSiteTargets.Check}.{RollSiteTargets.Skill}.{skill.Key}";
                    var reads = SkillSite(skill.Key).Targets;
                    if (!rules.CheckTargets.Any(t => reads.Contains(t, StringComparer.Ordinal))) continue;
                    if (TraitNames(rules.SkipTraits, traits, target)) continue;
                    if (met && !TraitNames(rules.KeepTraits, traits, target)) continue;
                    found.Add(new WornPenalty(item, target, (int)check));
                }
            }

            if (!string.IsNullOrWhiteSpace(rules.SpeedTarget) && ToDouble(Property(item, rules.SpeedProperty)) is { } speed && speed != 0)
            {
                var eased = met && speed < 0 ? Math.Min(0, speed + rules.SpeedEase) : speed;
                if (eased != 0) found.Add(new WornPenalty(item, rules.SpeedTarget, (int)eased));
            }
        }

        return found;
    }

    /// <summary>Whether one of <paramref name="traits"/> is a key of <paramref name="byTrait"/> whose targets name <paramref name="target"/>.</summary>
    private static bool TraitNames(Dictionary<string, List<string>> byTrait, HashSet<string> traits, string target) =>
        byTrait.Any(t => traits.Contains(t.Key) && t.Value.Contains(target, StringComparer.Ordinal));

    /// <summary>The worn items' penalties on targets that are no roll's (the speed target, a sheet kind's value), for <see cref="SheetModel"/>, which reads the sheet as stored.</summary>
    internal IReadOnlyList<WornPenalty> WornKindPenalties(IReadOnlyDictionary<string, object> sheet) =>
        WornPenalties(sheet, TotalModifierOf(sheet)).Where(p => !RollSiteTargets.IsRollTarget(system, p.Target)).ToList();

    /// <summary>The wearer's modifier of an attribute as the attribute rules work it out (base, bonuses, boosts and increases), for a caller that has no evaluation
    /// in progress and so cannot read <see cref="SheetEvaluation.Attributes"/>: the stored score is only that total once <see cref="Recompute"/> has written it.</summary>
    internal Func<string, int> TotalModifierOf(IReadOnlyDictionary<string, object> sheet)
    {
        var scratch = new SheetEvaluation();
        EvaluateAttributes(sheet, scratch);
        return attribute => ModifierOf(sheet, scratch, attribute);
    }

    /// <summary>The worn items' check penalties as features of the sheet, one per item named after it, so the roll sites read them like any modifier
    /// and the working credits the item. The speed penalty is not here: its target is a sheet kind's value (see <see cref="SheetModel"/>).</summary>
    internal IReadOnlyList<ActiveFeature> WornPenaltyFeatures(IReadOnlyDictionary<string, object> sheet, Func<string, int> modifierOf)
    {
        var penalties = WornPenalties(sheet, modifierOf).Where(p => RollSiteTargets.IsRollTarget(system, p.Target));
        return penalties.GroupBy(p => p.Item).Select(group =>
        {
            var modifiers = group.Select(p => new FeatureModifier(p.Target, p.Amount.ToString(CultureInfo.InvariantCulture), null, null)).ToList();
            return new ActiveFeature(group.Key.Name, group.Key.Description, group.Key, null, sheet, null, modifiers, Array.Empty<FeatureAdd>(), null);
        }).ToList();
    }
}
