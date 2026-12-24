using System.Globalization;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>What the GM has typed about one outcome of an improvised action: damage, a condition, and how the condition ends.</summary>
public sealed class HarmDraft
{
    public string Dice { get; set; } = string.Empty;
    public string DamageType { get; set; } = string.Empty;
    public string Condition { get; set; } = string.Empty;
    public string Rounds { get; set; } = string.Empty;
    public string Escape { get; set; } = string.Empty;
    public string EscapeDc { get; set; } = ImproviseDraft.UsualDc;
    public bool DiceInvalid { get; private set; }
    public bool EscapeInvalid { get; private set; }

    /// <summary>Whether the condition has a level of its own, and so neither rounds nor a check to get out of it.</summary>
    public bool Valued(SystemDefinition system) => Condition.Trim().Length > 0 && ConditionLines.ValuedNamed(system, null, ConditionLines.Canonical(system, Condition)) != null;

    /// <summary>The outcome as the table takes it, or null when something typed cannot be read (which is marked).</summary>
    public ImprovisedHarm? Read(SystemDefinition system)
    {
        var damage = EffectDamage.Clean(new EffectDamage(Dice, DamageType));
        var condition = ConditionLines.Canonical(system, Condition);
        var lasts = condition.Length > 0 && !Valued(system);
        var check = lasts ? CheckWords.Parse(Escape) : null;
        var dc = ImproviseDraft.Number(EscapeDc);
        DiceInvalid = Dice.Trim().Length > 0 && damage == null;
        EscapeInvalid = check != null && dc == null;
        if (DiceInvalid || EscapeInvalid) return null;
        return new ImprovisedHarm(damage, condition.Length == 0 ? null : condition, lasts ? ImproviseDraft.Number(Rounds) ?? 0 : 0,
            check == null ? null : new EffectEscape(check.Kind.ToString(), check.Key, dc!.Value));
    }
}

/// <summary>The improvised action as the GM types it. <see cref="Read"/> turns it into a plan, or marks what is missing.</summary>
public sealed class ImproviseDraft
{
    /// <summary>A middling number, which the GM changes when the move is easier or harder.</summary>
    public const string UsualDc = "15";

    public string Name { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string Check { get; set; } = string.Empty;
    public bool Opposed { get; set; }
    public string Dc { get; set; } = UsualDc;
    public string TargetCheck { get; set; } = string.Empty;
    public HashSet<string> Targets { get; } = new(StringComparer.Ordinal);
    public HarmDraft Works { get; } = new();
    public HarmDraft Fails { get; } = new();
    public bool DcInvalid { get; private set; }
    public bool TargetsInvalid { get; private set; }

    public static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 1000 ? n : null;

    public Improvisation? Read(SystemDefinition system, string fallbackName)
    {
        var dc = Number(Dc);
        var targets = Targets.Where(id => id != ActorId).ToList();
        DcInvalid = !Opposed && dc == null;
        TargetsInvalid = Opposed && targets.Count == 0;
        var works = Works.Read(system);
        var fails = Fails.Read(system);
        if (DcInvalid || TargetsInvalid || works == null || fails == null || CheckWords.Parse(Check) is not { } check) return null;
        return new Improvisation(Name.Trim().Length == 0 ? fallbackName : Name, ActorId, check, Opposed ? null : dc, Opposed ? CheckWords.Parse(TargetCheck) ?? check : null, targets,
            works, fails.IsNothing ? null : fails);
    }
}

/// <summary>A check as a page names it, in the reader's language, and as a select's value holds it.</summary>
public static class CheckWords
{
    /// <summary>The system rolls checks of skills, so the GM can ask for one. Without them (a dice pool of actions, a bare sheet) there is nothing to improvise with.</summary>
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

    public static string SaveName(Localizer L, AttributeDefinition attribute) => attribute.Save != null ? attribute.SaveLabel : L["Actor.Skills.Save", attribute.Label];
}
