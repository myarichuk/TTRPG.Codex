using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Codex.Rules;

/// <summary>
/// YamlDotNet hands back <c>object</c> graphs as strings, <c>List&lt;object&gt;</c> and
/// <c>Dictionary&lt;object, object&gt;</c>. This normalises them into the shape the rest of the app
/// (and RavenDB, and System.Text.Json) can work with: <c>string</c>, <c>long</c>, <c>double</c>,
/// <c>bool</c>, <c>List&lt;object&gt;</c>, <c>Dictionary&lt;string, object&gt;</c>.
/// </summary>
public static class YamlValues
{
    public static Dictionary<string, object> NormalizeMap(IDictionary<string, object>? map)
    {
        var result = new Dictionary<string, object>();
        if (map == null) return result;

        foreach (var (key, value) in map)
        {
            var normalized = Normalize(value);
            if (normalized != null)
            {
                result[key] = normalized;
            }
        }

        return result;
    }

    /// <summary>
    /// <see cref="NormalizeMap(IDictionary{string, object}?)"/> for an entry whose type declares Text and LongText fields: a property named in
    /// <paramref name="textKeys"/> holds the text the pack printed, so a scalar stays a string even when it reads like a number (<c>"2"</c>, <c>2</c>,
    /// <c>"0"</c>, <c>"true"</c>). A Number field, and a property no field names, is read as before.
    /// </summary>
    public static Dictionary<string, object> NormalizeMap(IDictionary<string, object>? map, IReadOnlySet<string>? textKeys)
    {
        if (textKeys == null || textKeys.Count == 0) return NormalizeMap(map);
        var result = new Dictionary<string, object>();
        if (map == null) return result;

        foreach (var (key, value) in map)
        {
            var normalized = textKeys.Contains(key) ? NormalizeText(value) : Normalize(value);
            if (normalized != null)
            {
                result[key] = normalized;
            }
        }

        return result;
    }

    /// <summary>The value of a Text field: a scalar as the text it was written as (a number in invariant form), anything else (a list, a map) as <see cref="Normalize"/>.</summary>
    public static object? NormalizeText(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        int or long or double or float or decimal => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => Normalize(value)
    };

    public static object? Normalize(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case string s:
                return ParseScalar(s);
            case bool or long or double or int:
                return value is int i ? (long)i : value;
            case IDictionary dictionary:
            {
                var map = new Dictionary<string, object>();
                foreach (DictionaryEntry entry in dictionary)
                {
                    var normalized = Normalize(entry.Value);
                    if (normalized != null)
                    {
                        map[entry.Key?.ToString() ?? string.Empty] = normalized;
                    }
                }

                return map;
            }
            case IEnumerable enumerable:
                return enumerable.Cast<object?>().Select(Normalize).Where(v => v != null).Select(v => v!).ToList();
            case float or decimal:
                return Whole(ToNumber(value)!.Value);
            default:
                // RavenDB's lazy number type (a whole number read back as "18.0") becomes a plain long or double.
                return ToNumber(value) is { } number ? Whole(number) : value;
        }
    }

    private static object Whole(double number) => number % 1 == 0 && Math.Abs(number) < 9e15 ? (object)(long)number : number;

    private static object ParseScalar(string s)
    {
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Length > 0 && s.Length < 19 && (char.IsDigit(s[0]) || (s[0] == '-' && s.Length > 1)))
        {
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !s.Contains('e') && !s.Contains('E')) return d;
        }

        return s;
    }

    /// <summary>
    /// A number out of a property bag, whatever it arrived as. RavenDB hands decimal numbers in an
    /// <c>object</c> back as its own lazy number type (a level saved as 4.0), which is neither a
    /// <c>double</c> nor a <c>string</c>, so anything unrecognised is read through its text.
    /// </summary>
    /// <summary>The value a new sheet starts a field with: its default, a whole number as a long. A Number field whose default the system's YAML
    /// read as text ("0") starts as the number, so a formula that compares it (<c>ancestrySpeed &gt; 0</c>) works before anything is chosen.</summary>
    public static object? SeedOf(Codex.Plugin.Abstractions.FieldDefinition field)
    {
        if (field.DefaultValue is null) return null;
        if (field.DefaultValue is int i) return (long)i;
        if (field.Type == Codex.Plugin.Abstractions.FieldType.Number && field.DefaultValue is string && ToNumber(field.DefaultValue) is { } number)
        {
            return number == Math.Floor(number) ? (long)number : number;
        }

        return field.DefaultValue;
    }

    public static double? ToNumber(object? value) => value switch
    {
        null => null,
        bool => null,
        long l => l,
        int i => i,
        double d => d,
        float f => f,
        decimal m => (double)m,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null,
        IEnumerable => null,
        _ => double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var text) ? text : null
    };

    /// <summary>
    /// Structural equality for two property-bag values, whatever store they came back from: numbers
    /// compare by value (a level saved as 4 and read back as 4.0 is the same level), maps and lists
    /// element by element, everything else by its text. Used to tell an edited sheet field from one
    /// the editor merely carried along.
    /// </summary>
    public static bool SameValue(object? left, object? right)
    {
        if (left is null || right is null) return left is null && right is null;
        if (left is bool lb) return right is bool rb && lb == rb;
        if (right is bool) return false;
        if (left is not string && right is not string && ToNumber(left) is { } ln && ToNumber(right) is { } rn) return ln.Equals(rn);

        if (left is IDictionary ld)
        {
            if (right is not IDictionary rd || ld.Count != rd.Count) return false;
            foreach (DictionaryEntry entry in ld)
            {
                if (!rd.Contains(entry.Key) || !SameValue(entry.Value, rd[entry.Key])) return false;
            }

            return true;
        }

        if (left is IEnumerable le and not string)
        {
            if (right is string || right is not IEnumerable re) return false;
            var l = le.Cast<object?>().ToList();
            var r = re.Cast<object?>().ToList();
            return l.Count == r.Count && l.Zip(r).All(pair => SameValue(pair.First, pair.Second));
        }

        return string.Equals(Convert.ToString(left, CultureInfo.InvariantCulture), Convert.ToString(right, CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>How many keys differ between two sheets, compared with <see cref="SameValue"/> so two lists of the same
    /// picks are equal and a list with one more pick is not (comparing <c>ToString()</c> missed every list, D4).</summary>
    public static int ChangedKeys(IReadOnlyDictionary<string, object> now, IReadOnlyDictionary<string, object> before)
    {
        var count = 0;
        foreach (var key in now.Keys.Union(before.Keys))
        {
            now.TryGetValue(key, out var a);
            before.TryGetValue(key, out var b);
            if (!SameValue(a, b)) count++;
        }

        return count;
    }

    /// <summary>Best-effort integer read from a normalised property bag.</summary>
    public static int? GetInt(IReadOnlyDictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) && ToNumber(value) is { } number ? (int)number : null;

    public static string? GetString(IReadOnlyDictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) ? value?.ToString() : null;

    /// <summary>The values a reference field holds, read by <see cref="ReferenceValues.Split"/> (the one reader): each item of a list, the parts of a
    /// text joined by <c>|</c>, none for a missing or empty one. A list is never read through <c>ToString</c>, which would give its type's name.</summary>
    public static List<string> GetStrings(IReadOnlyDictionary<string, object> map, string key) =>
        ReferenceValues.Split(map.TryGetValue(key, out var value) ? value : null);
}
