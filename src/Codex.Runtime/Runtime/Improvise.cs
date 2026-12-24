using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;

namespace Codex.Runtime;

/// <summary>A check as the GM picks it: the kind and the key on the sheet.</summary>
public sealed record CheckChoice(CheckKind Kind, string Key);

/// <summary>What an improvised action does to whoever it hits: damage, a condition, or both. <see cref="Rounds"/> below one lasts until removed; <see cref="Escape"/> is the
/// check that takes the condition off. A valued condition goes up by one and has neither.</summary>
public sealed record ImprovisedHarm(EffectDamage? Damage = null, string? Condition = null, int Rounds = 0, EffectEscape? Escape = null)
{
    public bool IsNothing => Damage == null && string.IsNullOrWhiteSpace(Condition);
}

/// <summary>
/// An action no rule covers, as the GM describes it (a half-orc throws a goblin at his friends): who tries it, what they roll, and what it does.
/// The roll is made against a fixed number (<see cref="Dc"/>: all the targets are hit, or none), or against each target's own roll of <see cref="Against"/>
/// (those it beats are hit; a tie does not beat). <see cref="OnFailure"/> happens to the one who tried, when nothing came of it.
/// </summary>
public sealed record Improvisation(string Name, string ActorId, CheckChoice Check, int? Dc, CheckChoice? Against, IReadOnlyList<string> TargetIds,
    ImprovisedHarm OnSuccess, ImprovisedHarm? OnFailure = null)
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
}

/// <summary>What the last improvised action came to. <see cref="CanUndo"/>: nothing it changed has been changed since, so all of it can be taken back at once.</summary>
public sealed record ImproviseOutcome(Improvisation Plan, bool Worked, int Total, bool CanUndo);

/// <summary>The improvised action that waits for its player's roll, and the undo of the last one made. Kept only while the table runs.</summary>
internal sealed class ImproviseDesk(CampaignRuntime runtime)
{
    private ImproviseOutcome? _last;
    private IReadOnlyList<(string ActorId, object Token)> _changes = Array.Empty<(string, object)>();

    /// <summary>One at a time: a new one takes the place of one still waiting.</summary>
    public Improvisation? Asked { get; set; }

    public ImproviseOutcome? Outcome() => _last == null ? null : _last with { CanUndo = CanUndo };

    private bool CanUndo => _changes.Count > 0 && _changes.All(c => ReferenceEquals(runtime.UndoToken(c.ActorId), c.Token));

    public void Made(ImproviseOutcome outcome, IReadOnlyList<(string ActorId, object Token)> changes)
    {
        _last = outcome;
        _changes = changes;
    }

    /// <summary>Takes back everything the action changed, or nothing: the creatures it was taken back on, or null when it is not the last one or something has changed since.</summary>
    public (string Name, IReadOnlyList<string> ActorIds)? Undo(string id)
    {
        if (_last?.Plan.Id != id || !CanUndo) return null;
        var undone = (_last.Plan.Name, (IReadOnlyList<string>)_changes.Select(c => c.ActorId).ToList());
        foreach (var (actorId, _) in _changes.Reverse()) runtime.Undo(actorId);
        _last = null;
        _changes = Array.Empty<(string, object)>();
        return undone;
    }

    /// <summary>The creature left the table: an action it was asked to roll for goes with it.</summary>
    public void Left(string actorId)
    {
        if (Asked?.ActorId == actorId) Asked = null;
    }
}

/// <summary>The GM asks the one who tries it to roll. Nothing has happened yet, so the log says nothing.</summary>
public sealed record AskImproviseCommand(Improvisation Plan) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.Improvising.Asked = ImproviseCommand.Checked(runtime, Plan);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Improvise", Array.Empty<EventMessage>());
}

/// <summary>The GM takes the request back before the roll.</summary>
public sealed record CancelImproviseCommand(string Id) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.Improvising.Asked?.Id == Id) runtime.Improvising.Asked = null;
    }

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Improvise", Array.Empty<EventMessage>());
}

/// <summary>
/// Rolls an improvised action and does what it does, as one: one line in the log, one undo (<see cref="UndoImproviseCommand"/>). With a <see cref="Plan"/> the GM rolls at
/// once; without one it is the roll for the request <see cref="AskedId"/>, which is spent by it, so two people pressing Roll make one roll.
/// </summary>
public sealed record ImproviseCommand(string UserId, bool AsGm, Improvisation? Plan = null, string? AskedId = null) : IRuntimeCommand
{
    private Improvisation _plan = null!;
    private bool _secret;
    private bool _worked;
    private CheckRequest _request = null!;
    private CheckResult? _result;
    private IReadOnlyList<EventMessage> _heard = Array.Empty<EventMessage>();
    private readonly List<(EventMessage Said, bool Secret)> _checks = new();
    private readonly List<IUndoableCommand> _done = new();

    public IReadOnlyCollection<string> AffectedActorIds => _plan == null ? Array.Empty<string>() : _plan.TargetIds.Prepend(_plan.ActorId).ToArray();

    /// <summary>The plan as the table can carry it out: what is not at the table left out, the text and dice cleaned. Refused (nothing has changed yet) without someone to try it,
    /// a check the system knows, and something to roll against.</summary>
    internal static Improvisation Checked(CampaignRuntime runtime, Improvisation plan)
    {
        if (runtime.System is not { } system || runtime.GetEntity(plan.ActorId) == null) throw new LocalizedException("Combat.Improvise.Gone");
        var targets = plan.TargetIds.Where(id => id != plan.ActorId && runtime.GetEntity(id) != null).Distinct(StringComparer.Ordinal).ToList();
        var known = ActorChecks.Resolve(system, plan.Check.Key, plan.Check.Kind) != null
            && (plan.Against is { } against ? targets.Count > 0 && ActorChecks.Resolve(system, against.Key, against.Kind) != null : plan.Dc is > 0);
        if (!known) throw new LocalizedException("Combat.Improvise.Incomplete");
        return plan with
        {
            Name = SheetConditions.CleanReason(plan.Name) ?? throw new LocalizedException("Combat.Improvise.Incomplete"),
            Dc = plan.Against == null ? plan.Dc : null,
            TargetIds = targets,
            OnSuccess = Clean(plan.OnSuccess),
            OnFailure = plan.OnFailure == null ? null : Clean(plan.OnFailure)
        };
    }

    private static ImprovisedHarm Clean(ImprovisedHarm harm) => harm with { Damage = EffectDamage.Clean(harm.Damage), Condition = string.IsNullOrWhiteSpace(harm.Condition) ? null : harm.Condition.Trim() };

    public void Apply(CampaignRuntime runtime)
    {
        var plan = Plan ?? runtime.Improvising.Asked;
        if (plan == null || (Plan == null && plan.Id != AskedId)) throw new LocalizedException("Combat.Improvise.Gone");
        var actor = runtime.GetActorDocument(plan.ActorId);
        if (!AsGm && (Plan != null || actor?.OwnerUserId != UserId)) throw new LocalizedException("Combat.Improvise.Gone");
        plan = Checked(runtime, plan);
        _plan = plan;
        if (Plan == null) runtime.Improvising.Asked = null;

        // What a player was asked for is rolled in the open, and so is any player character's; a monster's roll is the GM's own.
        _secret = Plan != null && actor?.Kind != ActorKind.PlayerCharacter;
        _request = new CheckRequest { ActorId = plan.ActorId, Check = plan.Check.Key, Kind = plan.Check.Kind, Dc = plan.Dc, Secret = _secret };
        var changes = new List<(string ActorId, object Token)>();
        var hit = new List<string>();
        Change(runtime, plan.ActorId, changes, () =>
        {
            _result = runtime.Checks.MakeWithFallback(_request, UserId);
            _checks.Add((Sentence(runtime, _request, _result), _secret));
            if (_result.Failed != CheckFailure.None) return;
            hit.AddRange(plan.Against is { } against ? plan.TargetIds.Where(id => Beats(runtime, id, against)) : _result.Outcome?.Passed == true ? plan.TargetIds : Array.Empty<string>());
            _worked = plan.Against != null ? hit.Count > 0 : _result.Outcome?.Passed == true;
            if (_result.Logged is { IsSecret: false } logged)
            {
                logged.Dc = plan.Dc;
                _heard = RolledEvents.Raise(runtime, logged, MakeCheckCommand.KindOf(_result), _worked, dc: plan.Dc);
            }

            if (!_worked && plan.OnFailure is { IsNothing: false } harm) Hurt(runtime, plan.ActorId, harm, Amount(runtime, harm));
        });

        // One throw of the damage dice for everyone it hits.
        var amount = hit.Count > 0 ? Amount(runtime, plan.OnSuccess) : null;
        foreach (var targetId in hit) Change(runtime, targetId, changes, () => Hurt(runtime, targetId, plan.OnSuccess, amount));
        runtime.Improvising.Made(new ImproviseOutcome(plan, _worked, _result?.Total ?? 0, false), changes);
    }

    /// <summary>One creature's part as one undoable change, kept when it changed anything (an earlier change's undo point is not this action's).</summary>
    private static void Change(CampaignRuntime runtime, string actorId, List<(string ActorId, object Token)> changes, Action change)
    {
        var before = runtime.UndoToken(actorId);
        runtime.ApplyUndoably(actorId, "Improvise", change);
        if (runtime.UndoToken(actorId) is { } token && !ReferenceEquals(token, before)) changes.Add((actorId, token));
    }

    /// <summary>A check's line as a whole sentence, since others follow it, with its skill named in each reader's language. A secret one is left out of the players' version by the
    /// command, not marked as the GM's: a marked name is never translated.</summary>
    internal static EventMessage Sentence(CampaignRuntime runtime, CheckRequest request, CheckResult? result) =>
        EventMessage.Of("Improvise.Rolled").With(new[] { CheckMessages.Of(runtime, request with { Secret = false }, result) });

    private bool Beats(CampaignRuntime runtime, string targetId, CheckChoice against)
    {
        var request = new CheckRequest { ActorId = targetId, Check = against.Key, Kind = against.Kind, Secret = runtime.GetActorDocument(targetId)?.Kind != ActorKind.PlayerCharacter };
        var roll = runtime.Checks.MakeWithFallback(request, UserId);
        _checks.Add((Sentence(runtime, request, roll), request.Secret));
        return roll.Failed != CheckFailure.None || _result!.Total > roll.Total;
    }

    private int? Amount(CampaignRuntime runtime, ImprovisedHarm harm)
    {
        if (harm.Damage is not { } damage) return null;
        if (int.TryParse(damage.Dice, out var plain)) return plain;
        var rolled = runtime.DiceRoller.Roll(damage.Dice);
        runtime.RecordRoll(new RollLogEntry
        {
            ActorId = _plan.ActorId, RollerUserId = UserId, Expression = damage.Dice, Result = rolled.ToString(), Total = rolled.Total, IsSecret = _secret, Label = _plan.Name,
            About = EventMessage.Of("Improvise.Damage", _plan.Name), Kept = rolled.Kept.ToList(), Dropped = rolled.Dropped.ToList(), Modifier = rolled.Modifier
        });
        return Math.Max(0, rolled.Total);
    }

    private void Hurt(CampaignRuntime runtime, string actorId, ImprovisedHarm harm, int? amount)
    {
        if (amount is > 0) Do(runtime, new ApplyDamageCommand(actorId, SystemDefinition.PrimaryKeyOf(runtime.System), amount.Value, string.Empty, harm.Damage?.Type));
        if (harm.Condition is not { } condition || runtime.GetEntity(actorId) is not { } entity || TableRules.IsDead(runtime, entity)) return;
        Do(runtime, TableRules.ValuedKeyOf(runtime.System, condition) != null
            ? new AdjustConditionCommand(actorId, condition, 1, _plan.Name)
            : new AddStatusEffectCommand(actorId, condition, string.Empty, harm.Rounds, EffectExpiry.EndOfTurn, actorId, Reason: _plan.Name, Escape: harm.Escape));
    }

    private void Do(CampaignRuntime runtime, IUndoableCommand command)
    {
        command.Apply(runtime);
        runtime.MarkActorsDirty(command.AffectedActorIds);
        _done.Add(command);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        // The name of the action opens the line, so it is not said again as each condition's reason.
        static IEnumerable<EventMessage> NoReason(IEnumerable<EventMessage> parts) => parts.Where(p => p.Key != "Condition.Reason");
        IEnumerable<EventMessage> Opening(bool forPlayers)
        {
            yield return EventMessage.Of("Improvise.Tried", runtime.ActorTerm(_plan.ActorId), _plan.Name);
            foreach (var (said, _) in _checks.Where(c => !forPlayers || !c.Secret)) yield return said;
            foreach (var heard in _heard) yield return heard;
            // The check's own line says how it went, unless it had no number to reach or players do not get to read it.
            if (_plan.Against != null || _secret) yield return EventMessage.Of(_worked ? "Improvise.Worked" : "Improvise.Failed");
        }

        var events = _done.Select(c => c.Describe(runtime)).ToList();
        return SessionEvent.From("Improvise", Opening(false).Concat(NoReason(events.SelectMany(e => e.Parts))), events.SelectMany(e => e.ActorIds).Concat(AffectedActorIds).Distinct().ToArray(),
            Opening(true).Concat(NoReason(events.SelectMany(e => e.PlayerParts ?? e.Parts))));
    }
}

/// <summary>Takes back everything the last improvised action changed, on every creature at once; refused when any of them has changed since.</summary>
public sealed record UndoImproviseCommand(string Id) : IRuntimeCommand
{
    private (string Name, IReadOnlyList<string> ActorIds) _undone = (string.Empty, Array.Empty<string>());

    public IReadOnlyCollection<string> AffectedActorIds => _undone.ActorIds;

    public void Apply(CampaignRuntime runtime) => _undone = runtime.Improvising.Undo(Id) ?? throw new LocalizedException("Combat.Improvise.UndoGone");

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Undo", new[] { EventMessage.Of("Improvise.Undone", _undone.Name) }, _undone.ActorIds);
}

/// <summary>A creature tries to get out of a condition that says how (<see cref="ActiveEffect.Escape"/>): the check is rolled, and takes the condition off when it succeeds.</summary>
public sealed record BreakFreeCommand(string ActorId, string EffectId, string UserId, bool AsGm) : IUndoableCommand
{
    private CheckRequest? _request;
    private CheckResult? _result;
    private RemoveStatusEffectCommand? _freed;
    private IReadOnlyList<EventMessage> _heard = Array.Empty<EventMessage>();

    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "StatusEffectRemoved";

    public void Apply(CampaignRuntime runtime)
    {
        var actor = runtime.GetActorDocument(ActorId);
        var held = runtime.GetEntity(ActorId) is { } entity && entity.Has<ActiveEffectsComponent>()
            ? entity.Get<ActiveEffectsComponent>().Effects.Find(e => e.Escape != null && string.Equals(e.EffectId, EffectId, StringComparison.OrdinalIgnoreCase)) : null;
        if (held?.Escape is not { } escape || (!AsGm && actor?.OwnerUserId != UserId)) throw new LocalizedException("Combat.Improvise.Gone");
        _request = new CheckRequest
        {
            ActorId = ActorId, Check = escape.Check, Kind = Enum.TryParse<CheckKind>(escape.Kind, out var kind) ? kind : null, Dc = escape.Dc,
            Secret = AsGm && actor?.Kind != ActorKind.PlayerCharacter
        };
        _result = runtime.Checks.MakeWithFallback(_request, UserId);
        if (_result.Logged is { IsSecret: false } logged)
        {
            logged.Dc = escape.Dc;
            _heard = RolledEvents.Raise(runtime, logged, MakeCheckCommand.KindOf(_result), _result.Outcome?.Passed, dc: escape.Dc);
        }

        if (_result.Outcome?.Passed != true) return;
        _freed = new RemoveStatusEffectCommand(ActorId, EffectId);
        _freed.Apply(runtime);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var after = _heard.Concat(_freed?.Describe(runtime).Parts ?? new List<EventMessage>()).ToList();
        var tried = EventMessage.Of("Improvise.TriedFree", runtime.ActorTerm(ActorId), EventTerm.Condition(EffectId));
        return SessionEvent.From(_freed != null ? "StatusEffectRemoved" : "DiceRoll", after.Prepend(ImproviseCommand.Sentence(runtime, _request!, _result)).Prepend(tried), new[] { ActorId },
            _request!.Secret ? after.Prepend(tried) : null);
    }
}
