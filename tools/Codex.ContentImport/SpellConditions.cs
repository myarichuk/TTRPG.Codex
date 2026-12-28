using System.Text.RegularExpressions;
using Codex.ContentImport.Degrees;

namespace Codex.ContentImport;

/// <summary>The rows of <c>Data/spell-conditions.yaml</c> and <c>Data/degrees-spell-conditions.yaml</c>: the conditions a spell's use puts on its targets (<c>use.conditions</c>). A row is written
/// by hand, so each condition in it has to stand in the spell's own text, else the run fails: a condition the book does not give never reaches the table.</summary>
public static class SpellConditions
{
    public const string Key = "conditions";

    // The systems' own effects, named for the spell and not for a word in its text (Guided: the next attack against the target has Advantage).
    private static readonly string[] Effects = { "Bless", "Bane", "Guided" };

    private static readonly Dictionary<string, object> Books = YamlData.Parse(BooksConfig.EmbeddedYaml("spell-conditions.yaml"));

    private static readonly Dictionary<string, string> Degrees = Regex.Matches(BooksConfig.EmbeddedYaml("degrees-spell-conditions.yaml"), @"^(?<id>[a-z][a-z-]*): (?<rows>\[.+\])\r?$", RegexOptions.Multiline)
        .ToDictionary(m => m.Groups["id"].Value, m => m.Groups["rows"].Value, StringComparer.Ordinal);

    /// <summary>The systems and spells a row is written for.</summary>
    public static IEnumerable<(string System, string Id)> Ids =>
        Books.SelectMany(b => ((Dictionary<string, object>)b.Value).Keys.Select(id => (b.Key, id))).Concat(Degrees.Keys.Select(id => ("four-degrees", id)));

    /// <summary>A 5E or Black Flag spell's use with its conditions, when a row gives it some.</summary>
    public static Dictionary<string, object>? With(string system, string id, string text, Dictionary<string, object>? use)
    {
        if (!((Dictionary<string, object>)Books[system]).TryGetValue(id, out var rows)) return use;
        foreach (var name in ((List<object>)rows).Cast<Dictionary<string, object>>().Select(r => (string)r["name"])) Check(id, name, text);
        return new Dictionary<string, object>(use ?? new Dictionary<string, object>()) { [Key] = rows };
    }

    /// <summary>The same for a spell of Four Degrees, whose use is written as YAML.</summary>
    public static string? WithDegrees(string id, string text, string? use)
    {
        if (!Degrees.TryGetValue(id, out var rows)) return use;
        foreach (Match name in Regex.Matches(rows, @"name: (?<name>[A-Za-z-]+)")) Check(id, name.Groups["name"].Value, text);
        return use == null ? $"{{ {Key}: {rows} }}" : $"{use[..^2]}, {Key}: {rows} }}";
    }

    private static void Check(string id, string name, string text)
    {
        if (!Effects.Contains(name) && !text.Contains(name, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Spell conditions, {id}: the spell's text does not name {name}.");
    }
}
