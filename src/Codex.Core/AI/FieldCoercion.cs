using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Codex.Core.AI;

/// <summary>Turns the values a model wrote into the types the fields declare. Whatever cannot be made to fit
/// (an unknown option, a word where a number belongs) comes back null and is dropped rather than saved.</summary>
internal static class FieldCoercion
{
    private static readonly Regex JsonObject = new(@"\{[\s\S]*\}", RegexOptions.Compiled);

    /// <summary>The outermost JSON object in a reply, tolerating prose or code fences around it.</summary>
    public static JsonDocument ParseObject(string? text)
    {
        var match = JsonObject.Match(text ?? string.Empty);
        if (!match.Success)
        {
            throw new FormatException("The model did not return a JSON object.");
        }

        try
        {
            return JsonDocument.Parse(match.Value);
        }
        catch (JsonException ex)
        {
            throw new FormatException("The model's JSON did not parse: " + ex.Message, ex);
        }
    }

    public static string? String(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    /// <param name="canonical">Maps a value the model wrote in the reader's language back to the stored one (a translated
    /// "Воплощение" to "Evocation"); applied to dropdowns, tags and short text. Null leaves values as written.</param>
    public static object? Coerce(JsonElement value, FieldSpec spec, Func<string, string>? canonical = null)
    {
        canonical ??= v => v;
        switch (spec.Type)
        {
            case "Number":
                if (!TryNumber(value, out var number)) return null;
                if (spec.Min.HasValue) number = Math.Max(spec.Min.Value, number);
                if (spec.Max.HasValue) number = Math.Min(spec.Max.Value, number);
                return (long)Math.Round(number);
            case "Boolean":
                return value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) ? parsed : null,
                    _ => null
                };
            case "TagList":
                IEnumerable<string>? tags = value.ValueKind switch
                {
                    JsonValueKind.Array => value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
                    JsonValueKind.String => value.GetString()!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    _ => null
                };
                return tags?.Select(t => t.Trim()).Where(t => t.Length > 0).Select(t => (object)canonical(t)).ToList();
            case "EntityReference" when spec.Multiple:
                // A list of references: an array of ids (or one text, the ids joined by a bar); each is an offered option or an id the Library has, and what is neither is dropped.
                IEnumerable<string>? wanted = value.ValueKind switch
                {
                    JsonValueKind.Array => value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
                    JsonValueKind.String => value.GetString()!.Split('|', StringSplitOptions.RemoveEmptyEntries),
                    _ => null
                };
                var matched = wanted?.Select(w => Reference(w.Trim(), spec, canonical)).Where(id => id != null).Select(id => id!).Distinct(StringComparer.Ordinal).Select(id => (object)id).ToList();
                return matched is { Count: > 0 } ? matched : null;
            case "Dropdown":
            case "EntityReference":
                if (value.ValueKind != JsonValueKind.String) return null;
                var chosen = value.GetString()!.Trim();
                if (spec.Options == null || spec.Options.Count == 0) return canonical(chosen);
                return Reference(chosen, spec, canonical);
            case "Collection":
                return value.ValueKind == JsonValueKind.Array ? Rows(value, spec.RowsNeedName) : null;
            case "Structured":
                // What the sheet rules read off an entry (use, modifiers, adds, uses): a map or a list of maps, kept as written.
                return value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? Plain(value, NestedDepth) : null;
            case AsWrittenType:
                // A key whose own check reads it (a campaign condition's): every kind of JSON is kept as written, empty maps and lists and false included, so the check
                // accepts it or refuses it with a path, instead of the value vanishing unseen.
                return AsWritten(value, NestedDepth);
            case "Text":
                return value.ValueKind switch
                {
                    JsonValueKind.String => canonical(value.GetString()!.Trim()),
                    JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                    _ => null
                };
            default:
                return value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                    _ => null
                };
        }
    }

    /// <summary>An offered option, or else an id that exists (the options are only the first of a long list, so a model that names another entry of the type is not wrong).</summary>
    private static string? Reference(string chosen, FieldSpec spec, Func<string, string>? canonical)
    {
        canonical ??= v => v;
        var matched = spec.Options is { Count: > 0 } options ? MatchOption(chosen, options) ?? MatchOption(canonical(chosen), options) : canonical(chosen);
        return matched ?? (spec.Type == "EntityReference" ? spec.ExistingId?.Invoke(chosen) : null);
    }

    public static bool TryNumber(JsonElement value, out double number)
    {
        number = 0;
        if (value.ValueKind == JsonValueKind.Number)
        {
            number = value.GetDouble();
            return true;
        }

        return value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    // Options are "id" or "id (label)"; accept either the id or the label, case-insensitively.
    private static string? MatchOption(string chosen, IReadOnlyList<string> options)
    {
        foreach (var option in options)
        {
            var id = option.Split(" (")[0].Trim();
            var label = option.Contains(" (") ? option[(option.IndexOf(" (", StringComparison.Ordinal) + 2)..].TrimEnd(')') : id;
            if (string.Equals(id, chosen, StringComparison.OrdinalIgnoreCase) || string.Equals(label, chosen, StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }

        return null;
    }

    // A collection is a list of small maps (a creature's actions: name / description); rows without a name are dropped, or, where the rows have none
    // (a hazard's level bands and damage parts), only a row with nothing in it.
    private static List<object>? Rows(JsonElement array, bool needName = true)
    {
        var rows = new List<object>();
        foreach (var element in array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
        {
            var row = new Dictionary<string, object>();
            foreach (var prop in element.EnumerateObject())
            {
                // A cell may be structured: what a feature grants (its modifiers, the entries it adds, its uses) is a small
                // map or a list of them beside the row's name and description.
                if (!IsScript(prop.Name) && Plain(prop.Value, NestedDepth) is { } cell and not "")
                {
                    row[prop.Name] = cell;
                }
            }

            if (needName ? row.TryGetValue("name", out var name) && name is string { Length: > 0 } : row.Count > 0)
            {
                rows.Add(row);
            }
        }

        return rows.Count == 0 ? null : rows;
    }

    // How deep a row's cell may nest, and how many values one list or map may hold. The deepest thing a feature holds is the refill of a free casting
    // inside an option: options, option, adds, add, free, recovers, recover. What is cut here is cut in silence, so leave room.
    private const int NestedDepth = 8;
    private const int NestedSize = 40;

    /// <summary>The spec type of a property kept exactly as written (<see cref="AsWritten"/>).</summary>
    public const string AsWrittenType = "AsWritten";

    private static object? AsWritten(JsonElement value, int depth) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Trim(),
        JsonValueKind.Number => value.TryGetInt64(out var whole) ? (object)whole : value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array when depth > 0 => value.EnumerateArray().Take(NestedSize).Select(e => AsWritten(e, depth - 1)).Where(e => e != null).Select(e => e!).ToList(),
        JsonValueKind.Object when depth > 0 => value.EnumerateObject().Take(NestedSize).Select(p => (p.Name, Value: AsWritten(p.Value, depth - 1))).Where(p => p.Value != null)
            .ToDictionary(p => p.Name, p => p.Value!),
        _ => null
    };

    // A feature's script is code that would run at the table: one a model writes goes in the entry's "scripts" (WorldBuilder.DraftScript),
    // which a person accepts one by one; in a row it is left out.
    private static bool IsScript(string key) => key.Equals(Codex.Rules.AbilityScripts.Key, StringComparison.OrdinalIgnoreCase);

    private static object? Plain(JsonElement value, int depth) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Trim(),
        JsonValueKind.Number => value.TryGetInt64(out var whole) ? (object)whole : value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array when depth > 0 => value.EnumerateArray().Take(NestedSize).Select(e => Plain(e, depth - 1)).Where(e => e is not (null or "")).Select(e => e!).ToList() is { Count: > 0 } list ? list : null,
        JsonValueKind.Object when depth > 0 => value.EnumerateObject().Where(p => !IsScript(p.Name)).Take(NestedSize).Select(p => (p.Name, Value: Plain(p.Value, depth - 1))).Where(p => p.Value is not (null or ""))
            .ToDictionary(p => p.Name, p => p.Value!) is { Count: > 0 } map ? map : null,
        _ => null
    };
}
