using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with <c>sheetRules.featureChoices</c> (a feature that leaves the player a pick among fixed words), and with the gates that read such a pick (<c>damageDice[].whenChoice</c>). A misspelt key is already
/// reported as an unknown key; these are the values that would make a rule do nothing, or share a stored pick.</summary>
internal static class FeatureChoiceChecks
{
    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        if (d.SheetRules is not { } rules) yield break;
        foreach (var pool in rules.SlotPools)
        {
            if (pool.Trade is not { WhenChoice: { } gate } trade) continue;
            foreach (var problem in GateProblems(d, gate, trade.Feature, trade.Source, $"sheetRules.slotPools '{pool.Key}' trade.whenChoice")) yield return problem;
        }

        for (var i = 0; i < rules.FeatureChoices.Count; i++)
        {
            var item = rules.FeatureChoices[i];
            var where = $"sheetRules.featureChoices[{i}]";
            if (string.IsNullOrWhiteSpace(item.Feature)) yield return $"{where}: feature is required (the name of the feature that asks for the pick).";
            if (string.IsNullOrWhiteSpace(item.Choice)) yield return $"{where}: choice is required (its name within the entry; the pick is stored under it).";
            else if (item.Choice.Contains("__", StringComparison.Ordinal)) yield return $"{where}: choice '{item.Choice}' cannot contain '__' (it joins the parts of the stored key).";
            if (item.Label != null && string.IsNullOrWhiteSpace(item.Label)) yield return $"{where}: label is empty; leave it out to use the choice's name.";

            if (item.Options.Count < 2) yield return $"{where}: options needs at least two words to pick from.";
            if (item.Options.Any(string.IsNullOrWhiteSpace)) yield return $"{where}: an option is empty.";
            foreach (var repeated in item.Options.Where(o => !string.IsNullOrWhiteSpace(o)).GroupBy(o => o.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            {
                yield return $"{where}: option '{repeated.Key}' is listed more than once.";
            }

            // The ids a system's own group picks use (rank.byGroup grants and rank.asCategory aliases) are stored under the same keys, so one entry may not use an id twice. The choices a content row
            // carries in its own `adds` are in the generated packs, not in the system, so a clash with those cannot be seen here: the engine leaves the second choice of a key alone at run time.
            if (!string.IsNullOrWhiteSpace(item.Choice))
            {
                foreach (var (feature, entry, choice) in GroupPickIds(rules))
                {
                    if (choice == item.Choice && MayShareEntry(entry, item.Source))
                    {
                        yield return $"{where}: choice '{item.Choice}' is also the id of a group pick of the same entry (rank byGroup or asCategory), so the two would share one stored pick.";
                    }
                }
            }

            for (var earlier = 0; earlier < i; earlier++)
            {
                var other = rules.FeatureChoices[earlier];
                if (!string.Equals(other.Choice, item.Choice, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(item.Choice)) continue;
                if (MayShareEntry(other.Source, item.Source))
                {
                    yield return $"{where}: choice '{item.Choice}' is already asked by featureChoices[{earlier}] of the same entry, so the two would share one stored pick.";
                }
            }
        }
    }

    /// <summary>Whether two choices may be stored under one key: the key is built from the entry that carries the feature, and a <c>source</c> that is left out means any entry with a feature of that name, so an
    /// item without one may land on the other's entry. Only two different named entries are surely apart.</summary>
    private static bool MayShareEntry(string? a, string? b) =>
        string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string Feature, string? Source, string Choice)> GroupPickIds(SheetRules rules)
    {
        foreach (var lookup in rules.Actions.Select(a => a.Rank).OfType<RankLookup>().Distinct())
        {
            if (lookup.ByGroup != null)
            {
                foreach (var grant in lookup.ByGroup.From.Where(g => !string.IsNullOrWhiteSpace(g.Choice))) yield return (grant.Feature, grant.Source, grant.Choice);
            }

            foreach (var alias in lookup.AsCategory.Where(a => !string.IsNullOrWhiteSpace(a.Choice))) yield return (alias.Feature, alias.Source, alias.Choice!);
        }
    }

    /// <summary>What is wrong with the gates of the opt-in variants of the multiple attack penalty that read a feature choice or a rank.</summary>
    internal static IEnumerable<string> VariantProblems(SystemDefinition d)
    {
        if (d.SheetRules?.MultipleAttack is not { } map) yield break;
        for (var i = 0; i < map.Variants.Count; i++)
        {
            var variant = map.Variants[i];
            var where = $"sheetRules.multipleAttack.variants[{i}]";
            if (variant.OptIn == null) continue;
            if (variant.WhenChoice is { } gate)
            {
                if (string.IsNullOrWhiteSpace(variant.Feature) && string.IsNullOrWhiteSpace(gate.Feature))
                {
                    yield return $"{where}.whenChoice: name the feature that carries the choice, in feature (here or on the variant).";
                    continue;
                }

                foreach (var problem in GateProblems(d, gate, variant.Feature ?? string.Empty, variant.Source, $"{where}.whenChoice")) yield return problem;
            }

            if (variant.MinRank != null)
            {
                var ranked = d.SheetRules.Actions.Where(a => a.Rank != null).Select(a => d.SheetRules.Ranked.FirstOrDefault(l => l.Key.Equals(a.Rank!.List, StringComparison.OrdinalIgnoreCase)))
                    .OfType<RankedListRule>().ToList();
                if (ranked.Count == 0) yield return $"{where}: minRank needs an action with a rank.";
                else if (!ranked.Any(l => d.SheetRules.RanksFor(l).Any(r => r.Key.Equals(variant.MinRank, StringComparison.OrdinalIgnoreCase)))) yield return $"{where}: minRank '{variant.MinRank}' is not a rank of the actions' rank list.";
            }
        }
    }

    /// <summary>What is wrong with a gate on the pick of a feature choice, for a rule of feature <paramref name="feature"/> carried by <paramref name="source"/>.</summary>
    internal static IEnumerable<string> GateProblems(SystemDefinition d, ChoiceGate gate, string feature, string? source, string where)
    {
        if (string.IsNullOrWhiteSpace(gate.Choice)) yield return $"{where}: choice is required (the id of an item of sheetRules.featureChoices).";
        if (string.IsNullOrWhiteSpace(gate.Is)) yield return $"{where}: is is required (one of the choice's options).";
        if (string.IsNullOrWhiteSpace(gate.Choice) || string.IsNullOrWhiteSpace(gate.Is)) yield break;

        var name = string.IsNullOrWhiteSpace(gate.Feature) ? feature : gate.Feature!;
        var entry = string.IsNullOrWhiteSpace(gate.Source) ? source : gate.Source;
        var declared = d.SheetRules!.FeatureChoices.FirstOrDefault(c => c.Feature == name && c.Choice == gate.Choice
            && (string.IsNullOrWhiteSpace(c.Source) || string.IsNullOrWhiteSpace(entry) || c.Source.Equals(entry, StringComparison.OrdinalIgnoreCase)));
        if (declared == null)
        {
            yield return $"{where}: no item of sheetRules.featureChoices asks for choice '{gate.Choice}' on feature '{name}'; the gate could never hold.";
            yield break;
        }

        if (!declared.Options.Any(o => o.Equals(gate.Is, StringComparison.OrdinalIgnoreCase)))
        {
            yield return $"{where}: is '{gate.Is}' is not one of the options of that choice ({string.Join(", ", declared.Options)}).";
        }
    }
}
