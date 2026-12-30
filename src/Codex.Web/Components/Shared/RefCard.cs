using Codex.Plugin.Abstractions;
using Codex.Web.Services;

namespace Codex.Web.Components.Shared;

/// <summary>Reads the structured properties the reference cards draw from. A card shows only when
/// its entry has the fields it needs; otherwise the Library falls back to the generic detail.</summary>
public static class RefCard
{
    public static string? Text(ContentEntry entry, string key) =>
        entry.Properties.TryGetValue(key, out var v) && v is IConvertible && Plain(v) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>One of the entry's own values ("Evocation", "1d8 Slashing") in the reader's language, by the field of the localized <paramref name="system"/> that holds it.</summary>
    public static string Word(SystemDefinition? system, ContentEntry entry, string key, string value) =>
        system?.FindType(entry.Type)?.Fields.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Display(value) ?? value;

    /// <summary>A stored value as the reader should see it: dropdown and tag values are translated, never replaced. A reference shows the entry's name ("Wizard"),
    /// not its id ("wizard"), when the system's content has it.</summary>
    public static string Shown(IContentRegistry registry, string systemId, FieldDefinition? field, string value, string culture) =>
        field is { Type: FieldType.EntityReference, TargetEntityType: { } target } && registry.GetEntry(systemId, target, value) is { } referenced
            ? registry.Name(referenced, culture)
            : field?.Display(value) ?? value;

    // The database hands whole numbers back as 5.0.
    private static string? Plain(object value) => value is decimal or double ? ((IFormattable)value).ToString("0.###", null) : value.ToString();

    /// <summary>A row's cell as text; null when it is missing or not a plain value (a nested map or list has no text of its own,
    /// and its <c>ToString()</c> is a type name).</summary>
    public static string? Cell(IReadOnlyDictionary<string, object> row, string key) =>
        row.TryGetValue(key, out var v) && v is IConvertible && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString() : null;

    /// <summary>True for a value that reads as text: a string, number or flag, or a list of those.</summary>
    public static bool IsPlain(object? value) => value switch
    {
        null or IConvertible => true,
        IEnumerable<object> list => list.All(item => item is null or IConvertible),
        _ => false
    };

    public static int? Int(ContentEntry entry, string key) =>
        entry.Properties.TryGetValue(key, out var v) && v != null && int.TryParse(v.ToString(), out var n) ? n : null;

    public static bool Flag(ContentEntry entry, string key) =>
        entry.Properties.TryGetValue(key, out var v) && (v is true || string.Equals(v?.ToString(), "true", StringComparison.OrdinalIgnoreCase));

    public static List<string> List(ContentEntry entry, string key) =>
        entry.Properties.TryGetValue(key, out var v) && v is IEnumerable<object> items && v is not string
            ? items.OfType<IConvertible>().Select(o => o.ToString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : new List<string>();

    /// <summary>The list as a line: "acid, fire; bludgeoning, piercing, and slashing from nonmagical attacks". An item with a comma in it stands between semicolons.</summary>
    /// <param name="shown">How one item is shown; null: as it is.</param>
    public static string Joined(ContentEntry entry, string key, Func<string, string>? shown = null)
    {
        var items = List(entry, key).Select(i => shown?.Invoke(i) ?? i).ToList();
        return string.Concat(items.Select((item, i) => i == 0 ? item : (item.Contains(',') || items[i - 1].Contains(',') ? "; " : ", ") + item));
    }

    public static List<Dictionary<string, object>> Rows(ContentEntry entry, string key) =>
        entry.Properties.TryGetValue(key, out var v) && v is IEnumerable<object> items
            ? items.OfType<IDictionary<string, object>>().Select(r => new Dictionary<string, object>(r)).ToList()
            : new List<Dictionary<string, object>>();

    /// <summary>A stat block's modifier: the SRD's monsters are always the d20 rule.</summary>
    public static string Modifier(int score) => Signed(AttributeDefinition.HalfMinusFive(score));

    /// <summary>A modifier with its sign, a true minus for a negative one.</summary>
    public static string Signed(int modifier) => modifier >= 0 ? "+" + modifier : "−" + -modifier;

    /// <summary>The description without its leading italic line and bold "Label:" lines, which the
    /// card header already shows. Paragraphs are separated by blank lines.</summary>
    public static string Body(string? description, params string[] metaLabels)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;
        var paragraphs = description.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
        while (paragraphs.Count > 0 && IsMeta(paragraphs[0], metaLabels))
        {
            paragraphs.RemoveAt(0);
        }

        return string.Join("\n\n", paragraphs);
    }

    private static bool IsMeta(string paragraph, string[] labels) =>
        (paragraph.StartsWith('*') && !paragraph.StartsWith("**") && paragraph.EndsWith('*') && !paragraph.Contains('\n'))
        || labels.Any(l => paragraph.StartsWith("**" + l, StringComparison.OrdinalIgnoreCase));
}
