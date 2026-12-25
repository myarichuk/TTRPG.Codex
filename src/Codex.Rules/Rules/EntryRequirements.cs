using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>What a rule's conditions ask of an entry a model is about to write: the properties the entry is given whatever the model
/// says, and sentences for what can only be asked of it ("level: at most 3").</summary>
public sealed record EntryRequirements(IReadOnlyDictionary<string, object> Properties, IReadOnlyList<string> Hints)
{
    // Candidate values the engine reads off the entry itself, not off a property: nothing to set.
    private static readonly string[] NotProperties = { "id", "name", "type", "tags", "packid" };

    /// <summary>Turns <paramref name="where"/> (a list's or a field's conditions) into <see cref="EntryRequirements"/> for this sheet,
    /// or null when some condition cannot be written for (a value another entry names, an entry's id or name), so the slot is left
    /// alone. Equals, in (its first value), gte, lte, equalsField, containsNameOfField, lteField and gteField become properties;
    /// lteLookup, and the lower bound beside it, become a hint. <paramref name="entityType"/> is the type of the entry, whose fields say whether a property
    /// holds a list or one value. This is a head start: the engine has the last word.</summary>
    public static EntryRequirements? For(IEnumerable<RuleCondition> where, SystemDefinition system, IEntryResolver entries, SheetRuleEngine engine, IReadOnlyDictionary<string, object> sheet,
        string? entityType = null)
    {
        sheet = engine.FirstClassView(sheet);
        var fields = entityType == null ? null : system.FindType(entityType)?.Fields;
        // A list is written unless the type says the property holds one value (a talent's category, against a spell's classes).
        bool HoldsOneValue(string property) =>
            fields?.FirstOrDefault(f => f.Key.Equals(property, StringComparison.OrdinalIgnoreCase)) is { } field && !field.Multiple && field.Type is not (FieldType.TagList or FieldType.Collection);
        var properties = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var lower = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var upper = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var looked = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var condition in where)
        {
            if (condition.EqualsPropertyOfField != null || condition.Present.HasValue) return null;
            // An alternative (`or`) widens what the engine accepts; the entry is written for the condition's own comparison, which the alternative also allows.
            if (NotProperties.Contains(condition.Property, StringComparer.OrdinalIgnoreCase) && Compares(condition)) return null;

            if (condition.Equals != null)
            {
                properties[condition.Property] = condition.Equals;
            }
            else if (condition.In is { Count: > 0 } options)
            {
                properties[condition.Property] = options[0];
            }
            else if (condition.Gte.HasValue || condition.Lte.HasValue)
            {
                if (condition.Gte.HasValue) Raise(lower, condition.Property, condition.Gte.Value);
                if (condition.Lte.HasValue) Lower(upper, condition.Property, condition.Lte.Value);
            }
            else if (condition.EqualsField != null)
            {
                if (!sheet.TryGetValue(condition.EqualsField, out var value) || value == null) return null;
                properties[condition.Property] = value;
            }
            else if (condition.ContainsNameOfField != null)
            {
                var field = system.ActorFields.FirstOrDefault(f => f.Key == condition.ContainsNameOfField);
                var id = sheet.TryGetValue(condition.ContainsNameOfField, out var named) ? named?.ToString() : null;
                var entry = field?.TargetEntityType == null || string.IsNullOrEmpty(id) ? null : entries.Resolve(field.TargetEntityType, id);
                if (entry == null) return null;
                properties[condition.Property] = new List<object> { entry.Name };
            }
            else if (condition.ContainsPropertyOfField is { } containsProperty)
            {
                object? wanted = null;
                // The value comes from the entry the field names, or when that entry has none, from the entry of the fallback field.
                // A property that holds a list of words (an ancestry's traits) needs only one of them on the entry: the first is written, and the engine accepts any.
                foreach (var source in new[] { containsProperty, containsProperty.Or, containsProperty.Also })
                {
                    if (source == null) continue;
                    var field = system.ActorFields.FirstOrDefault(f => f.Key == source.Field);
                    var id = sheet.TryGetValue(source.Field, out var named) ? named?.ToString() : null;
                    var entry = field?.TargetEntityType == null || string.IsNullOrEmpty(id) ? null : entries.Resolve(field.TargetEntityType, id);
                    if (entry == null || !entry.Properties.TryGetValue(source.Property, out var value) || value == null) continue;
                    var isList = value is not string and IEnumerable<object>;
                    var first = isList ? ((IEnumerable<object>)value).Select(o => o?.ToString() ?? string.Empty).FirstOrDefault(n => n.Length > 0 && !containsProperty.Except.Contains(n, StringComparer.OrdinalIgnoreCase)) : value.ToString();
                    if (string.IsNullOrEmpty(first)) continue;
                    wanted = isList ? first : value;
                    break;
                }

                if (wanted == null) return null;
                properties[condition.Property] = HoldsOneValue(condition.Property) ? wanted : new List<object> { wanted };
            }
            else if (condition.Contains != null)
            {
                properties[condition.Property] = new List<object> { condition.Contains };
            }
            else if (condition.ContainsChoice != null || condition.EqualsChoice != null || condition.ContainsPickOf != null)
            {
                return null; // what another choice picked: nothing to write ahead
            }
            else if (condition.LteField != null || condition.GteField != null)
            {
                if (condition.LteField != null)
                {
                    if (YamlValues.ToNumber(sheet.GetValueOrDefault(condition.LteField)) is not { } bound) return null;
                    Lower(upper, condition.Property, bound / condition.FieldDividedBy);
                }

                if (condition.GteField != null)
                {
                    if (YamlValues.ToNumber(sheet.GetValueOrDefault(condition.GteField)) is not { } bound) return null;
                    Raise(lower, condition.Property, bound / condition.FieldDividedBy);
                }
            }
            else if (condition.LteLookup is { } lookup)
            {
                if (engine.Lookup(lookup, sheet) is not { } bound) return null;
                Lower(looked, condition.Property, bound);
            }
        }

        var hints = new List<string>();
        foreach (var property in lower.Keys.Concat(upper.Keys).Concat(looked.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (properties.ContainsKey(property)) continue;
            var low = lower.TryGetValue(property, out var l) ? l : (double?)null;
            var high = upper.TryGetValue(property, out var u) ? u : (double?)null;
            if (looked.TryGetValue(property, out var lookedUp)) high = high.HasValue ? Math.Min(high.Value, lookedUp) : lookedUp;
            if (low.HasValue && high.HasValue && Math.Ceiling(low.Value) > Math.Floor(high.Value)) return null;

            // A bound that comes from a table is the most the writer may use, not a value to copy: asked in words.
            if (looked.ContainsKey(property))
            {
                hints.Add($"{property}: {Range(low, high)}");
            }
            else
            {
                properties[property] = (long)(low.HasValue ? Math.Ceiling(low.Value) : Math.Floor(high!.Value));
            }
        }

        return new EntryRequirements(properties, hints);
    }

    private static bool Compares(RuleCondition c) => c.Equals != null || c.In != null || c.Gte.HasValue || c.Lte.HasValue || c.EqualsField != null || c.ContainsNameOfField != null || c.ContainsPropertyOfField != null || c.Contains != null || c.ContainsChoice != null || c.ContainsPickOf != null || c.EqualsChoice != null || c.LteField != null || c.GteField != null || c.LteLookup != null || c.Present.HasValue;

    private static void Raise(Dictionary<string, double> bounds, string property, double value) =>
        bounds[property] = bounds.TryGetValue(property, out var current) ? Math.Max(current, value) : value;

    private static void Lower(Dictionary<string, double> bounds, string property, double value) =>
        bounds[property] = bounds.TryGetValue(property, out var current) ? Math.Min(current, value) : value;

    private static string Range(double? low, double? high) => (low, high) switch
    {
        ({ } a, { } b) => $"at least {Math.Ceiling(a)} and at most {Math.Floor(b)}",
        (_, { } b) => $"at most {Math.Floor(b)}",
        ({ } a, _) => $"at least {Math.Ceiling(a)}",
        _ => string.Empty
    };
}
