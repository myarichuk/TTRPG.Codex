using System.Globalization;
using System.Text.RegularExpressions;

namespace Codex.Rules.Systems;

public enum PrintedRollKind { Attack, Damage, Recharge }

/// <summary>A roll a creature's action asks for. <paramref name="Bonus"/> is an attack's; <paramref name="Dice"/> is a damage's or a recharge's;
/// <paramref name="Detail"/> is the damage type in lower case (null for healing and other dice), or the faces a recharge needs ("5–6").</summary>
public sealed record PrintedRoll(PrintedRollKind Kind, int? Bonus = null, string? Dice = null, string? Detail = null);

/// <summary>
/// Reads the rolls of an action off its own text, the way 5e stat blocks print them ("Melee Attack Roll: +16", "+7 to hit", "18 (2d8 + 9) Slashing damage",
/// "Acid Breath (Recharge 5–6)"). The text is the only copy, so an action the GM edits or writes rolls what it says.
/// </summary>
public static partial class PrintedRolls
{
    public static IReadOnlyList<PrintedRoll> Read(string? name, string? description)
    {
        var rolls = new List<PrintedRoll>();
        var text = description ?? string.Empty;
        foreach (Match match in Attack().Matches(text))
        {
            rolls.Add(new PrintedRoll(PrintedRollKind.Attack, int.Parse(Plain(match.Groups["n"].Value), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)));
        }

        foreach (Match match in Damage().Matches(text))
        {
            rolls.Add(new PrintedRoll(PrintedRollKind.Damage, Dice: Plain(match.Groups["dice"].Value), Detail: match.Groups["type"] is { Success: true } type ? type.Value.ToLowerInvariant() : null));
        }

        if (Recharge().Match(name ?? string.Empty) is { Success: true } recharge)
        {
            rolls.Add(new PrintedRoll(PrintedRollKind.Recharge, Dice: "1d6", Detail: recharge.Groups["faces"].Value));
        }

        // "or 14 (3d6) Fire damage" twice in one text is one button.
        return rolls.Distinct().ToList();
    }

    /// <summary>The action's name without what is printed after it in brackets: "Acid Breath (Recharge 5–6)" is "Acid Breath".</summary>
    public static string ShortName(string name) => Bracket().Replace(name, string.Empty).Trim();

    // Books print a minus sign or a dash where the dice roller reads a hyphen.
    private static string Plain(string text) => text.Replace(" ", string.Empty).Replace('−', '-').Replace('–', '-').ToLowerInvariant();

    [GeneratedRegex(@"Attack Roll:\W*?(?<n>[+\-−–]\s?[0-9]+)|(?<n>[+\-−–]\s?[0-9]+) to hit", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Attack();

    [GeneratedRegex(@"[0-9]+ \((?<dice>[0-9]+d[0-9]+(?:\s*[+\-−–]\s*[0-9]+)?)\)(?:\s+(?<type>\p{L}+)(?=\s+damage))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Damage();

    [GeneratedRegex(@"\(Recharge (?<faces>[1-6](?:\s?[\-–]\s?6)?)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Recharge();

    [GeneratedRegex(@"\s*\([^()]*\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Bracket();
}
