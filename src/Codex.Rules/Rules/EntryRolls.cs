using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;

namespace Codex.Rules;

/// <summary>What a damage line such as <c>1d8+1 Slashing (two-handed: 1d10+1)</c> says: all its dice joined, the kind named first, and the dice of other ways to hold the weapon.</summary>
public sealed record DamageLine(string Dice, string? Type, IReadOnlyDictionary<string, string> Alternatives);

/// <summary>
/// The roll map of an entry someone writes by hand (<see cref="ActionSource.Property"/>): the homebrew editor fills it, and it follows the entry's own damage line, so that a sword whose
/// text says 2d6 never rolls the 1d8 it was copied from.
/// </summary>
public static partial class EntryRolls
{
    public const string Damage = "damage", DamageType = "damageType", Alternatives = "alternatives", AtLevels = "atLevels";

    /// <summary>Whether the sheet can roll it: a dice expression, or a plain number for a fixed amount.</summary>
    public static bool CanRoll(string? dice)
    {
        if (string.IsNullOrWhiteSpace(dice)) return false;
        if (int.TryParse(dice.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _)) return true;
        try
        {
            DiceExpressionParser.Parse(dice);
            return true;
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>The dice a damage line prints, or null when it prints none.</summary>
    public static DamageLine? Read(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var others = new Dictionary<string, string>();
        foreach (Match other in Bracket().Matches(line)) others[other.Groups["name"].Value.Trim()] = other.Groups["dice"].Value.Replace(" ", string.Empty);
        var parts = Part().Matches(Bracket().Replace(line, " "));
        if (parts.Count == 0) return null;
        var type = parts.Select(p => p.Groups["type"].Value).FirstOrDefault(t => t.Length > 0);
        return new DamageLine(string.Join("+", parts.Select(p => p.Groups["dice"].Value.Replace(" ", string.Empty))), type, others);
    }

    /// <summary>The line that says what the map rolls, the way the packs print it.</summary>
    public static string Write(string dice, string? type, IEnumerable<KeyValuePair<string, string>> alternatives)
    {
        var others = string.Join(", ", alternatives.Select(a => $"{a.Key}: {a.Value}"));
        return string.Join(" ", new[] { dice, type, others.Length == 0 ? null : $"({others})" }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    /// <summary>The roll map in <paramref name="values"/>, made there when it is asked for and missing.</summary>
    public static Dictionary<string, object>? MapOf(Dictionary<string, object> values, string property, bool create = false)
    {
        if (YamlValues.Normalize(values.GetValueOrDefault(property)) is Dictionary<string, object> map) values[property] = map;
        else if (create) values[property] = map = new Dictionary<string, object>();
        else return null;
        return map;
    }

    /// <summary>After the entry's own fields changed: a damage line that says other dice than <paramref name="before"/> brings them to the roll map. An entry that rolls nothing yet is left so,
    /// and a line with no dice in it changes nothing.</summary>
    public static void Follow(Dictionary<string, object> values, string property, string? before)
    {
        var line = values.GetValueOrDefault(Damage)?.ToString();
        if (line == before || MapOf(values, property) is not { } map || Read(line) is not { } read || !CanRoll(read.Dice)) return;
        map[Damage] = read.Dice;
        if (read.Type != null) map[DamageType] = read.Type;
        if (read.Alternatives.Count > 0) map[Alternatives] = read.Alternatives.ToDictionary(a => a.Key, a => (object)a.Value);
        else map.Remove(Alternatives);
        // The dice of higher levels belonged to the old line.
        map.Remove(AtLevels);
    }

    /// <summary><c>5: 2d10, 11: 3d10</c> as the map an entry holds; null when a pair cannot be read.</summary>
    public static Dictionary<string, object>? ReadLevels(string? text)
    {
        var found = new Dictionary<string, object>();
        foreach (var pair in (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (pair.Split(':', 2, StringSplitOptions.TrimEntries) is not [var at, var dice] || !int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var level) || !CanRoll(dice)) return null;
            found[level.ToString(CultureInfo.InvariantCulture)] = dice;
        }

        return found;
    }

    private const string Dice = @"\d*d\d+(?:\s*[+-]\s*\d+(?!\s*d\d|\d))?";

    [GeneratedRegex(@"\((?<name>[^:()]+):\s*(?<dice>" + Dice + @")\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Bracket();

    [GeneratedRegex(@"(?<![\p{L}\d])(?<dice>" + Dice + @")(?:\s+(?!plus\b)(?<type>\p{L}+))?", RegexOptions.IgnoreCase)]
    private static partial Regex Part();
}
