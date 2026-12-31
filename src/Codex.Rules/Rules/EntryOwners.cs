using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>What an entry must name before a character can pick it: a subclass its class. Read from the sheet rules, so nothing here is any game's word.</summary>
public static class EntryOwners
{
    /// <summary>The reference fields <paramref name="properties"/> leave empty although the sheet offers an entry of this type only to the characters whose own field matches
    /// (<c>{ property: class, equalsField: class }</c>). A field that may stay empty (<c>orEmpty</c>) is not one of them.</summary>
    public static IReadOnlyList<FieldDefinition> Missing(SystemDefinition system, string type, IReadOnlyDictionary<string, object> properties)
    {
        if (system.SheetRules is not { } rules || system.FindType(type) is not { } definition) return [];
        var held = system.ActorFields.Where(f => string.Equals(f.TargetEntityType, type, StringComparison.OrdinalIgnoreCase)).Select(f => f.Key).ToHashSet();
        var needed = rules.Constraints.Where(c => held.Contains(c.Field)).SelectMany(c => c.Where)
            .Where(w => w is { EqualsField: not null, OrEmpty: false, Or: null }).Select(w => w.Property).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return definition.Fields.Where(f => f.Type == FieldType.EntityReference && needed.Contains(f.Key) && string.IsNullOrWhiteSpace(properties.GetValueOrDefault(f.Key)?.ToString())).ToList();
    }

    /// <summary>The system's subclasses: their type, the type of the class they belong to, the property that names it and the level they are chosen at. Null when it has none.</summary>
    public static (string Type, string ClassType, string Property, int Level)? Subclasses(SystemDefinition system)
    {
        if ((system.SheetRules?.Multiclass?.SubclassField ?? system.SheetRules?.Progression?.SubclassField) is not { } field
            || system.ActorFields.FirstOrDefault(f => f.Key == field)?.TargetEntityType is not { } type
            || Missing(system, type, new Dictionary<string, object>()).FirstOrDefault() is not { TargetEntityType: { } owner } property) return null;
        return (type, owner, property.Key, system.SheetRules.Multiclass?.SubclassLevel ?? 1);
    }
}
