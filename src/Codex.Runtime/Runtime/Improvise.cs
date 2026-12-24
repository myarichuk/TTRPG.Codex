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

/// <summary>One roll of an improvised action, against a fixed number (<see cref="Dc"/>: it stands for every target), or against each target's own roll of <see cref="Against"/>
/// (it goes on with those it beats; a tie does not beat).</summary>
public sealed record ImprovisedRoll(CheckChoice Check, int? Dc, CheckChoice? Against = null);

/// <summary>
/// An action no rule covers, as the GM describes it (a half-orc throws a goblin at his friends): who tries it, what they roll, and what it does.
/// <see cref="Rolls"/> are made in order and the first one missed ends it (the monk runs, then leaps off the burning hobgoblin). <see cref="OnFailure"/> happens to the one who
/// tried, when nothing came of it. The system's own check roll (<c>dice.checkRoll</c>) judges each roll; <see cref="Degrees"/> is what an outcome of the last one does when it is
/// not to be the usual (by the outcome's key: <c>criticalSuccess</c>, or whatever the system declares). One left out works or fails like any other, with
/// <c>dice.criticalDamage</c> on an outcome marked critical.
/// </summary>
public sealed record Improvisation(string Name, string ActorId, IReadOnlyList<ImprovisedRoll> Rolls, IReadOnlyList<string> TargetIds, ImprovisedHarm OnSuccess, ImprovisedHarm? OnFailure = null,
    IReadOnlyDictionary<string, ImprovisedHarm>? Degrees = null)
{
    /// <summary>As many as anyone wants to wait for in the middle of a fight.</summary>
    public const int MaxRolls = 4;

    public string Id { get; init; } = Guid.NewGuid().ToString();
}

/// <summary>An improvised action that waits for its player, and what the rolls made so far came to; all of those were made well.</summary>
public sealed record ImproviseRequest(Improvisation Plan, IReadOnlyList<int> Totals)
{
    public ImprovisedRoll Next => Plan.Rolls[Totals.Count];
}

/// <summary>What the last improvised action came to, and the total of each roll it got to. <see cref="CanUndo"/>: nothing it changed has been changed since, so all of it can be
/// taken back at once. <see cref="Degree"/>: the outcome of the last roll, when the system has more than success and failure and it was one of those.</summary>
public sealed record ImproviseOutcome(Improvisation Plan, bool Worked, IReadOnlyList<int> Totals, bool CanUndo, string? Degree = null);

/// <summary>An improvised action under way: its rolls so far, who is still going to be hit, and what the log will say once it is over.</summary>
internal sealed class ImproviseRun(Improvisation plan, bool secret)
{
    public Improvisation Plan { get; set; } = plan;

    /// <summary>A monster's roll, which is the GM's own.</summary>
    public bool Secret { get; } = secret;
    public List<int> Totals { get; } = new();
    public List<string> Hit { get; set; } = plan.TargetIds.ToList();
    public List<(EventMessage Said, bool Secret)> Said { get; } = new();
    public List<(string ActorId, object Token)> Changes { get; } = new();
}

/// <summary>The improvised action that waits for its player's roll, and the undo of the last one made. Kept only while the table runs.</summary>
internal sealed class ImproviseDesk(CampaignRuntime runtime)
{
    private ImproviseOutcome? _last;
    private IReadOnlyList<(string ActorId, object Token)> _changes = Array.Empty<(string, object)>();

    /// <summary>One at a time: a new one takes the place of one still waiting.</summary>
    public ImproviseRun? Asked { get; set; }

    public ImproviseRequest? Request() => Asked == null ? null : new ImproviseRequest(Asked.Plan, Asked.Totals.ToArray());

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
        if (Asked?.Plan.ActorId == actorId) Asked = null;
    }
}

/// <summary>The GM asks the one who tries it to roll. Nothing has happened yet, so the log says nothing.</summary>
public sealed record AskImproviseCommand(Improvisation Plan) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.Improvising.Asked = new ImproviseRun(ImproviseCommand.Checked(runtime, Plan), secret: false);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Improvise", Array.Empty<EventMessage>());
}

/// <summary>The GM takes the request back before the roll.</summary>
public sealed record CancelImproviseCommand(string Id) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.Improvising.Asked?.Plan.Id == Id) runtime.Improvising.Asked = null;
    }

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Improvise", Array.Empty<EventMessage>());
}

/// <summary>
/// Rolls an improvised action and does what it does, as one: one line in the log, one undo (<see cref="UndoImproviseCommand"/>). With a <see cref="Plan"/> the GM makes all its
/// rolls at once; without one it is one roll of the request <see cref="AskedId"/>, the one after <see cref="Made"/> others, so two people pressing Roll make one roll. The log waits
/// for the last of them.
/// </summary>
public sealed record ImproviseCommand(string UserId, bool AsGm, Improvisation? Plan = null, string? AskedId = null, int Made = 0) : IRuntimeCommand, ISilentCommand
{
    private Improvisation _plan = null!;
    private ImproviseRun _run = null!;
    private bool _waits;
    private bool _worked;
    private CheckOutcome? _outcome;
    private readonly List<IUndoableCommand> _done = new();

    public IReadOnlyCollection<string> AffectedActorIds => _plan == null ? Array.Empty<string>() : _plan.TargetIds.Prepend(_plan.ActorId).ToArray();

    bool ISilentCommand.IsSilent => _waits;

    /// <summary>The plan as the table can carry it out: what is not at the table left out, the text and dice cleaned. Refused (nothing has changed yet) without someone to try it,
    /// checks the system knows, and something to roll each against.</summary>
    internal static Improvisation Checked(CampaignRuntime runtime, Improvisation plan)
    {
        if (runtime.System is not { } system || runtime.GetEntity(plan.ActorId) == null) throw new LocalizedException("Combat.Improvise.Gone");
        var targets = plan.TargetIds.Where(id => id != plan.ActorId && runtime.GetEntity(id) != null).Distinct(StringComparer.Ordinal).ToList();
        bool Known(CheckChoice check) => ActorChecks.Resolve(system, check.Key, check.Kind) != null;
        var ready = plan.Rolls.Count is > 0 and <= Improvisation.MaxRolls
            && plan.Rolls.All(r => Known(r.Check) && (r.Against is { } against ? targets.Count > 0 && Known(against) : r.Dc is > 0));
        if (!ready) throw new LocalizedException("Combat.Improvise.Incomplete");
        return plan with
        {
            Name = SheetConditions.CleanReason(plan.Name) ?? throw new LocalizedException("Combat.Improvise.Incomplete"),
            Rolls = plan.Rolls.Select(r => r.Against == null ? r : r with { Dc = null }).ToList(),
            TargetIds = targets,
            OnSuccess = Clean(plan.OnSuccess),
            OnFailure = plan.OnFailure == null ? null : Clean(plan.OnFailure),
            Degrees = plan.Degrees?.ToDictionary(d => d.Key, d => Clean(d.Value), StringComparer.Ordinal)
        };
    }

    private static ImprovisedHarm Clean(ImprovisedHarm harm) => harm with { Damage = EffectDamage.Clean(harm.Damage), Condition = string.IsNullOrWhiteSpace(harm.Condition) ? null : harm.Condition.Trim() };

    public void Apply(CampaignRuntime runtime)
    {
        var asked = Plan == null ? runtime.Improvising.Asked : null;
        if (Plan == null && (asked == null || asked.Plan.Id != AskedId || asked.Totals.Count != Made)) throw new LocalizedException("Combat.Improvise.Gone");
        var plan = Plan ?? asked!.Plan;
        var actor = runtime.GetActorDocument(plan.ActorId);
        if (!AsGm && (Plan != null || actor?.OwnerUserId != UserId)) throw new LocalizedException("Combat.Improvise.Gone");
        plan = Checked(runtime, plan);
        _plan = plan;

        // What a player was asked for is rolled in the open, and so is any player character's; a monster's roll is the GM's own.
        var run = _run = asked ?? new ImproviseRun(plan, actor?.Kind != ActorKind.PlayerCharacter);
        run.Plan = plan;
        run.Hit.RemoveAll(id => !plan.TargetIds.Contains(id));
        Change(runtime, plan.ActorId, run.Changes, () =>
        {
            do _worked = Roll(runtime, plan.Rolls[run.Totals.Count]);
            while (_worked && asked == null && run.Totals.Count < plan.Rolls.Count);
            _waits = _worked && run.Totals.Count < plan.Rolls.Count;
            if (!_worked && (OwnHarm ?? plan.OnFailure) is { IsNothing: false } harm) Hurt(runtime, plan.ActorId, harm, Amount(runtime, harm));
        });
        if (_waits) return;
        if (asked != null) runtime.Improvising.Asked = null;

        // One throw of the damage dice for everyone it hits.
        var hit = _worked ? run.Hit : new List<string>();
        var critical = _outcome?.Mark == CheckGrading.CriticalMark;
        var works = OwnHarm ?? plan.OnSuccess;
        var amount = hit.Count > 0 ? Amount(runtime, works) : null;
        if (critical && OwnHarm == null) amount *= runtime.System?.Dice.CriticalDamage ?? 1;
        foreach (var targetId in hit) Change(runtime, targetId, run.Changes, () => Hurt(runtime, targetId, works, amount, critical));
        runtime.Improvising.Made(new ImproviseOutcome(plan, _worked, run.Totals, false, _outcome?.Key is null or ActorChecks.Success or ActorChecks.Failure ? null : _outcome.Key), run.Changes);
    }

    /// <summary>What the GM said this very outcome does, or null: the usual.</summary>
    private ImprovisedHarm? OwnHarm => _outcome == null ? null : _plan.Degrees?.GetValueOrDefault(_outcome.Key);

    /// <summary>Makes one roll of the action. Whether the action goes on after it.</summary>
    private bool Roll(CampaignRuntime runtime, ImprovisedRoll roll)
    {
        var request = new CheckRequest { ActorId = _plan.ActorId, Check = roll.Check.Key, Kind = roll.Check.Kind, Dc = roll.Dc, Secret = _run.Secret };
        var result = runtime.Checks.MakeWithFallback(request, UserId);
        _outcome = result.Outcome;
        _run.Totals.Add(result.Total);
        _run.Said.Add((Sentence(runtime, request, result), _run.Secret));
        if (result.Failed != CheckFailure.None) return false;
        if (roll.Against is { } against) _run.Hit = _run.Hit.Where(id => Beats(runtime, id, against, result.Total)).ToList();
        var passed = roll.Against != null ? _run.Hit.Count > 0 : result.Outcome?.Passed == true;
        if (result.Logged is { IsSecret: false } logged)
        {
            logged.Dc = roll.Dc;
            _run.Said.AddRange(RolledEvents.Raise(runtime, logged, MakeCheckCommand.KindOf(result), passed, dc: roll.Dc).Select(heard => (heard, false)));
        }

        return passed;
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

    private bool Beats(CampaignRuntime runtime, string targetId, CheckChoice against, int total)
    {
        var request = new CheckRequest { ActorId = targetId, Check = against.Key, Kind = against.Kind, Secret = runtime.GetActorDocument(targetId)?.Kind != ActorKind.PlayerCharacter };
        var roll = runtime.Checks.MakeWithFallback(request, UserId);
        _run.Said.Add((Sentence(runtime, request, roll), request.Secret));
        return roll.Failed != CheckFailure.None || total > roll.Total;
    }

    private int? Amount(CampaignRuntime runtime, ImprovisedHarm harm)
    {
        if (harm.Damage is not { } damage) return null;
        if (int.TryParse(damage.Dice, out var plain)) return plain;
        var rolled = runtime.DiceRoller.Roll(damage.Dice);
        runtime.RecordRoll(new RollLogEntry
        {
            ActorId = _plan.ActorId, RollerUserId = UserId, Expression = damage.Dice, Result = rolled.ToString(), Total = rolled.Total, IsSecret = _run.Secret, Label = _plan.Name,
            About = EventMessage.Of("Improvise.Damage", _plan.Name), Kept = rolled.Kept.ToList(), Dropped = rolled.Dropped.ToList(), Modifier = rolled.Modifier
        });
        return Math.Max(0, rolled.Total);
    }

    private void Hurt(CampaignRuntime runtime, string actorId, ImprovisedHarm harm, int? amount, bool critical = false)
    {
        if (amount is > 0) Do(runtime, new ApplyDamageCommand(actorId, SystemDefinition.PrimaryKeyOf(runtime.System), amount.Value, string.Empty, harm.Damage?.Type, critical));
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
            foreach (var (said, _) in _run.Said.Where(c => !forPlayers || !c.Secret)) yield return said;
            // The last check's own line says how it went, unless it had no number to reach or players do not get to read it.
            if (_plan.Rolls[_run.Totals.Count - 1].Against != null || _run.Secret) yield return EventMessage.Of(_worked ? "Improvise.Worked" : "Improvise.Failed");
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
