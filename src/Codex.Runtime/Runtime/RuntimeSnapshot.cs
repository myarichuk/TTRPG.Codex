using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;

namespace Codex.Runtime;

/// <summary>
/// An immutable picture of everything a table page renders, published by the runtime's command
/// loop after each command (F13). The loop mutates the live <see cref="EncounterDocument"/>, the
/// session's roll log and notes and the ECS components on its own thread; a Blazor circuit that
/// enumerated those directly while rendering could collide with a write and throw inside render,
/// killing that player's circuit. Render from a snapshot instead: nothing in it is ever mutated.
/// <see cref="RosterVersion"/> changes whenever an actor joins or leaves the table or its document changes (a reveal), so a
/// page knows to reload the list of who it may see. <see cref="Campaign"/> is the campaign's clocks and tables, whole: a page
/// shows a player only what <c>CampaignObjects.Visible</c> leaves. <see cref="ChallengeAsked"/> is the challenge that waits for its roll and
/// <see cref="ChallengeMade"/> what the last one came to: a page shows them to the GM and to the owner of the one who rolls.
/// <see cref="Story"/> is the improvised move under way and <see cref="StoryTold"/> the last one closed.
/// </summary>
public sealed record RuntimeSnapshot(
    EncounterSnapshot? Encounter,
    IReadOnlyList<RollLogEntry> RollLog,
    IReadOnlyList<SessionNote> Notes,
    IReadOnlyDictionary<string, ActorStateSnapshot> Actors,
    int RosterVersion = 0,
    IReadOnlyDictionary<string, object>? Campaign = null,
    IReadOnlyDictionary<string, PlacedHazard>? Hazards = null,
    IReadOnlyCollection<string>? UndoableHazards = null,
    ChallengeRequest? ChallengeAsked = null,
    ChallengeOutcome? ChallengeMade = null,
    StoryNow? Story = null,
    StoryTold? StoryTold = null)
{
    /// <summary>The hazards (<see cref="HazardLedger.KeyOf"/>) whose last change the table made and can offer to take back.</summary>
    public IReadOnlyCollection<string> HazardUndo => UndoableHazards ?? Array.Empty<string>();

    /// <summary>The state of the hazards the running encounter holds (<see cref="HazardLedger.KeyOf"/>), as copies; empty outside an encounter. GM-only: a page
    /// shows it to the GM alone.</summary>
    public IReadOnlyDictionary<string, PlacedHazard> LiveHazards => Hazards ?? new Dictionary<string, PlacedHazard>();

    public static RuntimeSnapshot Empty { get; } = new(
        null,
        Array.Empty<RollLogEntry>(),
        Array.Empty<SessionNote>(),
        new Dictionary<string, ActorStateSnapshot>());

    public ActorStateSnapshot? Actor(string actorId) => Actors.GetValueOrDefault(actorId);
}

public sealed record EncounterSnapshot(string Id, int Round, int TurnIndex, IReadOnlyList<ParticipantSnapshot> Participants, string? LocationId = null, string? PreparedEncounterId = null,
    IReadOnlyList<string>? TakenOut = null)
{
    public ParticipantSnapshot? Current => Participants.Count > 0 && TurnIndex >= 0 && TurnIndex < Participants.Count ? Participants[TurnIndex] : null;
}

public sealed record ParticipantSnapshot(string ActorId, int InitiativeRoll, int TieBreak, TurnState State, bool HasActed, DateTime? TurnStartedAt = null);

/// <summary>One actor's live pools and conditions; <see cref="Pools"/> is null for an actor with no resource pool.
/// <see cref="UndoKind"/> names the last change the DM can still take back (an event type, "Damage"), or is null (R5).
/// <see cref="IsDead"/> and <see cref="IsDown"/> are the table rules' own verdicts, so a page never works them out again.
/// <see cref="SheetConditions"/> is the sheet's own conditions as the table has them (its cached copy of the
/// sheet's <c>conditions</c>), which a page's copy of the sheet does not follow until it reloads: one the GM removed at the table is gone here at once.
/// Null when the runtime has no copy of the sheet. <see cref="Carried"/> is what it carries, as stored (<see cref="InventoryMoves"/>).</summary>
public sealed record ActorStateSnapshot(IReadOnlyDictionary<string, int>? Pools, IReadOnlyList<EffectSnapshot> Effects, string? UndoKind = null,
    bool IsDead = false, bool IsDown = false, IReadOnlyList<string>? SheetConditions = null, IReadOnlyList<string>? OfferedMoments = null,
    IReadOnlyDictionary<string, string>? SheetWaived = null, IReadOnlyDictionary<string, string>? SheetReasons = null, IReadOnlyList<string>? Carried = null)
{
    /// <summary>The moments the creature's owner or the GM may take in place of its last change (a script's <c>offer</c>: avoiding death by spending hero points), while
    /// that change is still its last. Each is a declared moment of scope <c>offer</c>; its button is on the creature's table card.</summary>
    public IReadOnlyList<string> Offers => OfferedMoments ?? Array.Empty<string>();

    /// <summary>What the creature's ability scripts did in its last change (<see cref="Codex.Rules.AbilityScripts"/>), for its owner and the GM.</summary>
    public IReadOnlyList<EventMessage> ScriptLines { get; init; } = Array.Empty<EventMessage>();

    /// <summary>What the sheet's slot tracks hold (harm written down, by track key: a list, or a list for each level), as the table has them, null for one with nothing.
    /// Null when the system has no such track.</summary>
    public IReadOnlyDictionary<string, object?>? SlotTracks { get; init; }

    public int? Pool(string key) => Pools != null && Pools.TryGetValue(key, out var value) ? value : null;

    /// <summary>The sheet's own conditions that the table does not also hold as a status, each once: a condition set on the sheet page before the table ran.</summary>
    public IReadOnlyList<string> OnlyOnSheet =>
        (SheetConditions ?? Array.Empty<string>())
        .Where(c => !Effects.Any(e => string.Equals(e.EffectId, c, StringComparison.OrdinalIgnoreCase)))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The sheet as the table has it (<see cref="Codex.Rules.SheetConditions.LiveView(SystemDefinition, IReadOnlyDictionary{string, object}, IReadOnlyDictionary{string, int}?, IEnumerable{string}?, IEnumerable{string}?)"/>): <paramref name="sheet"/> with its own conditions as the
    /// table has them, the pools over its numbers and the statuses joined in. A copy, never saved.</summary>
    public Dictionary<string, object> LiveView(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) =>
        Codex.Rules.SheetConditions.LiveView(system, WithTableConditions(sheet), Pools, Effects.Select(e => e.EffectId),
            // A track nobody has marked yet is on no sheet: the table's number of it still counts.
            system.SheetKinds.SelectMany(k => k.Tracks).Where(t => t.Holds == null && t.Display != "slots").Select(t => t.Key));

    /// <summary><see cref="LiveView"/> with what the creature carries as the table has it: what was given, taken or put on there is on the table's copy of the sheet, and the one
    /// a card was drawn with follows when it reloads. For the table's own screens only: the sheet page keeps the inventory its player is editing.</summary>
    public Dictionary<string, object> TableView(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) => LiveView(system, WithCarried(system, sheet));

    private IReadOnlyDictionary<string, object> WithCarried(SystemDefinition system, IReadOnlyDictionary<string, object> sheet)
    {
        if (Carried == null || system.SheetRules?.Inventory is not { } inventory) return sheet;
        var copy = new Dictionary<string, object>(sheet, StringComparer.Ordinal);
        if (Carried.Count == 0) copy.Remove(inventory.Key);
        else copy[inventory.Key] = Carried.Cast<object>().ToList();
        return copy;
    }

    /// <summary><paramref name="sheet"/> with <c>conditions</c> replaced by the table's copy of them, when the table has one.</summary>
    public IReadOnlyDictionary<string, object> WithTableConditions(IReadOnlyDictionary<string, object> sheet)
    {
        if (SheetConditions == null && SheetWaived == null && SheetReasons == null && SlotTracks == null) return sheet;
        var copy = new Dictionary<string, object>(sheet, StringComparer.Ordinal);
        if (SheetConditions != null)
        {
            if (SheetConditions.Count == 0) copy.Remove(SheetModel.ConditionsKey);
            else copy[SheetModel.ConditionsKey] = SheetConditions.Cast<object>().ToList();
        }

        // The GM's waives and the reasons of hand-set conditions move at the table as the conditions do: the page's copy of the sheet does not follow until it reloads.
        Overlay(copy, SheetModel.WaivedConditionsKey, SheetWaived);
        Overlay(copy, SheetModel.ConditionReasonsKey, SheetReasons);
        foreach (var (key, held) in SlotTracks ?? new Dictionary<string, object?>())
        {
            if (held == null) copy.Remove(key);
            else copy[key] = held;
        }

        return copy;
    }

    private static void Overlay(Dictionary<string, object> sheet, string key, IReadOnlyDictionary<string, string>? table)
    {
        if (table == null) return;
        if (table.Count == 0) sheet.Remove(key);
        else sheet[key] = table.ToDictionary(p => p.Key, p => (object)p.Value, StringComparer.Ordinal);
    }
}

/// <summary>The flat checks that end a condition that deals damage, for the creature that holds it: the plain one, and the one with help that fits.</summary>
public sealed record EndChecks(int Plain, int Helped);

/// <summary>A condition on an actor; <see cref="RoundsRemaining"/> below zero means it lasts until removed. <see cref="EndsAt"/>: the rest or moment it lasts until, when it has one
/// (it is indefinite in rounds then, so a page must read this before it says "until removed").</summary>
public sealed record EffectSnapshot(string EffectId, string SourceId, int RoundsRemaining, EffectExpiry Expiry, string? HeldBy = null, string? Reason = null, EffectEnd? EndsAt = null,
    EffectDamage? Damage = null, EffectEscape? Escape = null, EndChecks? Checks = null)
{
    public bool IsIndefinite => RoundsRemaining < 0;
}
