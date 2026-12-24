using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>Damage that a hit or a failed save leaves on its target (an entry's <c>use.lasting</c>, a Strike's "plus 1d6 persistent fire"): not part of the damage roll, but put on with
/// it, as the system's condition that deals damage at the end of each turn (<see cref="ConditionEffectDefinition.Damage"/>).</summary>
/// <param name="Dice">Dice or a plain number, rolled anew each turn.</param>
/// <param name="Type">The damage type, or null.</param>
/// <param name="On">What part of it each outcome gives (<c>{ criticalFailure: 1 }</c>), where the entry's text says something else than the usual; null or an outcome left out: the usual.</param>
public sealed record LastingDamage(string Dice, string? Type, Dictionary<string, double>? On = null)
{
    /// <summary>The words <see cref="On"/> knows an attack's results by; a save's are the system's own outcomes.</summary>
    public const string Hit = "hit", CriticalHit = "criticalHit";

    private static readonly Regex Written = new(@"^(?:(?<count>\d+)d(?<sides>\d+))?(?<flat>[+-]?\d+)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Printed = new(@"(?<dice>\d+(?:d\d+)?(?:\s*[+-]\s*\d+)?)\s+persistent\s+(?<type>\p{L}+)", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The condition of the system that deals such damage; null for a system with none.</summary>
    public static string? ConditionOf(SystemDefinition? system) => system?.ConditionEffects.FirstOrDefault(c => c.Value.Damage != null).Key;

    /// <summary>The damage a stat block's line prints as persistent; null when it prints none.</summary>
    public static LastingDamage? InText(string? text) =>
        text != null && Printed.Match(text) is { Success: true } found ? new LastingDamage(found.Groups["dice"].Value.Replace(" ", string.Empty), found.Groups["type"].Value.ToLowerInvariant()) : null;

    /// <summary>The part of it a target takes for a save's outcome: none when it passed, and what the system says of that outcome's damage when it failed (double on a critical failure).</summary>
    public double PartOfSave(SystemDefinition? system, string outcome, bool passed) =>
        On?.TryGetValue(outcome, out var part) == true ? part : passed ? 0 : system?.Dice.SaveDamage.GetValueOrDefault(outcome, 1) ?? 1;

    /// <summary>The part of it a hit gives, unless <see cref="On"/> says otherwise: all, and twice as much for a critical one, as its damage.</summary>
    public double PartOfHit(SystemDefinition? system, bool critical) =>
        On?.TryGetValue(critical ? CriticalHit : Hit, out var part) == true ? part : critical ? system?.Dice.CriticalDamage ?? 1 : 1;

    /// <summary>The dice of so many times it (<c>1d6</c> twice is <c>2d6</c>); null for none of it.</summary>
    public string? Times(double part)
    {
        var times = (int)Math.Floor(part);
        if (times <= 0 || Written.Match(Dice) is not { Success: true } parts) return null;
        if (times == 1) return Dice;
        var flat = parts.Groups["flat"].Success ? int.Parse(parts.Groups["flat"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) * times : 0;
        return parts.Groups["count"].Success
            ? SheetRuleEngine.WithBonus($"{int.Parse(parts.Groups["count"].Value, CultureInfo.InvariantCulture) * times}d{parts.Groups["sides"].Value}", flat)
            : flat.ToString(CultureInfo.InvariantCulture);
    }
}
