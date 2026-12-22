using Codex.Plugin.Abstractions;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>One spend a viewer may press on a roll: the system's key, its name (a word of the system, said in the reader's language by the page), and whether
/// the actor can pay for it now.</summary>
/// <param name="PaidBy">When the point is another actor's (a companion's owner's, <c>borrows</c>): that actor's name; null when the actor pays itself.</param>
/// <param name="Held">What the paying actor can pay from the track on this roll now.</param>
/// <param name="Asks">Whether the player picks the amount, and <paramref name="Suggested"/> the amount to start from: what the roll misses its number by, when that can be paid.</param>
public sealed record RollSpendChoice(string Key, string Label, bool CanPay, int Cost = 1, string Track = "", string? PaidBy = null, int Held = 0, bool Asks = false, int Suggested = 1);

/// <summary>Another actor whose pool may pay for a reroll: its document, its state at the table, and whether this viewer may edit it.</summary>
public sealed record RollSpendLender(ActorDocument Actor, ActorStateSnapshot? State, bool CanEdit);

/// <summary>
/// What the table shows a viewer who is not the DM. Their actor list already leaves out Hidden actors, so anything the
/// console renders from the runtime's full lists (the order, the roll log) is cut down to the actors in that list here.
/// Split out of <see cref="CombatConsole"/> so it can be tested without rendering the component (S2).
/// </summary>
public static class TableVisibility
{
    /// <summary>"Turn 2 of 4" for this viewer. A player counts only the rows they can see, and gets no count while an
    /// unseen participant acts, so neither the order's length nor a hidden ambusher's place in it shows.</summary>
    public static (int Position, int Count)? TurnPosition(EncounterSnapshot encounter, bool isDm, IReadOnlySet<string> visibleActorIds)
    {
        if (isDm) return (encounter.TurnIndex + 1, encounter.Participants.Count);
        var position = 0;
        var count = 0;
        for (var i = 0; i < encounter.Participants.Count; i++)
        {
            if (!visibleActorIds.Contains(encounter.Participants[i].ActorId)) continue;
            count++;
            if (i == encounter.TurnIndex) position = count;
        }

        return position == 0 ? null : (position, count);
    }

    /// <summary>The roll a player just made for <paramref name="actorId"/>, read back from the shared log: the latest entry of theirs with that label,
    /// never a secret one and never one another user rolled. A secret check the GM made for the same actor (a hazard's Perception) can land in the log
    /// between the player's roll and this read; it is not theirs to see.</summary>
    public static RollLogEntry? OwnLast(IEnumerable<RollLogEntry> log, string actorId, string? label, string rollerUserId) =>
        log.LastOrDefault(r => r.ActorId == actorId && r.Label == label && !r.IsSecret && r.RollerUserId == rollerUserId);

    /// <summary>The rerolls this viewer may press on a roll: the system's, when the roll can be rerolled, for the GM and the actor's owner (a secret roll for the GM
    /// alone), each with whether the actor can pay now. Empty otherwise.</summary>
    /// <param name="lenderOf">Finds the actor whose pool a borrowing kind pays from (<c>borrows</c>) by its id: a companion's reroll is offered only when it is found and the viewer
    /// may edit it (the GM always may). Without it, a borrowed pool offers nothing.</param>
    public static IReadOnlyList<RollSpendChoice> SpendsFor(SystemDefinition? system, RollLogEntry entry, bool isDm, bool isOwner, ActorStateSnapshot? state, ActorDocument? actor,
        Func<string, RollSpendLender?>? lenderOf = null)
    {
        if (system == null || actor == null || !(isDm || isOwner) || (entry.IsSecret && !isDm)) return Array.Empty<RollSpendChoice>();
        var kind = Codex.Rules.SheetLayout.KindOf(system, actor.Sheet);
        var choices = new List<RollSpendChoice>();
        RollSpendChoice Choice(RollSpendDefinition r, string track, int held, string? paidBy = null) => new(r.Key, r.Label.Length > 0 ? r.Label : r.Key, held >= r.Spend!.Amount, r.Spend.Amount, track,
            paidBy, held, r.Spend.Asks, entry.Dc is { } dc ? Math.Clamp(dc - entry.Total, 1, Math.Max(1, held)) : 1);
        foreach (var r in RollSpends.Offered(system, entry, actor.Sheet))
        {
            if (RollSpends.LenderOf(system, actor.Sheet, r.Spend!.Track, actor.Id) is { } lenderId)
            {
                // The lender's kind names the track in the reader's words; their count is what the button shows. It must be of the kind the link declares.
                if (lenderOf?.Invoke(lenderId) is not { } lender || !(isDm || lender.CanEdit)) continue;
                if (RollSpends.LenderOf(system, actor.Sheet, r.Spend.Track, actor.Id, _ => lender.Actor.Sheet) == null) continue;
                var lenderTrack = Codex.Rules.SheetLayout.KindOf(system, lender.Actor.Sheet)?.Tracks.FirstOrDefault(t => t.Key == r.Spend.Track)?.Label is { Length: > 0 } named ? named : r.Spend.Track;
                var held = RollSpends.Held(lender.State?.LiveView(system, lender.Actor.Sheet) ?? lender.Actor.Sheet, r.Spend.Track);
                choices.Add(Choice(r, lenderTrack, held, lender.Actor.Name));
                continue;
            }

            choices.Add(Choice(r, kind?.Tracks.FirstOrDefault(t => t.Key == r.Spend.Track)?.Label is { Length: > 0 } track ? track : r.Spend.Track,
                RollSpends.Payable(system, entry, r.Spend.Track, state, actor.Sheet)));
        }

        return choices;
    }

    /// <summary>The rerolls on the sheet page's last roll: only a roll that is in the table's shared log (as the table holds it now, so one already rerolled
    /// is not offered again) and only to someone who can edit the sheet (the GM or its owner).</summary>
    public static IReadOnlyList<RollSpendChoice> SpendsOnSheet(SystemDefinition? system, RuntimeSnapshot snapshot, RollLogEntry? roll, ActorDocument? actor, bool isDm, bool canEdit,
        Func<string, RollSpendLender?>? lenderOf = null)
    {
        if (roll == null || actor == null || !canEdit) return Array.Empty<RollSpendChoice>();
        return snapshot.RollLog.FirstOrDefault(r => r.Id == roll.Id) is { } current
            ? SpendsFor(system, current, isDm, true, snapshot.Actor(actor.Id), actor, lenderOf)
            : Array.Empty<RollSpendChoice>();
    }

    /// <summary>Who a roll of the log was made by. <paramref name="known"/> is every actor the viewer may see, retired ones too, so a roll of an actor retired since (a hazard's, when its
    /// encounter ended) still has its name. One the viewer may not see is never named: the GM gets its id, anyone else <paramref name="unseen"/>.</summary>
    public static string RollerName(string actorId, IReadOnlyDictionary<string, ActorDocument> known, bool isDm, string unseen) =>
        known.GetValueOrDefault(actorId)?.Name ?? (isDm ? actorId : unseen);

    /// <summary>The latest rolls this viewer may see: no secret rolls, and none made for an actor they cannot see, since a
    /// hidden monster's initiative or attack would announce it, dice and all, the moment the DM rolled for it (as the
    /// session log already avoids).</summary>
    public static IEnumerable<RollLogEntry> Rolls(IEnumerable<RollLogEntry> log, bool isDm, IReadOnlySet<string> visibleActorIds, int take = 20) =>
        log.Where(entry => isDm || (!entry.IsSecret && (entry.ActorId == null || visibleActorIds.Contains(entry.ActorId))))
            .OrderByDescending(entry => entry.Timestamp)
            .Take(take);
}
