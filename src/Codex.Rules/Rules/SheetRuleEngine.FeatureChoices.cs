using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    // ---- Picks among fixed words that a feature asks for (sheetRules.featureChoices) ----
    //
    // The feature rows are generated content, so the pick cannot be written on them: the system names the feature (by name, and the entry that carries it when two share the name) and the words on offer,
    // and once the sheet has the feature the player picks one. The pick is a value choice like any other (choice__{entryId}__{choice}, a warning until made, ChoicePicker shows it as radio buttons), and
    // other rules read it by the feature and the choice (ChoiceGate: a damageDice rule that is offered for one word only).

    /// <summary>Makes each choice of <c>featureChoices</c> whose feature the sheet has a pending or made choice (a warning while it is open, a violation for a stored word that is no longer offered). A choice whose key another
    /// choice of the entry already holds is left alone, as a group pick is.</summary>
    private void EvaluateFeatureChoices(IReadOnlyList<ActiveFeature> features, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules is not { FeatureChoices.Count: > 0 } rules) return;
        var keysSeen = result.PendingChoices.Concat(result.MadeChoices).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in rules.FeatureChoices)
        {
            if (string.IsNullOrWhiteSpace(rule.Choice) || rule.Options.Count == 0) continue;
            foreach (var feature in features.Where(f => IsNamedFeature(f, rule.Feature, rule.Source)))
            {
                var key = ChoiceKey(feature.Source.Id, feature.Copy, rule.Choice);
                if (!keysSeen.Add(key)) continue; // another choice of the entry already uses this id: its picks are not ours

                string? picked = null;
                foreach (var raw in RawList(sheet, key))
                {
                    var match = rule.Options.FirstOrDefault(o => o.Equals(raw, StringComparison.OrdinalIgnoreCase));
                    if (match != null && picked == null) picked = match;
                    else if (match == null)
                    {
                        result.Violations.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): \"{raw}\" no longer fits this choice. Choose again.", ChoiceStaleKey,
                            new object?[] { feature.Name, feature.Source, raw }));
                    }
                }

                var label = string.IsNullOrWhiteSpace(rule.Label) ? EntryChoiceWords.Humanize(rule.Choice) : rule.Label!;
                var choice = new PendingChoice(key, feature.Name, feature.Source.Name, 1, picked == null ? Array.Empty<string>() : new[] { picked },
                    rule.Options.Select(o => new ChoiceOption(o, o)).ToList(), null, ValueTarget, false, false, feature, Noun: label);
                if (picked == null)
                {
                    result.PendingChoices.Add(choice);
                    result.Warnings.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): choose 1 more {label.ToLowerInvariant()}.", ChoicePendingKey,
                        new object?[] { feature.Name, feature.Source, 1, label }));
                }
                else
                {
                    result.MadeChoices.Add(choice);
                }
            }
        }
    }

    /// <summary>Whether the sheet's pick of the choice <paramref name="gate"/> names is the word it asks for. The feature and its entry default to <paramref name="feature"/> and <paramref name="source"/>, the ones of the
    /// rule the gate is on. False while the sheet does not have the feature, or the choice is open or stale.</summary>
    private static bool ChoiceHolds(ChoiceGate gate, string feature, string? source, SheetEvaluation result)
    {
        var name = string.IsNullOrWhiteSpace(gate.Feature) ? feature : gate.Feature!;
        var entry = string.IsNullOrWhiteSpace(gate.Source) ? source : gate.Source;
        return result.Features.Where(f => IsNamedFeature(f, name, entry))
            .Select(f => ChoiceKey(f.Source.Id, f.Copy, gate.Choice))
            .Any(key => result.MadeChoices.Any(c => c.Key == key && c.Made.Contains(gate.Is, StringComparer.OrdinalIgnoreCase)));
    }
}
