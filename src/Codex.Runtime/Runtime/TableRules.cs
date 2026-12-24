using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using DefaultEcs;

namespace Codex.Runtime;

/// <summary>
/// The table's vitals rules, as <c>system.yaml</c>'s <c>vitals:</c> section describes them: damage
/// types against a creature's resistances, what reaching zero does, death saves, temporary hit
/// points, exhaustion levels, hit dice and rests. The rules are <see cref="VitalsHandlers"/>, which return intents; this
/// reads the creature for them, applies what they return to the entity on the runtime's command loop, and carries out the
/// intents only the table can (a kill, an end of concentration). The commands call in and describe what came back.
/// A system without <see cref="VitalsRules"/> gets the plain behaviour: damage stops at zero.
/// </summary>
internal static class TableRules
{
    public static string PrimaryKey(CampaignRuntime runtime) => SystemDefinition.PrimaryKeyOf(runtime.System);
    public static string PrimaryMaxKey(CampaignRuntime runtime) => MaxKeyOf(runtime, PrimaryKey(runtime));
    public static string TemporaryKey(CampaignRuntime runtime) => SystemDefinition.TemporaryKeyOf(runtime.System);

    /// <summary>The one rule for where a pool's maximum lives (R9): <see cref="SystemDefinition.MaxKeyOf"/>.</summary>
    public static string MaxKeyOf(CampaignRuntime runtime, string key) => SystemDefinition.PoolMaxKey(runtime.System, key);

    // ---- The vitals handlers' view and intents ----

    /// <summary>The creature as <see cref="VitalsHandlers"/> read it; null when it has no pools, which the rules do not touch.</summary>
    /// <param name="withoutPools">Reads a creature with no pools too (reviving changes only its conditions then).</param>
    private static VitalsView? View(CampaignRuntime runtime, string actorId, Entity entity, bool withoutPools = false)
    {
        var hasPools = entity.Has<ResourcePoolComponent>();
        if (!hasPools && !withoutPools) return null;
        var doc = runtime.GetActorDocument(actorId);
        var conditions = entity.Has<ActiveEffectsComponent>() ? entity.Get<ActiveEffectsComponent>().Effects.Select(e => e.EffectId).ToList() : new List<string>();
        var pools = hasPools ? new Dictionary<string, int>(entity.Get<ResourcePoolComponent>().Pools) : new Dictionary<string, int>();
        return new VitalsView(pools, conditions, doc?.Kind == ActorKind.PlayerCharacter, doc?.Sheet, hasPools);
    }

    /// <summary>Applies what a vitals handler returned to the creature it read, in order: pools, the table's tallies,
    /// conditions, a kill, an end of concentration. A roll it asks for is the caller's to say.</summary>
    internal static void Apply(CampaignRuntime runtime, string actorId, Entity entity, IEnumerable<SheetIntent> intents)
    {
        foreach (var intent in intents)
        {
            var fields = intent.Fields;
            switch (intent.Kind)
            {
                case "set" when fields.GetValueOrDefault("track")?.ToString() is { } track && YamlValues.ToNumber(fields.GetValueOrDefault("to")) is { } to:
                    Pools(entity).Set(track, (int)to);
                    break;
                case VitalsHandlers.CounterKind:
                    Counter(entity, fields);
                    break;
                case "condition" when fields.GetValueOrDefault("add")?.ToString() is { Length: > 0 } add:
                    runtime.World.AddStatus(entity, add, fields.GetValueOrDefault("source")?.ToString() ?? "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                    break;
                case "condition" when fields.GetValueOrDefault("remove")?.ToString() is { Length: > 0 } remove:
                    RemoveStatusLeaving(runtime, entity, actorId, remove);
                    break;
                case VitalsHandlers.KillKind:
                    Kill(runtime, entity, actorId);
                    break;
                case VitalsHandlers.EndConcentrationKind:
                    EndConcentration(runtime, actorId, entity);
                    break;
            }
        }
    }

    /// <summary><c>counter { key, to } | { key, by } | { key, clear: true }</c>: a tally the table keeps in the creature's pools,
    /// beside the sheet.</summary>
    internal static void Counter(Entity entity, IReadOnlyDictionary<string, object?> fields)
    {
        if (fields.GetValueOrDefault("key")?.ToString() is not { Length: > 0 } key) return;
        var pool = Pools(entity);
        if (fields.GetValueOrDefault("clear") is true) pool.Pools.Remove(key);
        else if (YamlValues.ToNumber(fields.GetValueOrDefault("to")) is { } to) pool.Set(key, (int)to);
        else if (YamlValues.ToNumber(fields.GetValueOrDefault("by")) is { } by) pool.Modify(key, (int)by);
    }

    private static ResourcePoolComponent Pools(Entity entity)
    {
        if (!entity.Has<ResourcePoolComponent>()) entity.Set(new ResourcePoolComponent());
        return entity.Get<ResourcePoolComponent>();
    }

    private static T Run<T>(CampaignRuntime runtime, string actorId, Entity entity, VitalsResult<T> result)
    {
        Apply(runtime, actorId, entity, result.Intents);
        return result.Report;
    }

    // ---- Damage ----

    /// <summary>Damage by the vitals rules (<see cref="VitalsHandlers.Damage"/>), applied to the creature.</summary>
    public static DamageReport ApplyDamage(CampaignRuntime runtime, string actorId, Entity entity, string poolName, int amount, string? damageType, bool isCritical, bool nonlethal = false, int blocked = 0, IReadOnlyList<DamagePart>? also = null, IReadOnlyCollection<string>? counted = null) =>
        View(runtime, actorId, entity) is { } view
            ? Run(runtime, actorId, entity, VitalsHandlers.Damage(runtime.System, view, poolName, amount, damageType, isCritical, nonlethal, blocked, also, counted))
            : DamageReport.Nothing;

    // ---- Healing and temporary hit points ----

    /// <summary>Healing by the vitals rules (<see cref="VitalsHandlers.Heal"/>), applied to the creature.</summary>
    public static HealReport ApplyHealing(CampaignRuntime runtime, string actorId, Entity entity, string poolName, int amount) =>
        View(runtime, actorId, entity) is { } view
            ? Run(runtime, actorId, entity, VitalsHandlers.Heal(runtime.System, view, poolName, amount))
            : HealReport.Nothing;

    /// <summary>Temporary hit points by the vitals rules (<see cref="VitalsHandlers.GrantTemporary"/>): they do not stack.</summary>
    public static bool GrantTemporary(CampaignRuntime runtime, string actorId, Entity entity, int amount) =>
        View(runtime, actorId, entity) is { } view && Run(runtime, actorId, entity, VitalsHandlers.GrantTemporary(runtime.System, view, amount));

    // ---- Death saves ----

    /// <summary>Rolls a death save with the table's dice and records it (<see cref="VitalsHandlers.RollDeathSave"/>).</summary>
    public static DeathSaveReport RollDeathSave(CampaignRuntime runtime, string actorId, Entity entity) =>
        View(runtime, actorId, entity) is { } view
            ? Run(runtime, actorId, entity, VitalsHandlers.RollDeathSave(runtime.System, view, die => runtime.DiceRoller.Roll(die).Total))
            : DeathSaveReport.None;

    /// <summary>Records a death save the player rolled themselves (or a hit while down).</summary>
    public static DeathSaveReport RecordDeathSave(CampaignRuntime runtime, string actorId, Entity entity, bool success, int count) =>
        View(runtime, actorId, entity) is { } view
            ? Run(runtime, actorId, entity, VitalsHandlers.RecordDeathSave(runtime.System, view, success, count))
            : DeathSaveReport.None;

    /// <summary>A creature at zero that is no longer dying: still unconscious, no more saves.</summary>
    public static bool Stabilize(CampaignRuntime runtime, string actorId, Entity entity) =>
        View(runtime, actorId, entity) is { } view && Run(runtime, actorId, entity, VitalsHandlers.Stabilize(runtime.System, view));

    // ---- Exhaustion ----

    /// <summary>Moves the exhaustion level by <paramref name="delta"/> within 0 and the maximum; reaching the maximum kills.</summary>
    public static (int Level, bool Died)? AdjustExhaustion(CampaignRuntime runtime, string actorId, Entity entity, int delta) =>
        View(runtime, actorId, entity) is { } view
            ? Run(runtime, actorId, entity, VitalsHandlers.AdjustExhaustion(runtime.System, view, delta))
            : null;

    // ---- Valued conditions ----

    /// <summary>Moves a valued condition's value by <paramref name="delta"/> within 0 and its maximum (a number or a formula, worked out on the live view).
    /// The exhaustion condition goes through <see cref="VitalsHandlers.AdjustExhaustion"/>, which also kills at the top level. Never writes a status: the value
    /// is the condition's only record. Null when the system has no such valued condition (or the creature no pools).</summary>
    public static (string Name, int Level, bool Died)? AdjustCondition(CampaignRuntime runtime, string actorId, Entity entity, string condition, int delta)
    {
        if (VitalsHandlers.IsExhaustion(runtime.System, condition))
        {
            var name = runtime.System!.Vitals!.Exhaustion!.Condition ?? condition;
            return AdjustExhaustion(runtime, actorId, entity, delta) is { } o ? (name, o.Level, o.Died) : null;
        }

        if (runtime.System is not { } system || SheetConditions.EffectOf(system, condition) is not { Effect.Value: { } value } found) return null;
        var pool = Pools(entity);
        var key = SheetConditions.KeyOf(found.Name, value);
        var max = runtime.GetActorDocument(actorId) is { } doc
            ? new SheetRuleEngine(system, runtime.Resolver).ConditionMax(found.Name, runtime.LiveSheetOf(doc))
            : null;
        var level = Math.Clamp(pool.Get(key) + delta, 0, max ?? int.MaxValue);
        pool.Set(key, level);
        return (found.Name, level, false);
    }

    /// <summary>The key a valued condition's number lives under (the exhaustion level's, or <c>value.key</c>), or null when the system has no such valued condition.</summary>
    internal static string? ValuedKeyOf(SystemDefinition? system, string condition)
    {
        if (system == null) return null;
        if (VitalsHandlers.IsExhaustion(system, condition)) return system.Vitals!.Exhaustion!.Key;
        return SheetConditions.EffectOf(system, condition) is { Effect.Value: { } value } found ? SheetConditions.KeyOf(found.Name, value) : null;
    }

    /// <summary>Keeps the reason a valued condition was raised for, on the sheet: set when the level goes from 0 to above it (a raise without a reason clears an old one),
    /// forgotten when the level reaches 0. Returns the reason kept, or null. Written as a new map, so an undo point sees the change.</summary>
    internal static string? NoteReason(CampaignRuntime runtime, string actorId, string condition, int was, int now, string? reason, bool restate = false)
    {
        if (runtime.GetActorDocument(actorId) is not { } doc) return null;
        string? kept = null;
        var changed = false;
        if (now <= 0) changed = SheetConditions.ClearReason(doc.Sheet, condition);
        // Adding a condition already held, with a reason typed (the add panel): the reason is set, or replaced, without changing the level.
        else if (restate && SheetConditions.CleanReason(reason) is { } restated)
        {
            kept = restated;
            changed = SheetConditions.SetReason(doc.Sheet, condition, kept);
        }
        else if (was <= 0)
        {
            kept = SheetConditions.CleanReason(reason);
            changed = SheetConditions.SetReason(doc.Sheet, condition, kept);
        }

        if (changed) runtime.SheetKeyWritten(actorId, SheetModel.ConditionReasonsKey);
        return kept;
    }

    /// <summary>Lowers every valued condition whose <c>decrease.on</c> is <paramref name="moment"/> (<c>turnEnd</c>, <c>turnStart</c>, a rest or a moment) by its
    /// <c>by</c>, on this creature, never below 0. Returns what happened, in words, for the log: with the creature named (<paramref name="nested"/> false), or
    /// without it for a line that is already about the creature (a rest). A condition at 0 is left alone.</summary>
    public static List<EventMessage> DecreaseConditions(CampaignRuntime runtime, string actorId, Entity entity, string moment, bool nested)
    {
        var messages = new List<EventMessage>();
        if (runtime.System is not { } system || !entity.Has<ResourcePoolComponent>()) return messages;
        var pool = entity.Get<ResourcePoolComponent>();
        foreach (var drop in SheetConditions.Drops(system, key => pool.Pools.TryGetValue(key, out var now) ? now : null, moment))
        {
            pool.Set(drop.Key, drop.To);
            if (drop.To == 0) NoteReason(runtime, actorId, drop.Condition, drop.From, 0, null);
            var term = EventTerm.Condition(drop.Condition);
            messages.Add(nested
                ? drop.To == 0 ? EventMessage.Of("Rest.ConditionEnds", term) : EventMessage.Of("Rest.ConditionDrops", term, drop.To)
                : drop.To == 0 ? EventMessage.Of("Condition.Ends", runtime.ActorTerm(actorId), term) : EventMessage.Of("Condition.Drops", runtime.ActorTerm(actorId), term, drop.To));
        }

        return messages;
    }

    // ---- Endings at a moment ----

    /// <summary>A rest or a moment as the log names it: a rest by its name and a declared moment by its key, each read in the reader's language (the system's translation); the built-in
    /// dawn moment, whose label is its key, and a name the system does not know stay as they are.</summary>
    internal static object MomentTerm(CampaignRuntime runtime, string moment) =>
        SystemMoments.Find(runtime.System, moment) is { } found
            ? found.IsRest ? EventTerm.Rest(found.Key) : found.Kind == MomentKind.Declared ? EventTerm.Moment(found.Key, found.Label) : found.Label
            : moment;

    /// <summary>
    /// <paramref name="moment"/> (a rest of the creature's, or a moment of the table) comes for this creature only (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 4.2):
    /// <list type="bullet">
    /// <item>each of its statuses that ends at that moment (<see cref="ActiveEffect.EndsAt"/>, any case) counts it down by one, and goes when none are left. It goes through
    /// <see cref="RemoveEffectLeaving"/>, so what it implies and leaves behind (<c>stays</c>) is written as a status, as other endings write it;</item>
    /// <item>each campaign condition on the creature's own sheet list whose entry ends at that moment (a list holds no ending, so the entry's default is the rule) leaves the list.
    /// One that has more than one time to come is carried into the table as a status that has the rest of its times, since a list cannot count.</item>
    /// </list>
    /// Returns what happened, in words, for the log of the rest or moment (a line about the creature already). Other creatures' statuses are never touched.
    /// </summary>
    public static List<EventMessage> EndAtMoment(CampaignRuntime runtime, string actorId, Entity entity, string moment)
    {
        var messages = new List<EventMessage>();
        if (string.IsNullOrWhiteSpace(moment)) return messages;
        var same = (string? other) => string.Equals(other, moment, StringComparison.OrdinalIgnoreCase);

        if (entity.Has<ActiveEffectsComponent>())
        {
            var effects = entity.Get<ActiveEffectsComponent>().Effects;
            // Snapshot first: an ending writes statuses (what it leaves behind) into the same list.
            foreach (var effect in effects.Where(e => e.EndsAt != null && same(e.EndsAt.Moment)).ToList())
            {
                var index = effects.IndexOf(effect);
                if (index < 0) continue;
                var term = EventTerm.Condition(effect.EffectId);
                if (effect.EndsAt!.Times > 1)
                {
                    var left = effect.EndsAt.Times - 1;
                    effects[index] = effect with { EndsAt = effect.EndsAt with { Times = left } };
                    messages.Add(EventMessage.Of("Rest.ConditionTimes", term, left));
                    continue;
                }

                messages.Add(EventMessage.Of("Rest.Lifted", term));
                messages.AddRange(RemoveEffectLeaving(runtime, entity, actorId, effect).Select(stayed => EventMessage.Of("Status.Gained", runtime.ActorTerm(actorId), EventTerm.Condition(stayed))));
            }
        }

        if (runtime.System is { CampaignConditions.Count: > 0 } system && runtime.GetActorDocument(actorId) is { } doc)
        {
            var endingHere = system.CampaignConditions.Where(c => c.Ends is { Moment: { } m } && same(m)).ToDictionary(c => c.Name, c => c.Ends!, StringComparer.OrdinalIgnoreCase);
            var own = SheetRuleEngine.RawList(doc.Sheet, SheetModel.ConditionsKey);
            var leaving = own.Where(endingHere.ContainsKey).ToList();
            if (leaving.Count > 0)
            {
                own.RemoveAll(c => endingHere.ContainsKey(c));
                foreach (var name in leaving.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var reason = SheetConditions.ReasonOf(doc.Sheet, name);
                    if (SheetConditions.ClearReason(doc.Sheet, name)) runtime.SheetKeyWritten(actorId, SheetModel.ConditionReasonsKey);
                    var times = Math.Max(1, endingHere[name].Times ?? 1);
                    var term = EventTerm.Condition(name);
                    // A status of the same name keeps the creature under it: the entry leaves the list, and nothing is lifted or counted, so nothing is said.
                    var stillHeld = CodexWorld.HasStatus(entity, name);
                    if (times > 1)
                    {
                        // A list holds no count: from here the table counts it, with the times still to come (a status already there keeps its own count).
                        if (stillHeld) continue;
                        runtime.World.AddStatus(entity, name, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId, null, reason, new EffectEnd(SystemMoments.Find(system, moment)?.Key ?? moment, times - 1));
                        messages.Add(EventMessage.Of("Rest.ConditionTimes", term, times - 1));
                        continue;
                    }

                    if (stillHeld) continue;
                    messages.Add(EventMessage.Of("Rest.Lifted", term));
                    foreach (var left in SheetConditions.Stays(system, name).Where(c => !CodexWorld.HasStatus(entity, c) && !own.Contains(c, StringComparer.OrdinalIgnoreCase)))
                    {
                        runtime.World.AddStatus(entity, left, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                        messages.Add(EventMessage.Of("Status.Gained", runtime.ActorTerm(actorId), EventTerm.Condition(left)));
                    }
                }

                if (own.Count == 0) doc.Sheet.Remove(SheetModel.ConditionsKey);
                else doc.Sheet[SheetModel.ConditionsKey] = own.Cast<object>().ToList();
                runtime.SheetKeyWritten(actorId, SheetModel.ConditionsKey);
            }
        }

        return messages;
    }

    /// <summary>The end of a creature's turn for the conditions that deal damage then (<c>conditionEffects.&lt;name&gt;.damage</c>): each one's damage, rolled anew, by the
    /// table's own rules, and then for each a flat check that ends that one. The damage is one blow for the system's <c>damaged</c> event, so a dying creature's value rises once.
    /// A condition put on with no amount only has its check. Returns the line for the log, with the players' version of it; null when the creature holds none, or is dead.
    /// Called from inside the creature's undoable change.</summary>
    internal static SessionEvent? DealAtTurnEnd(CampaignRuntime runtime, string actorId, Entity entity, IDiceRoller roller)
    {
        if (runtime.System is not { } system || CodexWorld.HasStatus(entity, (system.Vitals?.Down ?? new DownRules()).DeadCondition)) return null;
        var held = new List<(string Name, ConditionDamageDefinition Ends, ActiveEffect? Status)>();
        var listed = runtime.GetActorDocument(actorId) is { } doc ? SheetRuleEngine.RawList(doc.Sheet, SheetModel.ConditionsKey) : new List<string>();
        foreach (var (name, effect) in system.ConditionEffects)
        {
            if (effect.Damage is not { } ends) continue;
            var statuses = entity.Has<ActiveEffectsComponent>() ? entity.Get<ActiveEffectsComponent>().Effects.Where(e => string.Equals(e.EffectId, name, StringComparison.OrdinalIgnoreCase)).ToList() : new();
            held.AddRange(statuses.Select(s => (name, ends, (ActiveEffect?)s)));
            // Set on the sheet page before the table ran: no status, and no amount.
            if (statuses.Count == 0 && listed.Contains(name, StringComparer.OrdinalIgnoreCase)) held.Add((name, ends, null));
        }

        if (held.Count == 0) return null;

        var parts = new List<EventMessage>();
        var players = new List<EventMessage>();
        var touched = new List<string> { actorId };
        var pool = PrimaryKey(runtime);
        var before = AfterDamageEvents.Pool(runtime, actorId, pool);
        var hits = new List<ApplyDamageCommand>();
        foreach (var (name, _, status) in held)
        {
            if (status?.Damage is not { } damage) continue;
            var amount = damage.Roll(roller);
            parts.Add(damage.Dice.Contains('d') ? EventMessage.Of("Ongoing.Rolled", EventTerm.Condition(name), damage.Dice, amount) : EventMessage.Of("Ongoing.Fixed", EventTerm.Condition(name)));
            var hit = new ApplyDamageCommand(actorId, pool, Math.Max(0, amount), string.Empty, damage.Type, RaiseAfter: false);
            hit.Apply(runtime);
            var said = hit.Describe(runtime);
            parts.AddRange(said.Parts);
            players = said.PlayerParts ?? players;
            hits.Add(hit);
        }

        if (hits.Count > 0)
        {
            var types = hits.Select(h => h.DamageType).Distinct().ToList();
            var followed = AfterDamageEvents.Damaged(runtime, actorId, pool, before, hits.Sum(h => h.Amount), hits.Sum(h => h.Report.Dealt), hits.Sum(h => h.Report.Absorbed), false, null,
                string.Empty, types.Count == 1 ? types[0] : null, hits.Any(h => h.Report.WentDown), hits.Any(h => h.Report.Died), location: system.DamageLocationOf(null));
            if (followed != null)
            {
                parts.AddRange(followed.Messages);
                touched.AddRange(followed.Touched);
            }
        }

        foreach (var (name, ends, status) in held)
        {
            // Dead of it: no check to make.
            if (CodexWorld.HasStatus(entity, (system.Vitals?.Down ?? new DownRules()).DeadCondition)) break;
            var (_, line) = RollToEnd(runtime, entity, actorId, name, CheckToEnd(runtime, actorId, ends, ends.FlatCheck, status?.Damage?.Type), status, roller);
            parts.Add(line);
            players.Add(line);
        }

        return SessionEvent.From(hits.Count > 0 ? "Damage" : "StatusEffect", parts, touched.Distinct().ToArray(), players);
    }

    /// <summary>The flat check that ends this damage on this creature: the system's, with what the creature's sheet changes for the type (<c>damage.changes</c>).</summary>
    private static int CheckToEnd(CampaignRuntime runtime, string actorId, ConditionDamageDefinition ends, int check, string? type) =>
        type != null && ends.Changes.FirstOrDefault(c => string.Equals(c.Key, type, StringComparison.OrdinalIgnoreCase)).Value is { } key ? check + runtime.DerivedOf(actorId, key) : check;

    /// <summary>The extra checks the table offers against a condition that deals damage; null when the condition deals none, or its system offers none (<c>damage.helpedCheck</c>).</summary>
    internal static EndChecks? ChecksToEnd(CampaignRuntime runtime, string actorId, string condition, EffectDamage? damage) =>
        runtime.System?.ConditionEffects.FirstOrDefault(c => string.Equals(c.Key, condition, StringComparison.OrdinalIgnoreCase)).Value?.Damage is { HelpedCheck: { } helped } ends
            ? new EndChecks(CheckToEnd(runtime, actorId, ends, ends.FlatCheck, damage?.Type), CheckToEnd(runtime, actorId, ends, helped, damage?.Type)) : null;

    /// <summary>The flat check itself, in words, and the condition off the creature when it succeeds.</summary>
    internal static (bool Ended, EventMessage Line) RollToEnd(CampaignRuntime runtime, Entity entity, string actorId, string name, int check, ActiveEffect? status, IDiceRoller roller)
    {
        var face = roller.Roll("1d20").Total;
        var ended = face >= check;
        if (ended)
        {
            if (status != null) RemoveEffectLeaving(runtime, entity, actorId, status);
            // The last of its name goes from the sheet's own list too, with its reason.
            if (!CodexWorld.HasStatus(entity, name)) new RemoveStatusEffectCommand(actorId, name).Apply(runtime);
        }

        return (ended, status?.Damage?.Type is { } type
            ? EventMessage.Of(ended ? "Ongoing.EndsTyped" : "Ongoing.StaysTyped", check, face, EventTerm.Condition(name), EventTerm.DamageType(type))
            : EventMessage.Of(ended ? "Ongoing.Ends" : "Ongoing.Stays", check, face, EventTerm.Condition(name)));
    }

    /// <summary>Takes this one status off the creature (another of the same name stays), and writes what it leaves as conditions of their own (<c>stays</c>) as statuses,
    /// unless the creature still holds the condition by another or already has them. Returns the ones it wrote.</summary>
    internal static IReadOnlyList<string> RemoveEffectLeaving(CampaignRuntime runtime, Entity entity, string actorId, ActiveEffect effect)
    {
        var stayed = new List<string>();
        entity.Get<ActiveEffectsComponent>().Effects.Remove(effect);
        if (runtime.System is { } system && !CodexWorld.HasStatus(entity, effect.EffectId))
        {
            foreach (var left in SheetConditions.Stays(system, effect.EffectId).Where(c => !CodexWorld.HasStatus(entity, c)))
            {
                runtime.World.AddStatus(entity, left, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                stayed.Add(left);
            }
        }

        return stayed;
    }

    // ---- Hit dice ----

    /// <summary>Spends hit dice by the vitals rules (<see cref="VitalsHandlers.SpendHitDice"/>), rolled with the table's dice and
    /// the creature's attribute modifier.</summary>
    public static HitDiceReport? SpendHitDice(CampaignRuntime runtime, string actorId, Entity entity, int count, int dieSides)
    {
        if (runtime.System?.Vitals?.HitDice is not { } rules || View(runtime, actorId, entity) is not { } view) return null;
        var modifier = AttributeModifier(runtime, actorId, entity, rules.Attribute);
        return Run(runtime, actorId, entity, VitalsHandlers.SpendHitDice(runtime.System, view, count, dieSides, modifier,
            die => runtime.DiceRoller.Roll(die).Total));
    }

    // ---- Rests ----

    /// <summary>Applies a named rest (<see cref="VitalsHandlers.Rest"/>): the slot pools the caller passes, then whatever the
    /// rest rule says. Returns what happened, in words, for the log.</summary>
    public static List<EventMessage> Rest(CampaignRuntime runtime, string actorId, Entity entity, string restName, IEnumerable<string> slotPools)
    {
        var pools = slotPools.ToList();
        if (View(runtime, actorId, entity) is not { } view)
        {
            return pools.Count > 0 ? new List<EventMessage> { EventMessage.Of("Rest.Slots") } : new List<EventMessage>();
        }

        return Run(runtime, actorId, entity, VitalsHandlers.Rest(runtime.System, view, restName, pools)).Select(step => step.Kind switch
        {
            "slots" => EventMessage.Of("Rest.Slots"),
            "restored" => EventMessage.Of("Rest.Restored", LogTerms.Resource(runtime, step.Key!)),
            "cleared" => EventMessage.Of("Rest.Cleared", LogTerms.Resource(runtime, step.Key!)),
            "hitDice" => EventMessage.Of("Rest.HitDice", step.Amount),
            "exhaustionGone" => EventMessage.Of("Rest.ExhaustionGone"),
            "exhaustionNow" => EventMessage.Of("Rest.ExhaustionNow", step.Amount),
            _ => EventMessage.Of("Rest.Lifted", EventTerm.Condition(step.Key!))
        }).ToList();
    }

    /// <summary>The slot pools named by <paramref name="keys"/> back to their maximum, and nothing else of a rest or a moment. One
    /// <c>Rest.Slots</c> message when any of them gained.</summary>
    public static List<EventMessage> RefillSlots(CampaignRuntime runtime, Entity entity, IEnumerable<string> keys)
    {
        var happened = new List<EventMessage>();
        if (!entity.Has<ResourcePoolComponent>()) return happened;
        var pool = entity.Get<ResourcePoolComponent>();
        var refilled = false;
        foreach (var key in keys.ToList())
        {
            if (!pool.Pools.TryGetValue(key, out var now) || !pool.Pools.TryGetValue(MaxKeyOf(runtime, key), out var max) || now >= max) continue;
            runtime.World.AdjustResource(entity, key, max - now, k => MaxKeyOf(runtime, k));
            refilled = true;
        }

        if (refilled) happened.Add(EventMessage.Of("Rest.Slots"));
        return happened;
    }

    /// <summary>
    /// Refills the creature's feature counters whose refill rules name <paramref name="moment"/> (a rest's name, or
    /// <see cref="FeatureRecovery.Initiative"/> / <see cref="FeatureRecovery.Dawn"/>): all of it, a part, or dice rolled with the
    /// table's dice and entered in the roll log. A rule marked "when empty" applies only if nothing is left. Returns one message per
    /// counter that gained (<c>Rest.Refilled</c>), for the log. The rules are read from the sheet, so the table needs no evaluation.
    /// </summary>
    public static List<EventMessage> RefillCounters(CampaignRuntime runtime, string actorId, Entity entity, string moment, string rollerUserId = "")
    {
        var messages = new List<EventMessage>();
        if (!entity.Has<ResourcePoolComponent>() || runtime.GetActorDocument(actorId)?.Sheet is not { } sheet) return messages;

        var pool = entity.Get<ResourcePoolComponent>();
        foreach (var key in sheet.Keys.Where(SheetRuleEngine.IsUsesKey).ToList())
        {
            var rules = FeatureRecovery.For(sheet, key, moment);
            if (rules.Count == 0 || !pool.Pools.TryGetValue(key + SheetRuleEngine.UsesMaxSuffix, out var max)) continue;
            var label = SheetRuleEngine.UsesLabel(sheet, key);
            var outcome = FeatureRecovery.Apply(rules, pool.Pools.TryGetValue(key, out var current) ? current : max, max, dice =>
            {
                var rolled = runtime.DiceRoller.Roll(dice);
                runtime.RecordRoll(new RollLogEntry
                {
                    ActorId = actorId, RollerUserId = rollerUserId, Expression = dice, Result = rolled.ToString(), Total = rolled.Total, Label = label,
                    Kept = rolled.Kept.ToList(), Dropped = rolled.Dropped.ToList(), Modifier = rolled.Modifier, CheckDieIndex = rolled.CheckDieIndex
                });
                return rolled.Total;
            });
            if (outcome.Regained <= 0) continue;
            pool.Set(key, outcome.Value);
            // The counter is named by its feature's label as a word of the system, like the line for adjusting a counter (TableEvents), so each reader sees the feature's name in their
            // language. Lines stored before this one kept a slot term keyed uses_{id}, from which no name can be read back; those still render as they were stored.
            messages.Add(EventMessage.Of("Rest.Refilled", new EventTerm(EventTerm.SystemKind, label, runtime.System?.DisplayValue(label) ?? label), outcome.Regained));
        }

        return messages;
    }

    // ---- State queries ----

    public static bool IsDead(CampaignRuntime runtime, Entity entity) =>
        runtime.System?.Vitals?.Down is { } down && CodexWorld.HasStatus(entity, down.DeadCondition);

    /// <summary>Dead, or a thing with hit points that has none left: a destroyed complex hazard (it has no life track, so it is not "down").</summary>
    public static bool IsDestroyed(CampaignRuntime runtime, Entity entity) =>
        IsDead(runtime, entity) || (entity.Has<ResourcePoolComponent>() && entity.Get<ResourcePoolComponent>() is { } pool && pool.Pools.ContainsKey(PrimaryKey(runtime)) && pool.Get(PrimaryKey(runtime)) <= 0);

    /// <summary>At zero on the primary resource and not dead.</summary>
    public static bool IsDown(CampaignRuntime runtime, Entity entity) =>
        SystemDefinition.HasLifeTrack(runtime.System) && entity.Has<ResourcePoolComponent>() && entity.Get<ResourcePoolComponent>().Get(PrimaryKey(runtime)) <= 0 && !IsDead(runtime, entity);

    /// <summary>The attribute's modifier for a creature: from its live attributes, else its sheet, else the default.</summary>
    public static int AttributeModifier(CampaignRuntime runtime, string actorId, Entity entity, string attributeKey)
    {
        var definition = runtime.System?.Attributes.FirstOrDefault(a => a.Key == attributeKey);
        if (definition == null)
        {
            return 0;
        }

        int? score = entity.Has<AttributesComponent>() && entity.Get<AttributesComponent>().Values.TryGetValue(attributeKey, out var live) ? live : null;
        if (runtime.GetActorDocument(actorId) is { } doc)
        {
            score ??= YamlValues.GetInt(doc.Sheet, attributeKey);
            definition = SheetRuleEngine.OnSheet(definition, doc.Sheet);
        }

        return definition.ModifierFor(score ?? definition.Default) ?? 0;
    }

    /// <summary>What a status that just expired leaves behind (<c>stays</c>: Prone after Unconscious), written once as a status on whoever lost it, unless the
    /// creature still holds the source. Returns the lines for the log, one per stay.</summary>
    internal static List<EventMessage> StaysAfterExpiry(CampaignRuntime runtime, IEnumerable<(Entity Entity, ActiveEffect Effect)> expired)
    {
        var messages = new List<EventMessage>();
        if (runtime.System is not { } system) return messages;
        foreach (var (entity, effect) in expired)
        {
            if (runtime.ActorIdOf(entity) is not { } owner || CodexWorld.HasStatus(entity, effect.EffectId)) continue;
            foreach (var left in SheetConditions.Stays(system, effect.EffectId).Where(c => !CodexWorld.HasStatus(entity, c)))
            {
                runtime.World.AddStatus(entity, left, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, owner);
                messages.Add(EventMessage.Of("Status.Gained", runtime.ActorTerm(owner), EventTerm.Condition(left)));
            }
        }

        if (messages.Count > 0) runtime.MarkAllHydratedActorsDirty();
        return messages;
    }

    /// <summary>Takes a status off the creature, and writes the conditions it leaves as conditions of their own (<c>stays</c>: Prone after Unconscious) as
    /// statuses, once, unless the creature has them. Returns the ones it wrote, for the log.</summary>
    internal static IReadOnlyList<string> RemoveStatusLeaving(CampaignRuntime runtime, Entity entity, string actorId, string condition)
    {
        var stayed = new List<string>();
        if (runtime.System is { } system && CodexWorld.HasStatus(entity, condition))
        {
            foreach (var left in SheetConditions.Stays(system, condition).Where(c => !CodexWorld.HasStatus(entity, c)))
            {
                runtime.World.AddStatus(entity, left, "rules", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
                stayed.Add(left);
            }
        }

        runtime.World.RemoveStatus(entity, condition);
        return stayed;
    }

    /// <summary>Death, by the rules or by the DM's hand (R3): the dead condition, no longer down or stable, the death-save
    /// tally gone, and what hung on this creature ends with it (R4): its concentration, and the timed effects counted on its
    /// turns, which will not come round again. Returns false when it was already dead or the system has no death.</summary>
    public static bool Kill(CampaignRuntime runtime, Entity entity, string actorId)
    {
        if (runtime.System?.Vitals?.Down is not { } down || IsDead(runtime, entity))
        {
            return false;
        }

        // Dying ends the down condition like any other end: what it leaves behind (Prone after Unconscious) stays on the body.
        RemoveStatusLeaving(runtime, entity, actorId, down.Condition);
        runtime.World.RemoveStatus(entity, down.StableCondition);
        ResetDeathSaves(runtime, entity);
        EndConcentration(runtime, actorId, entity);
        ExpireTurnsOf(runtime, actorId);
        runtime.World.AddStatus(entity, down.DeadCondition, "died", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, actorId);
        return true;
    }

    /// <summary>Back from the dead (a revival spell, or a death marked by mistake), R3, by <see cref="VitalsHandlers.Revive"/>.
    /// Returns false when it was not dead.</summary>
    public static bool Revive(CampaignRuntime runtime, string actorId, Entity entity) =>
        View(runtime, actorId, entity, withoutPools: true) is { } view && Run(runtime, actorId, entity, VitalsHandlers.Revive(runtime.System, view));

    /// <summary>Ends the timed effects counted on <paramref name="actorId"/>'s turns, on every creature: it died or left the
    /// order, so those turns will not come (R4). Returns how many ended.</summary>
    public static int ExpireTurnsOf(CampaignRuntime runtime, string actorId)
    {
        var expired = runtime.World.ExpireAnchoredTo(actorId);
        var ended = expired.Count;
        StaysAfterExpiry(runtime, expired);
        if (ended > 0)
        {
            runtime.MarkAllHydratedActorsDirty();
        }

        return ended;
    }

    // ---- Concentration ----

    public static bool IsConcentrating(CampaignRuntime runtime, Entity entity) =>
        runtime.System?.Vitals?.Concentration is { } rules && CodexWorld.HasStatus(entity, rules.Condition);

    /// <summary>The condition a concentrating creature carries, or null when the system has no concentration.</summary>
    public static string? ConcentrationCondition(CampaignRuntime runtime) => runtime.System?.Vitals?.Concentration?.Condition;

    /// <summary>Ends <paramref name="actorId"/>'s concentration: the condition goes, and so does every effect it held up, on
    /// whichever creature carries it (R4). Returns how many held effects ended.</summary>
    public static int EndConcentration(CampaignRuntime runtime, string actorId, Entity entity)
    {
        if (ConcentrationCondition(runtime) is { } condition)
        {
            runtime.World.RemoveStatus(entity, condition);
        }

        var ended = runtime.World.EndHeldBy(actorId).Count;
        if (ended > 0)
        {
            runtime.MarkAllHydratedActorsDirty();
        }

        return ended;
    }

    /// <summary>Back above zero: no longer down or stable, death saves reset. Returns whether anything changed.</summary>
    private static void ResetDeathSaves(CampaignRuntime runtime, Entity entity)
    {
        if (runtime.System?.Vitals?.DeathSaves is not { } rules || !entity.Has<ResourcePoolComponent>())
        {
            return;
        }

        var pool = entity.Get<ResourcePoolComponent>();
        pool.Pools.Remove(rules.SuccessesKey);
        pool.Pools.Remove(rules.FailuresKey);
    }
}
