using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with an action source's <c>damageDice</c> (extra damage dice offered as a tick box on the damage roll). Kept apart from the loader's
/// other checks; the loader makes one call. A misspelt key is already reported as an unknown key; these are the values that would make a rule do nothing, or do
/// something other than what its author meant.</summary>
internal static class ActionDiceChecks
{
    private const string Melee = "melee";
    private const string Ranged = "ranged";

    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        if (d.SheetRules is not { } rules) yield break;
        var formulas = SheetFormulas.For(d);
        foreach (var (action, rule) in rules.Actions.SelectMany(a => a.LeastDice.Select(r => (a, r))))
        {
            if (string.IsNullOrWhiteSpace(rule.Feature)) yield return $"sheetRules.actions '{action.Key}' leastDice: feature is required (the name of the feature that gives it).";
            if (rule.Least < 2) yield return $"sheetRules.actions '{action.Key}' leastDice: least must be 2 or more.";
        }

        foreach (var action in rules.Actions.Where(a => a.DamageDice.Count > 0))
        {
            if (action.Inventory == null && action.Lists.Count == 0)
            {
                yield return $"sheetRules.actions '{action.Key}' damageDice: the source reads neither the inventory nor a list, so no entry has damage to add to.";
            }

            for (var i = 0; i < action.DamageDice.Count; i++)
            {
                var rule = action.DamageDice[i];
                var where = $"sheetRules.actions '{action.Key}' damageDice[{i}]";
                if (string.IsNullOrWhiteSpace(rule.Feature)) yield return $"{where}: feature is required (the name of the feature that gives the dice).";
                if (string.IsNullOrWhiteSpace(rule.Die)) yield return $"{where}: die is required (a number or a formula for the number of faces).";
                if (string.IsNullOrWhiteSpace(rule.Count)) yield return $"{where}: count is empty; leave it out for 1, or give a number or a formula.";
                foreach (var (name, formula) in new[] { ("count", rule.Count), ("die", rule.Die) })
                {
                    if (!string.IsNullOrWhiteSpace(formula) && formulas.Check(formula) is { } formulaError) yield return $"{where}: {name} '{formula}' cannot be read: {formulaError}";
                }

                if (rule.OptIn is { } optIn)
                {
                    if (optIn.Spends != null) yield return $"{where}: optIn.spends is not read here; the dice are a tick box that costs nothing.";
                    if (optIn.Ends) yield return $"{where}: optIn.ends only works on a condition's effect.";
                }

                if (rule.WhenChoice is { } gate)
                {
                    foreach (var problem in FeatureChoiceChecks.GateProblems(d, gate, rule.Feature, rule.Source, $"{where}.whenChoice")) yield return problem;
                }

                if (rule.Fits.Count == 0) yield return $"{where}: fits is empty, so the dice would fit no entry; list the entries they fit (an attack kind, a trait).";
                for (var f = 0; f < rule.Fits.Count; f++)
                {
                    foreach (var problem in FitProblems(rule.Fits[f], $"{where}.fits[{f}]")) yield return problem;
                }

                for (var w = 0; w < rule.Widen.Count; w++)
                {
                    var widening = rule.Widen[w];
                    var at = $"{where}.widen[{w}]";
                    if (string.IsNullOrWhiteSpace(widening.Feature)) yield return $"{at}: feature is required.";
                    if (string.IsNullOrWhiteSpace(widening.Property)) yield return $"{at}: property is required (the entry property that holds the category).";
                    if (widening.MaxDie.Count == 0) yield return $"{at}: maxDie is empty, so it would limit nothing; name the largest die of each category.";
                    foreach (var (category, faces) in widening.MaxDie)
                    {
                        if (faces < 1) yield return $"{at}: maxDie '{category}' must be a number of faces of 1 or more, not {faces}.";
                    }
                }
            }
        }
    }

    internal static IEnumerable<string> FitProblems(DamageVariant fit, string where, string bonusReason = "the dice come from count and die")
    {
        if (!string.IsNullOrWhiteSpace(fit.Bonus)) yield return $"{where}: bonus is not read here ({bonusReason}); remove it.";
        if (fit.Attack == null && fit.Property == null && fit.Has == null)
        {
            yield return $"{where}: nothing in it, so it would fit every entry; give an attack kind or a property with a trait.";
            yield break;
        }

        if (fit.Attack != null && !fit.Attack.Equals(Melee, StringComparison.OrdinalIgnoreCase) && !fit.Attack.Equals(Ranged, StringComparison.OrdinalIgnoreCase))
        {
            yield return $"{where}: attack '{fit.Attack}' must be '{Melee}' or '{Ranged}'.";
        }

        if (fit.Has != null && string.IsNullOrWhiteSpace(fit.Property)) yield return $"{where}: has '{fit.Has}' needs the property that lists it (traits).";
        if (fit.Property != null && string.IsNullOrWhiteSpace(fit.Has)) yield return $"{where}: property '{fit.Property}' needs the trait it must list, in has.";
    }
}
