using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;

namespace Codex.Runtime;

/// <summary>
/// The system's <c>rolled</c> event: raised after an actor's attack, save, check or death save was graded, by the commands that make such rolls (never by
/// <see cref="CampaignRuntime.RecordRoll"/>, which also logs initiative, hit dice and a hazard's rolls). Not raised for a secret roll, since what the event changes
/// would give the result away, nor for a roll nobody graded. What it changed in the actor's pools is kept on the roll (<see cref="RollLogEntry.Changed"/>), so a
/// spend on the roll can take it back first: the points a failure gave are not there to pay for undoing that failure.
/// </summary>
internal static class RolledEvents
{
    /// <summary>Raises the event for a graded roll, inside the actor's undoable change. <paramref name="passed"/> is null when the outcome does not say.</summary>
    /// <param name="kind">What was rolled: <c>attack</c>, <c>save</c>, <c>check</c>, <c>deathSave</c> or a named roll's key.</param>
    /// <param name="roll">For a named roll, the roll as the rules made it: the event carries its inputs.</param>
    public static IReadOnlyList<EventMessage> Raise(CampaignRuntime runtime, RollLogEntry entry, string kind, bool? passed, IDiceSource? dice = null, int? dc = null,
        SheetRollResult? roll = null)
    {
        if (entry is not { ActorId: { } actorId, IsSecret: false } || (passed == null && entry.Outcome == null) || !TableEvents.Handles(runtime, "rolled") || runtime.GetEntity(actorId) is not { } entity)
        {
            return Array.Empty<EventMessage>();
        }

        entry.Turn ??= runtime.TurnStamp;
        int? natural = entry.CheckDieIndex is { } at && at >= 0 && at < entry.Kept.Count ? entry.Kept[at] : null;
        var ev = SheetEvent.Of("rolled", ("kind", kind), ("name", entry.Name ?? entry.Label), ("total", entry.Total), ("natural", natural), ("dc", dc ?? entry.Dc),
            ("outcome", entry.Outcome), ("passed", passed), ("again", entry.RerollOf != null), ("changedThisTurn", runtime.ChangedThisTurn(entry)),
            ("inputs", SheetEvent.InputsOf(roll)));
        var before = Pools(entity);
        var outcome = TableEvents.Raise(runtime, actorId, ev, dice);
        var after = Pools(entity);
        var changed = after.Keys.Union(before.Keys).Select(k => (Key: k, By: after.GetValueOrDefault(k) - before.GetValueOrDefault(k))).Where(c => c.By != 0).ToDictionary(c => c.Key, c => c.By);
        if (changed.Count > 0)
        {
            entry.Changed = changed;
            runtime.RollChanged(entry);
            runtime.NoteUndo(() => Forget(runtime, entry));
        }

        return outcome.Messages;
    }

    /// <summary>Takes back what the event changed for this roll (<see cref="RollLogEntry.Changed"/>), and says it.</summary>
    public static IReadOnlyList<EventMessage> TakeBack(CampaignRuntime runtime, RollLogEntry entry)
    {
        if (entry.Changed is not { Count: > 0 } changed || entry.ActorId is not { } actorId
            || runtime.GetEntity(actorId) is not { } entity || runtime.GetActorDocument(actorId) is not { } doc) return Array.Empty<EventMessage>();
        var messages = new List<EventMessage>();
        var pool = entity.Get<ResourcePoolComponent>();
        foreach (var (key, by) in changed)
        {
            var was = pool.Get(key);
            var now = Math.Max(0, was - by);
            pool.Set(key, now);
            if (doc.Sheet.ContainsKey(key))
            {
                doc.Sheet[key] = (long)now;
                runtime.SheetKeyWritten(actorId, key);
            }

            var label = (runtime.System is { } system ? SheetLayout.KindOf(system, doc.Sheet)?.Tracks.FirstOrDefault(t => t.Key == key)?.Label : null) is { Length: > 0 } named ? named : key;
            messages.Add(EventMessage.Of("Sheet.TrackChanged", runtime.ActorTerm(actorId), new EventTerm(EventTerm.SystemKind, label, runtime.System?.DisplayValue(label) ?? label), was, now));
        }

        Forget(runtime, entry);
        runtime.NoteUndo(() =>
        {
            entry.Changed = changed;
            runtime.RollChanged(entry);
        });
        return messages;
    }

    /// <summary>Puts back what <see cref="TakeBack"/> took, when the spend came to nothing.</summary>
    public static void GiveAgain(CampaignRuntime runtime, RollLogEntry entry, Dictionary<string, int>? changed)
    {
        if (changed == null || entry.ActorId is not { } actorId || runtime.GetEntity(actorId) is not { } entity || runtime.GetActorDocument(actorId) is not { } doc) return;
        foreach (var (key, by) in changed)
        {
            var now = entity.Get<ResourcePoolComponent>().Get(key) + by;
            entity.Get<ResourcePoolComponent>().Set(key, now);
            if (doc.Sheet.ContainsKey(key)) doc.Sheet[key] = (long)now;
        }

        entry.Changed = changed;
        runtime.RollChanged(entry);
    }

    private static void Forget(CampaignRuntime runtime, RollLogEntry entry)
    {
        entry.Changed = null;
        runtime.RollChanged(entry);
    }

    private static Dictionary<string, int> Pools(DefaultEcs.Entity entity) =>
        entity.Has<ResourcePoolComponent>() ? new Dictionary<string, int>(entity.Get<ResourcePoolComponent>().Pools) : new Dictionary<string, int>();
}
