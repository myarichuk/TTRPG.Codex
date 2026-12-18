using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Core.AI;

/// <summary>Everything a writer of entries of one type is told about making them count on the sheet: what a feature does
/// (<see cref="FeatureGrantGuide"/>), what the entry rolls (<see cref="ActionUseGuide"/>), and, for the type that holds a campaign's own
/// conditions, what a condition may say (<see cref="ConditionGuide"/>).</summary>
public static class EntryGuide
{
    /// <summary>The guides for <paramref name="entityType"/> as one text, or null when the system reads nothing from it.</summary>
    public static string? For(SystemDefinition system, string entityType) =>
        new[] { FeatureGrantGuide.For(system, entityType), ActionUseGuide.For(system, entityType), ConditionGuide.For(system, entityType) }.OfType<string>().ToList() is { Count: > 0 } guides
            ? string.Join("\n\n", guides)
            : null;

    /// <summary>The fields a writer fills for <paramref name="entityType"/> beside the type's own: the properties those guides
    /// describe. They are kept as written (a map or a list of maps) instead of being dropped as unknown keys. For the type that holds a campaign's
    /// conditions these are <see cref="CampaignConditions.ReservedKeys"/> (the type declares no field of those names), left to the condition check.</summary>
    public static IReadOnlyList<FieldSpec> Extras(SystemDefinition system, string entityType)
    {
        var specs = ActionUseGuide.Extras(system, entityType).ToList();
        if (CampaignConditions.TypeOf(system) is { } type && string.Equals(type.Type, entityType, StringComparison.OrdinalIgnoreCase))
        {
            // As ActionUseGuide does: a key the type declares as a field is its own field, not an extra.
            var declared = system.FindType(entityType)?.Fields.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
            void Add(string key, string label, string hint)
            {
                if (!declared.Contains(key) && specs.All(s => s.Key != key)) specs.Add(new FieldSpec(key, label, FieldCoercion.AsWrittenType, null, null, null, hint));
            }

            Add("modifiers", "Modifiers", "what it changes on the sheet; see the guide below");
            Add("value", "Value", "a condition with levels; see the guide below");
            Add("implies", "Brings", "conditions it brings with it; see the guide below");
            Add("ends", "Ends", "how it ends; see the guide below");
        }

        return specs;
    }
}
