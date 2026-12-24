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
            foreach (var modifier in grant.Modifiers.Where(m => SheetRuleEngine.KindOf(d, m.Target) == SheetRuleEngine.TargetKind.Unknown && !kindTargets.Contains(m.Target)))
            {
                yield return $"{where}: the modifier target '{modifier.Target}' is no number of the sheet.";
            }

            foreach (var add in grant.Adds)
            {
                var known = add.To is SheetRuleEngine.SkillsTarget or SheetRuleEngine.SavesTarget ? rules.Skills != null : Ranked(rules, add.To) != null;
                if (!known) yield return $"{where}: adds.to '{add.To}' is not skills, saves or a sheetRules.ranked list.";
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
