using System.Collections;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using DefaultEcs;

namespace Codex.Runtime;

/// <summary>
/// The live table raising a system's declared events (overhaul step 6, "events → intents"): damage, healing, a turn starting
/// or ending, a rest, or any other event a sheet kind's system handles. The handler runs against the actor's sheet as the
/// table has it now (the cached document with the live pools and conditions laid over it); the intents it returns are applied
/// by <see cref="SheetIntents"/> as on the sheet page, then written back where the table keeps each thing:
/// <list type="bullet">
/// <item>numeric tracks in the actor's <see cref="ResourcePoolComponent"/>;</item>
/// <item>slot tracks and other sheet keys on the cached document, persisted key by key (<see cref="CampaignRuntime.SheetKeyWritten"/>);</item>
/// <item>conditions added or removed as table statuses, and on the sheet's own list.</item>
/// </list>
/// What the sheet leaves for the table is done here too: another actor's direct intents are applied to that actor (one level
/// deep: what they leave is said, not followed), and rolls, questions and log lines go to the session log.
/// <para>Intents that name a clock or a campaign table change the campaign's objects the table holds
/// (<see cref="CampaignRuntime.CampaignObjectState"/>), written back key by key; an event with no actor
/// (<see cref="RaiseOnCampaign"/>) is a campaign's own: a clock ticked from the table.</para>
/// </summary>
internal static class TableEvents
{
    /// <summary>Whether this runtime's system has sheet kinds and handles <paramref name="type"/> itself.</summary>
    public static bool Handles(CampaignRuntime runtime, string type) =>
        runtime.System is { SheetKinds.Count: > 0 } system && system.Events.ContainsKey(type);

    /// <summary>What raising an event did, for the session log.</summary>
    public sealed record Outcome(IReadOnlyList<EventMessage> Messages, IReadOnlyCollection<string> Touched, string? Failed = null)
    {
        public static readonly Outcome None = new(Array.Empty<EventMessage>(), Array.Empty<string>());
    }

    /// <param name="dice">Where a script handler's <c>ctx.d</c> rolls (null: at random); the faces it rolled are logged.</param>
    /// <param name="linked">Resolves the sheets linked actors' links point to; none: the runtime's own cached documents (<see cref="CampaignRuntime.LinkedFor"/>: unknown when it links to an actor the table does not hold).</param>
    public static Outcome Raise(CampaignRuntime runtime, string actorId, SheetEvent ev, IDiceSource? dice = null, ILinkedSheets? linked = null)
    {
        linked ??= runtime.LinkedFor(runtime.GetActorDocument(actorId)?.Sheet);
        var rolled = new RecordingDice(dice ?? RandomDiceSource.Shared);
        // What the creature was before this event's handler ran, so an `offer` intent can later take back the handler's changes and nothing else. The state is taken after
        // the whole event (its kill included, which runs below, in Follow).
        var before = runtime.StateOf(actorId);
        runtime.ForgetOfferNote(actorId);
        var outcome = Change(runtime, actorId, ev.Type, (system, live, messages) =>
        {
            var raised = SheetEvents.Raise(system, runtime.Resolver, live, ev, actorId, runtime.CampaignObjectState, rolled, linked);
            if (rolled.Said is { } faces) messages.Add(EventMessage.Of("Sheet.ScriptRolled", runtime.ActorTerm(actorId), EventWord(system, ev.Type), faces));
            Campaign(runtime, system, raised.Campaign, messages);
            return raised.Applied;
        }, linked);
        runtime.CompleteOffer(actorId, before);
        return outcome;
    }

    /// <summary>The faces a script handler rolled, in order, so the log replays the dice actually rolled (overhaul section 4,
    /// rule 3).</summary>
    private sealed class RecordingDice(IDiceSource inner) : IDiceSource
    {
        private readonly List<string> _faces = new();

        public int Roll(int sides)
        {
            var face = inner.Roll(sides);
            _faces.Add($"d{sides}: {face}");
            return face;
        }

        public string? Said => _faces.Count == 0 ? null : string.Join(", ", _faces);
    }

    /// <summary>Raises an event that is the campaign's, on no sheet: its handlers read only the event, and what they ask of
    /// actors is done to those actors.</summary>
    public static Outcome RaiseOnCampaign(CampaignRuntime runtime, SheetEvent ev, IDiceSource? dice = null)
    {
        if (runtime.System is not { } system) return Outcome.None;
        var messages = new List<EventMessage>();
        var touched = new List<string>();
        var rolled = new RecordingDice(dice ?? RandomDiceSource.Shared);
        SheetEventResult raised;
        try
        {
            raised = SheetEvents.Raise(system, runtime.Resolver, new Dictionary<string, object>(), ev, null, runtime.CampaignObjectState, rolled);
            if (rolled.Said is { } faces) messages.Add(EventMessage.Of("Sheet.ScriptRolled", system.Name, EventWord(system, ev.Type), faces));
        }
        catch (Exception ex) when (ex is SheetEventException or FormulaException)
        {
            return new Outcome(new[] { EventMessage.Of("Campaign.Failed", EventWord(system, ev.Type), ex.Message) }, touched, ex.Message);
        }

        Campaign(runtime, system, raised.Campaign, messages);
        Follow(runtime, system, null, raised.Applied, messages, touched);
        return new Outcome(messages, touched);
    }

    /// <summary>Writes back what the campaign's intents changed, and says it: each clock or row that moved, by its number.</summary>
    private static void Campaign(CampaignRuntime runtime, SystemDefinition system, CampaignIntentResult? result, List<EventMessage> messages)
    {
        if (result == null) return;
        foreach (var key in result.Changed) runtime.CampaignKeyWritten(key);
        var clocks = CampaignObjects.Clocks(runtime.CampaignObjectState);
        foreach (var (key, name, field, was, now) in result.Changes)
        {
            if (key == CampaignObjects.ClocksKey)
            {
                var clock = clocks.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                messages.Add(EventMessage.Of("Campaign.ClockChanged", ClockTerm(clock, name), was, now, clock?.Segments ?? 0));
            }
            else
            {
                var table = CampaignObjects.TableOf(system, key);
                var named = table?.Visibility == CampaignObjects.GmOnly ? EventTerm.GmOnly(name) : (object)name;
                messages.Add(EventMessage.Of("Campaign.RowChanged", Term(system, table?.Label ?? key), named, Term(system, field ?? ""), was, now));
            }
        }
    }

    // A clock's name as the log says it: marked for the GM alone when the clock is kept for the GM.
    private static object ClockTerm(CampaignClock? clock, string name) =>
        clock != null && string.Equals(clock.Visibility, CampaignObjects.GmOnly, StringComparison.OrdinalIgnoreCase) ? EventTerm.GmOnly(name) : name;

    /// <summary>Makes a roll from the system's definitions on the actor's live sheet and applies what it asks (a cost, a mark).
    /// <paramref name="made"/> receives the roll, for the roll log; null when the actor or the system is not there.</summary>
    public static Outcome Roll(CampaignRuntime runtime, string actorId, SheetRollRequest request, IDiceSource dice, out SheetRollResult? made, ILinkedSheets? linked = null,
        bool applyIntents = true)
    {
        linked ??= runtime.LinkedFor(runtime.GetActorDocument(actorId)?.Sheet);
        SheetRollResult? rolled = null;
        var outcome = Change(runtime, actorId, request.Definition, (system, live, messages) =>
        {
            rolled = SheetRolls.Roll(system, runtime.Resolver, live, request, dice, linked);
            // A roll made again (a reroll) pays for nothing a second time: what the first roll cost was paid then.
            if (!applyIntents) return new SheetIntentResult();
            var all = rolled.AllIntents().ToList();
            var applied = SheetIntents.Apply(system, runtime.Resolver, live, all.Where(i => !CampaignObjects.IsFor(i)), actorId, linked);
            var onCampaign = CampaignObjects.Apply(system, runtime.CampaignObjectState, all.Where(CampaignObjects.IsFor));
            Campaign(runtime, system, onCampaign, messages);
            applied.Left.AddRange(onCampaign.Left);
            applied.Left.AddRange(onCampaign.Raised);
            return applied;
        }, linked);
        made = rolled;
        return outcome;
    }

    /// <summary>Takes <paramref name="by"/> from a numeric track of the actor's live sheet (the table's pool and the sheet, as any intent changes them). The
    /// caller has checked the track holds that much.</summary>
    public static Outcome Spend(CampaignRuntime runtime, string actorId, string track, int by, ILinkedSheets? linked = null) =>
        Change(runtime, actorId, track, (system, live, _) => SheetIntents.Apply(system, runtime.Resolver, live,
            new[] { new SheetIntent("adjust", null, new Dictionary<string, object?> { ["track"] = track, ["by"] = (double)-by }) }, actorId, linked ?? runtime.LinkedFor(runtime.GetActorDocument(actorId)?.Sheet)), linked);

    /// <summary>One change an ability's script asked for (<see cref="TableScripts"/>), as any intent is applied. <paramref name="pool"/>: the pool it writes, when that is no
    /// track of the sheet's kind.</summary>
    public static Outcome Do(CampaignRuntime runtime, string actorId, SheetIntent intent, string? pool)
    {
        var linked = runtime.LinkedFor(runtime.GetActorDocument(actorId)?.Sheet);
        return Change(runtime, actorId, intent.Kind, (system, live, _) => SheetIntents.Apply(system, runtime.Resolver, live, new[] { intent }, actorId, linked, pool), linked, pool);
    }

    /// <summary>Runs <paramref name="act"/> on the actor's live sheet, writes back what changed, and does what is left for the
    /// table. A handler or roll that cannot run is said in the log and changes nothing.</summary>
    private static Outcome Change(CampaignRuntime runtime, string actorId, string what, Func<SystemDefinition, Dictionary<string, object>, List<EventMessage>, SheetIntentResult> act,
        ILinkedSheets? linked = null, string? pool = null)
    {
        if (runtime.System is not { } system || runtime.GetEntity(actorId) is not { } entity || runtime.GetActorDocument(actorId) is not { } doc)
        {
            return Outcome.None;
        }

        linked ??= runtime.LinkedFor(doc.Sheet);
        var messages = new List<EventMessage>();
        var touched = new List<string> { actorId };
        SheetIntentResult result;
        try
        {
            result = Apply(runtime, system, actorId, entity, doc, live => act(system, live, messages), messages, linked, pool);
        }
        catch (Exception ex) when (ex is SheetEventException or RollException or FormulaException)
        {
            return new Outcome(new[] { EventMessage.Of("Sheet.Failed", runtime.ActorTerm(actorId), what, ex.Message) }, touched, ex.Message);
        }

        Follow(runtime, system, actorId, result, messages, touched, linked);
        return new Outcome(messages, touched);
    }

    /// <summary>What a sheet (or the campaign, with no <paramref name="actorId"/>) left for the table: another actor's direct
    /// intents applied to them, the rest said.</summary>
    private static void Follow(CampaignRuntime runtime, SystemDefinition system, string? actorId, SheetIntentResult result, List<EventMessage> messages, List<string> touched,
        ILinkedSheets? linked = null)
    {
        FollowAll(runtime, system, actorId, result, messages, touched, linked);
        // Whoever else the handler changed is written with this command, not only the actor it names.
        runtime.MarkActorsDirty(touched);
    }

    private static void FollowAll(CampaignRuntime runtime, SystemDefinition system, string? actorId, SheetIntentResult result, List<EventMessage> messages, List<string> touched, ILinkedSheets? linked)
    {
        // `linked` is this actor's own; another actor's direct intent is worked out with that actor's links.
        foreach (var left in result.Left)
        {
            if (SheetEvents.TableKinds.Contains(left.Kind, StringComparer.Ordinal))
            {
                OnCreature(runtime, system, left.Actor ?? actorId, left, messages, touched);
                continue;
            }

            if (left.Actor is { } other && other != actorId && SheetEvents.DirectKinds.Contains(left.Kind, StringComparer.Ordinal) && !CampaignObjects.IsFor(left))
            {
                if (runtime.GetEntity(other) is { } otherEntity && runtime.GetActorDocument(other) is { } otherDoc)
                {
                    var fields = left.Fields.Where(f => f.Key != "actor").ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
                    var theirLinked = runtime.LinkedFor(otherDoc.Sheet);
                    try
                    {
                        var theirs = Apply(runtime, system, other, otherEntity, otherDoc,
                            live => SheetEvents.Raise(system, runtime.Resolver, live, new SheetEvent(left.Kind, fields), other, runtime.CampaignObjectState, null, theirLinked).Applied, messages, theirLinked);
                        foreach (var further in theirs.Left) messages.Add(Said(runtime, system, other, further));
                    }
                    catch (SheetEventException ex)
                    {
                        messages.Add(EventMessage.Of("Sheet.Failed", runtime.ActorTerm(other), left.Kind, ex.Message));
                    }

                    touched.Add(other);
                }
                else
                {
                    messages.Add(EventMessage.Of("Sheet.NotAtTable", Term(system, other), left.Kind));
                }

                continue;
            }

            messages.Add(Said(runtime, system, actorId, left));
        }
    }

    /// <summary>
    /// What the table does to a creature rather than to its sheet (the vitals handlers' intents, which a system's handler may
    /// return too): <c>kill</c> (by the system's vitals when it has them, which add its dead condition; otherwise what the
    /// creature held and the effects counted on its turns end, and the intent's <c>condition</c>, if any, is added),
    /// <c>endConcentration</c> (every effect it held up ends) and <c>counter { key, to | by | clear }</c> (a tally kept in its
    /// pools, beside the sheet).
    /// </summary>
    private static void OnCreature(CampaignRuntime runtime, SystemDefinition system, string? actorId, SheetIntent intent, List<EventMessage> messages, List<string> touched)
    {
        if (actorId == null || runtime.GetEntity(actorId) is not { } entity)
        {
            messages.Add(EventMessage.Of("Sheet.NotAtTable", Term(system, actorId ?? "?"), intent.Kind));
            return;
        }

        touched.Add(actorId);
        var name = runtime.ActorTerm(actorId);
        switch (intent.Kind)
        {
            case VitalsHandlers.KillKind:
                if (system.Vitals?.Down != null)
                {
                    if (TableRules.Kill(runtime, entity, actorId)) messages.Add(EventMessage.Of("Sheet.Killed", name));
                    break;
                }

                TableRules.EndConcentration(runtime, actorId, entity);
                TableRules.ExpireTurnsOf(runtime, actorId);
                if (intent.Fields.GetValueOrDefault("condition")?.ToString() is { Length: > 0 } condition && !CodexWorld.HasStatus(entity, condition))
                {
                    runtime.World.AddStatus(entity, condition, "died", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                }

                messages.Add(EventMessage.Of("Sheet.Killed", name));
                break;
            case VitalsHandlers.EndConcentrationKind:
                messages.Add(EventMessage.Of("Sheet.ConcentrationEnded", name, TableRules.EndConcentration(runtime, actorId, entity)));
                break;
            case SheetEvents.InitiativeKind when intent.Fields.GetValueOrDefault("before")?.ToString() == "current":
                // The line names no other creature: the one acting now may be one the reader cannot see.
                if (runtime.MoveBeforeCurrent(actorId)) messages.Add(EventMessage.Of("Initiative.MovedUp", name));
                break;
            case SheetEvents.OfferKind when intent.Fields.GetValueOrDefault("moment")?.ToString() is { Length: > 0 } moment && SystemMoments.Find(runtime.System, moment) is { OfferOnly: true }:
                runtime.NoteOffer(actorId, moment);
                break;
            case SheetEvents.OfferKind:
                // A script cannot be read before it runs, so a moment it offers that is no offer of the system is said here, to the GM's log, and nothing is offered.
                messages.Add(EventMessage.Of("Offer.NotAnOffer", name, intent.Fields.GetValueOrDefault("moment")?.ToString() ?? "?"));
                break;
            case VitalsHandlers.CounterKind when intent.Fields.GetValueOrDefault("key")?.ToString() is { Length: > 0 } key:
                var was = entity.Has<ResourcePoolComponent>() ? entity.Get<ResourcePoolComponent>().Get(key) : 0;
                TableRules.Counter(entity, intent.Fields);
                messages.Add(EventMessage.Of("Sheet.CounterChanged", name, Term(system, key), was, entity.Get<ResourcePoolComponent>().Get(key)));
                break;
            default:
                messages.Add(EventMessage.Of("Sheet.NotDone", name, intent.Kind));
                break;
        }
    }

    /// <summary>Runs <paramref name="act"/> on one actor's live sheet and writes back what changed; the changes are described
    /// into <paramref name="messages"/>.</summary>
    private static SheetIntentResult Apply(CampaignRuntime runtime, SystemDefinition system, string actorId, Entity entity, ActorDocument doc,
        Func<Dictionary<string, object>, SheetIntentResult> act, List<EventMessage> messages, ILinkedSheets? linked = null, string? alsoPool = null)
    {
        if (!entity.Has<ResourcePoolComponent>()) entity.Set(new ResourcePoolComponent());
        var pool = entity.Get<ResourcePoolComponent>();
        var model = new SheetModel(system, runtime.Resolver, doc.Sheet, linked);
        var numeric = model.TrackKeys().Select(model.TrackOf).OfType<SheetTrack>().Where(t => !t.IsSlots).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);

        // A feature's counter of uses (uses_*) is a number the table keeps in the pool too, so a roll that spends one (a ticked opt-in) lowers the table's
        // value and the sheet's together, as the Use button does.
        foreach (var key in doc.Sheet.Keys.Where(SheetRuleEngine.IsUsesKey)) numeric.Add(key);
        if (alsoPool != null) numeric.Add(alsoPool);

        // The sheet as the table has it (SheetConditions.LiveView): the pools win over the cached sheet for numeric tracks, and the table's
        // conditions join the sheet's own. It is what the handler runs on; only what the handler changes is written back to doc.Sheet below.
        var statuses = Statuses(entity);
        var own = SheetRuleEngine.RawList(doc.Sheet, SheetModel.ConditionsKey);
        // Only the pools this method writes back (the numeric tracks and uses_*) are laid over, so a key the handler changes is one the write-back below moves in the pool too.
        var numericPools = pool.Pools.Where(p => numeric.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var (_, valuedKey, _) in SheetConditions.Valued(system))
        {
            if (pool.Pools.TryGetValue(valuedKey, out var level)) numericPools[valuedKey] = level;
        }

        var live = SheetConditions.LiveView(system, doc.Sheet, numericPools, statuses, numeric);
        // The resources (hit points and their maximum) as the table has them, for a handler to read. No intent changes a resource, so nothing here is written back.
        foreach (var resource in system.Resources)
        {
            foreach (var key in new[] { resource.Key, system.MaxKeyOf(resource.Key) })
            {
                if (pool.Pools.TryGetValue(key, out var held)) live[key] = (long)held;
            }
        }

        var valuedKeys = SheetConditions.Valued(system).ToDictionary(v => v.Key, v => v.Condition, StringComparer.Ordinal);
        var before = SheetRuleEngine.RawList(live, SheetModel.ConditionsKey);

        var result = act(live);
        var name = runtime.ActorTerm(actorId);
        foreach (var key in result.Changed)
        {
            if (key == SheetModel.ConditionsKey)
            {
                var after = SheetRuleEngine.RawList(live, SheetModel.ConditionsKey);
                foreach (var added in after.Where(c => !before.Contains(c, StringComparer.OrdinalIgnoreCase)))
                {
                    // A campaign condition with an ending of its own is a status only, as when the GM adds it: a list entry beside it would outlive its rounds or its rest.
                    var ends = system.CampaignConditions.FirstOrDefault(c => string.Equals(c.Name, added, StringComparison.OrdinalIgnoreCase))?.Ends;
                    if (!CodexWorld.HasStatus(entity, added))
                    {
                        runtime.World.AddStatus(entity, added, "rules", ends?.Rounds ?? ActiveEffect.Indefinite, ends?.Turn == "start" ? EffectExpiry.StartOfTurn : EffectExpiry.EndOfTurn, actorId,
                            endsAt: ends?.Moment is { } moment ? new EffectEnd(moment, ends.Times ?? 1) : null);
                    }

                    if (ends == null && !own.Contains(added, StringComparer.OrdinalIgnoreCase)) own.Add(added);
                    messages.Add(EventMessage.Of("Sheet.ConditionAdded", name, EventTerm.Condition(added)));
                }

                foreach (var removed in before.Where(c => !after.Contains(c, StringComparer.OrdinalIgnoreCase)))
                {
                    runtime.World.RemoveStatus(entity, removed);
                    own.RemoveAll(c => string.Equals(c, removed, StringComparison.OrdinalIgnoreCase));
                    // The reason it was set for goes with it (a status's own reason is on the effect and went with it).
                    if (SheetConditions.ClearReason(doc.Sheet, removed)) runtime.SheetKeyWritten(actorId, SheetModel.ConditionReasonsKey);
                    messages.Add(EventMessage.Of("Sheet.ConditionRemoved", name, EventTerm.Condition(removed)));
                    // What the ended condition leaves behind as a condition of its own (Prone after Unconscious, `stays`): written once, and said on its own line.
                    foreach (var stayed in SheetConditions.Stays(system, removed).Where(c => !after.Contains(c, StringComparer.OrdinalIgnoreCase) && !own.Contains(c, StringComparer.OrdinalIgnoreCase)))
                    {
                        if (!CodexWorld.HasStatus(entity, stayed)) runtime.World.AddStatus(entity, stayed, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                        own.Add(stayed);
                        messages.Add(EventMessage.Of("Sheet.ConditionAdded", name, EventTerm.Condition(stayed)));
                    }
                }

                if (own.Count == 0) doc.Sheet.Remove(SheetModel.ConditionsKey);
                else doc.Sheet[SheetModel.ConditionsKey] = own.Cast<object>().ToList();
                runtime.SheetKeyWritten(actorId, SheetModel.ConditionsKey);
                continue;
            }

            // A valued condition's number: the table keeps it in the pool, and the sheet mirrors it (ActorSheetSync).
            if (valuedKeys.TryGetValue(key, out var valued))
            {
                var level = YamlValues.GetInt(live, key) ?? 0;
                var levelWas = pool.Pools.TryGetValue(key, out var heldLevel) ? heldLevel : 0;
                pool.Set(key, level);
                doc.Sheet[key] = (long)level;
                if (SheetConditions.ForgetReasonOnLevelChange(doc.Sheet, valued, levelWas, level)) runtime.SheetKeyWritten(actorId, SheetModel.ConditionReasonsKey);
                messages.Add(level == 0 ? EventMessage.Of("Condition.None", name, EventTerm.Condition(valued)) : EventMessage.Of("Condition.Level", name, EventTerm.Condition(valued), level));
                runtime.SheetKeyWritten(actorId, key);
                continue;
            }

            var label = Term(system, model.TrackOf(key)?.Label ?? (SheetRuleEngine.IsUsesKey(key) ? SheetRuleEngine.UsesLabel(doc.Sheet, key) : PoolLabel(system, key)));
            if (numeric.Contains(key))
            {
                var was = pool.Pools.TryGetValue(key, out var p) ? p : YamlValues.GetInt(doc.Sheet, key) ?? 0;
                var now = YamlValues.GetInt(live, key) ?? 0;
                pool.Set(key, now);
                doc.Sheet[key] = (long)now;
                if (was != now) messages.Add(EventMessage.Of("Sheet.TrackChanged", name, label, was, now));
            }
            else
            {
                if (live.TryGetValue(key, out var value)) doc.Sheet[key] = value;
                else doc.Sheet.Remove(key);
                // A list's entries changed (a skill's level): said by the list's name. A slot track says what it holds.
                var list = model.Kind?.KeyedLists.FirstOrDefault(l => l.Key == key)?.Label ?? model.Kind?.Lists.FirstOrDefault(l => l.Key == key)?.Label;
                messages.Add(list != null
                    ? EventMessage.Of("Sheet.ListChanged", name, Term(system, list))
                    : EventMessage.Of("Sheet.SlotsChanged", name, label, string.Join(", ", Texts(live.GetValueOrDefault(key)))));
            }

            runtime.SheetKeyWritten(actorId, key);
        }

        return result;
    }

    /// <summary>A resource by its label, a level of slots by its pool's ("Spell slots 2"); any other key as it is.</summary>
    private static string PoolLabel(SystemDefinition system, string key) =>
        system.Resources.FirstOrDefault(r => r.Key == key)?.Label
        ?? (system.SheetRules?.SlotPools.FirstOrDefault(p => p.OwnsLevel(key)) is { } slots && slots.TryLevel(key, out var level) ? $"{slots.Label} {level}" : key);

    private static List<string> Statuses(Entity entity) =>
        entity.Has<ActiveEffectsComponent>() ? entity.Get<ActiveEffectsComponent>().Effects.Select(e => e.EffectId).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();

    // What a slot track holds, flat: a list, or by level.
    private static IEnumerable<string> Texts(object? value) => value switch
    {
        IDictionary<string, object> levels => levels.OrderBy(l => l.Key, StringComparer.Ordinal).SelectMany(l => Texts(l.Value)),
        IEnumerable list and not string => list.Cast<object?>().Select(o => o?.ToString() ?? "").Where(t => t.Length > 0),
        _ => Array.Empty<string>()
    };

    /// <summary>A roll, a question or a log line the sheet could not answer, as the session log says it.</summary>
    private static EventMessage Said(CampaignRuntime runtime, SystemDefinition system, string? actorId, SheetIntent intent)
    {
        var who = intent.Actor is { } actor && actor != actorId ? runtime.ActorTerm(actor) : actorId != null ? runtime.ActorTerm(actorId) : Term(system, system.Name);
        if (CampaignObjects.IsFor(intent))
        {
            var named = intent.Fields.GetValueOrDefault("clock") ?? intent.Fields.GetValueOrDefault("row");
            return EventMessage.Of("Campaign.NotThere", named?.ToString() ?? "?");
        }

        switch (intent.Kind)
        {
            case SheetEvents.RollKind:
                // By the name on its button, which is what the reader looks for.
                var definition = intent.Fields.GetValueOrDefault("definition")?.ToString() ?? "?";
                return EventMessage.Of("Sheet.RollAsked", who, Term(system, system.Rolls.FirstOrDefault(r => r.Key == definition)?.Label ?? definition));
            case SheetEvents.AskKind:
                var choices = intent.Fields.GetValueOrDefault("choices") is IEnumerable list and not string
                    ? string.Join(", ", list.Cast<object?>().Select(c => system.DisplayValue(c?.ToString() ?? "")))
                    : "";
                var asked = intent.Fields.GetValueOrDefault("who")?.ToString() == "gm" ? "Sheet.AskGm" : "Sheet.AskPlayer";
                return EventMessage.Of(asked, who, choices);
            case SheetEvents.LogKind when intent.Fields.GetValueOrDefault("key")?.ToString() == CampaignObjects.FullLogKey
                                           && intent.Fields.GetValueOrDefault("args") is IEnumerable full and not string:
                var name = full.Cast<object?>().FirstOrDefault()?.ToString() ?? "";
                return EventMessage.Of("Campaign.ClockFull", ClockTerm(CampaignObjects.Clocks(runtime.CampaignObjectState).FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)), name));
            case SheetEvents.LogKind:
                var args = intent.Fields.GetValueOrDefault("args") is IEnumerable values and not string
                    ? values.Cast<object?>().Select(a => a?.ToString() ?? "").Select(a => runtime.GetActorDocument(a)?.Name ?? system.DisplayValue(a)).ToArray()
                    : Array.Empty<string>();
                var key = intent.Fields.GetValueOrDefault("key")?.ToString() ?? "";
                return EventMessage.Of("Sheet.Log", who, Term(system, key), string.Join(", ", args));
            default:
                return EventMessage.Of("Sheet.NotDone", who, intent.Kind);
        }
    }

    /// <summary>A word of the system's (a track's label, an event name, a log key), shown in the reader's language when the system's
    /// translation names it.</summary>
    /// <summary>An event's name for a message. A system's own translation wins; with none, the two turn events read as plain English instead of the raw key
    /// ("the end of turn rule rolled d20"), while the key stays the term's value for a translation to find.</summary>
    private static EventTerm EventWord(SystemDefinition system, string type)
    {
        var shown = system.DisplayValue(type);
        if (shown == type)
        {
            shown = type switch { "turnEnd" => "end of turn", "turnStart" => "start of turn", _ => type };
        }

        return new EventTerm(EventTerm.SystemKind, type, shown);
    }

    private static EventTerm Term(SystemDefinition system, string word) => new(EventTerm.SystemKind, word, system.DisplayValue(word));
}
