using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>Whether the next damage roll is a critical hit's. The player ticks it, or the attack roll before it does when it came out critical; the damage roll takes it off.
/// The hosts of a roll (the sheet, the table card) hold one each.</summary>
public sealed class CriticalNext
{
    public bool On { get; set; }

    /// <summary>Whether the tick has anything to do here: the system says what a critical hit does to damage.</summary>
    public static bool Offered(SystemDefinition? system) => CriticalDamage.Offers(system);

    /// <summary>The damage roll as a critical hit makes it, with every bonus already in <paramref name="expression"/>, or null when it is not one: the tick is off, or the roll is
    /// no damage. Takes the tick off.</summary>
    public string? Take(SystemDefinition? system, ActionRoll roll, string expression)
    {
        if (!On || system == null || !Applies(system, roll)) return null;
        On = false;
        return CriticalDamage.Of(system, expression, roll.CriticalDice ?? roll.Action?.CriticalDice);
    }

    // Where dice are rolled twice, only an attack can be a critical hit; where damage is doubled, a failed save doubles it as well.
    private static bool Applies(SystemDefinition system, ActionRoll roll) =>
        roll.Kind == RollKind.Damage && Offered(system) && (roll.Action is not { Attack: null } || system.Dice.CriticalDamage != null);

    /// <summary>Sets the tick by the attack just rolled: its degree when it was made against a number, else the check die's critical faces.</summary>
    public void After(SystemDefinition? system, ActionRoll roll, RollLogEntry? entry)
    {
        if (entry == null || !Offered(system) || roll.Kind is not (RollKind.WeaponAttack or RollKind.SpellAttack)) return;
        int? natural = entry.CheckDieIndex is { } at && at >= 0 && at < entry.Kept.Count ? entry.Kept[at] : null;
        On = entry.Outcome != null ? entry.Mark == CheckGrading.CriticalMark : natural >= (roll.Action?.Critical ?? system!.Dice.CheckTopFace() ?? int.MaxValue);
    }

    /// <summary>The roll's label as a message with "critical hit" beside it.</summary>
    public static EventMessage? About(EventMessage? about) => about == null ? null : EventMessage.Of("Roll.Name.Critical").With(new[] { about });
}
