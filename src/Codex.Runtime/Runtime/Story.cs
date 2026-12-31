using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>An improvised move under way ("Improvise"): what happened in it so far, oldest first, as the log keeps it (a page redacts it for its viewer). <see cref="PastTurn"/>: it goes on
/// when the turn ends; otherwise "Next turn" closes it.</summary>
public sealed record StoryNow(string Id, string? Name, bool PastTurn, IReadOnlyList<SessionEvent> Lines);

/// <summary>The last improvised move that was closed. <see cref="CanUndo"/>: nothing it changed has been changed since, so all of it can be taken back at once.</summary>
public sealed record StoryTold(string Id, string? Name, bool CanUndo);

/// <summary>Changes to several creatures that go back together or not at all: each creature with the token of its own undo (<see cref="CampaignRuntime.UndoToken"/>).
/// <paramref name="restoreOrder"/> puts the initiative order back for all of them; without it each creature's undo puts back its own move in it.</summary>
internal sealed class SharedUndo(CampaignRuntime runtime, IReadOnlyList<(string ActorId, object Token)> changes, Action? restoreOrder = null)
{
    public static SharedUndo None(CampaignRuntime runtime) => new(runtime, Array.Empty<(string, object)>());

    public bool Possible => changes.Count > 0 && changes.All(c => ReferenceEquals(runtime.UndoToken(c.ActorId), c.Token));

    /// <summary>Takes all of it back, the last first. The creatures it was taken back on.</summary>
    public IReadOnlyList<string> Undo()
    {
        restoreOrder?.Invoke();
        foreach (var (actorId, _) in changes.Reverse()) runtime.Undo(actorId, withOrder: restoreOrder == null);
        return changes.Select(c => c.ActorId).ToList();
    }
}

/// <summary>
/// The improvised move under way: whatever the table does while it is open (rolls, damage, conditions, items, a challenge) belongs to it. Each thing is applied and logged at once, as
/// always; its log lines carry the move's id (<see cref="SessionEvent.StoryId"/>), and closing it leaves each creature it changed with one undo point for all of it
/// (<see cref="CampaignRuntime.CloseStory"/>). Kept only while the table runs: a move cut off by a restart stays in the log, without a closing line.
/// </summary>
internal sealed class StoryDesk(CampaignRuntime runtime)
{
    private StoryNow? _open;
    private readonly List<SessionEvent> _lines = new();
    private StoryTold? _last;
    private SharedUndo _undo = SharedUndo.None(runtime);

    public bool IsOpen => _open != null;

    public StoryNow? Now() => _open == null ? null : _open with { Lines = _lines.ToArray() };

    public StoryTold? Told() => _last == null ? null : _last with { CanUndo = _undo.Possible };

    /// <summary>Opens a move, unless one is open already.</summary>
    public void Start(string? name)
    {
        if (_open != null) return;
        _lines.Clear();
        _open = new StoryNow(Guid.NewGuid().ToString("N"), SheetConditions.CleanReason(name), false, Array.Empty<SessionEvent>());
    }

    public void Rename(string id, string? name)
    {
        if (_open?.Id == id) _open = _open with { Name = SheetConditions.CleanReason(name) };
    }

    public void GoesOn(string id, bool pastTurn)
    {
        if (_open?.Id == id) _open = _open with { PastTurn = pastTurn };
    }

    /// <summary>The encounter is over: a move that was closed before it is no longer offered to be taken back.</summary>
    public void Forget()
    {
        _last = null;
        _undo = SharedUndo.None(runtime);
    }

    /// <summary>A line the table logs while the move is open is part of it.</summary>
    public void Logged(SessionEvent line)
    {
        if (_open == null) return;
        line.StoryId = _open.Id;
        _lines.Add(line);
    }

    /// <summary>The turn passes: the move ends with it, unless the GM said it goes on. Its closing line, or null.</summary>
    public SessionEvent? TurnEnds() => _open is { PastTurn: false } ? Finish() : null;

    /// <summary>Closes the move. The line that says so, or null when nothing happened in it: then there is no move to speak of.</summary>
    public SessionEvent? Finish()
    {
        if (_open is not { } done) return null;
        _open = null;
        var undo = runtime.CloseStory();
        if (_lines.Count == 0) return null;
        _last = new StoryTold(done.Id, done.Name, false);
        _undo = undo;
        var closing = SessionEvent.From("Story", new[] { done.Name == null ? EventMessage.Of("Story.Unnamed") : EventMessage.Of("Story.Named", done.Name) });
        closing.StoryId = done.Id;
        return closing;
    }

    /// <summary>Takes back everything the last move changed, or nothing: null when it is not the last one or something has changed since.</summary>
    public (string? Name, IReadOnlyList<string> ActorIds)? Undo(string id)
    {
        if (_last?.Id != id || !_undo.Possible) return null;
        var undone = (_last.Name, _undo.Undo());
        _last = null;
        _undo = SharedUndo.None(runtime);
        return undone;
    }
}

/// <summary>The GM opens an improvised move. Nothing has happened yet, so the log says nothing.</summary>
public sealed record StartStoryCommand(string? Name = null) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.Stories.Start(Name);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Story", Array.Empty<EventMessage>());
}

/// <summary>The GM names the open move. Only the name: a page that sent the other field with it sent that field as it last drew it, and wiped what was typed since.</summary>
public sealed record NameStoryCommand(string Id, string? Name) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.Stories.Rename(Id, Name);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Story", Array.Empty<EventMessage>());
}

/// <summary>The GM says whether the open move goes on past this turn.</summary>
public sealed record KeepStoryGoingCommand(string Id, bool PastTurn) : IRuntimeCommand, ISilentCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime) => runtime.Stories.GoesOn(Id, PastTurn);

    // Never called (see ISilentCommand).
    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Story", Array.Empty<EventMessage>());
}

/// <summary>Done: the open move becomes one story in the log with one undo. A move in which nothing happened leaves no trace.</summary>
public sealed record FinishStoryCommand(string Id) : IRuntimeCommand, ISilentCommand
{
    private SessionEvent? _closing;

    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    bool ISilentCommand.IsSilent => _closing == null;

    // Pressed twice, or after the turn closed it: nothing to do.
    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.Stories.Now()?.Id == Id) _closing = runtime.Stories.Finish();
    }

    public SessionEvent Describe(CampaignRuntime runtime) => _closing!;
}

/// <summary>Takes back everything the last improvised move changed, on every creature at once; refused when any of them has changed since. Its lines stay in the log.</summary>
public sealed record UndoStoryCommand(string Id) : IRuntimeCommand
{
    private (string? Name, IReadOnlyList<string> ActorIds) _undone = (null, Array.Empty<string>());

    public IReadOnlyCollection<string> AffectedActorIds => _undone.ActorIds;

    public void Apply(CampaignRuntime runtime) => _undone = runtime.Stories.Undo(Id) ?? throw new LocalizedException("Combat.Challenge.UndoGone");

    // Names no creature, so a player reads that the move was taken back whoever was in it.
    public SessionEvent Describe(CampaignRuntime runtime) =>
        SessionEvent.From("Undo", new[] { _undone.Name == null ? EventMessage.Of("Story.UndoneUnnamed") : EventMessage.Of("Improvise.Undone", _undone.Name) });
}

/// <summary>Someone at the table adds a line to the open move: what they do, and what they rolled when they used real dice (<see cref="Rolled"/>). It changes nothing. A player speaks for a
/// character of their own; the GM for anyone, or for nobody. (Dice the app rolls are a <see cref="RollDiceCommand"/> with the words as its label.)</summary>
public sealed record TellStoryCommand(string UserId, bool AsGm, string? ActorId, string Text, int? Rolled = null) : IRuntimeCommand
{
    public const int MaxChars = 200;

    /// <summary>No dice anyone throws at a table come to more.</summary>
    public const int MaxRolled = 9999;

    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        var speaks = ActorId == null ? AsGm : runtime.GetActorDocument(ActorId) is { } actor && (AsGm || actor.OwnerUserId == UserId);
        if (!runtime.Stories.IsOpen || !speaks || Text.Trim() is not { Length: > 0 and <= MaxChars }) throw new LocalizedException("Combat.Improvise.Closed");
        if (Rolled is < -MaxRolled or > MaxRolled) throw new LocalizedException("Combat.Improvise.TotalTooBig", MaxRolled);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        object who = ActorId != null ? runtime.ActorTerm(ActorId) : string.Empty;
        var text = Text.Trim();
        return SessionEvent.From("Story", new[]
        {
            (ActorId, Rolled) switch
            {
                (null, null) => EventMessage.Of("Story.Line", text),
                (null, { } rolled) => EventMessage.Of("Story.LineRolled", text, rolled),
                (_, null) => EventMessage.Of("Story.Said", who, text),
                (_, { } rolled) => EventMessage.Of("Story.SaidRolled", who, text, rolled)
            }
        }, ActorId != null ? new[] { ActorId } : null);
    }
}

/// <summary>Gives a creature <paramref name="Count"/> of an item, or takes that many away (below zero; as many as it has). Undoable like damage.</summary>
/// <param name="Type">The item's entity type, one of <see cref="InventoryRules.Types"/>.</param>
/// <param name="Name">The item's own (English) name, for the log; each reader sees it as their pack names it.</param>
public sealed record ChangeItemCommand(string ActorId, string Type, string ItemId, string Name, int Count) : IUndoableCommand
{
    private int _moved;

    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Items";

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.System is not { SheetRules.Inventory: { } rules } system || runtime.GetActorDocument(ActorId) is not { } actor) return;
        var raw = SheetRuleEngine.RawList(actor.Sheet, rules.Key).ToList();
        _moved = Count > 0 ? Count : -Math.Min(-Count, InventoryMoves.Count(raw, rules, ItemId));
        if (_moved == 0) return;
        if (_moved > 0) InventoryMoves.Add(raw, rules, ItemId, _moved);
        else InventoryMoves.Take(raw, rules, ItemId, -_moved);
        runtime.ChangeSheet(ActorId, sheet =>
        {
            if (raw.Count == 0) sheet.Remove(rules.Key);
            else sheet[rules.Key] = raw.Cast<object>().ToList();
            SheetRuleEngine.SettleCarried(system, actor.Reading(runtime.Resolver, system), sheet);
        });
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Items",
        new[] { EventMessage.Of(_moved >= 0 ? "Items.Got" : "Items.Lost", runtime.ActorTerm(ActorId), EventTerm.Entry(Type, ItemId, Name), Math.Abs(_moved)) }, new[] { ActorId });
}

/// <summary>A creature puts on, takes up or puts away something it carries. Putting on armor takes off the armor worn, and a shield the shield held. Undoable like damage.</summary>
/// <param name="Name">The item's own (English) name, for the log.</param>
public sealed record EquipItemCommand(string ActorId, string Type, string ItemId, string Name, bool On) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { ActorId };

    public string UndoKind => "Items";

    public void Apply(CampaignRuntime runtime)
    {
        if (runtime.System is not { SheetRules: { Inventory: { } rules } all } system || runtime.GetActorDocument(ActorId) is not { } actor) return;
        var resolver = actor.Reading(runtime.Resolver, system);
        var raw = SheetRuleEngine.RawList(actor.Sheet, rules.Key).ToList();
        if (!InventoryMoves.Equip(raw, rules, ItemId, On, WornOnce(all.ArmorClass, rules, resolver))) return;
        runtime.ChangeSheet(ActorId, sheet =>
        {
            sheet[rules.Key] = raw.Cast<object>().ToList();
            SheetRuleEngine.SettleCarried(system, resolver, sheet);
        });
    }

    // Which items the new one takes the place of: one suit of armor and one shield are worn at a time.
    private Func<string, bool>? WornOnce(ArmorClassRules? armor, InventoryRules rules, IEntryResolver resolver)
    {
        if (armor == null || SlotOf(ItemId) is not { } slot) return null;
        return id => SlotOf(id) == slot;

        string? SlotOf(string id) => rules.Types.Select(type => resolver.Resolve(type, id)).FirstOrDefault(e => e != null) is not { } entry ? null
            : SheetRuleEngine.IsShield(entry, armor) ? "shield" : SheetRuleEngine.IsBodyArmor(entry, armor) ? "armor" : null;
    }

    public SessionEvent Describe(CampaignRuntime runtime) => SessionEvent.From("Items",
        new[] { EventMessage.Of(On ? "Items.PutOn" : "Items.PutAway", runtime.ActorTerm(ActorId), EventTerm.Entry(Type, ItemId, Name)) }, new[] { ActorId });
}

/// <summary>Items or coins changed hands away from the live state (<see cref="IActorRepository.TryMoveItemAsync"/>, already stored): the table takes the sheets as they are now, so its
/// cards show them and its own later changes start from them.</summary>
public sealed record ItemHandedCommand(ItemMove Move, IReadOnlyList<ActorDocument> Actors) : IRuntimeCommand
{
    public IReadOnlyCollection<string> AffectedActorIds { get; } = Array.Empty<string>();

    public void Apply(CampaignRuntime runtime)
    {
        foreach (var actor in Actors) runtime.RefreshDocument(actor);
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        object what = Move.Coins ? EventTerm.Resource(Move.ItemId, Move.Name) : EventTerm.Entry(Move.Type, Move.ItemId, Move.Name);
        return SessionEvent.From("Items", new[]
        {
            Move.ToActorId == ItemMove.Stash ? EventMessage.Of("Items.Stashed", what, Move.Quantity) : EventMessage.Of("Items.Got", runtime.ActorTerm(Move.ToActorId), what, Move.Quantity)
        }, Actors.Select(a => a.Id).ToArray());
    }
}
