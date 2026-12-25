using System.Text.RegularExpressions;

namespace Codex.ContentImport.Degrees;

/// <summary>The rows of <c>Data/degrees-spell-rolls.yaml</c>: the <c>use</c> map of a spell whose text <see cref="SpellRolls"/> reads no single amount from. A row is written by hand, so each die and each damage type
/// in it has to stand in the spell's own text, else the run fails: a wrong number never reaches a sheet.</summary>
public static class SpellRollRows
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private static readonly Regex Row = new(@"^(?<id>[a-z][a-z-]*): (?<use>\{ .+ \})(?: #.*)?\r?$", Options | RegexOptions.Multiline);
    private static readonly Regex Dice = new(@"(?<count>\d+)d(?<sides>\d+)", Options);
    private static readonly Regex Type = new(@"\[(?<type>[a-z]+)\]|damageType: (?<type>[a-z]+)", Options);

    private static readonly Dictionary<string, string> Rows =
        Row.Matches(BooksConfig.EmbeddedYaml("degrees-spell-rolls.yaml")).ToDictionary(m => m.Groups["id"].Value, m => m.Groups["use"].Value, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Ids => Rows.Keys;

    /// <summary>The spell's <c>use</c> map as YAML, or null when no row names it.</summary>
    public static string? Of(string id, string description) => Rows.TryGetValue(id, out var use) ? Checked(id, use, description) : null;

    public static string Checked(string id, string use, string description)
    {
        // "One additional die of the normal size": a step of a single die may be printed only as its size.
        var die = Dice.Matches(use).FirstOrDefault(m => !Regex.IsMatch(description, $@"(?<!\d){m.Value}(?!\d)") && !(m.Groups["count"].Value == "1" && Regex.IsMatch(description, $@"\dd{m.Groups["sides"].Value}(?!\d)")));
        if (die != null) throw new DegreesException($"degrees-spell-rolls.yaml, {id}: the spell's text prints no {die.Value}.");
        var type = Type.Matches(use).Select(m => m.Groups["type"].Value).FirstOrDefault(t => !description.Contains(t, StringComparison.Ordinal));
        if (type != null) throw new DegreesException($"degrees-spell-rolls.yaml, {id}: the spell's text names no {type} damage.");
        return use;
    }
}
