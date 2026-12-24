using System.Globalization;
using System.Text.RegularExpressions;

namespace Codex.Plugin.Abstractions.Dice;

/// <summary>One group of dice in an expression: <c>4d6kh3</c>, or <c>-1d4</c> (a penalty die, <see cref="Sign"/> -1).
/// <see cref="Explodes"/> (<c>3d6!</c>): a die showing its highest face adds another. <see cref="SuccessAt"/> (<c>5d10&gt;=8</c>):
/// the term counts the dice at or over that face instead of adding them.</summary>
public sealed record DiceTerm(int Sign, int Count, int Sides, char? KeepMode, int KeepCount)
{
    public bool Explodes { get; init; }
    public int? SuccessAt { get; init; }

    /// <summary>The least each die counts for (<c>2d6min3</c>: a 1 or a 2 is a 3); null when a die counts what it shows.</summary>
    public int? Least { get; init; }

    /// <summary>How many times the term counts: more than once inside a group a number multiplies (<c>2*(1d8+4)</c>). The dice are rolled once.</summary>
    public int Times { get; init; } = 1;

    /// <summary>What kind of damage the dice are (<c>1d4[sonic]</c>); null when the expression does not say.</summary>
    public string? Label { get; init; }

    /// <summary>How many of <see cref="Count"/> rolled dice are kept: all of them unless
    /// <see cref="KeepMode"/> narrows it (e.g. <c>4d6kh3</c> keeps 3 of 4).</summary>
    public int EffectiveKeepCount => KeepMode is null ? Count : Math.Min(KeepCount, Count);

    /// <summary>A single d20 that counts (<c>1d20</c>, <c>adv</c>, <c>dis</c>, <c>2d20kh1</c>): the die a natural 20 or 1 is read from.</summary>
    public bool IsCheckDie => Sides == 20 && EffectiveKeepCount == 1 && Sign > 0 && Times == 1 && !Explodes && SuccessAt == null;
}

/// <summary>The parsed, unrolled shape of a dice expression - separated from <see cref="StandardDiceRoller"/>
/// so the grammar can be unit-tested without needing to seed randomness. <see cref="Dice"/> holds every dice term in order,
/// <see cref="Modifier"/> the plain numbers summed; the single-term properties read the first dice term.</summary>
public sealed record ParsedDiceExpression(IReadOnlyList<DiceTerm> Dice, int Modifier)
{
    /// <summary>The part of <see cref="Modifier"/> that is of a named kind (<c>+3[fire]</c>), by the kind.</summary>
    public IReadOnlyList<(string Label, int Amount)> LabeledNumbers { get; init; } = Array.Empty<(string, int)>();

    public int Count => Dice[0].Count;
    public int Sides => Dice[0].Sides;
    public char? KeepMode => Dice[0].KeepMode;
    public int KeepCount => Dice[0].KeepCount;
    public int EffectiveKeepCount => Dice[0].EffectiveKeepCount;

    /// <summary>The one term a natural 20 or 1 is read from, or null when there is none or more than one (<c>1d20+1d20</c>
    /// says nothing about which die is the check).</summary>
    public DiceTerm? CheckDie => Dice.Count(t => t.IsCheckDie) == 1 ? Dice.First(t => t.IsCheckDie) : null;
}

/// <summary>
/// Parses the dice expression grammar the plan calls for (3.6): terms joined by <c>+</c> and <c>-</c>, each dice
/// (<c>2d6</c>, <c>4d6kh3</c> keep-highest-3, <c>klN</c> keep-lowest-N, and <c>adv</c>/<c>dis</c> for "roll 2d20, keep the
/// highest/lowest") or a number. <c>1d8+1d6</c> (sneak attack), <c>2d6+3+2</c> and <c>1d20+5-1d4</c> all parse (R8).
/// A dice term may explode (<c>3d6!</c>: each die showing its highest face adds another, which may explode in turn) and may
/// count successes (<c>5d10&gt;=8</c>: the term is the number of dice at 8 or over). A roll that counts successes counts
/// them in every dice term; mixing counted and added dice says nothing a player can read. A group in brackets may be multiplied by a whole
/// number (<c>2*(1d8+4)+1d10</c>, a critical hit that doubles the damage and adds a die): its dice are rolled once and count that many times.
/// A die may count for no less than a number (<c>2d6min3</c>). A term may say what kind of damage it is, in square brackets (<c>1d12[electricity]+1d4[sonic]</c>); the total is the same, and the roll says how much of it is of each kind.
/// </summary>
public static class DiceExpressionParser
{
    private static readonly Regex Term = new(
        @"\G\s*(?<sign>[+-])?\s*(?:(?<prefix>adv|dis)(?![a-z0-9])|(?<count>\d+)?d(?<sides>\d+)(?<explode>!)?(?:k(?<keepMode>h|l)(?<keepCount>\d+))?(?:min(?<least>\d+))?(?:\s*>=\s*(?<success>\d+))?|(?<number>\d+)(?![d\d]))(?:\s*\[(?<label>[^\[\]()]+)\])?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Group = new(@"\G\s*(?<sign>[+-])?\s*(?<times>\d+)\s*\*\s*\((?<inner>[^()]*)\)", RegexOptions.Compiled);

    private const int MaxTimes = 10;
    private const int MaxDice = 100;
    private const int MaxSides = 1000;
    private const int MaxModifier = 10_000;
    private const int MaxTerms = 20;

    // Too many digits for an int is the same kind of mistake as too many dice: callers catch FormatException only (D8).
    private static int Number(string digits, string expression) =>
        int.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"The number '{digits}' is too large in '{expression}'.");

    public static ParsedDiceExpression Parse(string expression)
    {
        expression ??= string.Empty;
        var dice = new List<DiceTerm>();
        var modifier = 0L;
        var labeled = new List<(string Label, int Amount)>();
        var terms = 0;
        var at = 0;
        while (at < expression.Length && expression[at..].Trim().Length > 0)
        {
            if (Group.Match(expression, at) is { Success: true } group && (terms == 0 || group.Groups["sign"].Success))
            {
                var times = Number(group.Groups["times"].Value, expression);
                if (times is < 1 or > MaxTimes) throw new FormatException($"A group can be multiplied by 1 to {MaxTimes} in '{expression}'.");
                // The group is an expression of its own (it needs dice, and holds no group), counted that many times.
                var inner = Parse(group.Groups["inner"].Value);
                if (inner.Dice.Any(t => t.SuccessAt != null)) throw new FormatException($"Counted successes cannot be multiplied in '{expression}'.");
                var way = group.Groups["sign"].Value == "-" ? -1 : 1;
                dice.AddRange(inner.Dice.Select(t => t with { Sign = t.Sign * way, Times = times }));
                modifier += (long)way * times * inner.Modifier;
                labeled.AddRange(inner.LabeledNumbers.Select(n => (n.Label, n.Amount * way * times)));
                if (++terms > MaxTerms) throw new FormatException($"Too many terms in '{expression}'.");
                at += group.Length;
                continue;
            }

            var match = Term.Match(expression, at);
            if (!match.Success || match.Length == 0 || (terms > 0 && !match.Groups["sign"].Success))
            {
                throw new FormatException($"Unrecognized dice expression '{expression}'.");
            }

            if (++terms > MaxTerms)
            {
                throw new FormatException($"Too many terms in '{expression}'.");
            }

            var sign = match.Groups["sign"].Value == "-" ? -1 : 1;
            if (match.Groups["number"].Success)
            {
                var number = Number(match.Groups["number"].Value, expression);
                modifier += sign * (long)number;
                if (match.Groups["label"].Success && number <= MaxModifier) labeled.Add((match.Groups["label"].Value.Trim(), sign * number));
            }
            else
            {
                dice.Add(DiceOf(match, sign, expression));
            }

            at += match.Length;
        }

        if (dice.Count == 0)
        {
            throw new FormatException($"Unrecognized dice expression '{expression}'.");
        }

        if (dice.Any(t => t.SuccessAt != null) && dice.Any(t => t.SuccessAt == null))
        {
            throw new FormatException($"Either every dice term counts successes or none does in '{expression}'.");
        }

        if (dice.Sum(t => t.Count) > MaxDice)
        {
            throw new FormatException($"Dice count must be between 1 and {MaxDice} in '{expression}'.");
        }

        if (Math.Abs(modifier) > MaxModifier)
        {
            throw new FormatException($"The modifier must be between -{MaxModifier} and {MaxModifier} in '{expression}'.");
        }

        return new ParsedDiceExpression(dice, (int)modifier) { LabeledNumbers = labeled };
    }

    private static readonly Regex Labels = new(@"\s*\[(?<label>[^\[\]()]+)\]", RegexOptions.Compiled);

    /// <summary>The expression as a reader sees it, each kind of damage in their words (<c>1d12 electricity + 1d4 sonic</c>), or without the kinds when <paramref name="word"/> is null.
    /// One that names no kind is left as it is.</summary>
    public static string Say(string expression, Func<string, string>? word) =>
        !expression.Contains('[', StringComparison.Ordinal) ? expression
        : word == null ? Labels.Replace(expression, string.Empty)
        : Labels.Replace(expression, m => " " + word(m.Groups["label"].Value.Trim())).TrimStart().Replace("+", " + ", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal).Trim();

    private static DiceTerm DiceOf(Match match, int sign, string expression)
    {
        if (match.Groups["prefix"].Success)
        {
            return new DiceTerm(sign, 2, 20, match.Groups["prefix"].Value.Equals("adv", StringComparison.OrdinalIgnoreCase) ? 'h' : 'l', 1);
        }

        var count = match.Groups["count"].Success ? Number(match.Groups["count"].Value, expression) : 1;
        var sides = Number(match.Groups["sides"].Value, expression);
        char? keepMode = match.Groups["keepMode"].Success ? char.ToLowerInvariant(match.Groups["keepMode"].Value[0]) : null;
        var keepCount = keepMode != null ? Number(match.Groups["keepCount"].Value, expression) : 0;

        if (count is <= 0 or > MaxDice)
        {
            throw new FormatException($"Dice count must be between 1 and {MaxDice} in '{expression}'.");
        }

        if (sides is <= 1 or > MaxSides)
        {
            throw new FormatException($"Die sides must be between 2 and {MaxSides} in '{expression}'.");
        }

        if (keepMode != null && keepCount <= 0)
        {
            throw new FormatException($"Keep count must be positive in '{expression}'.");
        }

        int? successAt = match.Groups["success"].Success ? Number(match.Groups["success"].Value, expression) : null;
        if (successAt is { } at && (at < 1 || at > sides))
        {
            throw new FormatException($"A success needs a face the die has in '{expression}'.");
        }

        int? least = match.Groups["least"].Success ? Number(match.Groups["least"].Value, expression) : null;
        if (least is { } floor && (floor < 1 || floor > sides))
        {
            throw new FormatException($"The least a die counts for needs to be a face it has in '{expression}'.");
        }

        return new DiceTerm(sign, count, sides, keepMode, keepCount) { Least = least, Explodes = match.Groups["explode"].Success, SuccessAt = successAt, Label = match.Groups["label"].Success ? match.Groups["label"].Value.Trim() : null };
    }
}
