using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.ContentImport;

/// <summary>
/// What a class's Weapon Mastery feature lets it pick (2024 rules): <c>weaponMastery</c>, one row per level with the number of kinds, and <c>masteryWeapons</c>, the equipment
/// tag they must have. The number is the class table's Weapon Mastery column where it has one (the Barbarian, the Fighter), else the one the feature's text states.
/// </summary>
public static class WeaponMastery
{
    /// <summary>The name of the class feature.</summary>
    public const string Feature = "Weapon Mastery";

    /// <summary>The Levels file's column for how many kinds of weapons the class has mastered.</summary>
    public const string Column = "weapon_mastery";

    private static readonly Regex Kinds = new(@"mastery properties of (two|three|four) kinds of (?:Simple or Martial (Melee )?)?weapons", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Gives each class with the feature its table. A text that states no number stops the import.</summary>
    public static void Apply(IReadOnlyList<ContentEntry> entries, ClassColumns columns)
    {
        foreach (var entry in entries.Where(e => e.Type == "class"))
        {
            var row = (entry.Properties.GetValueOrDefault("features") as IEnumerable<object>)?.OfType<IDictionary<string, object>>().FirstOrDefault(f => f["name"]?.ToString() == Feature);
            if (row == null) continue;
            if (Kinds.Match(row["description"]?.ToString() ?? string.Empty) is not { Success: true } text) throw new InvalidDataException($"The {entry.Name}'s {Feature} does not say how many kinds of weapons.");

            var stated = text.Groups[1].Value.ToLowerInvariant() switch { "two" => 2, "three" => 3, _ => 4 };
            entry.Properties["weaponMastery"] = Enumerable.Range(1, 20)
                .Select(level => (object)new Dictionary<string, object> { ["level"] = (long)level, ["kinds"] = (long)(columns.ValueAt(entry.Id, Column, level) ?? stated) })
                .ToList();
            entry.Properties["masteryWeapons"] = text.Groups[2].Success ? "melee weapons" : "weapons";
        }
    }
}
