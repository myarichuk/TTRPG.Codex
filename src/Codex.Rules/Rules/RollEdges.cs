using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>Which way a roll of two dice leans: the higher or the lower one counts (docs/ROLL_ADVANTAGE_DESIGN.md).</summary>
public enum RollEdge { Advantage, Disadvantage }

/// <summary>An always-on advantage or disadvantage a feature or a condition gives the rolls that read <see cref="Target"/>.</summary>
public sealed record RollEdgeSource(string Source, RollEdge Edge, string Target);

/// <summary>What the roller chose for a check roll. <see cref="Normal"/> leaves it to the sheet; <see cref="Advantage"/> and <see cref="Disadvantage"/> count
/// beside what the sheet gives; <see cref="Plain"/> rolls one die whatever the sheet says (the frightening creature is out of sight).</summary>
public enum RollMode { Normal, Advantage, Disadvantage, Plain }

/// <summary>Advantage and disadvantage as a modifier's amount: the two words, how several come together, and the dice they make of a roll.</summary>
public static partial class RollEdges
{
    public const string AdvantageWord = "advantage";
    public const string DisadvantageWord = "disadvantage";

    /// <summary>What the AI is told about the two words, in a feature's guide and a condition's.</summary>
    internal const string Guide = "On an attack, a saving throw, a check or initiative (never damage) an \"amount\" may also be the word \"advantage\" or \"disadvantage\": the creature's own roll is made with two dice. " +
                                  "It cannot say that others have it on rolls against the creature; leave that in the text.";

    /// <summary>One die at the start of an expression, alone or with something added: the <c>1d20</c> of <c>1d20+5</c>, never the <c>2d6</c> of <c>2d6+3</c>.</summary>
    [GeneratedRegex(@"^\s*1?[dD](?<faces>\d+)(?=\s*(?:[+-]|$))")]
    private static partial Regex LeadingDie();

    /// <summary>The edge an amount names (<c>advantage</c>, <c>disadvantage</c>, in any case); null for a number, dice or a formula.</summary>
    public static RollEdge? Parse(string? amount) => amount?.Trim().ToLowerInvariant() switch
    {
        AdvantageWord => RollEdge.Advantage,
        DisadvantageWord => RollEdge.Disadvantage,
        _ => null
    };

    public static string Word(RollEdge edge) => edge == RollEdge.Advantage ? AdvantageWord : DisadvantageWord;

    /// <summary>What several come to: any advantage with any disadvantage is a normal roll (null), however many there are of each, and two of one kind are still one.</summary>
    public static RollEdge? Net(IEnumerable<RollEdge> edges)
    {
        var distinct = edges.Distinct().ToList();
        return distinct.Count == 1 ? distinct[0] : null;
    }

    /// <summary><see cref="Net(IEnumerable{RollEdge})"/> of what the sheet gives and what the roller chose: their own advantage or disadvantage counts as one more,
    /// and <see cref="RollMode.Plain"/> is one die whatever the sheet gives.</summary>
    public static RollEdge? Net(RollMode mode, IEnumerable<RollEdge> edges) => mode switch
    {
        RollMode.Plain => null,
        RollMode.Advantage => Net(edges.Append(RollEdge.Advantage)),
        RollMode.Disadvantage => Net(edges.Append(RollEdge.Disadvantage)),
        _ => Net(edges)
    };

    /// <summary><paramref name="expression"/> with its leading die rolled twice: <c>1d20+5</c> is <c>adv+5</c>, <c>1d12</c> is <c>2d12kh1</c>. Unchanged with no
    /// edge, or when the roll does not start with one die.</summary>
    public static string Apply(string expression, RollEdge? edge)
    {
        if (edge is not { } way || LeadingDie().Match(expression) is not { Success: true } die) return expression;
        var faces = die.Groups["faces"].Value;
        var high = way == RollEdge.Advantage;
        return (faces == "20" ? high ? "adv" : "dis" : $"2d{faces}{(high ? "kh1" : "kl1")}") + expression[die.Length..];
    }

    /// <summary>Whether the system's checks roll one die, which advantage can roll twice; a pool of dice has no advantage.</summary>
    public static bool Fits(SystemDefinition? system) => system != null && LeadingDie().IsMatch(system.Dice.Check ?? string.Empty);

    /// <summary>Whether <paramref name="target"/> is a roll an edge can be on: an attack, a save or a check, or the derived value the system adds to initiative.
    /// Damage is not: its dice are not a check die.</summary>
    public static bool Reaches(SystemDefinition system, string target)
    {
        if (!Fits(system)) return false;
        if (target.Length > 0 && (target == system.Dice.InitiativeBonus || target == system.Dice.InitiativeExtra)) return true;
        return RollSiteTargets.IsRollTarget(system, target) && target != RollSiteTargets.Damage && !target.StartsWith(RollSiteTargets.Damage + ".", StringComparison.Ordinal);
    }

    /// <summary>Why a roll leans, for its label: <c>disadvantage: Poisoned, Prone</c>, both sides (advantage first) when they cancel. Empty with none.</summary>
    /// <param name="word">Says the two words in the reader's language; null: as written in the data.</param>
    public static string Why(IEnumerable<(string Source, RollEdge Edge)> edges, Func<RollEdge, string>? word = null) =>
        string.Join("; ", edges.GroupBy(e => e.Edge).OrderBy(g => g.Key).Select(g => string.Create(CultureInfo.InvariantCulture,
            $"{(word ?? Word)(g.Key)}: {string.Join(", ", g.Select(e => e.Source).Distinct(StringComparer.Ordinal))}")));
}
