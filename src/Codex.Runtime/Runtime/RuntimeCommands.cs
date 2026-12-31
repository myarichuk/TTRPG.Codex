using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;

namespace Codex.Runtime;

/// <summary>Immediate, clamped damage (3.4/B7) with the table's vitals rules applied: the damage
/// type is checked against the creature's immunities, resistances and vulnerabilities, temporary
/// hit points absorb first, and reaching zero knocks a character down (death saves begin) or kills
/// a creature outright (<see cref="TableRules.ApplyDamage"/>).</summary>
public sealed record ApplyDamageCommand(string ActorId, string PoolName, int Amount, string SourceId, string? DamageType = null, bool IsCritical = false, bool RaiseAfter = true,
    bool Nonlethal = false, string? Location = null) : IUndoableCommand
{
    /// <summary>How the creature's own save against this damage came out, by the outcome's key; the amount already counts it. The system's <c>damaged</c> handler hears it.</summary>
    public string? SaveOutcome { get; init; }

    /// <summary>The parts of <see cref="Amount"/> that are of other types than <see cref="DamageType"/>; null or empty when it is all of one.</summary>
    public IReadOnlyList<Codex.Rules.DamagePart>? Also { get; init; }

    /// <summary>The creature's weaknesses and resistances the GM says hold for this blow, by <see cref="Codex.Rules.DamageTrait.Key"/>: those that hang on what dealt it.</summary>
    public IReadOnlyCollection<string>? Counted { get; init; }

    // The type of the whole blow, for the log and the system's `damaged` event: none when it is of several.
    private string? OneType => Also is { Count: > 0 } ? null : DamageType;

    /// <summary>The creature blocks with its raised shield: the hardness comes off, and the shield takes what is left. Ignored when it cannot block.</summary>
    public bool Block { get; init; }

    // The shield that blocked, as the blow left it, and what it took.
    private (Codex.Rules.ShieldState Shield, int Took)? _blocked;

    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Damage";

    private Codex.Rules.DamageReport _outcome = Codex.Rules.DamageReport.Nothing;

    /// <summary>Once applied: the save the creature owes to keep concentrating, or null when it was not concentrating (R4).</summary>
    public int? ConcentrationDc => _outcome.ConcentrationDc;

    /// <summary>Once applied: everything the table's rules did with the damage (immunity, temporary hit points, down or dead, concentration).</summary>
    public Codex.Rules.DamageReport Report => _outcome;

    /// <summary>Once applied: the damage that reached the creature (after resistance, immunity and temporary hit points), by the table's own rules; 0 when a
    /// system handler took the damage instead.</summary>
    public int Dealt => _outcome.Dealt;

    // A system with sheet kinds that handles damage itself: what its handler did, instead of the vitals rules.
    private TableEvents.Outcome? _raised;

    // What the system's `damaged` handler did after the built-in damage (null: none declared, nothing dealt, or `RaiseAfter` is off).
    private TableEvents.Outcome? _followed;

    public void Apply(CampaignRuntime runtime)
    {
        // A nonlethal blow only counts where the system declares nonlethal damage (vitals.nonlethal); elsewhere the flag is ignored.
        var nonlethal = Nonlethal && runtime.System?.Vitals?.Nonlethal != null;
        // Where the blow landed, for a system that declares damageLocations: the place named, else the first; elsewhere none.
        var location = runtime.System?.DamageLocationOf(Location);
        if (TableEvents.Handles(runtime, "damage"))
        {
            var fields = new Dictionary<string, object?>(StringComparer.Ordinal) { ["amount"] = (double)Amount, ["critical"] = IsCritical, ["source"] = SourceId };
            if (nonlethal) fields["nonlethal"] = true;
            if (!string.IsNullOrWhiteSpace(DamageType)) fields["damageType"] = DamageType;
            if (location != null) fields["location"] = location;
            _raised = TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent("damage", fields));
            return;
        }

        if (runtime.GetEntity(ActorId) is { } e)
        {
            var before = AfterDamageEvents.Pool(runtime, ActorId, PoolName);
            var shield = Block ? runtime.BlockingShield(ActorId, DamageType) : null;
            _outcome = TableRules.ApplyDamage(runtime, ActorId, e, PoolName, Amount, DamageType, IsCritical, nonlethal, shield?.Hardness ?? 0, Also, Counted);
            // An immunity left nothing to block.
            if (shield != null && _outcome.Modifier != "immune") _blocked = (runtime.WearShield(ActorId, shield, _outcome.Dealt), _outcome.Dealt);
            if (RaiseAfter)
            {
                _followed = AfterDamageEvents.Damaged(runtime, ActorId, PoolName, before, Amount, _outcome.Dealt, _outcome.Absorbed, IsCritical, SaveOutcome, SourceId, OneType,
                    _outcome.WentDown, _outcome.Died, nonlethal, location);
            }
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        if (_raised is { } raised) return RaiseEventCommand.Describe(runtime, "Damage", ActorId, raised);
        var name = runtime.ActorTerm(ActorId);
        var type = string.IsNullOrWhiteSpace(OneType) ? null : EventTerm.DamageType(OneType.ToLowerInvariant());
        var source = LogTerms.Source(runtime, SourceId);
        var parts = new List<EventMessage>();
        if (_outcome.Modifier == "immune")
        {
            // Immune to all of it: the blow's first type stands for the rest.
            type ??= string.IsNullOrWhiteSpace(DamageType) ? null : EventTerm.DamageType(DamageType.ToLowerInvariant());
            parts.Add(source == null ? EventMessage.Of("Damage.Immune", name, type, Amount) : EventMessage.Of("Damage.ImmuneFrom", name, type, Amount, source));
        }
        else
        {
            parts.Add((type, source) switch
            {
                (null, null) => EventMessage.Of("Damage.Took", name, _outcome.Dealt),
                (null, _) => EventMessage.Of("Damage.TookFrom", name, _outcome.Dealt, source),
                (_, null) => EventMessage.Of("Damage.TookTyped", name, _outcome.Dealt, type),
                _ => EventMessage.Of("Damage.TookTypedFrom", name, _outcome.Dealt, type, source)
            });
            if (_outcome.Modifier != null)
            {
                parts.Add(EventMessage.Of(_outcome.Modifier == "resisted" ? "Damage.Resisted" : _outcome.Modifier == "vulnerable" ? "Damage.Vulnerable" : "Damage.ResistedVulnerable", Amount));
            }

            if (_blocked is { } blocked)
            {
                var shield = EventTerm.Entry(blocked.Shield.Item.Entry.Type, blocked.Shield.Item.Entry.Id, blocked.Shield.Item.Entry.Name);
                parts.Add(EventMessage.Of("Damage.Blocked", shield, blocked.Shield.Hardness));
                if (blocked.Shield.Max > 0 && blocked.Took > 0)
                {
                    parts.Add(EventMessage.Of(blocked.Shield.Destroyed ? "Damage.ShieldDestroyed" : blocked.Shield.Broken ? "Damage.ShieldBroken" : "Damage.ShieldTook",
                        shield, blocked.Took, blocked.Shield.HitPoints, blocked.Shield.Max));
                }
            }

            if (_outcome.Absorbed > 0) parts.Add(EventMessage.Of("Damage.Absorbed", _outcome.Absorbed));
        }

        if (_outcome.Died) parts.Add(EventMessage.Of("Damage.Died", name));
        else if (_outcome.WentDown) parts.Add(EventMessage.Of("Damage.Down", name));
        else if (_outcome.FailuresAdded > 0) parts.Add(EventMessage.Of("Damage.HitWhileDown", name, _outcome.FailuresAdded));

        if (_outcome.ConcentrationLost) parts.Add(EventMessage.Of("Concentration.Lost", name));
        else if (_outcome.ConcentrationDc is { } dc) parts.Add(EventMessage.Of("Concentration.Save", name, dc));

        if (_followed != null) parts.AddRange(_followed.Messages);
        var player = EventMessage.Of(_outcome.Died ? "Damage.PlayerDied" : _outcome.WentDown ? "Damage.PlayerDown" : "Damage.Player", name);
        return SessionEvent.From("Damage", parts, _followed is { Touched.Count: > 0 } ? _followed.Touched.Append(ActorId).Distinct().ToArray() : new[] { ActorId }, new[] { player });
    }
}

public sealed record ApplyHealingCommand(string ActorId, string PoolName, int Amount, string SourceId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Healing";

    private Codex.Rules.HealReport _outcome = Codex.Rules.HealReport.Nothing;

    private TableEvents.Outcome? _raised;
    private TableEvents.Outcome? _followed;
    private List<string> _stayed = new();

    private static List<string> StatusNames(DefaultEcs.Entity e) =>
        e.Has<ActiveEffectsComponent>() ? e.Get<ActiveEffectsComponent>().Effects.Select(x => x.EffectId).ToList() : new List<string>();

    public void Apply(CampaignRuntime runtime)
    {
        if (TableEvents.Handles(runtime, "heal"))
        {
            _raised = TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent("heal",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["amount"] = (double)Amount, ["source"] = SourceId }));
            return;
        }

        if (runtime.GetEntity(ActorId) is { } e)
        {
            var before = StatusNames(e);
            var was = AfterDamageEvents.Pool(runtime, ActorId, PoolName);
            _outcome = TableRules.ApplyHealing(runtime, ActorId, e, PoolName, Amount);
            // Coming up from 0 ends Unconscious and what it leaves behind (Prone) is written: said on its own line.
            _stayed = StatusNames(e).Except(before, StringComparer.OrdinalIgnoreCase).ToList();
            _followed = AfterDamageEvents.Healed(runtime, ActorId, PoolName, was, Amount, _outcome, SourceId);
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        if (_raised is { } raised) return RaiseEventCommand.Describe(runtime, "Healing", ActorId, raised);
        var name = runtime.ActorTerm(ActorId);
        var source = LogTerms.Source(runtime, SourceId);
        var parts = new List<EventMessage>();
        if (_outcome.WasDead)
        {
            parts.Add(source == null ? EventMessage.Of("Healing.Dead", name, Amount) : EventMessage.Of("Healing.DeadFrom", name, Amount, source));
        }
        else
        {
            var pool = LogTerms.Resource(runtime, PoolName);
            parts.Add(source == null ? EventMessage.Of("Healing.Recovered", name, _outcome.Healed, pool) : EventMessage.Of("Healing.RecoveredFrom", name, _outcome.Healed, pool, source));
            if (_outcome.Revived) parts.Add(EventMessage.Of("Healing.Revived", name));
        }

        foreach (var stayed in _stayed) parts.Add(EventMessage.Of("Status.Gained", name, EventTerm.Condition(stayed)));
        if (_followed != null) parts.AddRange(_followed.Messages);
        return SessionEvent.From("Healing", parts, _followed is { Touched.Count: > 0 } ? _followed.Touched.Append(ActorId).Distinct().ToArray() : new[] { ActorId }, new[] { EventMessage.Of(_outcome.Revived ? "Healing.PlayerRevived" : "Healing.Player", name) });
    }
}

/// <summary>Temporary hit points: the creature keeps the higher of what it has and what it is offered.</summary>
public sealed record GrantTemporaryHitPointsCommand(string ActorId, int Amount, string SourceId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "TemporaryHitPoints";

    private bool _applied;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            _applied = TableRules.GrantTemporary(runtime, ActorId, e, Amount);
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        var source = LogTerms.Source(runtime, SourceId);
        var key = (_applied ? "TempHp.Gained" : "TempHp.Kept") + (source == null ? "" : "From");
        return SessionEvent.From("TemporaryHitPoints",
            new[] { source == null ? EventMessage.Of(key, name, Amount) : EventMessage.Of(key, name, Amount, source) },
            new[] { ActorId },
            new[] { EventMessage.Of(_applied ? "TempHp.PlayerGained" : "TempHp.PlayerKept", name) });
    }
}

/// <summary>Rolls a death save with the table's dice for a character at zero hit points.</summary>
public sealed record RollDeathSaveCommand(string ActorId, string RollerUserId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "DeathSave";

    private Codex.Rules.DeathSaveReport _outcome = Codex.Rules.DeathSaveReport.None;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            _outcome = TableRules.RollDeathSave(runtime, ActorId, e);
            if (_outcome.Roll is { } roll)
            {
                var entry = new RollLogEntry
                {
                    ActorId = ActorId,
                    RollerUserId = RollerUserId,
                    Expression = runtime.System?.Vitals?.DeathSaves?.Die ?? "1d20",
                    Result = $"Death save: {roll}",
                    Total = roll,
                    About = EventMessage.Of("Roll.Name.DeathSave"),
                    Kept = { roll }
                };
                runtime.RecordRoll(entry);
                if (_outcome.Success is { } saved) RolledEvents.Raise(runtime, entry, CheckGrading.DeathSave, saved, dc: runtime.System?.Vitals?.DeathSaves?.SuccessOn);
            }
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime) => DeathSaveEvents.Describe(runtime, ActorId, _outcome);
}

/// <summary>Records a death save rolled away from the table (a player's own dice), or corrects the tally.</summary>
public sealed record RecordDeathSaveCommand(string ActorId, bool Success, int Count = 1) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "DeathSave";

    private Codex.Rules.DeathSaveReport _outcome = Codex.Rules.DeathSaveReport.None;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            _outcome = TableRules.RecordDeathSave(runtime, ActorId, e, Success, Count);
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime) => DeathSaveEvents.Describe(runtime, ActorId, _outcome);
}

internal static class DeathSaveEvents
{
    public static SessionEvent Describe(CampaignRuntime runtime, string actorId, Codex.Rules.DeathSaveReport outcome)
    {
        var name = runtime.ActorTerm(actorId);
        var parts = new List<EventMessage>();
        if (outcome.NotApplicable)
        {
            parts.Add(EventMessage.Of("DeathSave.NotApplicable", name));
        }
        else if (outcome.Revived)
        {
            parts.Add(EventMessage.Of("DeathSave.Revived", name, outcome.Roll));
        }
        else
        {
            parts.Add(EventMessage.Of(outcome.Died ? "DeathSave.Died" : outcome.Stabilized ? "DeathSave.Stable" : outcome.Success == true ? "DeathSave.Succeeded" : "DeathSave.Failed", name));
            if (outcome.Roll is { } r) parts.Add(EventMessage.Of("DeathSave.Rolled", r));
            if (!outcome.Died && !outcome.Stabilized) parts.Add(EventMessage.Of("DeathSave.Tally", outcome.Successes, outcome.Failures));
        }

        return SessionEvent.From("DeathSave", parts, new[] { actorId });
    }
}

/// <summary>Stabilises a creature at zero (a Medicine check, Spare the Dying): no more death saves, still down.</summary>
public sealed record StabilizeCommand(string ActorId, string SourceId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Stabilized";

    private bool _applied;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            _applied = TableRules.Stabilize(runtime, ActorId, e);
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Stabilized",
        new[]
        {
            !_applied ? EventMessage.Of("Stabilized.None", runtime.ActorTerm(ActorId))
                : LogTerms.Source(runtime, SourceId) is { } source ? EventMessage.Of("Stabilized.DoneBy", runtime.ActorTerm(ActorId), source)
                : EventMessage.Of("Stabilized.Done", runtime.ActorTerm(ActorId))
        },
        new[] { ActorId });
}

/// <summary>Raises or lowers a valued condition's value (Exhaustion 3, frightened 2) within 0 and its maximum. It holds while the value is above 0 and
/// is never stored as a status. The exhaustion condition keeps its own level and its death at the top (<c>vitals.exhaustion</c>), and its log lines.
/// <paramref name="Reason"/> (optional, cleaned as <see cref="SheetConditions.CleanReason"/>) is kept on the sheet (<see cref="SheetModel.ConditionReasonsKey"/>) when this
/// raises the condition from 0, and forgotten when the level reaches 0 again; a later raise keeps the reason it started with.</summary>
public sealed record AdjustConditionCommand(string ActorId, string Condition, int Delta, string? Reason = null) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    // The event type the change is logged as: "Exhaustion" for the exhaustion level (so old entries still read), "StatusEffect" for any other condition.
    public string UndoKind => _exhaustion ? "Exhaustion" : "StatusEffect";

    private (string Name, int Level, bool Died)? _outcome;
    private bool _exhaustion;

    /// <summary><see cref="Delta"/> is the value to reach: a condition already that high or higher stays as it is (an effect that gives frightened 2 does not add to frightened 3). Exhaustion adds up all the same.</summary>
    public bool AtLeast { get; init; }

    public void Apply(CampaignRuntime runtime)
    {
        _exhaustion = Codex.Rules.VitalsHandlers.IsExhaustion(runtime.System, Condition);
        if (runtime.GetEntity(ActorId) is { } e)
        {
            var key = TableRules.ValuedKeyOf(runtime.System, Condition);
            var was = key != null && e.Has<ResourcePoolComponent>() ? e.Get<ResourcePoolComponent>().Get(key) : 0;
            _outcome = TableRules.AdjustCondition(runtime, ActorId, e, Condition, AtLeast && !_exhaustion ? Math.Max(Delta - was, 0) : Delta);
            if (_outcome is { } o && key != null) _startedWithReason = TableRules.NoteReason(runtime, ActorId, o.Name, was, o.Level, Reason, restate: Delta == 0);
        }
    }

    // The reason kept for the condition when this raised it from nothing; null otherwise.
    private string? _startedWithReason;

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        EventMessage message;
        if (_outcome is not { } o) message = _exhaustion ? EventMessage.Of("Exhaustion.Failed", name) : EventMessage.Of("Condition.Failed", name, EventTerm.Condition(Condition));
        else if (_exhaustion) message = o.Died ? EventMessage.Of("Exhaustion.Died", name) : o.Level == 0 ? EventMessage.Of("Exhaustion.None", name) : EventMessage.Of("Exhaustion.Level", name, o.Level);
        else message = o.Level == 0 ? EventMessage.Of("Condition.None", name, EventTerm.Condition(o.Name)) : EventMessage.Of("Condition.Level", name, EventTerm.Condition(o.Name), o.Level);
        // The reason is said once, when the condition starts with it (or is given one): the line that raised it from nothing. The death of exhaustion says it too.
        var parts = new List<EventMessage> { message };
        if (_outcome is { Level: > 0 } && _startedWithReason is { } why) parts.Add(EventMessage.Of("Condition.Reason", why));
        return SessionEvent.From(UndoKind, parts, new[] { ActorId });
    }
}

/// <summary>Spends hit dice during a rest: each die plus the attribute modifier heals.</summary>
public sealed record SpendHitDiceCommand(string ActorId, int Count, int DieSides) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "HitDice";

    private Codex.Rules.HitDiceReport? _outcome;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            _outcome = TableRules.SpendHitDice(runtime, ActorId, e, Count, DieSides);
            if (_outcome is { Spent: > 0 } o)
            {
                runtime.RecordRoll(new RollLogEntry
                {
                    ActorId = ActorId,
                    RollerUserId = "table",
                    Expression = $"{o.Spent}d{DieSides}{(o.Modifier >= 0 ? "+" : "")}{o.Modifier} each",
                    Result = $"Hit dice: {string.Join(", ", o.Rolls)}",
                    Total = o.Healed
                });
            }
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        if (_outcome is { Spent: > 0 } o)
        {
            return SessionEvent.From("HitDice",
                new[] { EventMessage.Of("HitDice.Spent", name, o.Spent, DieSides, string.Join(", ", o.Rolls), o.Healed) },
                new[] { ActorId },
                new[] { EventMessage.Of("HitDice.Player", name) });
        }

        // Nothing to hide, but said so: a hit-dice event without a players' version is not shown to other players.
        var none = new[] { EventMessage.Of("HitDice.None", name) };
        return SessionEvent.From("HitDice", none, new[] { ActorId }, none);
    }
}

/// <summary>Adds a status effect without clobbering whatever else <paramref name="ActorId"/> is
/// already under (B6). <paramref name="AnchorActorId"/> is whose turn ticks the duration down -
/// usually the affected actor itself, but a DM-applied hazard might anchor to its source instead.
/// <paramref name="Rounds"/> below one means the effect lasts until it is removed. <paramref name="HeldBy"/> names the creature
/// whose concentration keeps it up (R4): it gets the system's concentration condition, and the effect ends when that does.
/// <paramref name="Reason"/> is an optional short text for why it was set ("Fairy curse"), cleaned to one line of at most <see cref="SheetConditions.MaxReasonLength"/> characters
/// (<see cref="SheetConditions.CleanReason"/>) and kept on the effect, so it goes when the effect does, whatever ends it.
/// <paramref name="EndsAt"/> makes the effect last until a rest or a moment of the creature's own instead of a number of rounds (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 4.2):
/// <see cref="TableRules.EndAtMoment"/> ends it there. The moment must be a rest or a moment of the table (not initiative, and not one only a script offers): the key is stored as the
/// system writes it, and the times are held to <see cref="CampaignConditions.MaxTimes"/>; any other ending is dropped and the effect is added as if none were given.
/// Nothing is taken from the campaign condition's own entry: what the GM saw in the "Lasts" control is exactly what is sent (the rounds and turn boundary, or the moment), so a page whose copy of the
/// entry differs from the table's cannot make the table apply another ending. Rounds below one still mean until removed.</summary>
public sealed record AddStatusEffectCommand(string ActorId, string EffectId, string SourceId, int Rounds, EffectExpiry Expiry, string AnchorActorId, string? HeldBy = null,
    string? Reason = null, EffectEnd? EndsAt = null, EffectDamage? Damage = null, EffectEscape? Escape = null) : IUndoableCommand
{
    // Of two amounts of one type the higher stays: what was held and stayed, when this one was not added.
    private EffectDamage? _kept;

    /// <summary>The damage it is added with: only for a condition that deals damage (<c>conditionEffects.&lt;name&gt;.damage</c>), and only when its dice can be read.</summary>
    private EffectDamage? Dealing(CampaignRuntime runtime) =>
        runtime.System is { } system && SheetConditions.EffectOf(system, EffectId) is { Effect.Damage: not null } ? EffectDamage.Clean(Damage) : null;

    /// <summary>The ending as it is stored: the moment as the system writes its key, at most <see cref="CampaignConditions.MaxTimes"/> times; null for a moment that is none of the table's.</summary>
    private static EffectEnd? Canonical(CampaignRuntime runtime, EffectEnd? end)
    {
        if (EffectEnd.Clean(end) is not { } clean || SystemMoments.Find(runtime.System, clean.Moment) is not { } moment) return null;
        return moment.Kind == MomentKind.Initiative || moment.ActorOnly || moment.OfferOnly ? null : new EffectEnd(moment.Key, Math.Min(clean.Times, CampaignConditions.MaxTimes));
    }

    /// <summary>The rounds, turn boundary and moment the effect is added with: the moment the caller passed (when it is a time of the table), else the rounds given.</summary>
    private (int Rounds, EffectExpiry Expiry, EffectEnd? Ends) Ending(CampaignRuntime runtime) =>
        EndsAt != null && Canonical(runtime, EndsAt) is { } given ? (ActiveEffect.Indefinite, Expiry, given) : (Rounds, Expiry, null);

    public IReadOnlyCollection<string> AffectedActorIds { get; } = string.IsNullOrEmpty(HeldBy) || HeldBy == ActorId ? new[] { ActorId } : new[] { ActorId, HeldBy };

    public string UndoKind => "StatusEffect";

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is { } e)
        {
            var concentration = TableRules.ConcentrationCondition(runtime);
            var holder = concentration != null && !string.IsNullOrEmpty(HeldBy) ? runtime.GetEntity(HeldBy) : null;
            var (rounds, expiry, ends) = Ending(runtime);
            var damage = Dealing(runtime);
            if (damage != null && e.Has<ActiveEffectsComponent>())
            {
                var held = e.Get<ActiveEffectsComponent>().Effects;
                var same = held.Find(x => string.Equals(x.EffectId, EffectId, StringComparison.OrdinalIgnoreCase) && x.Damage != null && x.Damage.Type == damage.Type);
                if (same != null && EffectDamage.AverageOf(same.Damage!.Dice) >= EffectDamage.AverageOf(damage.Dice))
                {
                    _kept = same.Damage;
                    return;
                }

                if (same != null) held.Remove(same);
            }

            runtime.World.AddStatus(e, EffectId, SourceId, rounds, expiry, AnchorActorId, holder != null ? HeldBy : null, Reason, ends, damage, Escape);
            if (holder is { } concentrating && !TableRules.IsConcentrating(runtime, concentrating))
            {
                runtime.World.AddStatus(concentrating, concentration!, "concentrating", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, HeldBy!);
            }
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        var effect = EventTerm.Condition(EffectId);
        if (_kept is { } kept)
        {
            return SessionEvent.From("StatusEffect", new[] { kept.Type is { } same ? EventMessage.Of("Status.HigherStaysTyped", name, effect, kept.Dice, EventTerm.DamageType(same)) : EventMessage.Of("Status.HigherStays", name, effect, kept.Dice) }, new[] { ActorId });
        }

        var parts = new List<EventMessage>
        {
            LogTerms.Source(runtime, SourceId) is { } source ? EventMessage.Of("Status.GainedFrom", name, effect, source) : EventMessage.Of("Status.Gained", name, effect)
        };
        var (rounds, expiry, ends) = Ending(runtime);
        var start = expiry == EffectExpiry.StartOfTurn;
        if (Dealing(runtime) is { } dealt)
        {
            parts.Add(dealt.Type is { } type ? EventMessage.Of("Status.DealsTyped", dealt.Dice, EventTerm.DamageType(type)) : EventMessage.Of("Status.Deals", dealt.Dice));
        }

        // The turn is always named, even the creature's own: "their turn" has a gender in Hebrew. So is the creature a moment is counted for.
        // One that deals damage says how it goes on and ends by its check, so "until removed" would mislead.
        if (ends != null || rounds >= 1 || Dealing(runtime) == null)
        {
            parts.Add(ends != null
                ? ends.Times > 1
                    ? EventMessage.Of("Status.UntilMomentTimes", name, TableRules.MomentTerm(runtime, ends.Moment), ends.Times)
                    : EventMessage.Of("Status.UntilMoment", name, TableRules.MomentTerm(runtime, ends.Moment))
                : rounds < 1
                    ? EventMessage.Of("Status.Indefinite")
                    : EventMessage.Of(start ? "Status.UntilStart" : "Status.UntilEnd", rounds, runtime.ActorTerm(AnchorActorId)));
        }
        if (!string.IsNullOrEmpty(HeldBy) && TableRules.ConcentrationCondition(runtime) != null)
        {
            parts.Add(EventMessage.Of("Concentration.Holds", runtime.ActorTerm(HeldBy)));
        }

        if (SheetConditions.CleanReason(Reason) is { } why) parts.Add(EventMessage.Of("Condition.Reason", why));
        return SessionEvent.From("StatusEffect", parts, string.IsNullOrEmpty(HeldBy) ? new[] { ActorId } : new[] { ActorId, HeldBy });
    }
}

/// <summary>Advances the end-of-turn boundary for one actor: every effect anchored to them, across
/// every entity in the encounter, ticks down and expires independently (3.4).</summary>
public sealed record AdvanceTurnCommand(string ActorId) : IRuntimeCommand
{
    // Effects anchored to ActorId can live on any entity in the encounter, not just ActorId's own -
    // Apply marks every affected actor dirty directly rather than trying to predict them here.
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) != null)
        {
            _dropped.AddRange(TableRules.StaysAfterExpiry(runtime, runtime.World.AdvanceTurn(ActorId, EffectExpiry.EndOfTurn)));
            runtime.MarkAllHydratedActorsDirty();
            _dropped.AddRange(runtime.DecreaseConditionsUndoably(ActorId, "turnEnd"));
        }
    }

    private readonly List<EventMessage> _dropped = new();

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("TurnAdvance", new[] { EventMessage.Of("Turn.Ended", runtime.ActorTerm(ActorId)) }.Concat(_dropped), new[] { ActorId });
}

/// <summary>Removes every instance of a status effect from an actor (3.7 "remove conditions") -
/// the counterpart <see cref="AddStatusEffectCommand"/> never got, since B6's fix only needed
/// "add without clobbering." With <paramref name="Damage"/> only the one that deals that damage goes: a creature may burn and bleed at once.</summary>
/// <summary>Help against a condition that deals damage (assisted recovery): one more flat check at once, against the lower number when the help fits well
/// (<c>conditionEffects.&lt;name&gt;.damage.helpedCheck</c>). For the creature's own player and the GM; how often in a round is theirs to keep.</summary>
public sealed record HelpToEndCommand(string ActorId, string EffectId, EffectDamage? Damage, bool Fitting, string UserId, bool AsGm) : IUndoableCommand
{
    /// <summary>The table's dice when null; tests give their own.</summary>
    public IDiceSource? Dice { get; init; }

    private EventMessage? _line;
    private bool _ended;

    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "StatusEffect";

    public void Apply(CampaignRuntime runtime)
    {
        var held = runtime.GetEntity(ActorId) is { } entity && entity.Has<ActiveEffectsComponent>()
            ? entity.Get<ActiveEffectsComponent>().Effects.Find(e => e.Damage == Damage && string.Equals(e.EffectId, EffectId, StringComparison.OrdinalIgnoreCase)) : null;
        if (held == null || TableRules.ChecksToEnd(runtime, ActorId, held.EffectId, held.Damage) is not { } checks
            || (!AsGm && runtime.GetActorDocument(ActorId)?.OwnerUserId != UserId)) throw new LocalizedException("Combat.Ongoing.Gone");
        (_ended, _line) = TableRules.RollToEnd(runtime, runtime.GetEntity(ActorId)!.Value, ActorId, held.EffectId, Fitting ? checks.Helped : checks.Plain, held,
            Dice == null ? runtime.DiceRoller : new StandardDiceRoller(Dice));
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From(_ended ? "StatusEffectRemoved" : "StatusEffect", new[] { EventMessage.Of(Fitting ? "Ongoing.HelpedWell" : "Ongoing.Helped", runtime.ActorTerm(ActorId)), _line! }, new[] { ActorId });
}

public sealed record RemoveStatusEffectCommand(string ActorId, string EffectId, EffectDamage? Damage = null) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "StatusEffectRemoved";

    // How many effects the creature's concentration held up, when the condition removed was concentration.
    private int _released;
    private readonly List<string> _stayed = new();

    public void Apply(CampaignRuntime runtime)
    {
        if (Damage != null)
        {
            if (runtime.GetEntity(ActorId) is { } holding && holding.Has<ActiveEffectsComponent>()
                && holding.Get<ActiveEffectsComponent>().Effects.Find(x => x.Damage == Damage && string.Equals(x.EffectId, EffectId, StringComparison.OrdinalIgnoreCase)) is { } one)
            {
                _stayed.AddRange(TableRules.RemoveEffectLeaving(runtime, holding, ActorId, one));
            }

            return;
        }

        if (runtime.GetEntity(ActorId) is { } e)
        {
            _released = string.Equals(EffectId, TableRules.ConcentrationCondition(runtime), StringComparison.OrdinalIgnoreCase)
                ? TableRules.EndConcentration(runtime, ActorId, e)
                : 0;
            _stayed.AddRange(TableRules.RemoveStatusLeaving(runtime, e, ActorId, EffectId));
        }

        // A condition set on the sheet page before the table ran is in the sheet's own list, not a status: it is taken off there too, as a new
        // list (the undo point holds the old one), and the next persist writes it.
        if (runtime.GetActorDocument(ActorId) is { } doc)
        {
            var own = SheetRuleEngine.RawList(doc.Sheet, SheetModel.ConditionsKey);
            if (own.RemoveAll(c => string.Equals(c, EffectId, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                // Set on the sheet before the table ran, so no status was removed above: what it leaves behind (Prone) is written here, as a status.
                if (runtime.System is { } system && runtime.GetEntity(ActorId) is { } holder && _stayed.Count == 0)
                {
                    foreach (var left in SheetConditions.Stays(system, EffectId).Where(c => !CodexWorld.HasStatus(holder, c) && !own.Contains(c, StringComparer.OrdinalIgnoreCase)))
                    {
                        runtime.World.AddStatus(holder, left, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, ActorId);
                        _stayed.Add(left);
                    }
                }

                if (own.Count == 0) doc.Sheet.Remove(SheetModel.ConditionsKey);
                else doc.Sheet[SheetModel.ConditionsKey] = own.Cast<object>().ToList();
                runtime.SheetKeyWritten(ActorId, SheetModel.ConditionsKey);
                // The reason it was set for goes with it.
                if (SheetConditions.ClearReason(doc.Sheet, EffectId)) runtime.SheetKeyWritten(ActorId, SheetModel.ConditionReasonsKey);
            }
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var parts = new List<EventMessage> { EventMessage.Of("Status.Lost", runtime.ActorTerm(ActorId), EventTerm.Condition(EffectId)) };
        if (_released > 0) parts.Add(EventMessage.Of("Concentration.Released", _released));
        foreach (var stayed in _stayed) parts.Add(EventMessage.Of("Status.Gained", runtime.ActorTerm(ActorId), EventTerm.Condition(stayed)));
        return SessionEvent.From("StatusEffectRemoved", parts, new[] { ActorId });
    }
}

/// <summary>
/// Adds a participant to the encounter's initiative order if new, or updates their roll if
/// already present (3.5) - the encounter is created lazily on the first roll, since a campaign
/// spends most of its time with no combat happening at all. Ties are broken by
/// <paramref name="TieBreak"/> (a secondary roll or stat), then by actor id for a fully
/// deterministic order - two participants must never silently swap places between renders.
/// Whoever is acting when the order changes keeps the turn.
/// </summary>
public sealed record SetInitiativeCommand(string ActorId, int InitiativeRoll, int TieBreak = 0, string RollerUserId = "") : IRuntimeCommand
{
    // Initiative order lives on the EncounterDocument, which the runtime persists separately (see
    // CampaignRuntime.PersistEncountersAsync); only an actor whose counters refilled on entering it, or whose ability did something then, has changed state too.
    public IReadOnlyCollection<string> AffectedActorIds => _refilled.Count > 0 || _told.Touched.Count > 0 ? new[] { ActorId } : Array.Empty<string>();

    // Set by Apply and read by Describe on the same instance.
    private List<EventMessage> _refilled = new();
    private TableEvents.Outcome _told = TableEvents.Outcome.None;

    public void Apply(CampaignRuntime runtime)
    {
        // The counters that refill on initiative do so when the actor enters the order, not on a corrected roll. They are refilled before the order is touched, so a refill that
        // throws (a die it cannot roll) leaves the order as it was. The refill itself is not atomic: a counter refilled before the one that threw keeps its new value and its log line.
        var entering = runtime.ActiveEncounter?.Participants.Any(p => p.ActorId == ActorId) != true;
        if (entering && runtime.GetEntity(ActorId) is { } entity)
        {
            _refilled = TableRules.RefillCounters(runtime, ActorId, entity, Codex.Rules.FeatureRecovery.Initiative, RollerUserId);
        }

        var encounter = runtime.GetOrCreateEncounter();
        // Only a fight under way has a current turn to keep; while the order is still being rolled
        // the turn belongs to whoever ends up on top.
        var underWay = encounter.Round > 1 || encounter.Participants.Any(p => p.HasActed);
        var current = underWay && encounter.TurnIndex < encounter.Participants.Count ? encounter.Participants[encounter.TurnIndex] : null;
        var participant = encounter.Participants.FirstOrDefault(p => p.ActorId == ActorId);
        if (participant == null)
        {
            participant = new EncounterParticipant { ActorId = ActorId };
            encounter.Participants.Add(participant);
        }

        encounter.TakenOut.Remove(ActorId);
        participant.InitiativeRoll = InitiativeRoll;
        participant.TieBreak = TieBreak;
        CampaignRuntime.SortParticipants(encounter);
        encounter.TurnIndex = current != null ? Math.Max(0, encounter.Participants.IndexOf(current)) : 0;
        runtime.MarkEncounterDirty();
        if (entering)
        {
            _told = TableScripts.Raise(runtime, ActorId, Codex.Rules.AbilityScripts.OnMoment, new Dictionary<string, object?> { ["name"] = Codex.Rules.FeatureRecovery.Initiative });
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("Initiative", _told.Messages.Prepend(_refilled.Count > 0
            ? EventMessage.Of("Initiative.RolledWith", runtime.ActorTerm(ActorId), InitiativeRoll).With(_refilled)
            : EventMessage.Of("Initiative.Rolled", runtime.ActorTerm(ActorId), InitiativeRoll)), new[] { ActorId });
}

/// <summary>Rolls <paramref name="Expression"/> (the initiative die with the actor's bonus) once, logs that roll and puts
/// the actor in the order at its total. The console used to roll on its own thread and enqueue a separate roll, so the
/// log and the order showed two different numbers (D7).</summary>
public sealed record RollInitiativeCommand(string ActorId, string Expression, string RollerUserId, int TieBreak = 0) : IRuntimeCommand
{
    // The actor's counters may refill on entering the order, which the set command reports.
    public IReadOnlyCollection<string> AffectedActorIds => _set?.AffectedActorIds ?? Array.Empty<string>();

    // Set by Apply and read by Describe on the same instance, as RollDiceCommand does.
    private DiceRollResult? _result;
    private SetInitiativeCommand? _set;

    /// <summary>The roll's id in the roll log, so whoever sent the command can show its result where it was asked for; null until it is made.</summary>
    public string? EntryId { get; private set; }

    /// <summary>A player rolling their own character in: only the character's owner, once, into a fight that has begun, and not after the GM took them out. Checked here, on the
    /// table's one writer, so a second tap or a second phone rolls nothing. Off for the GM, who may add anyone and roll again.</summary>
    public bool ByPlayer { get; init; }

    /// <summary>Whether a player may roll the actor in now, for a page to offer it.</summary>
    public static bool PlayerMay(IEnumerable<string>? inOrder, IEnumerable<string>? takenOut, string actorId, bool dead) =>
        !dead && inOrder?.ToList() is { Count: > 0 } order && !order.Contains(actorId) && takenOut?.Contains(actorId) != true;

    private bool _refused;
    private bool _joinedLast;

    public void Apply(CampaignRuntime runtime)
    {
        if (ByPlayer && !(runtime.GetActorDocument(ActorId)?.OwnerUserId == RollerUserId
            && PlayerMay(runtime.ActiveEncounter?.Participants.Select(p => p.ActorId), runtime.ActiveEncounter?.TakenOut, ActorId, runtime.GetEntity(ActorId) is { } e && TableRules.IsDead(runtime, e))))
        {
            _refused = true;
            return;
        }

        if (!TableInitiative.Used(runtime.System))
        {
            // Nothing to roll: behind whoever is there already, and someone already in keeps their place.
            _joinedLast = true;
            var order = runtime.ActiveEncounter?.Participants;
            if (order?.Any(p => p.ActorId == ActorId) == true) return;
            _set = new SetInitiativeCommand(ActorId, order is { Count: > 0 } ? order.Min(p => p.InitiativeRoll) - 1 : 0, 0, RollerUserId);
            _set.Apply(runtime);
            return;
        }

        _result = runtime.DiceRoller.Roll(Expression);

        // Logged once the actor is in the order, so a set that fails leaves no roll for an actor that did not join. The entry is made after the set, so its time is
        // not earlier than the rolls the set's refill logged before it.
        _set = new SetInitiativeCommand(ActorId, _result.Total, TieBreak, RollerUserId);
        _set.Apply(runtime);
        var entry = new RollLogEntry
        {
            ActorId = ActorId,
            RollerUserId = RollerUserId,
            Expression = Expression,
            Result = _result.ToString(),
            Total = _result.Total,
            Kept = _result.Kept.ToList(),
            Dropped = _result.Dropped.ToList(),
            Modifier = _result.Modifier,
            CheckDieIndex = _result.CheckDieIndex,
            About = EventMessage.Of("Roll.Name.Initiative")
        };
        runtime.RecordRoll(entry);
        EntryId = entry.Id;
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        _refused ? SessionEvent.From("Initiative", new[] { EventMessage.Of("Initiative.Refused", runtime.ActorTerm(ActorId)) }, new[] { ActorId }) :
        _joinedLast ? SessionEvent.From("OrderJoined", new[] { EventMessage.Of("Initiative.JoinedOrder", runtime.ActorTerm(ActorId)) }, new[] { ActorId }) :
        _set?.Describe(runtime) ?? SessionEvent.From("Initiative", new[] { EventMessage.Of("Initiative.Rolled", runtime.ActorTerm(ActorId), 0) }, new[] { ActorId });
}

/// <summary>Moves the encounter to the next participant's turn (3.5): end-of-turn effects
/// anchored to the participant whose turn just ended tick, then start-of-turn effects anchored
/// to the one whose turn begins. Dead participants are skipped. Wraps to a new round (and resets
/// who's acted) once every participant has gone.</summary>
public sealed record NextTurnCommand : IRuntimeCommand, IFollowedByEvents
{
    /// <summary>Where a script handler's dice roll (null: at random); a test gives it a fixed sequence.</summary>
    public IDiceSource? Dice { get; init; }

    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        var encounter = runtime.ActiveEncounter;
        if (encounter == null || encounter.Participants.Count == 0)
        {
            return;
        }

        // An improvised move is over with the turn it was made in, before anything the turn's end does.
        _closing = runtime.Stories.TurnEnds();
        var current = encounter.Participants[encounter.TurnIndex];
        // Everything here counts once a round for each creature, so a turn passed again after a step back, or handed back after someone acted in between, ends nothing twice.
        _raised.AddRange(runtime.TickTurnEnd(current, encounter));

        // A system with sheet kinds hears the turn end and the next one start (a death save each turn while mortally wounded).
        // The handler and the drop (frightened 2 -> 1) are one change to the creature whose turn ends, so one Undo takes both back (a persistent damage check that ended
        // the condition, and frightened going down).
        // When the turn comes round to the same creature (it is alone in the order), its start belongs in the same undo point, so one Undo takes back all of it.
        runtime.ApplyUndoably(current.ActorId, "TurnAdvance", () =>
        {
            _raised.AddRange(runtime.TurnEndEvents(current, encounter, Dice, _dealt));

            current.HasActed = true;
            runtime.MoveTurnOn(encounter, fromPointer: false);
            runtime.MarkEncounterDirty();

            if (encounter.Participants.Count > 0 && encounter.Participants[encounter.TurnIndex].ActorId == current.ActorId)
            {
                _raised.AddRange(runtime.TurnStartEvents(current, encounter, Dice));
            }
        });

        // Likewise for the creature whose turn begins: the handler (a dying creature's recovery check) and the drop are one undo point.
        if (encounter.Participants.Count > 0) _raised.AddRange(runtime.RaiseTurnStart(encounter.Participants[encounter.TurnIndex].ActorId, Dice));
    }

    private readonly List<EventMessage> _raised = new();

    // The damage a condition dealt as the turn ended is a line of its own, so a player reads a creature's as they read any damage: without the numbers.
    private readonly List<SessionEvent> _dealt = new();

    IReadOnlyList<SessionEvent> IFollowedByEvents.EventsAfter(CampaignRuntime runtime) => _closing == null ? _dealt : _dealt.Prepend(_closing).ToList();

    private SessionEvent? _closing;

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var encounter = runtime.ActiveEncounter;
        var upNextId = encounter is { Participants.Count: > 0 } ? encounter.Participants[encounter.TurnIndex].ActorId : null;
        var round = encounter?.Round ?? 1;
        return SessionEvent.From("TurnAdvance",
            new[] { upNextId != null ? EventMessage.Of("Turn.Passed", runtime.ActorTerm(upNextId), round) : EventMessage.Of("Turn.PassedNobody", round) }.Concat(_raised),
            upNextId != null ? new[] { upNextId } : null);
    }
}

/// <summary>Steps the initiative pointer back one participant (3.5), for correcting a misclick -
/// it does not un-tick durations advanced by the turn it's undoing, since effect expiry isn't
/// reversible without risking a status coming back after its owner was already told it wore off.</summary>
public sealed record PreviousTurnCommand : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        var encounter = runtime.ActiveEncounter;
        if (encounter == null || encounter.Participants.Count == 0)
        {
            return;
        }

        encounter.TurnIndex--;
        if (encounter.TurnIndex < 0)
        {
            encounter.TurnIndex = encounter.Participants.Count - 1;
            encounter.Round = Math.Max(1, encounter.Round - 1);
            foreach (var participant in encounter.Participants)
            {
                participant.HasActed = true;
                participant.TurnStarted = true;
            }
        }

        encounter.Participants[encounter.TurnIndex].HasActed = false;
        runtime.MarkEncounterDirty();
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var encounter = runtime.ActiveEncounter;
        var currentId = encounter is { Participants.Count: > 0 } ? encounter.Participants[encounter.TurnIndex].ActorId : null;
        return SessionEvent.From("TurnAdvance",
            new[] { currentId != null ? EventMessage.Of("Turn.Back", runtime.ActorTerm(currentId)) : EventMessage.Of("Turn.BackNobody") },
            currentId != null ? new[] { currentId } : null);
    }
}

/// <summary>Marks a participant as delaying or holding a readied action (3.5), or clears that
/// back to normal.</summary>
public sealed record SetTurnStateCommand(string ActorId, TurnState State) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        var participant = runtime.ActiveEncounter?.Participants.FirstOrDefault(p => p.ActorId == ActorId);
        if (participant == null)
        {
            return;
        }

        participant.State = State;
        runtime.MarkEncounterDirty();
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("TurnState",
        new[] { EventMessage.Of(State switch { TurnState.Delayed => "Turn.Delayed", TurnState.Readied => "Turn.Readied", _ => "Turn.Normal" }, runtime.ActorTerm(ActorId)) },
        new[] { ActorId });
}

/// <summary>A delayed or readied participant acts now: they move to just before whoever is acting,
/// take the turn, and keep that place in the order from here on.</summary>
public sealed record ActNowCommand(string ActorId) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        var encounter = runtime.ActiveEncounter;
        var participant = encounter?.Participants.FirstOrDefault(p => p.ActorId == ActorId);
        if (encounter == null || participant == null)
        {
            return;
        }

        var current = encounter.Participants[encounter.TurnIndex];
        participant.State = TurnState.Normal;
        participant.HasActed = false;
        if (participant != current)
        {
            // Straight in front of whoever is acting, then tiebreaks that keep exactly this order:
            // nudging one number could still sort them ahead of someone who has already gone.
            encounter.Participants.Remove(participant);
            var at = encounter.Participants.IndexOf(current);
            encounter.Participants.Insert(at, participant);
            participant.InitiativeRoll = current.InitiativeRoll;
            participant.TieBreak = current.TieBreak;
            CampaignRuntime.FixTieOrder(encounter, current.InitiativeRoll);
            encounter.TurnIndex = at;
            runtime.BeginTurn(participant);
            _raised.AddRange(runtime.RaiseTurnStart(participant.ActorId));
        }

        runtime.MarkEncounterDirty();
    }

    private readonly List<EventMessage> _raised = new();

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("TurnAdvance",
        new[] { EventMessage.Of("Turn.ActsNow", runtime.ActorTerm(ActorId), runtime.ActiveEncounter?.Round ?? 1) }.Concat(_raised),
        new[] { ActorId });
}

/// <summary>Takes a participant out of the initiative order (a dead monster, a creature that fled).
/// The actor stays in the campaign and at the table.</summary>
public sealed record RemoveParticipantCommand(string ActorId) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private bool _removed;

    public void Apply(CampaignRuntime runtime)
    {
        _removed = runtime.RemoveParticipant(ActorId);
        // Taken out on purpose: their player doesn't roll them straight back in.
        if (_removed && runtime.ActiveEncounter is { } encounter && !encounter.TakenOut.Contains(ActorId)) encounter.TakenOut.Add(ActorId);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => _removed && !TableInitiative.Used(runtime.System)
        ? SessionEvent.From("OrderLeft", new[] { EventMessage.Of("Initiative.LeftOrder", runtime.ActorTerm(ActorId)) }, new[] { ActorId })
        : SessionEvent.From("InitiativeRemoved",
        new[] { EventMessage.Of(_removed ? "Initiative.Removed" : "Initiative.NotIn", runtime.ActorTerm(ActorId)) },
        new[] { ActorId });
}

/// <summary>Ends the encounter: the order is closed (and kept with its end time), and conditions
/// with a round count expire, since combat is over; indefinite ones stay until removed.</summary>
public sealed record EndEncounterCommand : IRuntimeCommand, IFollowedByEvents
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private EncounterDocument? _ended;
    private SessionEvent? _closing;

    public void Apply(CampaignRuntime runtime)
    {
        _ended = runtime.EndEncounter();
        if (_ended == null)
        {
            return;
        }

        // What belonged to the fight ends with it: a roll still waited for, the last challenge's result, and an improvised move. A move closed now can be taken back; one
        // closed earlier no longer.
        runtime.Challenges.Forget();
        if (runtime.Stories.IsOpen) _closing = runtime.Stories.Finish();
        else runtime.Stories.Forget();

        foreach (var participant in _ended.Participants)
        {
            if (runtime.GetEntity(participant.ActorId) is { } e && e.Has<ActiveEffectsComponent>())
            {
                e.Get<ActiveEffectsComponent>().Effects.RemoveAll(effect => !effect.IsIndefinite);
            }
        }

        runtime.MarkAllHydratedActorsDirty();
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("EncounterEnded",
        new[] { _ended != null ? EventMessage.Of("Encounter.Ended", _ended.Round) : EventMessage.Of("Encounter.None") });

    IReadOnlyList<SessionEvent> IFollowedByEvents.EventsAfter(CampaignRuntime runtime) => _closing == null ? Array.Empty<SessionEvent>() : new[] { _closing };
}

/// <summary>The DM marks a creature dead (R3): through the table's rules, so it is no longer down or stable, its death-save
/// tally goes, and what it concentrated on or counted on its turns ends (<see cref="TableRules.Kill"/>).</summary>
public sealed record KillCommand(string ActorId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Killed";

    private bool _killed;

    public void Apply(CampaignRuntime runtime) =>
        _killed = runtime.GetEntity(ActorId) is { } e && TableRules.Kill(runtime, e, ActorId);

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        return SessionEvent.From("Killed", new[] { EventMessage.Of(_killed ? "Killed.Done" : "Killed.Already", name) }, new[] { ActorId });
    }
}

/// <summary>Brings a dead creature back (R3): not dead, down or stable, death saves reset, on at least one hit point
/// (<see cref="TableRules.Revive"/>). Removing the dead condition by hand left a character unconscious with its failed saves.</summary>
public sealed record ReviveCommand(string ActorId) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Revived";

    private bool _revived;

    public void Apply(CampaignRuntime runtime) =>
        _revived = runtime.GetEntity(ActorId) is { } e && TableRules.Revive(runtime, ActorId, e);

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        return SessionEvent.From("Revived", new[] { EventMessage.Of(_revived ? "Revived.Done" : "Revived.NotDead", name) }, new[] { ActorId });
    }
}

/// <summary>Takes back the last change to a creature's pools and conditions (R5): a damage number typed wrong, a condition put
/// on the wrong row. Refused, and logged as such, when something has changed the creature since; see <see cref="CampaignRuntime.Undo"/>.</summary>
/// <param name="UserId">Who asks. Only read when the change being taken back gave another actor's point back (a companion's reroll paid by its owner).</param>
/// <param name="AsGm">Whether the one asking is the GM. True by default, as the undo button has been the GM's; a player asking passes false and their id, and may take back a
/// change that paid from another actor's pool only when they own both.</param>
public sealed record UndoLastChangeCommand(string ActorId, string? UserId = null, bool AsGm = true) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds => _lenderId == null ? new[] { ActorId } : new[] { ActorId, _lenderId };

    private string? _undone;
    private bool _orderKept;
    private bool _refused;
    private string? _lenderId;

    public void Apply(CampaignRuntime runtime)
    {
        _undone = runtime.Undo(ActorId, UserId, AsGm);
        _refused = runtime.UndoRefused;
        _orderKept = _undone != null && runtime.OrderNotRestored;
        _lenderId = _undone != null ? runtime.UndoneLenderId : null;
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        var parts = new List<EventMessage> { _undone != null ? EventMessage.Of("Undo.Done", name) : EventMessage.Of(_refused ? "Undo.NotAllowed" : "Undo.Nothing", name) };
        // The change had moved the creature in the initiative order, and someone has been moved since: the order is left as it is now.
        if (_orderKept) parts.Add(EventMessage.Of("Undo.OrderKept", name));
        // What it had paid from another actor's pool is theirs again.
        if (_lenderId != null) parts.Add(EventMessage.Of("Undo.Returned", name, runtime.ActorTerm(_lenderId)));
        return SessionEvent.From("Undo", parts, AffectedActorIds);
    }
}

/// <summary>Gives the table a new copy of an actor's document after a change outside its live state (the DM revealed it, R1),
/// so every open table page reloads who it may see. The change itself is already stored.</summary>
public sealed record RefreshActorCommand(ActorDocument Actor, ActorVisibility? Revealed = null) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.RefreshDocument(Actor);

    // Players read the name they know it by: a stranger's public name, never the real one.
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("ActorVisibility",
        new[] { EventMessage.Of(Revealed switch { ActorVisibility.Known => "Visibility.Known", ActorVisibility.Unknown => "Visibility.Unknown", _ => "Visibility.Hidden" }, EventTerm.Actor(Actor.Id, Actor.Name)) },
        new[] { Actor.Id },
        new[] { EventMessage.Of("Visibility.Player", EventTerm.Actor(Actor.Id, Actor.NameFor(isDm: false))) });
}

/// <summary>Takes a deleted actor out of the live table: its entity and its place in the order go.</summary>
public sealed record RemoveActorCommand(string ActorId) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private object _name = string.Empty;

    public void Apply(CampaignRuntime runtime)
    {
        _name = runtime.ActorTerm(ActorId);
        runtime.RemoveActor(ActorId);
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("ActorLeft", new[] { EventMessage.Of("Actor.Left", _name) }, new[] { ActorId });
}

/// <summary>
/// Resolves and logs a dice roll (3.6) through whichever <see cref="IDiceRoller"/> the campaign's
/// system plugin provides (<see cref="StandardDiceRoller"/> if it doesn't override one). Doesn't
/// touch ECS state - the roll log lives on the live session, exactly like everything else 3.2
/// already logs - so <see cref="AffectedActorIds"/> is empty. What the system's <c>rolled</c> event then changes on the actor is a
/// change of the actor's own, which its undo takes back.
/// </summary>
/// <param name="Kind">What is rolled (<see cref="CheckGrading.KindOf"/>); an ordinary check when null.</param>
/// <param name="CriticalFrom">The lowest natural face that is a critical hit for this attack, when it is not the die's top face.</param>
public sealed record RollDiceCommand(string Expression, string? ActorId, string RollerUserId, bool IsSecret, string? Label = null, int? Dc = null, bool Nonlethal = false,
    RollLogEffect? CriticalEffect = null, string? Kind = null, int? CriticalFrom = null) : IRuntimeCommand
{
    /// <summary><see cref="Label"/> for readers in other languages (<see cref="RollLogEntry.About"/>, <see cref="RollLogEntry.Why"/>).</summary>
    public EventMessage? About { get; init; }
    public IReadOnlyList<EventMessage> Why { get; init; } = Array.Empty<EventMessage>();

    /// <summary>What the damage rolled does to whoever it hits (<see cref="RollLogEntry.Harm"/>).</summary>
    public RollHarm? Harm { get; init; }

    /// <summary>Where a script handler's dice roll (null: at random); a test gives it a fixed sequence.</summary>
    public IDiceSource? Dice { get; init; }

    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    // Populated by Apply, read back by Describe on the same command instance right after - a
    // command is applied exactly once by the single-writer loop, so there's no reentrancy risk.
    private DiceRollResult? _result;

    public void Apply(CampaignRuntime runtime)
    {
        _result = runtime.DiceRoller.Roll(Expression);
        Harm?.TypesOf(_result, runtime.System);
        var entry = new RollLogEntry
        {
            ActorId = ActorId,
            RollerUserId = RollerUserId,
            Expression = Expression,
            Result = _result.ToString(),
            Total = _result.Total,
            IsSecret = IsSecret,
            Label = Label,
            About = About,
            Why = Why.ToList(),
            Kept = _result.Kept.ToList(),
            Dropped = _result.Dropped.ToList(),
            Modifier = _result.Modifier,
            CheckDieIndex = _result.CheckDieIndex,
            Nonlethal = Nonlethal,
            Harm = Harm
        };
        // Against a DC, the roll says its degree (the system's checkRoll); a system without one leaves the entry as it was.
        // On the sheet as the table has it, so a condition the table holds counts in the grade as it does in the bonus.
        var passed = CheckGrading.Apply(entry, runtime.System, runtime.Resolver, ActorId != null && runtime.GetActorDocument(ActorId) is { } actor ? runtime.LiveSheetOf(actor) : null, Dc,
            Kind, CriticalFrom);
        // A critical success of an attack whose weapon has an effect says it; any other degree does not.
        CheckGrading.AttachEffect(entry, CriticalEffect);
        entry.Replay = new RollReplay { Kind = RollReplay.OfExpression, Dc = Dc, CriticalEffect = CriticalEffect, RollKind = Kind, CriticalFrom = CriticalFrom };
        _entry = entry;
        runtime.RecordRoll(entry);
        if (passed != null && ActorId != null && !IsSecret && TableEvents.Handles(runtime, "rolled"))
        {
            runtime.ApplyUndoably(ActorId, "DiceRoll", () => _heard = RolledEvents.Raise(runtime, entry, Kind ?? CheckGrading.Check, passed, Dice));
        }
    }

    private RollLogEntry? _entry;
    private IReadOnlyList<EventMessage> _heard = Array.Empty<EventMessage>();

    /// <summary>The label is a sentence of an improvised move ("Swings from the chandelier"), not the name of a roll, and the log says it as one.</summary>
    public bool Told { get; init; }

    /// <summary>The roll's id in the roll log, so whoever sent the command can show its result where it was asked for; null until it is made.</summary>
    public string? EntryId => _entry?.Id;

    /// <summary>What the roll came to; null until it is made.</summary>
    public int? Total => _entry?.Total;

    /// <summary>The roll as the log keeps it, for whoever sent the command to read; null until it is made.</summary>
    public RollLogEntry? Entry => _entry;

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        object roller = ActorId != null ? runtime.ActorTerm(ActorId) : EventTerm.User(RollerUserId);
        // The kinds of damage are the system's words, which the log's own line cannot translate inside a text: the roll itself says them.
        var dice = DiceExpressionParser.Say(Expression, null);
        var message = IsSecret
            ? EventMessage.Of("Roll.Secret", roller, dice)
            : _entry is { Outcome: { } degree, Dc: { } against }
                ? About != null ? EventMessage.Of("Roll.AboutDegree", roller, dice, _result?.Total, EventTerm.Degree(degree), against).With(Why.Prepend(About)) : EventMessage.Of("Roll.Degree", roller, Label ?? dice, dice, _result?.Total, EventTerm.Degree(degree), against)
            : About != null
                ? EventMessage.Of("Roll.About", roller, dice, _result?.Total).With(Why.Prepend(About))
            : Label != null && Told
                ? EventMessage.Of("Story.SaidDice", roller, Label, dice, _result?.Total)
            : Label != null
                ? EventMessage.Of("Roll.Labeled", roller, Label, dice, _result?.Total)
                : EventMessage.Of("Roll.Plain", roller, dice, _result?.Total);
        return SessionEvent.From("DiceRoll", _heard.Prepend(message), ActorId != null ? new[] { ActorId } : null);
    }
}

/// <summary>
/// Something was used that rolls nothing and only puts a condition on (a spell against a save, a grapple): it goes into the roll log as an entry with no dice, from which the GM rolls the
/// saves and confirms who gets it, as they deal a damage roll. Nothing changes on anyone here.
/// </summary>
public sealed record OfferConditionsCommand(string ActorId, string RollerUserId, string Label, RollHarm Harm) : IRuntimeCommand
{
    /// <summary><see cref="Label"/> for readers in other languages (<see cref="RollLogEntry.About"/>).</summary>
    public EventMessage? About { get; init; }

    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    /// <summary>The entry's id in the roll log; null until it is made.</summary>
    public string? EntryId { get; private set; }

    public void Apply(CampaignRuntime runtime)
    {
        Harm.NoDamage = true;
        var entry = new RollLogEntry { ActorId = ActorId, RollerUserId = RollerUserId, Label = Label, About = About, Harm = Harm };
        EntryId = entry.Id;
        runtime.RecordRoll(entry);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("DiceRoll",
        new[] { About != null ? EventMessage.Of("Roll.Offered", runtime.ActorTerm(ActorId)).With(new[] { About }) : EventMessage.Of("Roll.Offered", runtime.ActorTerm(ActorId), Label) }, new[] { ActorId });
}

/// <summary>
/// A roll made from the system's roll definitions (overhaul steps 4 and 6) for an actor at the table: made on the actor's live
/// sheet with the host's dice, recorded in the roll log with its outcome and mark, and what it asks of the actor applied as an
/// event's intents are (<see cref="TableEvents.Roll"/>). Undoable like damage, for what it changed.
/// </summary>
public sealed record MakeRollCommand(string ActorId, string RollerUserId, Codex.Rules.SheetRollRequest Request, bool IsSecret = false,
    IDiceSource? Dice = null, bool Nonlethal = false) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "DiceRoll";

    private TableEvents.Outcome _outcome = TableEvents.Outcome.None;
    private Codex.Rules.SheetRollResult? _rolled;

    /// <summary>Once applied: the roll, or null when it could not be made (<see cref="Failed"/> says why).</summary>
    public Codex.Rules.SheetRollResult? Rolled => _rolled;

    public string? Failed => _outcome.Failed;

    public void Apply(CampaignRuntime runtime)
    {
        _outcome = TableEvents.Roll(runtime, ActorId, Request, Dice ?? new RandomDiceSource(), out _rolled);
        if (_rolled is not { } roll) return;
        var entry = EntryOf(runtime, ActorId, RollerUserId, roll, IsSecret);
        entry.Nonlethal = Nonlethal;
        // What it takes to make the same roll again: left out when the roll did more than roll (a follow-up roll, or intents of its own), since a second
        // roll would stand beside what the first had already done.
        if (RollSpends.CanReplay(runtime.System, roll.Definition))
        {
            entry.Replay = new RollReplay
            {
                Kind = RollReplay.OfDefinition,
                RollKey = Request.Definition,
                Inputs = Request.Inputs.ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal),
                SuppliedBy = Request.SuppliedBy.ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal),
                OptIns = Request.OptIns.ToList()
            };
        }

        Entry = entry;
        runtime.RecordRoll(entry);
        _heard = RolledEvents.Raise(runtime, entry, roll.Definition, PassedOf(runtime.System, roll.Definition, roll.Outcome), Dice, roll: roll);
    }

    private IReadOnlyList<EventMessage> _heard = Array.Empty<EventMessage>();

    /// <summary>Whether a named roll's outcome passes; null when it has none.</summary>
    internal static bool? PassedOf(SystemDefinition? system, string? definition, string? named) =>
        system?.Rolls.FirstOrDefault(r => r.Key == definition)?.Outcomes.FirstOrDefault(o => o.Name == named) is { } outcome ? Codex.Rules.SheetRolls.Passes(outcome) : null;

    /// <summary>Once applied: the roll as logged, null when it could not be made.</summary>
    public RollLogEntry? Entry { get; private set; }

    /// <summary>The log entry for a roll made from a definition: the same for a roll and for one made again.</summary>
    internal static RollLogEntry EntryOf(CampaignRuntime runtime, string actorId, string rollerUserId, Codex.Rules.SheetRollResult roll, bool isSecret)
    {
        var pool = runtime.System?.Rolls.FirstOrDefault(r => r.Key == roll.Definition)?.Pool != null;
        var choices = Codex.Rules.SheetRolls.Choices(runtime.System, roll);
        return new RollLogEntry
        {
            ActorId = actorId,
            RollerUserId = rollerUserId,
            Expression = roll.Definition,
            Result = string.Join(" ", roll.Kept) + " = " + roll.Total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Total = (int)Math.Round(roll.Total),
            IsSecret = isSecret,
            // The bonuses the roller ticked are said in the label, so the table's log shows what counted.
            Label = Codex.Rules.RollBonusLabel.Of(EventTerm.RollWords(roll.Label ?? roll.Definition, choices), roll.Bonuses, pool),
            // The same words as parts, so each reader's log line can say them in their language; Label stays the English fallback.
            Name = roll.Label ?? roll.Definition,
            Choices = choices,
            Pool = pool,
            Bonuses = roll.Bonuses.Where(b => b.Ticked).Select(b => new RollLogBonus { Source = b.Source, Label = b.Label, Amount = b.Amount }).ToList(),
            Kept = roll.Kept.ToList(),
            Dropped = roll.Dropped.ToList(),
            Modifier = (int)Math.Round(roll.Modifier),
            Outcome = roll.Outcome,
            Mark = roll.Mark
        };
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var roller = runtime.ActorTerm(ActorId);
        var parts = new List<EventMessage>();
        if (_rolled is { } roll)
        {
            object label = new EventTerm(EventTerm.SystemKind, roll.Label ?? roll.Definition, runtime.System?.DisplayValue(roll.Label ?? roll.Definition) ?? roll.Definition);
            if (Entry is { Choices: { Count: > 0 } choices }) label = EventTerm.Roll(roll.Label ?? roll.Definition, choices);
            parts.Add(IsSecret ? EventMessage.Of("Roll.Secret", roller, roll.Definition)
                : roll.Outcome is { } outcome
                    ? EventMessage.Of("Roll.Outcome", roller, label, new EventTerm(EventTerm.SystemKind, outcome, runtime.System?.DisplayValue(outcome) ?? outcome), roll.Total)
                    : EventMessage.Of("Roll.Labeled", roller, label, roll.Definition, roll.Total));
        }

        if (!IsSecret) parts.AddRange(_outcome.Messages.Concat(_heard));
        else if (_outcome.Failed != null) parts.AddRange(_outcome.Messages);
        return SessionEvent.From("DiceRoll", parts.Count > 0 ? parts : new[] { EventMessage.Of("Sheet.Nothing", roller, Request.Definition) },
            _outcome.Touched.Count > 0 ? _outcome.Touched.Distinct().ToArray() : new[] { ActorId });
    }
}

/// <summary>
/// One check on its own, for the GM's "ask for a check" (docs/HAZARDS_DESIGN.md section 12): made through <see cref="CampaignRuntime.Checks"/>, so it
/// reads the actor's live sheet, rolls the system's check die and records the roll. A secret check is a GM-only line in the log, which the
/// players' view leaves out whole.
/// </summary>
public sealed record MakeCheckCommand(CheckRequest Request, string RollerUserId) : IRuntimeCommand
{
    /// <summary>A stat block that does not print the number is read for the nearest one instead of asking the GM for it (<see cref="CheckService.MakeWithFallback"/>).</summary>
    public bool Fallback { get; init; }

    // Changes no actor state (it only records a roll), as RollDiceCommand: the actor is not marked dirty or re-persisted.
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private CheckResult? _result;

    /// <summary>Once applied: what the check came to.</summary>
    public CheckResult? Result => _result;

    public void Apply(CampaignRuntime runtime)
    {
        _result = Fallback ? runtime.Checks.MakeWithFallback(Request, RollerUserId) : runtime.Checks.Make(Request, RollerUserId);
        // The GM's check can be made again (a hazard's own step checks write no replay: the hazard's ledger holds what they decided).
        if (_result.Logged is { } logged)
        {
            logged.Replay = new RollReplay
            {
                Kind = RollReplay.OfCheck, Check = Request.Check, CheckKind = Request.Kind?.ToString(), Dc = Request.Dc, Bonus = Request.Bonus ?? (_result.Bonus is { Source: CheckBonusSource.Typed } found ? found.Value : null), Dice = Request.Dice,
                OptIns = Request.OptIns.ToList()
            };
            if (_result.Outcome is { } outcome && !logged.IsSecret && TableEvents.Handles(runtime, "rolled"))
            {
                runtime.ApplyUndoably(Request.ActorId, "DiceRoll", () => _heard = RolledEvents.Raise(runtime, logged, KindOf(_result), outcome.Passed, dc: Request.Dc));
            }
        }
    }

    private IReadOnlyList<EventMessage> _heard = Array.Empty<EventMessage>();

    internal static string KindOf(CheckResult result) => result.Spec?.Kind == CheckKind.Save ? CheckGrading.Save : CheckGrading.Check;

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("DiceRoll", _heard.Prepend(CheckMessages.Of(runtime, Request, _result)), new[] { Request.ActorId });
}

/// <summary>What a check says in the log: the one sentence <see cref="MakeCheckCommand"/> writes, and the hazard commands write for each check they make.
/// A secret check names its check as a GM-only term, so the players' log leaves the whole message out.</summary>
internal static class CheckMessages
{
    public static EventMessage Of(CampaignRuntime runtime, CheckRequest request, CheckResult? result)
    {
        var actor = runtime.ActorTerm(request.ActorId);
        var label = result?.Spec?.Label ?? request.Check;
        object shown = request.Secret ? EventTerm.GmOnly(label) : result?.Spec switch
        {
            { Kind: CheckKind.Skill, Key.Length: > 0 } skill => new EventTerm(EventTerm.SkillKind, skill.Key, label),
            { Kind: CheckKind.Save } save => new EventTerm(EventTerm.SaveKind, save.Key, label),
            { Kind: CheckKind.Attribute } attribute => new EventTerm(EventTerm.AttributeKind, attribute.Key, label),
            _ => new EventTerm(EventTerm.SystemKind, label, runtime.System?.DisplayValue(label) ?? label)
        };
        EventMessage message;
        if (result == null || result.Failed is CheckFailure.UnknownActor or CheckFailure.BadDice)
        {
            message = EventMessage.Of("Check.Failed", actor, shown);
        }
        else if (result.Failed == CheckFailure.Unresolved)
        {
            message = EventMessage.Of("Check.Unresolved", actor, shown);
        }
        else if (result.Failed != CheckFailure.None)
        {
            message = EventMessage.Of("Check.NeedsBonus", actor, shown);
        }
        else if (result.Spec?.Kind == CheckKind.ArmorClass)
        {
            // The fourth argument is not in the sentence: it carries the GM-only mark of a secret read, so the players' log leaves it out.
            message = EventMessage.Of("Check.ArmorClass", actor, result.Total, result.Dc?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-", shown);
        }
        else if (result.Spec?.Kind == CheckKind.Passive)
        {
            message = EventMessage.Of("Check.Passive", actor, shown, result.Total, result.Dc?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-");
        }
        else if (result.Outcome is { } outcome)
        {
            var said = outcome.Key is ActorChecks.Success or ActorChecks.Failure
                ? EventMessage.Of("Check.Outcome." + (outcome.Passed ? "Success" : "Failure"))
                : EventMessage.Of("Check.Outcome.Other", outcome.Key is "criticalSuccess" or "criticalFailure" ? EventTerm.Degree(outcome.Key) : new EventTerm(EventTerm.SystemKind, outcome.Key, runtime.System?.DisplayValue(outcome.Key) ?? outcome.Key));
            message = EventMessage.Of("Check.Made", actor, shown, result.Total, result.Dc).With(new[] { said });
        }
        else
        {
            message = EventMessage.Of("Roll.Plain", actor, shown, result.Total);
        }

        return message;
    }
}

/// <summary>Appends a DM/player quick note to the live session (3.7) - reuses the same
/// <see cref="SessionDocument.Notes"/> list the recap editor (4.1) will read from, rather than a
/// separate combat-log-only notes concept. With a speaker it is a line of dialogue; the event then names
/// the speaker's id, so a player who can't see them doesn't get it. The runtime stamps the encounter,
/// round and acting combatant, so a note written mid-fight says when it happened without anyone typing it.</summary>
public sealed record AddSessionNoteCommand(
    string AuthorId,
    string Text,
    bool IsSecret,
    string? SpeakerActorId = null,
    NoteKind Kind = NoteKind.Note,
    IReadOnlyList<string>? WithActorIds = null) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.AddSessionNote(new SessionNote
    {
        AuthorId = AuthorId,
        Text = Text,
        IsSecret = IsSecret,
        Kind = Kind,
        SpeakerActorId = SpeakerActorId,
        WithActorIds = SpeakerActorId == null ? new List<string>() : (WithActorIds ?? Array.Empty<string>()).Where(id => id != SpeakerActorId).Distinct().ToList()
    });

    // The note's words stay out of the event log: they are in the notes list, read per viewer, and a note
    // corrected or removed later would otherwise live on here unchanged.
    public SessionEvent Describe(CampaignRuntime runtime) => SessionNoteEvents.Describe(IsSecret, "Added", Kind, SpeakerActorId);
}

/// <summary>Corrects a table note's words or kind. Only its author or the DM may; anyone else's edit is ignored.</summary>
public sealed record EditSessionNoteCommand(string NoteId, string EditorId, bool EditorIsDm, string Text, NoteKind Kind) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private SessionNote? _edited;

    public void Apply(CampaignRuntime runtime) => _edited = runtime.EditSessionNote(NoteId, EditorId, EditorIsDm, Text, Kind);

    public SessionEvent Describe(CampaignRuntime runtime) => SessionNoteEvents.Describe(_edited is { IsSecret: true }, _edited == null ? "Unchanged" : "Corrected", Kind, _edited?.SpeakerActorId);
}

/// <summary>Takes a table note out of the session. Only its author or the DM may.</summary>
public sealed record DeleteSessionNoteCommand(string NoteId, string EditorId, bool EditorIsDm) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private SessionNote? _removed;

    public void Apply(CampaignRuntime runtime) => _removed = runtime.DeleteSessionNote(NoteId, EditorId, EditorIsDm);

    public SessionEvent Describe(CampaignRuntime runtime) => SessionNoteEvents.Describe(_removed is { IsSecret: true }, _removed == null ? "InPlace" : "Removed", _removed?.Kind ?? NoteKind.Note, _removed?.SpeakerActorId);
}

/// <summary>The one shape every note event takes: type "Note" (which the recap digest skips, since it reads the notes
/// themselves), no words and no names, and the speaker's id so a player who can't see them doesn't get the event.</summary>
/// <summary>Writes, changes or (empty) takes off the note on a roll of the live log. Only whoever rolled it or the GM may; anyone else's is ignored. The roll itself is not touched.</summary>
public sealed record SetRollNoteCommand(string RollId, string EditorId, bool EditorIsDm, string Text) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    private string _verb = "Unchanged";

    // A note on a roll the players do not see is not told to them either.
    private bool _secret;

    public static bool MayWrite(RollLogEntry entry, string userId, bool isDm) => isDm || (userId.Length > 0 && entry.RollerUserId == userId);

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.FindRoll(RollId) is not { } entry || !MayWrite(entry, EditorId, EditorIsDm)) return;
        _secret = entry.IsSecret || (entry.ActorId is { } actor && runtime.GetActorDocument(actor) is { Visibility: ActorVisibility.Hidden });
        var text = TextLimits.Cut(Text.Trim(), RollNoteText.MaxChars);
        if (text == (entry.Note?.Text ?? string.Empty)) return;
        _verb = text.Length == 0 ? "Removed" : entry.Note == null ? "Added" : "Corrected";
        entry.Note = text.Length == 0 ? null : new RollNoteText(text, EditorId, entry.Note != null);
        runtime.RollChanged(entry);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionNoteEvents.Describe(_secret, _verb, NoteKind.Note, null);
}

internal static class SessionNoteEvents
{
    public static SessionEvent Describe(bool secret, string verb, NoteKind kind, string? speakerActorId)
    {
        var noun = speakerActorId != null
            ? "Note.Noun.Quote"
            : kind switch { NoteKind.Clue => "Note.Noun.Clue", NoteKind.Loot => "Note.Noun.Loot", NoteKind.Ruling => "Note.Noun.Ruling", NoteKind.FollowUp => "Note.Noun.FollowUp", _ => "Note.Noun.Note" };
        var message = EventMessage.Of("Note." + verb + (secret ? "Secret" : "")).With(new[] { EventMessage.Of(noun) });
        return SessionEvent.From("Note", new[] { message }, speakerActorId == null ? null : new[] { speakerActorId });
    }
}

/// <summary>Hydrates an already-persisted <see cref="ActorDocument"/> into the already-running
/// runtime (3.7 "quick-add monsters from packs") - <see cref="CampaignRuntime.Hydrate"/> itself
/// only runs once, at startup, before any command is enqueued; an actor added mid-session, from
/// wherever it was created, has to go through the same single-writer loop as everything else.</summary>
public sealed record HydrateActorCommand(ActorDocument Actor) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { Actor.Id };

    public void Apply(CampaignRuntime runtime) => runtime.HydrateOne(Actor);

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("ActorJoined", new[] { EventMessage.Of("Actor.Joined", EventTerm.Actor(Actor.Id, Actor.Name)) }, new[] { Actor.Id });
}

/// <summary>Logs that the DM revealed a secret of a shared wiki page to the party, while a session is on: the table sees
/// it happen, and the recap has it. Changes nothing in the world; the page itself was saved before this was sent. Only the
/// page's title is logged, never the secret's words, and only for a page the party can already open.</summary>
public sealed record LogWikiRevealCommand(string PageTitle) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("WikiReveal", new[] { EventMessage.Of("Wiki.Revealed", PageTitle) });
}

/// <summary>Logs that a player changed a choice a feature left them (an expertise pick, a skill) on their sheet while a session is on,
/// so the table sees it and the recap has it. Changes nothing in the world: the sheet is saved on its own. Only the feature's name and the
/// names of the picks are logged. Players who can't see the character don't get the event.</summary>
public sealed record LogChoiceChangedCommand(string ActorId, string ActorName, string Feature, string Picks) : IRuntimeCommand
{
    // The event names the character, but the command writes nothing to it: the sheet is saved on its own.
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("ChoiceChanged", new[] { EventMessage.Of("Actor.ChoiceChanged", EventTerm.Actor(ActorId, ActorName), Feature, Picks) }, new[] { ActorId });
}

/// <summary>
/// Raises one of the system's declared events on an actor at the table (overhaul step 6): <c>sessionEnd</c> with the answers,
/// <c>advance</c>, a custom one (<c>assist</c>), or an intent the GM makes directly (<c>mark</c> harm, <c>adjust</c> stress).
/// The handler's intents are applied as <see cref="TableEvents"/> says, and can be undone like damage.
/// </summary>
/// <param name="Dice">Where a script handler rolls; null: at random.</param>
public sealed record RaiseEventCommand(string ActorId, string Type, IReadOnlyDictionary<string, object?> Fields, IDiceSource? Dice = null) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "SheetEvent";

    private TableEvents.Outcome _outcome = TableEvents.Outcome.None;

    /// <summary>Once applied: why the handler could not run, or null.</summary>
    public string? Failed => _outcome.Failed;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.System is not { SheetKinds.Count: > 0 } system || !Codex.Rules.SheetEvents.Handles(system, Type)) return;
        _outcome = TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent(Type, Fields), Dice);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => Describe(runtime, "SheetEvent", ActorId, _outcome);

    internal static SessionEvent Describe(CampaignRuntime runtime, string type, string actorId, TableEvents.Outcome outcome) =>
        SessionEvent.From(type, outcome.Messages.Count > 0 ? outcome.Messages : new[] { EventMessage.Of("Sheet.Nothing", runtime.ActorTerm(actorId), type) },
            outcome.Touched.Count > 0 ? outcome.Touched.Distinct().ToArray() : new[] { actorId });
}

/// <summary>Spends or regains one or more points of an expendable pool (a spell slot level, a feature's uses). A spend larger
/// than what is left is refused and changes nothing (<see cref="Failed"/> says so, and the log says it was refused), so two
/// people spending the last point at once cannot both succeed; a regain stops at the pool's maximum. <paramref name="Label"/>
/// is what the log calls it ("level 3 spell slot").</summary>
public sealed record AdjustResourceCommand(string ActorId, string PoolName, int Delta, string Label) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => Delta < 0 ? "ResourceSpent" : "ResourceRegained";

    /// <summary>Whether the runtime ran it (false until then, and when the table closed first).</summary>
    public bool Applied { get; private set; }

    /// <summary>Once applied: why the spend was refused (not enough left), or null.</summary>
    public string? Failed { get; private set; }

    /// <summary>The ability whose Use button this is, which its script hears (<see cref="Codex.Rules.AbilityScripts.OnUsed"/>); null for a number changed by hand.</summary>
    public Codex.Rules.AbilityRef? UseOf { get; init; }

    private TableEvents.Outcome _used = TableEvents.Outcome.None;

    /// <summary>Applied and not refused: the points were spent or regained.</summary>
    public bool Succeeded => Applied && Failed == null;

    public void Apply(CampaignRuntime runtime)
    {
        Applied = true;
        if (runtime.GetEntity(ActorId) is not { } e) return;
        var before = e.Has<Codex.Rules.Components.ResourcePoolComponent>() && e.Get<Codex.Rules.Components.ResourcePoolComponent>().Pools.TryGetValue(PoolName, out var was) ? was : (int?)null;
        if (!runtime.World.AdjustResource(e, PoolName, Delta, key => TableRules.MaxKeyOf(runtime, key)))
        {
            Failed = $"Not enough {PoolName} left to spend {-Delta}.";
            return;
        }

        // One prepared slot's counter (slots_2_s1) moves its level's count (slots_2) by what it really moved, in the same step, so the two never disagree and one undo puts both back.
        if (before is { } start && !PoolName.EndsWith("_Max", StringComparison.Ordinal)
            && runtime.System?.SheetRules?.SlotPools.FirstOrDefault(p => p.TryPrepared(PoolName, out _, out _)) is { } rule && rule.TryPrepared(PoolName, out var level, out _)
            && e.Get<Codex.Rules.Components.ResourcePoolComponent>().Pools.TryGetValue(PoolName, out var now) && now != start)
        {
            runtime.World.AdjustResource(e, rule.KeyFor(level), now - start, key => TableRules.MaxKeyOf(runtime, key));
        }

        if (UseOf is { } ability) _used = TableScripts.Raise(runtime, ActorId, Codex.Rules.AbilityScripts.OnUsed, only: ability);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From(
        Delta < 0 ? "ResourceSpent" : "ResourceRegained",
        _used.Messages.Prepend(EventMessage.Of(Failed != null ? "Resource.Refused" : Delta < 0 ? "Resource.Used" : "Resource.Regained", runtime.ActorTerm(ActorId), Math.Abs(Delta), EventTerm.Slot(PoolName, Label))),
        new[] { ActorId });
}

/// <summary>A track of the system's own changed by hand at the table (stress marked, harm written down or cleared): one direct intent on the actor's live sheet, so
/// overflow and pushing up follow the rules as they do on the sheet page.</summary>
public sealed record ChangeTrackCommand(string ActorId, Codex.Rules.SheetIntent Intent) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "ResourceSpent";

    private TableEvents.Outcome _done = TableEvents.Outcome.None;

    public void Apply(CampaignRuntime runtime) => _done = TableEvents.Do(runtime, ActorId, Intent, null);

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("ResourceSpent", _done.Messages, new[] { ActorId });
}

/// <summary>The Use button of an ability that costs nothing: its script hears it (<see cref="Codex.Rules.AbilityScripts.OnUsed"/>).</summary>
public sealed record UseAbilityCommand(string ActorId, Codex.Rules.AbilityRef Ability) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "ResourceSpent";

    private TableEvents.Outcome _used = TableEvents.Outcome.None;

    public void Apply(CampaignRuntime runtime) => _used = TableScripts.Raise(runtime, ActorId, Codex.Rules.AbilityScripts.OnUsed, only: Ability);

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("ResourceSpent",
        _used.Messages.Prepend(EventMessage.Of("Script.Used", runtime.ActorTerm(ActorId), EventTerm.Source(Ability.Name))), new[] { ActorId });
}

/// <summary>A rest: refills the named slot pools, then applies whatever the system's rest rule of that
/// name says (hit points, temporary hit points, hit dice, exhaustion, conditions).</summary>
public sealed record RestCommand(string ActorId, string RestName, IReadOnlyList<string> PoolNames) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Rest";

    private List<EventMessage> _happened = new();

    // What the system's own handler did: sentences of their own, which come after the line about the rest or moment.
    private readonly List<EventMessage> _said = new();

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is not { } e) return;
        _happened = TableRules.Rest(runtime, ActorId, e, RestName, PoolNames);
        // Valued conditions that fall at this rest (value.decrease); the rest's own exhaustionDelta is left out when Exhaustion has one.
        _happened.AddRange(TableRules.DecreaseConditions(runtime, ActorId, e, RestName, nested: true));
        // The creature's own conditions that last until this rest (a status's EndsAt, or a campaign condition on its sheet list whose entry ends here).
        _happened.AddRange(TableRules.EndAtMoment(runtime, ActorId, e, RestName));

        // The feature counters that name this rest refill by their own rules: all, a part, or a roll.
        _happened.AddRange(TableRules.RefillCounters(runtime, ActorId, e, RestName));
        if (TableEvents.Handles(runtime, "rest"))
        {
            _said.AddRange(TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent("rest",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = RestName })).Messages);
        }

        _said.AddRange(TableScripts.Raise(runtime, ActorId, Codex.Rules.AbilityScripts.OnMoment, new Dictionary<string, object?> { ["name"] = RestName }).Messages);
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Rest",
        _said.Prepend(EventMessage.Of(_happened.Count > 0 ? "Rest.TookWith" : "Rest.Took", runtime.ActorTerm(ActorId), EventTerm.Rest(RestName)).With(_happened)),
        new[] { ActorId });
}

/// <summary>A moment that is not a rest (dawn, called by the GM; or one the system declares) comes for a creature: the feature counters
/// that refill at it do so (all, a part, or a roll), the system's event handler of the same name runs when it has one, and the log says
/// what came back. Undoable like a rest. No rest rule runs: a moment is not a rest the system names.</summary>
public sealed record MomentCommand(string ActorId, string Moment) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Rest";

    private List<EventMessage> _happened = new();

    // What the system's own handler did: sentences of their own, which come after the line about the rest or moment.
    private readonly List<EventMessage> _said = new();

    /// <summary>Once applied: the moment is a choice a script offers (scope offer), which only <see cref="TakeOfferCommand"/> takes; nothing was done.</summary>
    public bool Refused { get; private set; }

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.GetEntity(ActorId) is not { } e) return;
        // An offered moment run by hand would do its handler (spend the points) without taking back what it is the choice in place of.
        if (Codex.Rules.SystemMoments.Find(runtime.System, Moment) is { OfferOnly: true })
        {
            Refused = true;
            return;
        }

        // The feature counters that name this moment refill by their own rules: all, a part, or a roll.
        _happened = TableRules.RefillCounters(runtime, ActorId, e, Moment);
        // Valued conditions that fall at this moment (value.decrease).
        _happened.AddRange(TableRules.DecreaseConditions(runtime, ActorId, e, Moment, nested: true));
        // The creature's own conditions that last until this moment (dawn, dailyPrep...), counted down or ended.
        _happened.AddRange(TableRules.EndAtMoment(runtime, ActorId, e, Moment));
        // The slot pools that recover at it (slotPools[].recoversOn names a declared moment) fill to their maximum, as a rest fills them.
        if (e.Has<Codex.Rules.Components.ResourcePoolComponent>())
        {
            var slotKeys = Codex.Rules.SystemMoments.SlotKeysRecoveredAt(runtime.System, e.Get<Codex.Rules.Components.ResourcePoolComponent>().Pools.Keys, Moment);
            if (slotKeys.Count > 0) _happened.AddRange(TableRules.RefillSlots(runtime, e, slotKeys));
        }

        // Then the system's own handler for it, when it has one (a sheet kind's system: armor boxes reset at "loadChosen"). The handlers are the party's, so a
        // companion or familiar (partyMember: false) gets none of them, only the recoveries above.
        if (TableEvents.Handles(runtime, Moment) && (runtime.GetActorDocument(ActorId)?.Sheet is not { } sheet || Codex.Rules.SystemMoments.RunsHandler(runtime.System, sheet)))
        {
            _said.AddRange(TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent(Moment, new Dictionary<string, object?>(StringComparer.Ordinal))).Messages);
        }

        // By the key the system writes, whatever case the caller used, so a script can compare it.
        _said.AddRange(TableScripts.Raise(runtime, ActorId, Codex.Rules.AbilityScripts.OnMoment,
            new Dictionary<string, object?> { ["name"] = Codex.Rules.SystemMoments.Find(runtime.System, Moment)?.Key ?? Moment }).Messages);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var actor = runtime.ActorTerm(ActorId);
        // The moment is told as a term (a rest by its name, a declared moment through the system's translation), as the ending lines say it, so a Russian or Hebrew log is not half English.
        var moment = TableRules.MomentTerm(runtime, Moment);
        if (Refused) return SessionEvent.From("Rest", new[] { EventMessage.Of("Offer.NotAButton", actor, moment) }, new[] { ActorId });
        var message = string.Equals(Moment, Codex.Rules.FeatureRecovery.Dawn, StringComparison.OrdinalIgnoreCase)
            ? (_happened.Count > 0 ? EventMessage.Of("Rest.DawnWith", actor).With(_happened) : EventMessage.Of("Rest.Dawn", actor))
            : (_happened.Count > 0 ? EventMessage.Of("Rest.MomentWith", actor, moment).With(_happened) : EventMessage.Of("Rest.Moment", actor, moment));
        return SessionEvent.From("Rest", _said.Prepend(message), new[] { ActorId });
    }
}

/// <summary>
/// The creature's owner or the GM takes an offer a script made after an event (<c>offer { moment }</c>, a declared moment of scope <c>offer</c>): what that event's handler
/// did to the creature is undone (its own changes only: the damage before it and anything after it stay), and the system's event handler of the moment's name runs in its
/// place. One undoable step, so Undo brings back what the handler had done. Refused, and said so in the log, when the offer is no longer the creature's last change (another
/// change came, or someone took it first).
/// </summary>
public sealed record TakeOfferCommand(string ActorId, string Moment) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "SheetEvent";

    private TableEvents.Outcome _outcome = TableEvents.Outcome.None;

    /// <summary>Once applied: whether the offer was still there, and was taken.</summary>
    public bool Taken { get; private set; }

    private bool _deathUndone;

    public void Apply(CampaignRuntime runtime)
    {
        // The creature as it stands, to put back whole if the moment's handler does nothing (the points were spent or taken away since the offer was made, say, which
        // the offer's own check of "still the last change" cannot see): a choice that gives nothing must not take the rise back for free.
        var standing = runtime.StateOf(ActorId);
        if (!runtime.TakeOffer(ActorId, Moment, out _deathUndone)) return;
        var reverted = runtime.StateOf(ActorId);
        if (TableEvents.Handles(runtime, Moment)) _outcome = TableEvents.Raise(runtime, ActorId, new Codex.Rules.SheetEvent(Moment, new Dictionary<string, object?>(StringComparer.Ordinal)));
        var done = runtime.StateOf(ActorId);
        if (standing != null && reverted != null && done != null && done.SameAs(reverted) && done.SheetKeysChangedFrom(reverted).Count == 0)
        {
            runtime.RestoreState(ActorId, standing);
            _outcome = TableEvents.Outcome.None;
            _deathUndone = false;
            return;
        }

        Taken = true;
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = runtime.ActorTerm(ActorId);
        if (!Taken) return SessionEvent.From("SheetEvent", new[] { EventMessage.Of("Offer.Gone", name) }, new[] { ActorId });
        var label = Codex.Rules.SystemMoments.Find(runtime.System, Moment)?.Label ?? Moment;
        var parts = new List<EventMessage> { EventMessage.Of("Offer.Taken", name, new EventTerm(EventTerm.SystemKind, label, runtime.System?.DisplayValue(label) ?? label)) };
        parts.AddRange(_outcome.Messages);
        if (_deathUndone) parts.Add(EventMessage.Of("Offer.DeathUndone", name));
        return SessionEvent.From("SheetEvent", parts, _outcome.Touched.Count > 0 ? _outcome.Touched.Append(ActorId).Distinct().ToArray() : new[] { ActorId });
    }
}

/// <summary>
/// A character-sheet save made while the table is live (F2). The runtime owns the hydrated copy of
/// the actor, so the sheet cannot store its own copy without reverting table damage and being
/// reverted by the next turn; instead the edit is merged onto the runtime's copy and the entity is
/// re-hydrated. <paramref name="BaselineSheet"/> is the sheet as the page loaded it: a field the
/// editor left as it was keeps its live value (HP the table changed since), a field it changed wins.
/// Throws <see cref="UnauthorizedAccessException"/> when <paramref name="Access"/> may not edit the actor.
/// </summary>
public sealed record ReplaceActorCommand(
    ActorDocument Edited,
    IReadOnlyDictionary<string, object>? BaselineSheet,
    CampaignAccess Access,
    SystemDefinition? System) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { Edited.Id };

    public void Apply(CampaignRuntime runtime) => runtime.ReplaceActor(Edited, BaselineSheet, Access, System);

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("SheetEdited", new[] { EventMessage.Of("Sheet.Edited", runtime.ActorTerm(Edited.Id)) }, new[] { Edited.Id });
}

/// <summary>The arguments of log messages that name something rather than count it.</summary>
internal static class LogTerms
{
    /// <summary>The source to name in the log ("from the trap"), or null for none. The table sends no source when a
    /// person just pressed the button: whoever clicked is not where the damage came from.</summary>
    public static object? Source(CampaignRuntime runtime, string? sourceId) =>
        string.IsNullOrWhiteSpace(sourceId) ? null : runtime.ActorTerm(sourceId);

    /// <summary>A resource pool by key, with the system's English label.</summary>
    public static EventTerm Resource(CampaignRuntime runtime, string key) =>
        EventTerm.Resource(key, runtime.System?.Resources.FirstOrDefault(r => r.Key == key)?.Label ?? key);
}

/// <summary>An event that is the campaign's (overhaul step 7): a clock ticked (<c>adjust { clock, by }</c>), a faction's status
/// moved, or a declared event with no actor whose handlers act on the campaign's objects. GM only, which the caller checks.</summary>
public sealed record CampaignEventCommand(string Type, IReadOnlyDictionary<string, object?> Fields) : IRuntimeCommand
{
    private TableEvents.Outcome _outcome = TableEvents.Outcome.None;

    public IReadOnlyCollection<string> AffectedActorIds => _outcome.Touched;

    /// <summary>Once applied: why the handler could not run, or null.</summary>
    public string? Failed => _outcome.Failed;

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.System is not { } system || !Codex.Rules.SheetEvents.Handles(system, Type)) return;
        _outcome = TableEvents.RaiseOnCampaign(runtime, new Codex.Rules.SheetEvent(Type, Fields));
    }

    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("Campaign", _outcome.Messages.Count > 0 ? _outcome.Messages : new[] { EventMessage.Of("Campaign.Nothing", Type) },
            _outcome.Touched.Count > 0 ? _outcome.Touched.Distinct().ToArray() : null);
}

/// <summary>The table takes another definition of its system: the campaign's own conditions changed (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.7). Sent through the table's loop so no
/// command sees half of the change. It is not undoable and writes no line to the log: it is not something that happened at the table.</summary>
public sealed record UseDefinitionCommand(SystemDefinition Definition) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.UseDefinition(Definition);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Campaign", new[] { EventMessage.Of("Campaign.Unchanged") });
}

/// <summary>The table takes the campaign's library again: its homebrew changed. Like <see cref="UseDefinitionCommand"/>, through the loop, not undoable and not logged.</summary>
public sealed record UseEntriesCommand(Codex.Rules.IEntryResolver Entries) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.UseEntries(Entries);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Campaign", new[] { EventMessage.Of("Campaign.Unchanged") });
}

/// <summary>The GM changing the campaign's objects themselves (a clock added, renamed or resized; a faction added): the edit
/// runs on the table's copy and returns false to change nothing. <see cref="Said"/> is what the log says; a message about
/// something kept for the GM names it with <see cref="EventTerm.GmOnly"/>.</summary>
public sealed record EditCampaignObjectsCommand(Func<Dictionary<string, object>, bool> Edit, EventMessage Said) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    /// <summary>Once applied: whether the edit changed anything.</summary>
    public bool Changed { get; private set; }

    public void Apply(CampaignRuntime runtime)
    {
        var state = runtime.CampaignObjectState;
        var before = Codex.Rules.CampaignObjects.Copy(state);
        Changed = Edit(state);
        if (!Changed) return;
        foreach (var key in state.Keys.Union(before.Keys).Where(k => !Codex.Rules.YamlValues.SameValue(state.GetValueOrDefault(k), before.GetValueOrDefault(k))).ToList())
        {
            runtime.CampaignKeyWritten(key);
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Campaign", new[] { Changed ? Said : EventMessage.Of("Campaign.Unchanged") });
}
