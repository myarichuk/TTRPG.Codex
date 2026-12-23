using Codex.Rules;

namespace Codex.Runtime;

/// <summary>Why a prepared encounter's start changed nothing at the table.</summary>
public enum PreparedStartRefusal
{
    /// <summary>An encounter with participants was already running when the start reached the loop.</summary>
    EncounterRunning,

    /// <summary>None of the actors the start named is new to the table: each failed to join, or (adding to a fight) was already in the order.</summary>
    NobodyAtTable,

    /// <summary>Adding to the fight under way, and no encounter with participants was running when the command reached the loop (it ended since the click). Never turned into a fresh start.</summary>
    NoEncounterRunning
}

/// <summary>A complex hazard that joins the order when a prepared encounter starts: its actor (Hidden, with the link to its placement, already at the table) and the
/// initiative bonus its own numbers give (<see cref="Codex.Rules.Systems.HazardNumbers.InitiativeOf"/>), worked out by the caller as the console's quick-add does.</summary>
public sealed record PreparedHazardJoin(string ActorId, int Bonus);

/// <summary>
/// Starts a prepared encounter at the table (ENCOUNTER_BUILDER_DESIGN.md 4.2), on the loop, after <c>PreparedEncounterService.StartAsync</c> made its creatures.
/// It sets the encounter's place and plan, and rolls each named actor's initiative through <see cref="RollInitiativeCommand"/>. The bonus and tie-break come
/// from <see cref="TableInitiative"/> over the actor's live sheet, as the console works them out. Its own log line names the plan and the place as GM-only
/// terms. Each roll's own "Initiative" line follows it, as a roll at the console writes it (<see cref="IFollowedByEvents"/>), so a Hidden creature's roll is
/// redacted exactly as today. Results are read off the command once it is applied, as <see cref="MakeCheckCommand.Result"/> is.
/// A complex hazard (<paramref name="Hazards"/>) joins after the creatures through <see cref="JoinInitiativeCommand"/>, the console's own path: a secret roll with the
/// hazard's own bonus and a GM-only line. It is never rolled by <see cref="RollInitiativeCommand"/>, whose roll and line a player could see, and the start's own line
/// never counts it, so a player cannot learn from it that a hidden hazard exists.
/// With <paramref name="AddToRunning"/> the same command adds the plan to the fight under way instead (ENCOUNTER_BUILDER_DESIGN.md 21): it needs an encounter with participants
/// (<see cref="PreparedStartRefusal.NoEncounterRunning"/> when none runs, never a quiet fresh start), leaves the fight's place and plan as they are, and never rolls an actor that is
/// already in the order again (<see cref="SetInitiativeCommand"/> would update its roll); those are named in <see cref="AlreadyIn"/>, not <see cref="Skipped"/>. Whoever had the turn keeps it.
/// </summary>
public sealed record StartPreparedEncounterCommand(
    string PreparedId,
    string Name,
    string? PlaceId,
    string PlaceLabel,
    IReadOnlyList<string> ActorIds,
    string RollerUserId,
    IReadOnlyList<PreparedHazardJoin>? Hazards = null,
    bool AddToRunning = false) : IRuntimeCommand, IFollowedByEvents
{
    private readonly List<RollInitiativeCommand> _rolls = new();
    private readonly List<JoinInitiativeCommand> _hazardJoins = new();
    private readonly List<string> _joinedHazards = new();
    private readonly List<string> _skippedHazards = new();
    private readonly List<string> _skipped = new();
    private readonly List<string> _alreadyIn = new();
    private readonly List<string> _halfApplied = new();

    /// <summary>Once applied: why nothing changed, or null when the encounter started (or the plan joined the fight).</summary>
    public PreparedStartRefusal? Refusal { get; private set; }

    /// <summary>Once applied and started: the live encounter's id.</summary>
    public string? EncounterId { get; private set; }

    /// <summary>Once applied: the named actors that are not in the order. Either the table does not hold them, or their roll could not be read.</summary>
    public IReadOnlyList<string> Skipped => _skipped;

    /// <summary>Once applied, adding to a fight: the named actors (a creature or a hazard) that were already in the order. They were not rolled again and are not in <see cref="Skipped"/>.</summary>
    public IReadOnlyList<string> AlreadyIn => _alreadyIn;

    /// <summary>Once applied: the actors that rolled and joined the order.</summary>
    public IReadOnlyList<string> Joined => _rolls.Select(r => r.ActorId).ToList();

    /// <summary>Once applied: the complex hazards that joined the order.</summary>
    public IReadOnlyList<string> JoinedHazards => _joinedHazards;

    /// <summary>Once applied: the hazard actors that did not join (not at the table, or their roll failed). Kept apart from <see cref="Skipped"/> so the log line's count says
    /// nothing of a hazard; the service names them to the game master.</summary>
    public IReadOnlyList<string> SkippedHazards => _skippedHazards;

    // Counters that refill on entering the order change the actor's state: each inner roll reports them (SetInitiativeCommand), and they are persisted.
    // An actor whose join threw after its apply began is skipped, but a refill may already have changed its counters, so it is named too (see the catch blocks).
    public IReadOnlyCollection<string> AffectedActorIds =>
        _rolls.SelectMany(r => r.AffectedActorIds).Concat(_hazardJoins.SelectMany(j => j.AffectedActorIds)).Concat(_halfApplied).Distinct().ToArray();

    public void Apply(CampaignRuntime runtime)
    {
        var running = runtime.ActiveEncounter is { Participants.Count: > 0 };
        if (running != AddToRunning)
        {
            Refusal = AddToRunning ? PreparedStartRefusal.NoEncounterRunning : PreparedStartRefusal.EncounterRunning;
            return;
        }

        // Read once, before any roll: an actor already in the order is left alone, and the ones this command adds are not "already in" for the next.
        var inOrder = AddToRunning ? runtime.ActiveEncounter!.Participants.Select(p => p.ActorId).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        var held = new List<(string Id, ActorDocument Doc)>();
        foreach (var id in ActorIds.Distinct(StringComparer.Ordinal))
        {
            if (inOrder.Contains(id))
            {
                _alreadyIn.Add(id);
                continue;
            }

            if (runtime.GetActorDocument(id) is not { } doc || doc.Retired || runtime.GetEntity(id) == null)
            {
                _skipped.Add(id);
                continue;
            }

            held.Add((id, doc));
        }

        var hazardsHeld = new List<PreparedHazardJoin>();
        foreach (var hazard in (Hazards ?? Array.Empty<PreparedHazardJoin>()).DistinctBy(h => h.ActorId, StringComparer.Ordinal))
        {
            if (inOrder.Contains(hazard.ActorId))
            {
                _alreadyIn.Add(hazard.ActorId);
                continue;
            }

            if (runtime.GetActorDocument(hazard.ActorId) is not { } doc || doc.Retired || runtime.GetEntity(hazard.ActorId) == null) _skippedHazards.Add(hazard.ActorId);
            else hazardsHeld.Add(hazard);
        }

        // Before GetOrCreateEncounter, so a start that joins nobody leaves no empty encounter behind.
        if (held.Count == 0 && hazardsHeld.Count == 0)
        {
            Refusal = PreparedStartRefusal.NobodyAtTable;
            return;
        }

        var system = runtime.System;
        var engine = system == null ? null : new SheetRuleEngine(system, runtime.Resolver);
        var die = TableInitiative.Die(system);
        foreach (var (id, doc) in held)
        {
            // Everything that can fail for one actor (its sheet, a die the system wrote badly) skips that actor and no one else: the numbers are worked out before the roll,
            // and the roll is logged only after the actor has joined the order, so a skipped actor leaves no roll and no place in the order.
            RollInitiativeCommand? roll = null;
            try
            {
                var bonus = TableInitiative.Bonus(system, engine, () => runtime.LiveSheetOf(doc), () => runtime.LinkedFor(doc.Sheet));
                var edge = RollEdges.Net(TableInitiative.Edges(system, engine, () => runtime.LiveSheetOf(doc), () => runtime.LinkedFor(doc.Sheet)).Select(e => e.Edge));
                roll = new RollInitiativeCommand(id, RollEdges.Apply(TableInitiative.Expression(die, bonus), edge), RollerUserId, TableInitiative.TieBreak(system, doc.Sheet));
                roll.Apply(runtime);
                _rolls.Add(roll);
            }
            catch (Exception)
            {
                _skipped.Add(id);
                // Once the roll's apply was entered, the failure may have come after a refill changed some counters (the first refilled, the next threw), or before any did. The actor
                // is not in the order either way; it is named as affected so a changed state is saved, and an unchanged one is saved again harmlessly.
                if (roll != null) _halfApplied.Add(id);
            }
        }

        // The complex hazards take their turn in the order after the creatures, each as the console's quick-add does it: the die with the hazard's own bonus, rolled in secret.
        foreach (var hazard in hazardsHeld)
        {
            var join = new JoinInitiativeCommand(hazard.ActorId, TableInitiative.Expression(die, hazard.Bonus), RollerUserId);
            try
            {
                join.Apply(runtime);
                _hazardJoins.Add(join);
                _joinedHazards.Add(hazard.ActorId);
            }
            catch (Exception)
            {
                _skippedHazards.Add(hazard.ActorId);
                _halfApplied.Add(hazard.ActorId);
            }
        }

        // Nobody rolled (the system's die is unreadable): nothing was added to the order, so there is nothing to start. No plan or place is set either.
        if (_rolls.Count + _hazardJoins.Count == 0 || runtime.ActiveEncounter is not { } encounter)
        {
            Refusal = PreparedStartRefusal.NobodyAtTable;
            return;
        }

        // A fight that is added to keeps its place and its plan.
        if (!AddToRunning)
        {
            encounter.PreparedEncounterId = PreparedId;
            if (!string.IsNullOrWhiteSpace(PlaceId)) encounter.LocationId = PlaceId;
        }

        runtime.MarkEncounterDirty();
        EncounterId = encounter.Id;
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var name = EventTerm.GmOnly(Name);
        if (Refusal is { } refused)
        {
            return SessionEvent.From("EncounterStarted", new[]
            {
                EventMessage.Of(refused switch
                {
                    PreparedStartRefusal.EncounterRunning => "Encounter.StartRefused",
                    PreparedStartRefusal.NoEncounterRunning => "Encounter.AddRefused",
                    _ => "Encounter.StartEmpty"
                }, name)
            });
        }

        // An add names the plan only (the place stays the fight's), as a GM-only term like the start's line, so the whole line is the GM's.
        var parts = new List<EventMessage>
        {
            AddToRunning ? EventMessage.Of("Encounter.Added", name)
            : string.IsNullOrWhiteSpace(PlaceId) ? EventMessage.Of("Encounter.StartedNoPlace", name)
            : EventMessage.Of("Encounter.Started", name, EventTerm.GmOnly(PlaceLabel))
        };
        if (_skipped.Count > 0) parts.Add(EventMessage.Of("Encounter.NotJoined", name, _skipped.Count));
        return SessionEvent.From("EncounterStarted", parts);
    }

    public IReadOnlyList<SessionEvent> EventsAfter(CampaignRuntime runtime) =>
        _rolls.Select(r => r.Describe(runtime)).Concat(_hazardJoins.Select(j => j.Describe(runtime))).ToList();
}
