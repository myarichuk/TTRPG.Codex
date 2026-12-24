using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with an action source's own parts: a sheet kind's actions (<c>sheetKinds[].actions</c>, <see cref="SheetKindDefinition.Actions"/>), and the parts of <c>sheetRules.actions</c> that both
/// share (<c>rows</c>, <c>where</c>, the variants and the formulas). Kept apart from the loader's other checks; the loader makes one call. A misspelt key is already reported as an unknown key; these are the
/// values that would make an action do nothing, or do something other than what its author meant.</summary>
internal static class KindActionChecks
{
    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        // Built only when an action has a formula to read: building it reads the system's scripts, which a caller may add after the load (SystemDefinition.AddScript), and the scripts are cached by the first read.
        var formulas = new Lazy<SheetFormulas>(() => SheetFormulas.For(d));
        var attributes = d.Attributes.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        if (d.SheetRules is { } rules)
        {
            foreach (var action in rules.Actions)
            {
                foreach (var problem in SourceProblems(action, $"sheetRules.actions '{action.Key}'", formulas, attributes)) yield return problem;
            }
        }

        foreach (var kind in d.SheetKinds.Where(k => k.Actions.Count > 0))
        {
            if (SheetRuleEngine.AppliesTo(d, kind))
            {
                yield return $"sheetKinds.{kind.Kind}.actions: the system's sheetRules apply to this kind, so its actions are sheetRules.actions; a kind's own actions are for a kind the rules leave alone (sheetRules.kinds).";
                continue;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var action in kind.Actions)
            {
                var where = $"sheetKinds.{kind.Kind}.actions '{action.Key}'";
                if (string.IsNullOrWhiteSpace(action.Key)) yield return $"sheetKinds.{kind.Kind}.actions: an action source needs a key.";
                else if (!seen.Add(action.Key)) yield return $"{where}: there are two action sources of that key.";
                if (action.Inventory != null || action.Tag != null) yield return $"{where}: a sheet kind has no inventory to read; name the kind's lists.";
                if (action.Lists.Count == 0) yield return $"{where}: lists is empty, so no entry is an action; name a list of the kind that holds entries.";
                foreach (var list in action.Lists)
                {
                    var found = kind.Lists.FirstOrDefault(l => l.Key == list);
                    if (found == null) yield return $"{where}: '{list}' is not one of the kind's lists.";
                    else if (found.Type == null) yield return $"{where}: the list '{list}' holds plain records, not entries, so it gives no actions.";
                }

                if (action.Rank != null || action.Spends.Count > 0 || action.SpendsPool != null || action.HigherSlots != null || action.LevelProperty != null || action.AutoLevel != null || action.Defense != null
                    || action.CriticalEffects != null || action.Technique != null || action.DamageDice.Count > 0 || action.DamageAdditions.Count > 0 || action.LeastDice.Count > 0)
                {
                    yield return $"{where}: rank, spends, spendsPool, higherSlots, levelProperty, autoLevel, defense, criticalEffects, technique, damageDice, damageAdditions and leastDice read the character build, which a sheet kind does not have; they are not read here.";
                }

                foreach (var problem in SourceProblems(action, where, formulas, attributes)) yield return problem;
            }
        }
    }

    /// <summary>The problems every action source can have, wherever it is declared: its rows, its <c>where</c> conditions, its variants and its formulas.</summary>
    private static IEnumerable<string> SourceProblems(ActionSource action, string where, Lazy<SheetFormulas> formulas, IReadOnlySet<string> attributes)
    {
        if (action.Rows is { } rows)
        {
            if (string.IsNullOrWhiteSpace(rows.Property)) yield return $"{where}: rows needs the property that holds the rows.";
            if (new[] { rows.Name, rows.Attack, rows.Damage, rows.DamageType, rows.Note }.Any(string.IsNullOrWhiteSpace)) yield return $"{where}: a rows field name is empty; leave it out for its default.";
            if (action.Inventory != null) yield return $"{where}: rows read the rows of a picked entry, not of an inventory item; name lists.";
            if (action.Lists.Count == 0) yield return $"{where}: rows needs lists (the entries whose rows are the actions).";
        }

        if (action.AutoLevel is { } auto && (string.IsNullOrWhiteSpace(auto.Property) || string.IsNullOrWhiteSpace(auto.Formula))) yield return $"{where}: autoLevel needs property (the entry's own level) and formula (the level it is used at).";

        for (var i = 0; i < action.Where.Count; i++)
        {
            for (var condition = action.Where[i]; condition != null; condition = condition.Or)
            {
                if (string.IsNullOrWhiteSpace(condition.Property)) yield return $"{where} where[{i}]: a condition needs the entry property it reads.";
            }
        }

        var variants = action.AttackVariants.Select((v, i) => ($"attackVariants[{i}]", v)).Concat(action.DamageVariants.Select((v, i) => ($"damageVariants[{i}]", v)));
        foreach (var (name, variant) in variants)
        {
            if (string.IsNullOrWhiteSpace(variant.Bonus)) yield return $"{where} {name}: bonus is required (a formula).";
            if ((variant.Property == null) != (variant.Has == null)) yield return $"{where} {name}: property and has go together (the entry property that lists traits, and the trait).";
        }

        foreach (var (attribute, i) in action.DamageVariants.Select((v, i) => (v.Attribute, i)))
        {
            if (attribute != null && !attributes.Contains(attribute)) yield return $"{where} damageVariants[{i}]: attribute '{attribute}' is not one of the system's.";
        }

        if (action.AttackVariants.Any(v => v.Attribute != null)) yield return $"{where}: attribute is for damageVariants; an attack takes the entry's own abilities.";

        foreach (var (way, i) in action.Ways.Select((w, i) => (w, i)))
        {
            if (string.IsNullOrWhiteSpace(way.Label)) yield return $"{where} ways[{i}]: label is required (what the row says beside the entry's name).";
            if ((way.Property == null) != (way.Has == null)) yield return $"{where} ways[{i}]: property and has go together (the entry property that lists traits, and the trait).";
            if (way.As == null && way.Abilities.Count == 0) yield return $"{where} ways[{i}]: needs as or abilities, or it is the entry's own attack again.";
            foreach (var ability in way.Abilities.Where(a => !attributes.Contains(a))) yield return $"{where} ways[{i}]: abilities names '{ability}', which is not one of the system's attributes.";
        }

        var named = new[]
        {
            ("attackBonus", action.AttackBonus), ("damageBonus", action.DamageBonus), ("abilityBonus", action.AbilityBonus), ("diceCount", action.DiceCount), ("saveDc", action.SaveDc),
            ("count", action.Count), ("critical", action.Critical), ("autoLevel.formula", action.AutoLevel?.Formula)
        }.Concat(action.AttackVariants.Select((v, i) => ($"attackVariants[{i}].bonus", (string?)v.Bonus))).Concat(action.DamageVariants.Select((v, i) => ($"damageVariants[{i}].bonus", (string?)v.Bonus)));
        foreach (var (name, formula) in named)
        {
            if (!string.IsNullOrWhiteSpace(formula) && formulas.Value.Check(formula) is { } formulaError) yield return $"{where}: {name} '{formula}' cannot be read: {formulaError}";
        }
    }
}
