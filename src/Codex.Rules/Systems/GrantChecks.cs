using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with <c>sheetRules.grants</c>: the values that would make a grant do nothing. Whether a pack has the feature is not known here.</summary>
internal static class GrantChecks
{
    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        if (d.SheetRules is not { } rules) yield break;
        var kindTargets = SheetConditions.KindTargets(d, kind => SheetRuleEngine.AppliesTo(d, kind));
        for (var i = 0; i < rules.Grants.Count; i++)
        {
            var grant = rules.Grants[i];
            var where = $"sheetRules.grants[{i}]";
            if (string.IsNullOrWhiteSpace(grant.Feature)) yield return $"{where}: feature is required (the name of the feature that gives it).";
            if (grant.WhenChoice is { } gate)
            {
                if (gate.Feature != null || gate.Source != null) yield return $"{where}.whenChoice: a grant reads a pick of its own feature, so leave feature and source out.";
                else foreach (var problem in FeatureChoiceChecks.GateProblems(d, gate, grant.Feature, grant.Source, $"{where}.whenChoice")) yield return problem;
            }

            foreach (var modifier in grant.Modifiers.Where(m => SheetRuleEngine.KindOf(d, m.Target) == SheetRuleEngine.TargetKind.Unknown && !kindTargets.Contains(m.Target)))
            {
                yield return $"{where}: the modifier target '{modifier.Target}' is no number of the sheet.";
            }

            foreach (var add in grant.Adds)
            {
                var known = add.To is SheetRuleEngine.SkillsTarget or SheetRuleEngine.SavesTarget ? rules.Skills != null : Ranked(rules, add.To) != null;
                var list = rules.Lists.Any(l => l.Key.Equals(add.To, StringComparison.OrdinalIgnoreCase));
                if (add.To.Length == 0 && add is { Choice: not null, From.Count: > 0 }) continue;
                if (!known && !list) yield return $"{where}: adds.to '{add.To}' is not skills, saves, a sheetRules.ranked list or a sheetRules.lists key.";
                if (list && !known && add.Choice == null && add.Entries.Count == 0) yield return $"{where}: adds on '{add.To}' needs entries or a choice.";
                if (list && !known && add.Choice != null && add.Where.Count == 0) yield return $"{where}: the choice '{add.Choice}' needs a where, or it would offer every entry.";
                if (add.Choice != null && add.Choose < 1) yield return $"{where}: the choice '{add.Choice}' must let the player choose at least 1.";
            }

            foreach (var (list, attribute) in grant.Attributes)
            {
                if (Ranked(rules, list) == null) yield return $"{where}: attributes names '{list}', which is not a sheetRules.ranked list.";
                if (!d.Attributes.Any(a => a.Key.Equals(attribute, StringComparison.OrdinalIgnoreCase))) yield return $"{where}: attributes uses '{attribute}', which is not one of the system's attributes.";
            }
        }

        if (d.Dice.InitiativeExtra is { } extra)
        {
            if (d.Dice.InitiativeBonus == null) yield return "dice.initiativeExtra needs dice.initiativeBonus, which it is added to.";
            if (!rules.Derived.Any(x => x.Key == extra)) yield return $"dice.initiativeExtra '{extra}' is not a sheetRules.derived value.";
        }
    }

    private static RankedListRule? Ranked(SheetRules rules, string key) => rules.Ranked.FirstOrDefault(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}
