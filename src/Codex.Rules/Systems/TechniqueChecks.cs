using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with an action source's <c>technique</c> (see <see cref="EntryTechnique"/>): the values that would make it show nothing. Whether the entry that explains a technique is in a
/// loaded pack is not known here; the sheet shows the technique's word without it.</summary>
internal static class TechniqueChecks
{
    public static IEnumerable<string> Problems(SystemDefinition d)
    {
        if (d.SheetRules is not { } rules) yield break;
        foreach (var action in rules.Actions.Where(a => a.Technique != null))
        {
            var technique = action.Technique!;
            var path = $"sheetRules.actions '{action.Key}' technique";
            if (string.IsNullOrWhiteSpace(technique.Label)) yield return $"{path}.label is required.";
            if (string.IsNullOrWhiteSpace(technique.Property)) yield return $"{path}.property is required (the entry property that names the technique).";
            if (rules.Lists.All(l => !l.Key.Equals(technique.List, StringComparison.OrdinalIgnoreCase))) yield return $"{path}.list '{technique.List}' is not a sheetRules.lists key.";
            if (d.FindType(technique.Text.Type) == null) yield return $"{path}.text.type '{technique.Text.Type}' is not one of the system's entity types.";
            foreach (var number in technique.Numbers.Where(n => string.IsNullOrWhiteSpace(n.Value) || string.IsNullOrWhiteSpace(n.Label) || string.IsNullOrWhiteSpace(n.Formula)))
            {
                yield return $"{path}.numbers: '{number.Value}' needs a value, a label and a formula.";
            }
        }
    }
}
