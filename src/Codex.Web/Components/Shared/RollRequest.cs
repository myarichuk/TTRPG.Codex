using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>An effect an action puts on the creature that took it (ActionsPanel): the effect's name, how many of the creature's own turn boundaries it lasts, and
/// which boundary counts. The table anchors it to the creature itself.</summary>
public sealed record EffectRequest(string Effect, int Rounds, EffectExpiry Expiry);

/// <summary>A d20 roll asked for from the sheet: what it is for and the bonus to add. <paramref name="Kind"/> and <paramref name="Key"/> say which
/// roll it is (a save or a check of an attribute, a skill's key, the sheet's own spell attack) so the host can add what features give that roll
/// (<see cref="RollBonusTray"/>); without them nothing is added. <paramref name="AddSiteNumber"/>: the bonus does not hold the always-on numbers of the roll's
/// targets (the sheet's spell attack), so the host adds them.</summary>
public sealed record RollRequest(string Label, int Bonus, RollKind? Kind = null, string? Key = null, bool AddSiteNumber = false, EventMessage? About = null);

/// <summary>A roll an action asks for (ActionsPanel): the check die with <see cref="CheckBonus"/> (an attack), or the dice of
/// <see cref="Expression"/> (damage, healing). <paramref name="Kind"/> and <paramref name="Action"/> say which roll of which action it is, so the host can
/// add what features give it. <paramref name="CheckBonus"/> already carries the multiple attack penalty of <paramref name="AttackNumber"/>; <paramref name="Dc"/> is
/// the number the attack is against (armor class), when the roller gave one, so the roll can say its degree. <paramref name="CriticalEffect"/> is what the weapon does on a critical success, in the roller's words, sent with a
/// graded attack so that a roll that turns out critical says it (the roll's result and log entry); null for any other roll.</summary>
public sealed record ActionRoll(string Label, int? CheckBonus, string? Expression, RollKind? Kind = null, SheetAction? Action = null, int? AttackNumber = null, int? Dc = null, RollLogEffect? CriticalEffect = null, EventMessage? About = null)
{
    /// <summary>The check bonus already holds what the conditions do to it (a stat block's number as the table shows it), so the host adds no number.</summary>
    public bool BonusIsWhole { get; init; }

    /// <summary>What the attack's traits do to a critical hit's damage, for a roll with no <see cref="Action"/> (a stat block's Strike).</summary>
    public CriticalDice? CriticalDice { get; init; }

    /// <summary>The type of the damage, for a roll with no <see cref="Action"/> (a stat block's).</summary>
    public string? DamageType { get; init; }

    /// <summary>The damage it leaves on its target besides the roll (<see cref="RollHarm.Lasting"/>).</summary>
    public LastingDamage? Lasting { get; init; }

    /// <summary>What a use that rolls nothing puts on its targets, already as the log keeps it (<see cref="OfferConditionsCommand"/>): the host makes no roll then. Null for a roll.</summary>
    public RollHarm? Offer { get; init; }

    /// <summary>What a feature's use puts on its targets, for the GM to confirm; null for a feature that puts nothing on.</summary>
    /// <param name="log">The feature's name as the log says it to every reader.</param>
    public static ActionRoll? Offering(string label, EventTerm log, ImposedOnUse? imposed) => imposed == null ? null
        : new ActionRoll(label, null, null, About: EventMessage.Of("Roll.Name.Use", log))
        {
            Offer = new RollHarm { NoDamage = true, Save = imposed.SaveDc == null ? null : imposed.Save, SaveDc = imposed.Save == null ? null : imposed.SaveDc, Conditions = imposed.Conditions.ToList() }
        };

    /// <summary>What the damage does to whoever it hits, for the roll log (<see cref="RollLogEntry.Harm"/>); null for a roll that is no damage, and for persistent damage, which a condition deals.
    /// An attack that puts a condition on and has no damage to roll carries it on the attack.</summary>
    public RollHarm? HarmOf(SystemDefinition? system, bool critical)
    {
        if (system == null) return null;
        var bare = Kind == RollKind.WeaponAttack && Action is { Conditions.Count: > 0, Alternatives.Count: 0 } && !SheetAction.HasDice(Action.Damage);
        if (Kind != RollKind.Damage && !bare) return null;
        var type = Action?.DamageType ?? DamageType;
        if (type != null && type.StartsWith("persistent", StringComparison.OrdinalIgnoreCase)) return null;
        return new RollHarm
        {
            // A word that is no type of the system's ("damage of the chosen type") leaves the damage without one.
            DamageType = system.Vitals?.Damage?.Types.FirstOrDefault(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)),
            Save = Action is { SaveDc: not null } ? Action.SaveAttribute : null,
            SaveDc = Action is { SaveAttribute: not null } ? Action.SaveDc : null,
            OnSave = Action?.OnSave,
            Lasting = Lasting is { } left && LastingDamage.ConditionOf(system) != null
                ? left with { Type = system.Vitals?.Damage?.Types.FirstOrDefault(t => string.Equals(t, left.Type, StringComparison.OrdinalIgnoreCase)) } : null,
            Conditions = Action?.Conditions.ToList() ?? new(),
            Concentration = Action?.Concentrates == true,
            NoDamage = bare,
            Critical = critical
        };
    }

    /// <summary>The key of a save or a skill check, for a roll of one of those kinds.</summary>
    public string? Key { get; init; }
}
