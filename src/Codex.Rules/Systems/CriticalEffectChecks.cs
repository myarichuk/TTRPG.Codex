using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with an action source's <c>criticalEffects</c> (the effect a critical success may add, and who gets it). Kept apart from the loader's other checks; the loader makes one call. A
/// misspelt key is already reported as an unknown key; these are the values that would make a rule do nothing, or do something other than what its author meant. Whether the entry named in <c>text</c> is
/// in a loaded pack is not known here: a sheet that is given an effect warns when it cannot read the entry.</summary>
internal static class CriticalEffectChecks
{
    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        if (d.SheetRules is not { } rules) yield break;
        foreach (var action in rules.Actions.Where(a => a.CriticalEffects != null))
        {
            var effects = action.CriticalEffects!;
            var path = $"sheetRules.actions '{action.Key}' criticalEffects";
            if (action.Inventory == null && action.Lists.Count == 0)
            {
                yield return $"{path}: the source reads neither the inventory nor a list, so no entry has an effect.";
            }

            if (string.IsNullOrWhiteSpace(effects.Property)) yield return $"{path}.property is required (the entry property whose value picks the effect).";
            if (string.IsNullOrWhiteSpace(effects.Text.Type)) yield return $"{path}.text.type is required.";
            else if (d.FindType(effects.Text.Type) == null) yield return $"{path}.text.type '{effects.Text.Type}' is not one of the system's entity types.";
            if (string.IsNullOrWhiteSpace(effects.Text.Id)) yield return $"{path}.text.id is required (the entry whose description holds a 'Label: text' line per value).";
            if (effects.From.Count == 0) yield return $"{path}.from needs at least one item; with none nobody gets an effect.";

            var rankKeys = RankKeys(rules, action);
            for (var i = 0; i < effects.From.Count; i++)
            {
                var grant = effects.From[i];
                var where = $"{path}.from[{i}]";
                if (string.IsNullOrWhiteSpace(grant.Feature)) yield return $"{where}: feature is required (the name of the feature that gives the effect).";
                if (grant.MinLevel is < 1) yield return $"{where}: minLevel must be 1 or more, not {grant.MinLevel}.";
                if (grant.When != null && string.IsNullOrWhiteSpace(grant.When)) yield return $"{where}: when is empty; leave it out for an effect with no condition.";
                if (grant.MinRank != null)
                {
                    if (action.Rank == null) yield return $"{where}: minRank needs the action's rank.";
                    else if (!rankKeys.Contains(grant.MinRank, StringComparer.OrdinalIgnoreCase)) yield return $"{where}: minRank '{grant.MinRank}' is not a rank of {action.Rank.List}.";
                }

                for (var f = 0; f < grant.Fits.Count; f++)
                {
                    foreach (var problem in ActionDiceChecks.FitProblems(grant.Fits[f], $"{where}.fits[{f}]", "a fit only picks which entries have the effect")) yield return problem;
                }

                if (grant.Entries.Any(string.IsNullOrWhiteSpace)) yield return $"{where}: entries holds an empty id.";
                if (grant.Favored && action.Rank?.ByEntry == null) yield return $"{where}: favored needs the action's rank.byEntry, which names the favored entry.";
                if (grant.WidenedBy is { } widened)
                {
                    if (string.IsNullOrWhiteSpace(widened.Feature)) yield return $"{where}.widenedBy: feature is required.";
                    else if (!action.DamageDice.Any(r => r.Widen.Any(w => w.Feature == widened.Feature && (string.IsNullOrEmpty(widened.Source) || widened.Source.Equals(w.Source, StringComparison.OrdinalIgnoreCase)))))
                    {
                        yield return $"{where}.widenedBy: no damageDice widen item of '{action.Key}' names the feature '{widened.Feature}'.";
                    }
                }
            }
        }
    }

    /// <summary>The rank keys the action's rank list has (<c>trained</c>, <c>master</c>); none when it has no rank or the list is missing (which is said elsewhere).</summary>
    private static List<string> RankKeys(SheetRules rules, ActionSource action) =>
        action.Rank != null && rules.Ranked.FirstOrDefault(l => l.Key.Equals(action.Rank.List, StringComparison.OrdinalIgnoreCase)) is { } list
            ? rules.RanksFor(list).Select(r => r.Key).ToList()
            : new List<string>();
}
