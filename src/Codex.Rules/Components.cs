using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Codex.Plugin.Abstractions.Dice;
using DefaultEcs;

namespace Codex.Rules.Components;

/// <summary>Which turn boundary an <see cref="ActiveEffect"/>'s round count ticks down on.</summary>
public enum EffectExpiry
{
    StartOfTurn,
    EndOfTurn
}

/// <summary>
/// One status effect an entity is currently under. Durations are whole rounds that tick on
/// <see cref="Codex.Rules.CodexWorld.AdvanceTurn"/> - never on wall-clock time - and expire
/// relative to a specific creature's turn (<see cref="AnchorId"/>, the actor whose turn boundary
/// counts), matching how conditions actually work at a table. The anchor is an id, not a live
/// entity, so the effect can be stored with the actor and survive the table being ended.
/// A <see cref="RoundsRemaining"/> below zero means "until removed".
/// <see cref="HeldBy"/> names the actor whose concentration keeps the effect up: it ends when they stop concentrating.
/// <see cref="Reason"/> is the short text the one who set it gave ("Fairy curse"); it lives and ends with the effect, whatever ends it, and undo brings it back with it.
/// <see cref="EndsAt"/> is a rest or a moment the effect lasts until (and how many times it must come); an effect with one is always indefinite in rounds, so turns never
/// tick it and the end of an encounter keeps it. Old stored effects have none.
/// <see cref="Escape"/> is the check that takes the effect off, when the one who set it gave one (a lasso: Athletics 14).
/// </summary>
public record ActiveEffect(string EffectId, string SourceId, int RoundsRemaining, EffectExpiry Expiry, string AnchorId, string? HeldBy = null, string? Reason = null, EffectEnd? EndsAt = null,
    EffectDamage? Damage = null, EffectEscape? Escape = null)
{
    public const int Indefinite = -1;

    public bool IsIndefinite => RoundsRemaining < 0;
}

/// <summary>The damage a status deals at the end of each of its creature's turns (<c>conditionEffects.&lt;name&gt;.damage</c>): dice or a plain number (<c>2d6</c>, <c>5</c>), rolled anew
/// each time, and its type, when it has one.</summary>
public sealed record EffectDamage(string Dice, string? Type = null)
{
    /// <summary>The damage cleaned for storage; null when the dice cannot be read.</summary>
    public static EffectDamage? Clean(EffectDamage? damage) =>
        damage != null && AverageOf(damage.Dice) != null
            ? new EffectDamage(damage.Dice.Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(damage.Type) ? null : damage.Type.Trim().ToLowerInvariant())
            : null;

    /// <summary>What the dice come to on average, which says which of two amounts is the higher; null when they cannot be read, or can never deal anything.</summary>
    public static double? AverageOf(string? dice)
    {
        if (int.TryParse(dice?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var fixedAmount)) return fixedAmount is > 0 and <= 10_000 ? fixedAmount : null;
        try
        {
            var parsed = DiceExpressionParser.Parse(dice ?? string.Empty);
            var average = parsed.Dice.Sum(t => t.Sign * t.Times * t.EffectiveKeepCount * (t.Sides + 1) / 2.0) + parsed.Modifier;
            return average > 0 ? average : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The amount this time: the dice rolled, or the plain number.</summary>
    public int Roll(IDiceRoller roller) => int.TryParse(Dice, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) ? amount : roller.Roll(Dice).Total;
}

/// <summary>The check that ends a status when it succeeds: what is rolled (<see cref="Kind"/> as the check service names it, "Skill", "Save" or "Attribute"; <see cref="Check"/>, its key)
/// and the number to reach.</summary>
public sealed record EffectEscape(string Kind, string Check, int Dc);

/// <summary>When a status ends at a moment: a rest of the system or a moment it declares (<see cref="Moment"/>, any case), and <see cref="Times"/>, how many times it must
/// still come for that creature before the status goes (1: the next one). Each time the moment comes, <c>TableRules.EndAtMoment</c> counts it down.</summary>
public sealed record EffectEnd(string Moment, int Times = 1)
{
    /// <summary>The ending cleaned for storage: no moment, no ending; fewer than one time is one.</summary>
    public static EffectEnd? Clean(EffectEnd? end) =>
        end == null || string.IsNullOrWhiteSpace(end.Moment) ? null : new EffectEnd(end.Moment.Trim(), Math.Max(1, end.Times));
}

/// <summary>An entity can have any number of concurrent effects, each expiring independently.</summary>
public struct ActiveEffectsComponent
{
    public List<ActiveEffect> Effects { get; init; }

    public ActiveEffectsComponent()
    {
        Effects = new List<ActiveEffect>();
    }
}

/// <summary>Depletable pools: "HP", "HP_Max", "TempHP", "Mana", ... keyed by the system's resource keys.</summary>
public struct ResourcePoolComponent
{
    public Dictionary<string, int> Pools { get; init; }

    public ResourcePoolComponent()
    {
        Pools = new Dictionary<string, int>();
    }

    public void Set(string name, int value) => Pools[name] = value;
    public int Get(string name) => Pools.TryGetValue(name, out var val) ? val : 0;

    public void Modify(string name, int delta)
    {
        Pools[name] = Get(name) + delta;
    }
}

/// <summary>
/// The system-defined attributes (ability scores, characteristics) of an actor, keyed by the
/// <c>AttributeDefinition.Key</c> of its system. Generic on purpose: a homebrew system with
/// "Grit" and "Guile" needs no new component type, just a different <c>system.yaml</c>.
/// </summary>
public struct AttributesComponent
{
    public Dictionary<string, int> Values { get; init; }

    public AttributesComponent()
    {
        Values = new Dictionary<string, int>();
    }

    public int Get(string key) => Values.TryGetValue(key, out var val) ? val : 0;
    public void Set(string key, int value) => Values[key] = value;
}

public record Modifier(string Stat, int Value, string Source, string? Description = null);

public struct StatModifierComponent
{
    public List<Modifier> Modifiers { get; init; }

    public StatModifierComponent()
    {
        Modifiers = new List<Modifier>();
    }
}

public struct TagsComponent
{
    public List<string> Tags { get; init; }

    public TagsComponent()
    {
        Tags = new List<string>();
    }
}

// For modeling "Who knows whom" or "Where is what" in ECS
public struct ActorReferenceComponent
{
    public string TargetId { get; init; }
    public string RelationType { get; init; }
    public Dictionary<string, object> Metadata { get; init; }

    public ActorReferenceComponent()
    {
        TargetId = string.Empty;
        RelationType = "Unknown";
        Metadata = new Dictionary<string, object>();
    }
}
