using System.Collections.Generic;

namespace Codex.Plugin.Abstractions;

public enum FieldType
{
    Text,
    LongText,
    Number,
    Boolean,
    Dropdown,
    TagList,
    ImagePicker,
    EntityReference, // Reference another entity (e.g., a character's class, an NPC's parent organization)
    Collection // A list of rows, each a small map (name / description / level ...)
}

public enum PreferredEditor
{
    Form,
    Graph,
    Hybrid,
    Timeline // For story/event authoring
}

/// <summary>
/// One field of a schema-driven form. A plain class (not a positional record) so it can be read
/// straight out of <c>system.yaml</c>; the positional constructor is kept for code that builds
/// schemas by hand.
/// </summary>
public class FieldDefinition
{
    public FieldDefinition()
    {
    }

    public FieldDefinition(
        string key,
        string label,
        FieldType type,
        string? description = null,
        List<string>? options = null,
        object? defaultValue = null,
        bool isRequired = false,
        string? targetEntityType = null,
        string? category = "General")
    {
        Key = key;
        Label = label;
        Type = type;
        Description = description;
        Options = options;
        DefaultValue = defaultValue;
        IsRequired = isRequired;
        TargetEntityType = targetEntityType;
        Category = category;
    }

    /// <summary>Required, unique within its list: the key the value is stored under on the sheet or entry.</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The field's name as the form shows it.</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>How the value is entered and kept. Default <c>Text</c>; an <c>EntityReference</c> needs
    /// <c>targetEntityType</c>.</summary>
    public FieldType Type { get; set; } = FieldType.Text;
    /// <summary>A line of help the form shows under the field.</summary>
    public string? Description { get; set; }
    /// <summary>The choices of a <c>Dropdown</c>.</summary>
    public List<string>? Options { get; set; }
    /// <summary>The value the form shows until one is set; for an actor field, also the value a new character starts with.</summary>
    public object? DefaultValue { get; set; }
    /// <summary>Marks the field as required in the form. Only a mark: nothing refuses an empty value.</summary>
    public bool IsRequired { get; set; }

    /// <summary>For <see cref="FieldType.EntityReference"/>: the content type the field points at.</summary>
    public string? TargetEntityType { get; set; }

    /// <summary>For <see cref="FieldType.EntityReference"/>: the field holds a list of references (a background's two feats), not one. The editor then shows the chosen entries, each with a remove button, and a select to add one.</summary>
    public bool Multiple { get; set; }

    /// <summary>For an actor field with <see cref="Multiple"/>: the key of the <c>sheetRules.derived</c> value that says how many entries the character may choose (<c>languagesToChoose</c>). The form counts them
    /// and the guided creation asks for the rest; nothing refuses more or fewer.</summary>
    public string? CountFrom { get; set; }

    /// <summary>For a <see cref="FieldType.Collection"/> whose rows are not a name and a description: the fields of one row, written as any other field is
    /// (a creature's weakness has <c>type</c>, <c>value</c> and <c>exception</c>). The form then asks for these in every row, and leaves a key it does not list as it was.
    /// Without it a row is a <c>name</c> and a <c>description</c>.</summary>
    public List<FieldDefinition>? Columns { get; set; }

    /// <summary>Grouping heading in the rendered form.</summary>
    public string? Category { get; set; } = "General";

    /// <summary>Lower bound for <see cref="FieldType.Number"/>.</summary>
    public double? Min { get; set; }

    /// <summary>Upper bound for <see cref="FieldType.Number"/>.</summary>
    public double? Max { get; set; }

    /// <summary>A short name where space is tight (the sheet's plate): "AC" for Armor Class. The label when unset.</summary>
    public string? Abbreviation { get; set; }

    /// <summary>The unit a number is measured in ("ft"), written after it where it stands alone.</summary>
    public string? Unit { get; set; }

    /// <summary>Set on a localized copy of a system: dropdown/tag value -> text to show. Values themselves never change,
    /// because the rules compare them; use <see cref="Display"/> wherever one is shown.</summary>
    [NotInYaml]
    public Dictionary<string, string>? OptionLabels { get; set; }

    /// <summary>For a TagList whose values are skill keys (<c>arcana</c>): each is shown by the skill's label in <c>sheetRules.skills</c>, in the reader's language.</summary>
    public bool SkillKeys { get; set; }

    /// <summary>Names for particular stored values of a <c>Number</c> or <c>Dropdown</c> field, keyed by the value as text ("0"): a spell level of 0
    /// is a "Cantrip", and a choice of two of them reads "choose 2 cantrips". A value with no entry is shown as it is. A Number's keys must be numbers and a
    /// Dropdown's must be among its options. The system's translation files can word each value (<c>fields: level: valueLabels: "0": { label, pluralLabel }</c>).</summary>
    public Dictionary<string, ValueLabel>? ValueLabels { get; set; }

    /// <summary>The name <see cref="ValueLabels"/> gives <paramref name="value"/> (3, "3" and "3.0" are the same number), or null.</summary>
    public ValueLabel? ValueLabelFor(object? value)
    {
        if (ValueLabels is not { Count: > 0 } || value is null) return null;
        var text = System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (Type == FieldType.Number && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            foreach (var (key, label) in ValueLabels)
            {
                if (double.TryParse(key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var k) && k == number) return label;
            }

            return null;
        }

        foreach (var (key, label) in ValueLabels)
        {
            if (string.Equals(key, text, System.StringComparison.OrdinalIgnoreCase)) return label;
        }

        return null;
    }

    /// <summary>The text to show for a stored dropdown/tag value; the value itself when it has no translation.</summary>
    public string Display(string value)
    {
        if (ValueLabelFor(value) is { } named) return named.Label;
        // A tag that is a choice between two or more ("arcana|nature") is read as one.
        if (Type == FieldType.TagList && value.Contains('|')) return string.Join(" / ", value.Split('|').Select(Display));
        if (OptionLabels == null) return value;
        if (Whole(value) is { } shown) return shown;

        // "25 gp", "1d8 Slashing (two-handed: 1d10)", "14 + Dex modifier (max 2)": the numbers stay, and each word or phrase between them is shown by its own translation.
        return value.Any(char.IsAsciiDigit) ? Phrase.Replace(value, m => Whole(m.Value) ?? m.Value) : value;

        // Pack data and the system's own values differ in case ("lawful evil" vs "Lawful Evil").
        string? Whole(string word) => OptionLabels.TryGetValue(word, out var exact) ? exact
            : OptionLabels.FirstOrDefault(l => string.Equals(l.Key, word, StringComparison.OrdinalIgnoreCase)).Value;
    }

    // Two letters or more, so the "d" of a die is none; and not a part of a key such as "level-3".
    private static readonly System.Text.RegularExpressions.Regex Phrase =
        new(@"(?<![\w-])[A-Za-z][A-Za-z' -]*[A-Za-z](?![\w-])", System.Text.RegularExpressions.RegexOptions.Compiled);
}

/// <summary>A name for one stored value of a field: <c>Label</c> alone ("Cantrip"), and <c>PluralLabel</c> where a count goes with it ("Cantrips").</summary>
public class ValueLabel
{
    /// <summary>Required: the name of the value ("Cantrip").</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>The name where a count other than one goes with it ("Cantrips"); the label when unset.</summary>
    public string? PluralLabel { get; set; }

    /// <summary>The name that fits <paramref name="count"/>: the plural for anything but one, falling back to <see cref="Label"/>.</summary>
    public string For(int count) => count == 1 || string.IsNullOrWhiteSpace(PluralLabel) ? Label : PluralLabel;
}

public record GraphEdgeSchema(
    string EdgeType,
    string Label,
    string TargetNodeType,
    bool IsBidirectional = false,
    string? Color = null
);

public record GraphNodeMetadata(
    string NodeType,
    string Icon,
    string Color,
    List<GraphEdgeSchema> AllowedEdges
);

public record UISchema(
    string EntityType,
    PreferredEditor PreferredEditor,
    List<FieldDefinition> Fields,
    List<GraphNodeMetadata>? GraphMetadata = null,
    string? Intent = "General" // e.g., "WorldBuilding", "Combat", "Knowledge"
);
