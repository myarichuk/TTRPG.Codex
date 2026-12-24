using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>What a weapon's own traits do to the damage of a critical hit: <see cref="ReplaceSides"/> swaps the weapon's die (a fatal d10 turns the d6 into a d10),
/// <see cref="Extra"/> are the dice rolled once beside the doubled damage (<c>1d10</c>).</summary>
public sealed record CriticalDice(int? ReplaceSides, string? Extra)
{
    public static readonly CriticalDice None = new(null, null);
}

/// <summary>The damage of a critical hit, as the system's <c>dice:</c> block says: the whole damage times <see cref="DiceConventions.CriticalDamage"/>, or the dice alone
/// times <see cref="DiceConventions.CriticalDice"/>, and what the weapon's traits add (<see cref="DiceConventions.TraitDice"/>).</summary>
public static partial class CriticalDamage
{
    /// <summary>Whether the system says what a critical hit does to damage, so a damage roll can be made as one.</summary>
    public static bool Offers(SystemDefinition? system) => system?.Dice is { CriticalDamage: not null } or { CriticalDice: not null };

    /// <summary>What the traits of a weapon or a stat block's attack add. A trait's die is read from the trait itself (<c>deadly-d10</c>, <c>deadly-2d10</c>, <c>fatal d8</c>) or,
    /// when the traits hold the bare word, from the text (<c>deadly d10</c>).</summary>
    /// <param name="weaponDice">How many dice the weapon rolls, for a trait that grows with them; null for a stat block, which prints the number.</param>
    public static CriticalDice Of(SystemDefinition system, IEnumerable<string> traits, string? text, int? weaponDice = null)
    {
        int? sides = null;
        var extra = new List<string>();
        var list = traits.ToList();
        foreach (var rule in system.Dice.TraitDice.Where(r => r.Critical != null))
        {
            if (Read(list, text, rule.Trait) is not { } die) continue;
            if (rule.Critical == TraitDieRule.Replace) sides = die.Sides;
            var count = die.Count ?? (rule.GrowsWithDice && weaponDice is { } dice ? Math.Max(1, dice - 1) : 1);
            extra.Add(string.Create(CultureInfo.InvariantCulture, $"{count}d{die.Sides}"));
        }

        return sides == null && extra.Count == 0 ? CriticalDice.None : new CriticalDice(sides, extra.Count == 0 ? null : string.Join("+", extra));
    }

    /// <summary>The die a trait names, and how many when it says so; null when the weapon does not have the trait or names no die for it.</summary>
    public static (int? Count, int Sides)? Read(IEnumerable<string> traits, string? text, string trait)
    {
        foreach (var held in traits.Where(t => t.StartsWith(trait, StringComparison.OrdinalIgnoreCase)))
        {
            if (held.Length == trait.Length) return Die(text, trait);
            if (Die(held, trait) is { } own) return own;
        }

        return null;
    }

    private static (int? Count, int Sides)? Die(string? text, string trait) =>
        text != null && Regex.Match(text, $@"(?<![\p{{L}}-]){Regex.Escape(trait)}[\s-]+(?<count>[0-9]*)d(?<sides>[0-9]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } match
            ? (match.Groups["count"].Value is { Length: > 0 } count ? int.Parse(count, CultureInfo.InvariantCulture) : null, int.Parse(match.Groups["sides"].Value, CultureInfo.InvariantCulture))
            : null;

    /// <summary><paramref name="expression"/> as a critical hit rolls it. Every bonus is already in it: what adds to the damage is doubled with it, and only the weapon's own extra dice are not.</summary>
    public static string Of(SystemDefinition system, string expression, CriticalDice? weapon = null)
    {
        if (weapon?.ReplaceSides is { } sides) expression = AnyDie().Replace(expression, m => m.Groups["count"].Value + "d" + sides.ToString(CultureInfo.InvariantCulture), 1);
        if (system.Dice.CriticalDamage is { } factor) expression = string.Create(CultureInfo.InvariantCulture, $"{factor}*({expression})");
        else if (system.Dice.CriticalDice is { } times) expression = AnyDie().Replace(expression, m => Times(m, times));
        return weapon?.Extra is { } extra ? $"{expression}+{extra}" : expression;
    }

    private static string Times(Match die, int times)
    {
        var count = die.Groups["count"].Value is { Length: > 0 } written ? int.Parse(written, CultureInfo.InvariantCulture) : 1;
        return string.Create(CultureInfo.InvariantCulture, $"{count * times}d{die.Groups["sides"].Value}");
    }

    [GeneratedRegex(@"(?<![a-zA-Z0-9])(?<count>[0-9]*)d(?<sides>[0-9]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AnyDie();
}
