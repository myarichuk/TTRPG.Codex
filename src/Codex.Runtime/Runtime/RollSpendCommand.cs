using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>What the system's <c>rollSpends</c> offer on a roll: which rolls can be made again or added to, and what the actor holds to pay with. Pure, so the table pages and the
/// command agree.</summary>
public static class RollSpends
{
    /// <summary>Whether a named roll can be made again by itself: it only rolls, with no follow-up roll or intents (<c>then</c>) and no group of participants, since
    /// what the first roll applied would otherwise stand beside the second.</summary>
    public static bool CanReplay(SystemDefinition? system, string definition) =>
        system?.Rolls.FirstOrDefault(r => r.Key == definition) is { } roll && roll.Then.Count == 0 && roll.Participants == null;

    /// <summary>The system's spends that apply to this roll: none unless it was made for an actor with a check die, carries what it takes to make it again
    /// (<see cref="RollLogEntry.Replay"/>) and has not been made again. One that makes it again is not offered on a second roll, nor once something was added to the roll
    /// (which would be lost); one that adds is not offered on a named roll, whose outcome only that roll can work out. A fixed amount is added once, a picked one as often as
    /// the actor can pay.</summary>
    public static IReadOnlyList<RollSpendDefinition> Offered(SystemDefinition? system, RollLogEntry entry, IReadOnlyDictionary<string, object>? actorSheet = null)
    {
        if (system == null || system.RollSpends.Count == 0 || entry.ActorId == null || entry.Replay is not { } replay) return Array.Empty<RollSpendDefinition>();
        if (entry.RerolledBy != null) return Array.Empty<RollSpendDefinition>();
        // A roll already made twice and kept (advantage-style: some dice were dropped) is a fortune effect itself, and cannot be made again; it can be added to.
        var again = entry.RerollOf == null && entry.Dropped.Count == 0 && entry.Added == 0;
        bool Fits(RollSpendDefinition r) => r.Adds ? replay.Kind != RollReplay.OfDefinition && (entry.Added == 0 || r.Spend?.Asks == true) : again;
        var hasCheckDie = replay.Kind switch
        {
            RollReplay.OfDefinition => CanReplay(system, replay.RollKey ?? string.Empty)
                && system.Rolls.First(r => r.Key == replay.RollKey) is { Pool: null, Dice: { } dice } && string.Equals(dice.Trim(), system.Dice.Check.Trim(), StringComparison.OrdinalIgnoreCase),
            RollReplay.OfExpression or RollReplay.OfCheck => entry.CheckDieIndex != null,
            _ => false
        };
        if (!hasCheckDie) return Array.Empty<RollSpendDefinition>();
        // Only what the actor's kind of sheet has to pay with: a monster has no hero points.
        // A pool the kind borrows through a link (a companion's owner's hero points) counts, once the sheet names who it is borrowed from.
        var tracks = actorSheet == null ? null : SheetLayout.KindOf(system, actorSheet)?.Tracks.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        return system.RollSpends.Where(r => r.Spend != null && Fits(r) && (tracks == null || tracks.Contains(r.Spend.Track) || (actorSheet != null && LenderOf(system, actorSheet, r.Spend.Track, entry.ActorId) != null))).ToList();
    }

    /// <summary>The actor whose pool pays for <paramref name="track"/> on this sheet when the sheet's kind has no such track but borrows it (<c>borrows</c>): the id its link
    /// stores. Null for a kind with a track of its own, one that does not borrow it, and a sheet whose link names nobody.</summary>
    /// <param name="selfId">The borrower's own id: a link to itself lends nothing.</param>
    /// <param name="sheetOf">Finds a sheet by actor id; with it, the linked actor must be of the kind the link declares (a link to a sheet of another kind lends nothing).</param>
    public static string? LenderOf(SystemDefinition system, IReadOnlyDictionary<string, object> sheet, string track, string? selfId = null,
        Func<string, IReadOnlyDictionary<string, object>?>? sheetOf = null)
    {
        if (SheetLayout.KindOf(system, sheet) is not { } kind || kind.Tracks.Any(t => t.Key == track)) return null;
        if (kind.Borrows.FirstOrDefault(b => b.Pool == track) is not { } borrow || SheetLinks.ActorId(sheet, borrow.Link) is not { } id || id == selfId) return null;
        if (sheetOf == null) return id;
        var declared = kind.Links.FirstOrDefault(l => l.Key == borrow.Link)?.Kind;
        return sheetOf(id) is { } lent && SheetLayout.KindOf(system, lent) is { } lentKind && string.Equals(lentKind.Kind, declared, StringComparison.OrdinalIgnoreCase) ? id : null;
    }

    /// <summary>Whether this roll is the one that counts: a roll that was not rerolled does; of a roll and its reroll, the second does unless the reroll
    /// keeps the higher and the first was higher; a reroll that was taken back (the first roll is no longer marked) does not.</summary>
    public static bool Counts(SystemDefinition? system, RollLogEntry entry, Func<string, RollLogEntry?> find)
    {
        bool KeepsHigher(string? key) => system?.RollSpends.FirstOrDefault(r => r.Key == key)?.KeepsHigher == true;
        if (entry.RerollOf is { } firstId)
        {
            var first = find(firstId);
            return first != null && first.RerolledBy == entry.Id && !(KeepsHigher(entry.RerollKey) && first.Total > entry.Total);
        }

        if (entry.RerolledBy is { } nextId)
        {
            var next = find(nextId);
            return next != null && KeepsHigher(next.RerollKey) && entry.Total > next.Total;
        }

        return true;
    }

    /// <summary>What the sheet holds of a numeric track, laid out as the table has it (<see cref="ActorStateSnapshot.LiveView"/>); 0 when it holds none.</summary>
    public static int Held(IReadOnlyDictionary<string, object> liveSheet, string track) => YamlValues.GetInt(liveSheet, track) ?? 0;

    /// <summary>What an actor can pay from <paramref name="track"/> on this roll, from the table's snapshot and the actor's stored sheet: what it holds, without what this very
    /// roll gave it (<see cref="RollLogEntry.Changed"/>), which goes back when the roll is spent on.</summary>
    public static int Payable(SystemDefinition system, RollLogEntry entry, string track, ActorStateSnapshot? state, IReadOnlyDictionary<string, object> sheet) =>
        Payable(entry, track, state?.LiveView(system, sheet) ?? sheet);

    internal static int Payable(RollLogEntry entry, string track, IReadOnlyDictionary<string, object> liveSheet) =>
        Math.Max(0, Held(liveSheet, track) - (entry.Changed?.GetValueOrDefault(track) ?? 0));
}

/// <summary>Why a reroll was not made.</summary>
public enum RollSpendFailure
{
    None,

    /// <summary>The roll is not there, cannot be rerolled (no replay data, a roll with a follow-up, already rerolled, itself a reroll) or the system has no such reroll.</summary>
    NotOffered,

    /// <summary>Not the actor's owner or the GM, or a secret roll offered to someone who is not the GM.</summary>
    NotAllowed,

    /// <summary>The actor holds less than the reroll costs.</summary>
    Short,

    /// <summary>The roll could not be made again (its definition or dice failed); nothing was spent.</summary>
    CouldNotRoll
}

/// <summary>
/// Spends on a roll already made what the system's <c>rollSpends</c> declare (<see cref="RollSpendDefinition"/>): adds to it, or makes it again. What the roll's own <c>rolled</c>
/// event gave is taken back first, and the event is raised for the new result. The cost is taken from the actor's track as any intent takes it
/// (so undoing the command gives it back), the roll is made again the way it was made the first time (a dice expression against the same DC, a named roll
/// with the same inputs, a check), and both entries stay in the roll log: the first is marked <see cref="RollLogEntry.RerolledBy"/>, the new one
/// <see cref="RollLogEntry.RerollOf"/>. A named roll costs nothing a second time, as what its bonuses spent was paid with the first. Refused, and changing nothing,
/// when the actor cannot pay. <c>keep: higher</c> leaves the higher of the two totals standing (<see cref="Standing"/>).
/// </summary>
/// <param name="ActorId">The actor who made the roll.</param>
/// <param name="AsGm">Whether the one asking is the GM; otherwise only the actor's owner may, and never on a secret roll.</param>
/// <param name="Amount">How much to pay when the player picks it (<c>by: ask</c>); not read otherwise.</param>
public sealed record RollSpendCommand(string ActorId, string EntryId, string RerollKey, string UserId, bool AsGm = false, IDiceSource? Dice = null, int? Amount = null) : IUndoableCommand
{
    public IReadOnlyCollection<string> AffectedActorIds => _lenderId == null ? new[] { ActorId } : new[] { ActorId, _lenderId };

    public string UndoKind => "DiceRoll";

    // Whose pool paid, when the actor has none of its own and borrows it through a link (<c>borrows</c>: a companion's owner's hero points); null when it paid itself.
    private string? _lenderId;

    /// <summary>Why nothing was done; <see cref="RollSpendFailure.None"/> when the roll was made again.</summary>
    public RollSpendFailure Failed { get; private set; }

    /// <summary>Once applied: the new roll, as logged.</summary>
    public RollLogEntry? Made { get; private set; }

    /// <summary>Once applied: the roll that counts, the new one or (with <c>keep: higher</c>) the first when it was the higher.</summary>
    public RollLogEntry? Standing { get; private set; }

    /// <summary>Once applied, for a named roll: the new roll as the rules worked it out (its bonuses, dice and outcome), for the sheet's roll card.</summary>
    public SheetRollResult? Rolled { get; private set; }

    private RollLogEntry? _old;
    private RollSpendDefinition? _reroll;
    private TableEvents.Outcome _spent = TableEvents.Outcome.None;
    private int _paid;
    private int _was;
    private readonly List<EventMessage> _heard = new();

    public void Apply(CampaignRuntime runtime)
    {
        var system = runtime.System;
        _old = runtime.FindRoll(EntryId);
        _reroll = system?.RollSpends.FirstOrDefault(r => r.Key == RerollKey);
        var doc = runtime.GetActorDocument(ActorId);
        if (system == null || _old == null || _reroll?.Spend is not { } spend || doc == null || _old.ActorId != ActorId || !RollSpends.Offered(system, _old, doc.Sheet).Contains(_reroll))
        {
            Failed = RollSpendFailure.NotOffered;
            return;
        }

        // The pool that pays: the actor's own, or the linked actor's when its kind borrows it. Whoever spends the lender's point must be able to edit the lender too.
        var lenderId = RollSpends.LenderOf(system, doc.Sheet, spend.Track, ActorId, id => runtime.GetActorDocument(id) is { Retired: false } found ? found.Sheet : null);
        if (lenderId == null && RollSpends.LenderOf(system, doc.Sheet, spend.Track, ActorId) != null)
        {
            // The link names an actor that is not on the table, or not of the kind the link declares.
            Failed = RollSpendFailure.Short;
            return;
        }

        var payerId = lenderId ?? ActorId;
        var payer = lenderId == null ? doc : runtime.GetActorDocument(lenderId);
        if (!AsGm && (_old.IsSecret || doc.OwnerUserId != UserId || (lenderId != null && payer?.OwnerUserId != UserId)))
        {
            Failed = RollSpendFailure.NotAllowed;
            return;
        }

        // A lender who is not on the table cannot pay.
        _paid = spend.Asks ? Amount ?? 1 : spend.Amount;
        if (payer == null || runtime.GetEntity(payerId) == null || _paid < 1
            || (lenderId == null ? RollSpends.Payable(_old, spend.Track, runtime.LiveSheetOf(payer)) : RollSpends.Held(runtime.LiveSheetOf(payer), spend.Track)) < _paid)
        {
            Failed = RollSpendFailure.Short;
            return;
        }

        var payerBefore = lenderId == null ? null : runtime.StateOf(payerId);
        var gave = _old.Changed;
        _heard.AddRange(RolledEvents.TakeBack(runtime, _old));
        _spent = TableEvents.Spend(runtime, payerId, spend.Track, _paid);
        _was = _old.Total;
        bool? passed = null;
        var made = _spent.Failed != null ? null : _reroll.Adds ? AddTo(runtime, system, doc, _old, out passed) : Again(runtime, system, doc, _old, out passed);
        if (made == null)
        {
            // Nothing was rolled, so nothing is kept: the cost goes back.
            if (_spent.Failed == null) TableEvents.Spend(runtime, payerId, spend.Track, -_paid);
            RolledEvents.GiveAgain(runtime, _old, gave);
            _spent = TableEvents.Outcome.None;
            Failed = RollSpendFailure.CouldNotRoll;
            return;
        }

        _lenderId = lenderId;
        if (payerBefore != null) runtime.NoteLender(payerId, payerBefore);

        Made = Standing = made;
        if (!_reroll.Adds)
        {
            made.RerollOf = _old.Id;
            made.RerollKey = _reroll.Key;
            made.Turn = _old.Turn;
            _old.RerolledBy = made.Id;
            runtime.RollChanged(_old);
            var old = _old;
            runtime.NoteUndo(() =>
            {
                old.RerolledBy = null;
                runtime.RollChanged(old);
            });
            if (_reroll.KeepsHigher && _old.Total > made.Total)
            {
                Standing = _old;
                passed = _old.Replay!.Kind == RollReplay.OfDefinition ? MakeRollCommand.PassedOf(system, _old.Replay.RollKey, _old.Outcome) : Grade(runtime, system, doc, _old);
            }
        }

        // The result changed (or the same one stands again): the system hears of the roll that counts.
        _heard.AddRange(RolledEvents.Raise(runtime, Standing, KindOf(system, _old.Replay!), passed, Dice, _old.Replay!.Dc, Rolled));
    }

    private static string KindOf(SystemDefinition system, RollReplay replay) => replay.Kind switch
    {
        RollReplay.OfDefinition => replay.RollKey ?? string.Empty,
        RollReplay.OfCheck => IsSave(system, replay) ? CheckGrading.Save : CheckGrading.Check,
        _ => replay.RollKind ?? CheckGrading.Check
    };

    private static bool IsSave(SystemDefinition system, RollReplay replay) =>
        ActorChecks.Resolve(system, replay.Check ?? string.Empty, Enum.TryParse<CheckKind>(replay.CheckKind, out var kind) ? kind : null)?.Kind == CheckKind.Save;

    /// <summary>Adds what was paid to the roll and grades it again: the die stays as it fell.</summary>
    private RollLogEntry AddTo(CampaignRuntime runtime, SystemDefinition system, ActorDocument doc, RollLogEntry old, out bool? passed)
    {
        var (total, added, outcome, mark, effect) = (old.Total, old.Added, old.Outcome, old.Mark, old.CriticalEffect);
        runtime.NoteUndo(() =>
        {
            (old.Total, old.Added, old.Outcome, old.Mark, old.CriticalEffect) = (total, added, outcome, mark, effect);
            runtime.RollChanged(old);
        });
        old.Total += _paid;
        old.Added += _paid;
        passed = Grade(runtime, system, doc, old);
        CheckGrading.AttachEffect(old, old.Replay!.CriticalEffect);
        runtime.RollChanged(old);
        return old;
    }

    // Grades a dice expression or a check against the number it was made against, as when it was rolled.
    private static bool? Grade(CampaignRuntime runtime, SystemDefinition system, ActorDocument doc, RollLogEntry entry)
    {
        var replay = entry.Replay!;
        var sheet = runtime.LiveSheetOf(doc);
        if (replay.Kind != RollReplay.OfCheck) return CheckGrading.Apply(entry, system, runtime.Resolver, sheet, replay.Dc, replay.RollKind, replay.CriticalFrom);
        if (replay.Dc is not { } dc) return null;
        int? natural = entry.CheckDieIndex is { } at && at >= 0 && at < entry.Kept.Count ? entry.Kept[at] : null;
        var graded = ActorChecks.Grade(system, runtime.Resolver, sheet, entry.Total, natural, dc, KindOf(system, replay));
        (entry.Outcome, entry.Mark) = (graded.Key, graded.Mark);
        return graded.Passed;
    }

    private RollLogEntry? Again(CampaignRuntime runtime, SystemDefinition system, ActorDocument doc, RollLogEntry old, out bool? passed)
    {
        passed = null;
        var replay = old.Replay!;
        switch (replay.Kind)
        {
            case RollReplay.OfExpression:
                DiceRollResult result;
                try
                {
                    result = runtime.DiceRoller.Roll(old.Expression);
                }
                catch (FormatException)
                {
                    return null;
                }

                var entry = new RollLogEntry
                {
                    ActorId = ActorId,
                    RollerUserId = UserId,
                    Expression = old.Expression,
                    Result = result.ToString(),
                    Total = result.Total,
                    IsSecret = old.IsSecret,
                    Label = old.Label,
                    About = old.About,
                    Why = old.Why.ToList(),
                    Kept = result.Kept.ToList(),
                    Dropped = result.Dropped.ToList(),
                    Modifier = result.Modifier,
                    CheckDieIndex = result.CheckDieIndex,
                    Nonlethal = old.Nonlethal
                };
                // Against the same number as the first roll, so its degree is worked out again.
                entry.Replay = replay;
                passed = Grade(runtime, system, doc, entry);
                // The weapon's effect goes with the new roll if that one is a critical success, whatever the first was.
                CheckGrading.AttachEffect(entry, replay.CriticalEffect);
                runtime.RecordRoll(entry);
                return entry;
            case RollReplay.OfDefinition:
                var request = new SheetRollRequest
                {
                    Definition = replay.RollKey ?? string.Empty,
                    Inputs = replay.Inputs,
                    SuppliedBy = replay.SuppliedBy,
                    OptIns = replay.OptIns,
                    OptInsPaid = true
                };
                var outcome = TableEvents.Roll(runtime, ActorId, request, Dice ?? new RandomDiceSource(), out var rolled, applyIntents: false);
                if (rolled == null || outcome.Failed != null) return null;
                Rolled = rolled;
                var made = MakeRollCommand.EntryOf(runtime, ActorId, UserId, rolled, old.IsSecret);
                runtime.RecordRoll(made);
                passed = MakeRollCommand.PassedOf(system, rolled.Definition, rolled.Outcome);
                return made;
            case RollReplay.OfCheck:
                var check = runtime.Checks.Make(new CheckRequest
                {
                    ActorId = ActorId,
                    Check = replay.Check ?? string.Empty,
                    Kind = Enum.TryParse<CheckKind>(replay.CheckKind, out var kind) ? kind : null,
                    Dc = replay.Dc,
                    Bonus = replay.Bonus,
                    Dice = replay.Dice,
                    OptIns = replay.OptIns,
                    Secret = old.IsSecret
                }, UserId);
                if (check.Failed != CheckFailure.None || check.Logged is not { } logged) return null;
                logged.Replay = replay;
                passed = check.Outcome?.Passed;
                return logged;
            default:
                return null;
        }
    }

    public SessionEvent Describe(CampaignRuntime runtime)
    {
        var actor = runtime.ActorTerm(ActorId);
        var system = runtime.System;
        var cost = new EventTerm(EventTerm.SystemKind, _reroll?.Label is { Length: > 0 } label ? label : RerollKey, system?.DisplayValue(_reroll?.Label is { Length: > 0 } l ? l : RerollKey) ?? RerollKey);
        EventMessage message;
        var parts = new List<EventMessage>();
        if (Failed != RollSpendFailure.None)
        {
            message = Failed == RollSpendFailure.Short ? EventMessage.Of("Roll.Reroll.Short", actor, cost) : EventMessage.Of("Roll.Reroll.Refused", actor);
        }
        else if (Made!.IsSecret)
        {
            message = EventMessage.Of(_reroll!.Adds ? "Roll.Added.Secret" : "Roll.Reroll.Secret", actor);
        }
        else
        {
            var what = _old!.Name ?? _old.Label ?? _old.Expression;
            var named = new EventTerm(EventTerm.SystemKind, what, system?.DisplayValue(what) ?? what);
            // When the point was the lender's (a companion's owner's), the line says whose.
            if (_reroll!.Adds)
            {
                message = Made.Outcome is { } outcome
                    ? EventMessage.Of("Roll.AddedDegree", actor, cost, _paid, named, Made.Total, _was, Made.Dc != null ? EventTerm.Degree(outcome) : new EventTerm(EventTerm.SystemKind, outcome, system?.DisplayValue(outcome) ?? outcome))
                    : EventMessage.Of("Roll.Added", actor, cost, _paid, named, Made.Total, _was);
            }
            else if (_lenderId == null)
            {
                message = EventMessage.Of(_reroll!.KeepsHigher ? "Roll.RerolledHigher" : "Roll.Rerolled", actor, cost, named, Made.Total, _old.Total);
            }
            else
            {
                // Whose it was, and how much of which pool: the pool is named as the lender's kind labels it.
                var track = _reroll!.Spend!.Track;
                var poolLabel = runtime.GetActorDocument(_lenderId) is { } lender && system != null && SheetLayout.KindOf(system, lender.Sheet)?.Tracks.FirstOrDefault(t => t.Key == track)?.Label is { Length: > 0 } named2 ? named2 : track;
                var pool = new EventTerm(EventTerm.SystemKind, poolLabel, system?.DisplayValue(poolLabel) ?? poolLabel);
                message = EventMessage.Of(_reroll.KeepsHigher ? "Roll.RerolledHigherFrom" : "Roll.RerolledFrom", actor, cost, named, Made.Total, _old.Total, runtime.ActorTerm(_lenderId), _paid, pool);
            }

            parts.AddRange(_spent.Messages.Concat(_heard));
        }

        parts.Insert(0, message);
        return SessionEvent.From("DiceRoll", parts, AffectedActorIds);
    }
}
