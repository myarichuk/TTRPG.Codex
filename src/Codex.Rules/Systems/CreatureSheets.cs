using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>A creature's sheet is its stat block: <c>ActorSheetSync.SeedFromBlueprint</c> copies every printed field onto it. This reads the block back off the
/// sheet, so the table and the sheet show what this one creature has (a homebrew one's too, and after the GM's edits), not what the Library's entry says.</summary>
public static class CreatureSheets
{
    /// <summary>The creature type a sheet is a stat block of; null for a character's sheet, one whose scores are no longer as printed, or one with a class.</summary>
    public static ContentTypeDefinition? TypeOf(SystemDefinition? system, IReadOnlyDictionary<string, object> sheet)
    {
        if (system == null || !string.Equals(YamlValues.GetString(sheet, SheetRuleEngine.MethodKey), SheetRuleEngine.PrintedMethod, StringComparison.OrdinalIgnoreCase)) return null;
        var classField = system.SheetRules?.Multiclass?.ClassField ?? system.FieldRoles.Class;
        if (!string.IsNullOrEmpty(classField) && !string.IsNullOrWhiteSpace(YamlValues.GetString(sheet, classField))) return null;
        return system.EntityTypes.FirstOrDefault(t => t.ActorBlueprint);
    }

    /// <summary>The stat block on <paramref name="sheet"/> as an entry the stat block cards draw, with the sheet's own scores and maximum hit points.</summary>
    public static ContentEntry ToEntry(SystemDefinition system, ContentTypeDefinition type, string name, IReadOnlyDictionary<string, object> sheet)
    {
        var entry = new ContentEntry { Type = type.Type, SystemId = system.Id, Name = name };
        foreach (var field in type.Fields)
        {
            if (sheet.TryGetValue(field.Key, out var value) && value != null) entry.Properties[field.Key] = value;
        }

        foreach (var (property, attribute) in type.AttributeProperties)
        {
            if (YamlValues.GetInt(sheet, attribute) is { } score) entry.Properties[property] = (long)score;
        }

        if (YamlValues.GetInt(sheet, SystemDefinition.PoolMaxKey(system, SystemDefinition.PrimaryKeyOf(system))) is { } hitPoints)
        {
            entry.Properties[type.HitPointsProperty ?? "hitPoints"] = (long)hitPoints;
        }

        return entry;
    }

    /// <summary>The bonus a creature's skills or saves text prints for a skill or an attribute ("Perception +17"), found by any of its names; null when it prints none.</summary>
    public static int? PrintedBonus(SystemDefinition system, IReadOnlyDictionary<string, object> sheet, bool save, string key, string? label)
    {
        var field = system.EntityTypes.Where(t => t.ActorBlueprint).Select(t => save ? t.PrintedSaves : t.PrintedSkills).FirstOrDefault(f => !string.IsNullOrWhiteSpace(f));
        if (field == null || YamlValues.GetString(sheet, field) is not { Length: > 0 } text) return null;

        var names = new List<string?> { key, label };
        if (save)
        {
            var attribute = system.Attributes.FirstOrDefault(a => Same(a.Key, key));
            names.AddRange(new[] { attribute?.Abbreviation, attribute?.Label, attribute?.CanonicalLabel, attribute?.CanonicalAbbreviation, attribute?.Save });
        }
        else
        {
            names.Add(system.SheetRules?.Skills?.List.FirstOrDefault(s => Same(s.Key, key))?.CanonicalLabel);
        }

        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var match = Regex.Match(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(name!.Trim()) + @"\s*(?<n>[+-]\s*[0-9]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success) return int.Parse(match.Groups["n"].Value.Replace(" ", string.Empty), CultureInfo.InvariantCulture);
        }

        return null;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
