using System.Globalization;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>What the GM has typed about one outcome of a challenge: damage, a condition, and how the condition ends.</summary>
public sealed class HarmDraft
{
    public string Dice { get; set; } = string.Empty;
    public string DamageType { get; set; } = string.Empty;
    public string Condition { get; set; } = string.Empty;
    public string Rounds { get; set; } = string.Empty;
    public string Escape { get; set; } = string.Empty;
    public string EscapeDc { get; set; } = ChallengeDraft.UsualDc;
    public bool DiceInvalid { get; private set; }
    public bool EscapeInvalid { get; private set; }

    /// <summary>Whether the condition has a level of its own, and so neither rounds nor a check to get out of it.</summary>
    public bool Valued(SystemDefinition system) => Condition.Trim().Length > 0 && ConditionLines.ValuedNamed(system, null, ConditionLines.Canonical(system, Condition)) != null;

    public static HarmDraft From(SystemDefinition system, ChallengeHarm? harm) => harm == null ? new HarmDraft() : new HarmDraft
    {
        Dice = harm.Damage?.Dice ?? string.Empty,
        DamageType = harm.Damage?.Type ?? string.Empty,
        Condition = harm.Condition == null ? string.Empty : system.DisplayCondition(harm.Condition),
        Rounds = harm.Rounds > 0 ? harm.Rounds.ToString(CultureInfo.InvariantCulture) : string.Empty,
        Escape = harm.Escape == null ? string.Empty : $"{harm.Escape.Kind}:{harm.Escape.Check}",
        EscapeDc = harm.Escape?.Dc.ToString(CultureInfo.InvariantCulture) ?? ChallengeDraft.UsualDc
    };

    /// <summary>The outcome as the table takes it, or null when something typed cannot be read (which is marked).</summary>
    public ChallengeHarm? Read(SystemDefinition system)
    {
        var damage = EffectDamage.Clean(new EffectDamage(Dice, DamageType));
        var condition = ConditionLines.Canonical(system, Condition);
        var lasts = condition.Length > 0 && !Valued(system);
        var check = lasts ? CheckWords.Parse(Escape) : null;
        var dc = ChallengeDraft.Number(EscapeDc);
        DiceInvalid = Dice.Trim().Length > 0 && damage == null;
        EscapeInvalid = check != null && dc == null;
        if (DiceInvalid || EscapeInvalid) return null;
        return new ChallengeHarm(damage, condition.Length == 0 ? null : condition, lasts ? ChallengeDraft.Number(Rounds) ?? 0 : 0,
            check == null ? null : new EffectEscape(check.Kind.ToString(), check.Key, dc!.Value));
    }
}

/// <summary>One roll of the action as the GM types it.</summary>
public sealed class RollDraft
{
    public string Check { get; set; } = string.Empty;
    public bool Opposed { get; set; }
    public string Dc { get; set; } = ChallengeDraft.UsualDc;
    public string TargetCheck { get; set; } = string.Empty;
    public bool DcInvalid { get; private set; }

    public static RollDraft From(ChallengeRoll roll) => new()
    {
        Check = CheckWords.ValueOf(roll.Check.Kind, roll.Check.Key),
        Opposed = roll.Against != null,
        Dc = roll.Dc?.ToString(CultureInfo.InvariantCulture) ?? ChallengeDraft.UsualDc,
        TargetCheck = roll.Against == null ? string.Empty : CheckWords.ValueOf(roll.Against.Kind, roll.Against.Key)
    };

    /// <summary>The roll as the table takes it, or null when its number cannot be read (which is marked).</summary>
    public ChallengeRoll? Read()
    {
        var dc = ChallengeDraft.Number(Dc);
        DcInvalid = !Opposed && dc == null;
        if (DcInvalid || CheckWords.Parse(Check) is not { } check) return null;
        return Opposed ? new ChallengeRoll(check, null, CheckWords.Parse(TargetCheck) ?? check) : new ChallengeRoll(check, dc);
    }
}

/// <summary>The challenge as the GM types it. <see cref="Read"/> turns it into a plan, or marks what is missing.</summary>
public sealed class ChallengeDraft
{
    /// <summary>A middling number, which the GM changes when the move is easier or harder.</summary>
    public const string UsualDc = "15";

    public string Name { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;

    /// <summary>Made in this order; there is always at least one.</summary>
    public List<RollDraft> Rolls { get; } = new();
    public HashSet<string> Targets { get; } = new(StringComparer.Ordinal);
    public HarmDraft Works { get; private init; } = new();
    public HarmDraft Fails { get; private init; } = new();

    /// <summary>What an outcome of the system's own does (a critical success), by its key; left empty, the usual.</summary>
    public Dictionary<string, HarmDraft> Degrees { get; } = new(StringComparer.Ordinal);
    public bool TargetsInvalid { get; private set; }

    private bool _nameNeeded;

    /// <summary>It was to be kept without a name, and still has none.</summary>
    public bool NameInvalid => _nameNeeded && Name.Trim().Length == 0;

    /// <summary>The player asked to roll is not told the number to reach.</summary>
    public bool HiddenDc { get; set; }

    /// <summary>The form as it opens: with what was prepared, or with one roll of the usual kind. Who tries it and who it hits is never part of what was prepared.</summary>
    public static ChallengeDraft From(SystemDefinition system, ChallengePlan? prepared)
    {
        var draft = new ChallengeDraft { Name = prepared?.Name ?? string.Empty, HiddenDc = prepared?.HiddenDc ?? false, Works = HarmDraft.From(system, prepared?.OnSuccess), Fails = HarmDraft.From(system, prepared?.OnFailure) };
        draft.Rolls.AddRange(prepared?.Rolls.Select(RollDraft.From) ?? new[] { new RollDraft { Check = CheckWords.Usual(system) } });
        foreach (var outcome in ActorChecks.OtherOutcomes(system)) draft.Degrees[outcome.Key] = HarmDraft.From(system, prepared?.Degrees?.GetValueOrDefault(outcome.Key));
        return draft;
    }

    public static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 1000 ? n : null;

    /// <summary>With <paramref name="preparing"/> it is kept for later: it needs a name to be found by, and nobody is in it yet.</summary>
    public ChallengePlan? Read(SystemDefinition system, string fallbackName, bool preparing = false)
    {
        var rolls = Rolls.Select(r => r.Read()).ToList();
        var targets = Targets.Where(id => id != ActorId).ToList();
        _nameNeeded = preparing;
        TargetsInvalid = !preparing && Rolls.Any(r => r.Opposed) && targets.Count == 0;
        var works = Works.Read(system);
        var fails = Fails.Read(system);
        var degrees = Degrees.ToDictionary(d => d.Key, d => d.Value.Read(system), StringComparer.Ordinal);
        if (degrees.ContainsValue(null) || NameInvalid || TargetsInvalid || works == null || fails == null || rolls.Contains(null)) return null;
        return new ChallengePlan(Name.Trim().Length == 0 ? fallbackName : Name, ActorId, rolls.OfType<ChallengeRoll>().ToList(), targets, works, fails.IsNothing ? null : fails,
            degrees.Values.All(d => d!.IsNothing) ? null : degrees.Where(d => !d.Value!.IsNothing).ToDictionary(d => d.Key, d => d.Value!, StringComparer.Ordinal)) { HiddenDc = HiddenDc };
    }
}

/// <summary>A check as a page names it, in the reader's language, and as a select's value holds it.</summary>
public static class CheckWords
{
    /// <summary>The system rolls checks of skills, so the GM can ask for one. Without them (a dice pool of actions, a bare sheet) there is nothing to challenge with.</summary>
    public static bool Offered(SystemDefinition? system) => system?.SheetRules?.Skills is { List.Count: > 0 };

    public static string ValueOf(CheckKind kind, string key) => $"{kind}:{key}";

    public static CheckChoice? Parse(string? value) =>
        value?.Split(':', 2) is [var kind, { Length: > 0 } key] && Enum.TryParse<CheckKind>(kind, out var parsed) ? new CheckChoice(parsed, key) : null;

    /// <summary>What someone is most often asked for when a move is all muscle, else the system's first skill.</summary>
    public static string Usual(SystemDefinition system) =>
        system.SheetRules?.Skills?.List is { Count: > 0 } skills ? ValueOf(CheckKind.Skill, (skills.FirstOrDefault(s => s.Key == "athletics") ?? skills[0]).Key) : string.Empty;

    public static string Name(Localizer L, SystemDefinition? system, CheckChoice check) => check.Kind switch
    {
        CheckKind.Skill => system?.SheetRules?.Skills?.List.FirstOrDefault(s => s.Key == check.Key)?.Label ?? check.Key,
        CheckKind.Save => system?.Attributes.FirstOrDefault(a => a.Key == check.Key) is { } saved ? SaveName(L, saved) : check.Key,
        _ => system?.Attributes.FirstOrDefault(a => a.Key == check.Key)?.Label ?? check.Key
    };

    /// <summary>What a challenge asks for, roll by roll.</summary>
    public static string Rolls(Localizer L, SystemDefinition? system, ChallengePlan plan) => string.Join(" · ", plan.Rolls.Select(r =>
        r.Dc is { } dc ? L["Combat.Challenge.Reach", Name(L, system, r.Check), dc] : L["Combat.Challenge.Contest", Name(L, system, r.Check)]));

    public static string SaveName(Localizer L, AttributeDefinition attribute) => attribute.Save != null ? attribute.SaveLabel : L["Actor.Skills.Save", attribute.Label];
}
