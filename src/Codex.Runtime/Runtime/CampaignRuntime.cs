using System.Collections.Concurrent;
using System.Threading.Channels;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using DefaultEcs;
using Microsoft.Extensions.Logging;

namespace Codex.Runtime;

/// <summary>
/// One live campaign's ECS state (3.1), replacing the single <c>CodexWorld</c> DI singleton every
/// campaign and every circuit used to share (B8 - not thread-safe, and one bad script or a stray
/// demo click advanced every duration on the server). Every mutation goes through
/// <see cref="EnqueueAsync"/> onto a <see cref="Channel{T}"/> drained by exactly one loop, so the
/// underlying <see cref="CodexWorld"/> is only ever touched from that one thread: no locks, no
/// races, deterministic ordering. After each command, the actors it touched are persisted in one
/// Raven write - a table's command rate (~1/s) makes write-through cheap and simpler than a
/// timed flush.
/// </summary>
public sealed class CampaignRuntime : IAsyncDisposable
{
    public string CampaignId { get; }
    public CodexWorld World { get; } = new();

    private readonly IActorRepository? _actorRepository;
    private readonly ComponentRegistry _componentRegistry;
    private readonly ISessionRepository? _sessionRepository;
    private readonly SessionDocument? _activeSession;
    private readonly IEncounterRepository? _encounterRepository;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Entity> _actorEntities = new();
    // Concurrent so a page rendering a card can read a linked actor's sheet (see Linked) while the loop adds and removes actors.
    private readonly ConcurrentDictionary<string, ActorDocument> _actorDocs = new();
    // The reverse index of the sheets' links (docs/CREW_LINKS_DESIGN.md), loop-owned: each actor's link targets (link__* ids on its
    // sheet), and for each target the actors that link to it. A change to the target names these actors too, so their cards re-evaluate.
    private readonly Dictionary<string, HashSet<string>> _linkTargets = new();
    private readonly Dictionary<string, HashSet<string>> _linkedBy = new();
    // Actors a command made stale without dirtying them (those that linked to an actor just removed), named in the next StateChanged.
    private readonly HashSet<string> _alsoAffected = new();
    private readonly HashSet<string> _dirtyActorIds = new();
    // Hazard actors whose encounter ended: retired in the next persist (their documents stay, for the log and the roll history).
    private readonly HashSet<string> _retireOnPersist = new();
    // Actors whose sheet was replaced by ReplaceActorCommand, so the next persist also writes the
    // editable fields (the value says whether the editor was the DM). Everything else is a State patch.
    private readonly Dictionary<string, bool> _pendingSheetWrites = new();
    // Sheet keys the table itself changed (an event's intents: a slot track, the sheet's conditions), by actor: the next persist
    // writes exactly these from the cached sheet, so a field nobody at the table touched is never written over.
    private readonly Dictionary<string, HashSet<string>> _pendingSheetKeys = new();
    // The campaign's clocks and tables (overhaul step 7), loop-owned like the actors, and the keys the table changed since the
    // last persist: the persist writes exactly those, so a key nobody at the table touched is never written over.
    private Dictionary<string, object> _campaignObjects = new();
    private readonly HashSet<string> _pendingCampaignKeys = new(StringComparer.Ordinal);
    // Hydrated ids, readable from any thread: lets a caller decide between the runtime and the
    // repository without touching the loop-owned dictionaries.
    private readonly ConcurrentDictionary<string, byte> _hydratedIds = new();
    // Session rows appended since the last flush. The session is persisted by appending these to
    // the stored document, never by storing the runtime's copy whole (F3).
    private readonly List<SessionEvent> _pendingEvents = new();
    private readonly List<RollLogEntry> _pendingRolls = new();
    private readonly List<SessionNote> _pendingNotes = new();
    // Corrections and removals of notes already stored, by id, in order: a null note means removed.
    private readonly List<(string Id, SessionNote? Note)> _pendingNoteChanges = new();
    private readonly List<string> _pendingEncounterIds = new();
    private volatile RuntimeSnapshot _snapshot = RuntimeSnapshot.Empty;
    private EncounterDocument? _activeEncounter;
    // The encounters the next persist writes: the live one when a command changed it, and the one
    // just ended (which is no longer active but still has to be saved with its end time).
    private readonly List<EncounterDocument> _encountersToPersist = new();
    // Bounded: a page stuck in a loop, or a flood of clicks, fills this and is refused instead of growing the queue without
    // end. A table at play never has more than a few commands waiting.
    internal const int CommandQueueCapacity = 256;
    private readonly Channel<QueuedCommand> _commands = Channel.CreateBounded<QueuedCommand>(
        new BoundedChannelOptions(CommandQueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    /// <summary>This campaign system's dice roller (3.6) - <see cref="StandardDiceRoller"/> unless
    /// the plugin overrides it (SWFFG's narrative dice, eventually).</summary>
    public IDiceRoller DiceRoller { get; }

    /// <summary>Makes checks for a command (a hazard's notice, a GM's ask): call it from inside a command, on the loop only. It rolls and records the
    /// roll log; the caller writes the event.</summary>
    public CheckService Checks { get; }

    /// <summary>The live state of the hazards the table has worked on, and what is written back to the places (HAZARDS_DESIGN.md 4.1): in the encounter's
    /// <c>ActiveEffects</c> while one runs, to the place at once otherwise. A command on the loop only.</summary>
    internal HazardLedger Hazards { get; }

    /// <summary>The challenge waiting for its roll and the last one made (its undo). A command on the loop only; gone when the table ends.</summary>
    internal ChallengeDesk Challenges { get; }

    /// <summary>The improvised move under way, and the undo of the last one. A command on the loop only; gone when the table ends.</summary>
    internal StoryDesk Stories { get; }

    /// <summary>Where a hazard's state is written back to its place (a patch of the placement alone, never the place); set by the host when the table starts.
    /// None: hazard state changes at the table and is not stored.</summary>
    public IRegionRepository? Places { get; set; }

    /// <summary>The encounter currently in progress, if any (3.5) - null until the first
    /// initiative roll of a session creates one via <see cref="GetOrCreateEncounter"/>, or the
    /// session's unfinished encounter restored when the table started.</summary>
    public EncounterDocument? ActiveEncounter => _activeEncounter;

    /// <summary>The campaign's system, for the table rules (<see cref="SystemDefinition.Vitals"/>,
    /// dice conventions). Null for a bare runtime, which then applies plain clamped damage.</summary>
    public SystemDefinition? System => _system;

    private volatile SystemDefinition? _system;

    /// <summary>The definition the table started with, before the campaign's own conditions were merged in: what a later merge is made onto, so a table never changes system version
    /// mid-session. Set by the manager when the table starts; null for a bare runtime.</summary>
    public SystemDefinition? BaseSystem { get; internal set; }

    /// <summary>Takes another definition of the same system (the campaign's own conditions changed). Only <see cref="UseDefinitionCommand"/> calls it, on the loop, so no command sees half a change.</summary>
    internal void UseDefinition(SystemDefinition? definition)
    {
        _system = definition;
        if (definition == null) return;

        // A valued condition the definition has only now (a campaign condition saved while the table runs) has no pool yet, and a step reads a missing pool as 0: a sheet already at
        // frightened 2 would step to 1, not 3. Its pool starts from the sheet's value, as hydrating would have made it; a pool the table already holds is left alone.
        foreach (var (id, entity) in _actorEntities)
        {
            if (!entity.Has<ResourcePoolComponent>() || _actorDocs.GetValueOrDefault(id) is not { } doc) continue;
            var pool = entity.Get<ResourcePoolComponent>();
            foreach (var (_, key, _) in Codex.Rules.SheetConditions.Valued(definition))
            {
                if (!pool.Pools.ContainsKey(key) && YamlValues.GetInt(doc.Sheet, key) is { } value) pool.Set(key, value);
            }
        }
    }

    /// <summary>Takes the campaign's library as it is now (its homebrew changed), and gives the sheets the counters it now grants. Only <see cref="UseEntriesCommand"/> calls it, on the loop.</summary>
    internal void UseEntries(Codex.Rules.IEntryResolver entries)
    {
        Resolver = entries;
        foreach (var actor in _actorDocs.Values.ToList()) SeedNewCounters(actor);
    }

    /// <summary>The campaign's library for the rules the table runs (an event handler reading an item, a track's maximum from a
    /// class): set by the host when the table starts, and again when the campaign's homebrew changes. None knows no entries.</summary>
    public Codex.Rules.IEntryResolver Resolver { get; set; } = Codex.Rules.NullEntryResolver.Instance;

    /// <summary>Where the campaign's clocks and tables are written back; set by the host when the table starts. None: they
    /// change at the table and are not stored.</summary>
    public ICampaignObjectsRepository? CampaignObjectsStore { get; set; }

    /// <summary>The live session commands log to (3.2) and read back from - a combat console
    /// reads <see cref="SessionDocument.RollLog"/> and <see cref="SessionDocument.Notes"/>
    /// directly off this rather than re-querying Raven on every render.</summary>
    public SessionDocument? ActiveSession => _activeSession;

    /// <summary>When the runtime started or last accepted a command; idle eviction measures from here.</summary>
    public DateTime LastActivityUtc => new(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);

    private long _lastActivityTicks = DateTime.UtcNow.Ticks;

    /// <summary>The latest immutable picture of the table, republished after every command and
    /// before <see cref="StateChanged"/> fires. A render must read this, never
    /// <see cref="ActiveEncounter"/>, <see cref="ActiveSession"/> or the entities, which the
    /// command loop mutates on its own thread (F13).</summary>
    public RuntimeSnapshot Snapshot => _snapshot;

    /// <param name="actorRepository">Where the creatures are written back. Null: a table that stores nothing (<see cref="ScriptTrial"/>).</param>
    /// <param name="sessionRepository">Persists <paramref name="activeSession"/>'s appended events (3.2).
    /// Optional so a caller that only needs bare ECS mutation (e.g. a unit test exercising a single
    /// command in isolation) doesn't have to stand up a session too; when omitted, commands still
    /// apply but nothing is logged.</param>
    /// <param name="activeSession">The table's live <see cref="SessionDocument"/> - every applied
    /// command's <see cref="IRuntimeCommand.Describe"/> is appended to its <see cref="SessionDocument.Events"/>.</param>
    /// <param name="encounterRepository">Persists the live <see cref="ActiveEncounter"/> (3.5).
    /// Optional for the same reason <paramref name="sessionRepository"/> is - a bare-ECS test has
    /// no initiative tracker to persist.</param>
    /// <param name="diceRoller">This campaign's <see cref="IDiceRoller"/> (3.6); defaults to
    /// <see cref="StandardDiceRoller"/> when the plugin doesn't provide its own.</param>
    /// <param name="system">The system definition whose table rules apply.</param>
    /// <param name="activeEncounter">The session's unfinished encounter, restored as the live one.</param>
    public CampaignRuntime(
        string campaignId,
        IActorRepository? actorRepository,
        ComponentRegistry componentRegistry,
        ILogger logger,
        ISessionRepository? sessionRepository = null,
        SessionDocument? activeSession = null,
        IEncounterRepository? encounterRepository = null,
        IDiceRoller? diceRoller = null,
        SystemDefinition? system = null,
        EncounterDocument? activeEncounter = null)
    {
        CampaignId = campaignId;
        _actorRepository = actorRepository;
        _componentRegistry = componentRegistry;
        _logger = logger;
        _sessionRepository = sessionRepository;
        _activeSession = activeSession;
        _encounterRepository = encounterRepository;
        DiceRoller = diceRoller ?? StandardDiceRoller.Instance;
        _system = system;
        Checks = new CheckService(this);
        Hazards = new HazardLedger(this);
        Challenges = new ChallengeDesk(this);
        Stories = new StoryDesk(this);
        _activeEncounter = activeEncounter is { EndedAt: null } ? activeEncounter : null;
        PublishSnapshot();
        _loop = Task.Run(RunLoopAsync);
    }

    /// <summary>Promotes a campaign's saved actors into live ECS entities. Called once, right
    /// after construction, before any command is enqueued.</summary>
    public void Hydrate(IEnumerable<ActorDocument> actors)
    {
        var all = actors.ToList();
        // Every document is known before the first is worked out, so an actor's link finds an actor hydrated after it.
        foreach (var actor in all) _actorDocs[actor.Id] = actor;
        foreach (var actor in all)
        {
            SeedNewCounters(actor);
            HydrateOne(actor);
        }

        PublishSnapshot();
    }

    // Copies of the sheets other actors link to, republished with the snapshot (loop thread): what a page's render reads, since the loop
    // changes the cached documents' sheets in place.
    private volatile IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> _linkedCopies = new Dictionary<string, IReadOnlyDictionary<string, object>>();

    /// <summary>Resolves a linked actor's sheet as the table had it after the last command (docs/CREW_LINKS_DESIGN.md): the live crew sheet is the
    /// source of what a member's link brings. Null for an actor nothing links to, or the table does not hold. A page's render reads this, never
    /// the loop's own documents, like <see cref="Snapshot"/>.</summary>
    public Codex.Rules.ILinkedSheets Linked => new CopiedLinkedSheets(_linkedCopies);

    // A slot track's value for a page to read while the loop goes on: a list of texts, or a list for each level.
    private static object? CopyOfSlots(object? held) => held switch
    {
        IDictionary<string, object> levels => levels.ToDictionary(p => p.Key, p => p.Value is List<object> texts ? new List<object>(texts) : p.Value, StringComparer.Ordinal),
        List<object> texts => new List<object>(texts),
        _ => held
    };

    private sealed class CopiedLinkedSheets(IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> copies) : Codex.Rules.ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => copies.GetValueOrDefault(actorId);
    }

    private sealed class LiveLinkedSheets(CampaignRuntime runtime) : Codex.Rules.ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => runtime._actorDocs.GetValueOrDefault(actorId) is { Retired: false } doc ? doc.Sheet : null;
    }

    /// <summary>For the loop's own work (a command, hydrate): the sheets the cached documents hold now. Null when the sheet links to an actor
    /// the table does not hold (retired, say): that link is left unknown, not taken as a deleted crew, so what the link made is kept.</summary>
    internal Codex.Rules.ILinkedSheets? LinkedFor(IReadOnlyDictionary<string, object>? sheet)
    {
        if (sheet == null) return null;
        var held = Codex.Runtime.ActorLinkedSheets.LinkedIds(sheet).All(id => _actorDocs.TryGetValue(id, out var doc) && !doc.Retired);
        return held ? new LiveLinkedSheets(this) : null;
    }

    private void PublishLinkedCopies()
    {
        var copies = new Dictionary<string, IReadOnlyDictionary<string, object>>(StringComparer.Ordinal);
        foreach (var target in _linkedBy.Keys)
        {
            if (!_actorDocs.TryGetValue(target, out var doc) || doc.Retired) continue;
            copies[target] = doc.Sheet.ToDictionary(p => p.Key, p => p.Value is List<object> list ? new List<object>(list) : p.Value, StringComparer.Ordinal);
        }

        _linkedCopies = copies;
    }

    /// <summary>The ids of the actors whose sheets link to <paramref name="actorId"/> (any <c>link__*</c> key), as the runtime's reverse index
    /// has them. Loop-owned: read it from a command, or from a test after the commands are done.</summary>
    public IReadOnlyCollection<string> ActorsLinkingTo(string actorId) =>
        _linkedBy.TryGetValue(actorId, out var members) ? members.ToArray() : Array.Empty<string>();

    /// <summary>Records (or, with a null sheet, forgets) the actor ids the actor's sheet links to.</summary>
    private void IndexLinks(string actorId, IReadOnlyDictionary<string, object>? sheet)
    {
        if (_linkTargets.Remove(actorId, out var was))
        {
            foreach (var target in was)
            {
                if (_linkedBy.TryGetValue(target, out var set) && set.Remove(actorId) && set.Count == 0) _linkedBy.Remove(target);
            }
        }

        if (sheet == null) return;
        var targets = sheet
            .Where(p => p.Key.StartsWith(Codex.Rules.SheetLinks.KeyPrefix, StringComparison.Ordinal))
            .Select(p => YamlValues.GetString(sheet, p.Key))
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .ToHashSet(StringComparer.Ordinal);
        if (targets.Count == 0) return;
        _linkTargets[actorId] = targets;
        foreach (var target in targets)
        {
            if (!_linkedBy.TryGetValue(target, out var set)) _linkedBy[target] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(actorId);
        }
    }

    /// <summary>The actors a command changed, and each actor whose sheet links to one of them.</summary>
    private string[] WithLinkers(IEnumerable<string> changed)
    {
        var ids = new HashSet<string>(changed, StringComparer.Ordinal);
        foreach (var id in ids.ToList())
        {
            if (_linkedBy.TryGetValue(id, out var members)) ids.UnionWith(members);
        }

        ids.UnionWith(_alsoAffected);
        _alsoAffected.Clear();
        return ids.ToArray();
    }

    /// <summary>A feature counter the sheet has never written (an ability the pack only now grants uses to, or a sheet seeded
    /// without opening it) joins the table full, so its Use button works before anyone opens and saves the sheet. Only missing
    /// counters are added: what was spent, and every other key, is left as stored.</summary>
    /// <summary>The feature counters of a sheet as the rules now work them out, written the way the sheet page writes them
    /// (<see cref="Codex.Rules.SheetRuleEngine.ApplyCounters"/>): a counter the sheet has never written (an ability the pack
    /// only now grants uses to, or a sheet seeded without opening it) joins the table full, one whose maximum, name or refill rules
    /// changed with the pack takes the new ones, and one whose feature is gone leaves. So a table shows the counters of a pack that
    /// changed under it before anyone opens the sheet, and a rest at the table refills them. What was spent is kept. The keys that
    /// changed are written to the stored sheet with the actor's next persist: the table takes the stored sheet as its own after
    /// each, and a counter without its refill rule there would never refill again.</summary>
    private void SeedNewCounters(ActorDocument actor)
    {
        if (System == null || Resolver is Codex.Rules.NullEntryResolver) return;
        var engine = new Codex.Rules.SheetRuleEngine(System, Resolver);
        Codex.Rules.SheetEvaluation evaluation;
        Codex.Rules.ILinkedSheets? linked;
        try
        {
            // A link to an actor the table does not hold (retired, say) is left unknown rather than taken as a deleted one, so its counters stay.
            linked = LinkedFor(actor.Sheet);
            // Worked out on the live view (the table's statuses and values over the sheet); only the counters it names are written to actor.Sheet.
            evaluation = engine.EvaluateLive(LiveSheetOf(actor), linked);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not work out the feature counters of {ActorId} for the table", actor.Id);
            return;
        }

        // Counters stored and no feature found: the library did not resolve the sheet's entries (a pack off, a class gone). Leave what is stored.
        string Counters() => string.Join("|", actor.Sheet.Where(p => Codex.Rules.SheetRuleEngine.IsUsesKey(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
        var before = Counters();
        if (evaluation.Features.Count == 0 && before.Length > 0) return;

        var was = new Dictionary<string, object>(actor.Sheet);
        engine.ApplyCounters(actor.Sheet, evaluation);
        // Not SheetKeyWritten: an actor nothing happens to is not written only for having sat down at the table.
        var changed = actor.Sheet.Keys.Union(was.Keys).Where(k => !YamlValues.SameValue(actor.Sheet.GetValueOrDefault(k), was.GetValueOrDefault(k))).ToList();
        if (changed.Count > 0)
        {
            if (!_pendingSheetKeys.TryGetValue(actor.Id, out var keys)) _pendingSheetKeys[actor.Id] = keys = new HashSet<string>(StringComparer.Ordinal);
            keys.UnionWith(changed);
        }

        if (Counters() != before) ActorSheetSync.ApplySheetToState(actor, System, _componentRegistry);
    }

    /// <summary>The actor's sheet as the table has it now (<see cref="Codex.Rules.SheetConditions.LiveView"/>): the stored sheet with the live pools over its
    /// numbers and the table's statuses and valued conditions in <c>conditions</c>. For working numbers out, never for saving; a copy.
    /// An actor the table holds no entity for, or a table with no system, gets a copy of the stored sheet.</summary>
    internal Dictionary<string, object> LiveSheetOf(ActorDocument actor)
    {
        if (System == null || !_actorEntities.TryGetValue(actor.Id, out var entity)) return new Dictionary<string, object>(actor.Sheet);
        var pools = entity.Has<ResourcePoolComponent>() ? entity.Get<ResourcePoolComponent>().Pools : null;
        var statuses = entity.Has<ActiveEffectsComponent>() ? entity.Get<ActiveEffectsComponent>().Effects.Select(e => e.EffectId).ToList() : null;
        return Codex.Rules.SheetConditions.LiveView(System, actor.Sheet, pools, statuses);
    }

    /// <summary>The values of the system's valued conditions on a sheet, as one string to compare before and after the table's pools are written onto it.</summary>
    private string ValuedConditionValues(IReadOnlyDictionary<string, object> sheet) =>
        System == null ? "" : string.Join("|", Codex.Rules.SheetConditions.Valued(System).Select(v => YamlValues.GetInt(sheet, v.Key)?.ToString() ?? ""));

    /// <summary>Takes off what the sheet's conditions granted its Number fields last time and puts on what they grant now
    /// (<see cref="Codex.Rules.SheetRuleEngine.StripGranted"/> and <c>ApplyGranted</c>, as the sheet page's recompute does), so a sheet stored while the
    /// table moved a condition's value agrees with it. A sheet the rules cannot work out is left as it is.</summary>
    private void SettleGranted(Dictionary<string, object> sheet)
    {
        if (System == null || Resolver is Codex.Rules.NullEntryResolver) return;
        try
        {
            var engine = new Codex.Rules.SheetRuleEngine(System, Resolver);
            engine.StripGranted(sheet);
            engine.ApplyGranted(sheet);
        }
        catch (Exception ex) when (ex is Codex.Rules.FormulaException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not settle what the conditions grant a stored sheet");
        }
    }

    /// <summary>A command changed a sheet key the conditions read (a waived condition): works out again what the conditions grant the sheet's Number fields and marks each key
    /// that moved as written, so the next persist stores it and an undo point takes it back with the change.</summary>
    internal void SettleSheet(string actorId) => ChangeSheet(actorId, SettleGranted);

    /// <summary>A derived value of a creature's sheet as the table has it now; 0 when it has none, or its sheet cannot be worked out.</summary>
    internal int DerivedOf(string actorId, string key)
    {
        if (System is not { } system || GetActorDocument(actorId) is not { } actor) return 0;
        try
        {
            return new SheetRuleEngine(system, Resolver).EvaluateLive(LiveSheetOf(actor), LinkedFor(actor.Sheet)).Derived.FirstOrDefault(d => d.Key == key).Value is { } value
                ? Convert.ToInt32(value, global::System.Globalization.CultureInfo.InvariantCulture) : 0;
        }
        catch (Exception ex) when (ex is FormulaException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not work out {Key} of {ActorId}", key, actorId);
            return 0;
        }
    }

    /// <summary>The raised shield a creature can block this damage with now (<c>sheetRules.armorClass.block</c>); null when it cannot.</summary>
    internal ShieldState? BlockingShield(string actorId, string? damageType)
    {
        if (System is not { SheetRules.ArmorClass.Block: { } rules } system || !SheetRuleEngine.Blocks(rules, damageType) || GetActorDocument(actorId) is not { } actor) return null;
        return new SheetRuleEngine(system, Resolver).EvaluateLive(LiveSheetOf(actor), LinkedFor(actor.Sheet)).ArmorClass is { CanBlock: true, Shield: { } shield } ? shield : null;
    }

    /// <summary>Takes hit points off a shield on the creature's sheet; the shield as it is then.</summary>
    internal ShieldState WearShield(string actorId, ShieldState shield, int damage)
    {
        var worn = shield with { HitPoints = Math.Max(shield.HitPoints - damage, 0) };
        if (shield.Max == 0 || damage <= 0 || System?.SheetRules?.Inventory is not { } rules) return shield;
        ChangeSheet(actorId, sheet =>
        {
            var raw = SheetRuleEngine.RawList(sheet, rules.Key);
            if (shield.Item.Index >= raw.Count) return;
            raw[shield.Item.Index] = SheetRuleEngine.WithDamage(raw[shield.Item.Index], worn.Max - worn.HitPoints);
            sheet[rules.Key] = raw.Cast<object>().ToList();
        });
        return worn;
    }

    /// <summary>Changes an actor's sheet at the table and marks each key that moved as written, so the next persist stores it.</summary>
    internal void ChangeSheet(string actorId, Action<Dictionary<string, object>> change)
    {
        if (!_actorDocs.TryGetValue(actorId, out var doc)) return;
        var before = new Dictionary<string, object>(doc.Sheet);
        change(doc.Sheet);
        foreach (var key in doc.Sheet.Keys.Union(before.Keys).Where(k => !YamlValues.SameValue(doc.Sheet.GetValueOrDefault(k), before.GetValueOrDefault(k))).ToList())
        {
            SheetKeyWritten(actorId, key);
        }
    }

    /// <summary>Takes the campaign's clocks and tables as stored. Called once, with <see cref="Hydrate"/>.</summary>
    public void HydrateCampaignObjects(IReadOnlyDictionary<string, object>? state)
    {
        _campaignObjects = Codex.Rules.CampaignObjects.Copy(state);
        PublishSnapshot();
    }

    /// <summary>The campaign's clocks and tables as the table has them now. Loop-owned: only a command may read or change it; a
    /// page reads <see cref="RuntimeSnapshot.Campaign"/>.</summary>
    internal Dictionary<string, object> CampaignObjectState => _campaignObjects;

    /// <summary>A command changed this key of the campaign's objects: the next persist writes it.</summary>
    internal void CampaignKeyWritten(string key) => _pendingCampaignKeys.Add(key);

    /// <summary>Hydrates one actor into the live ECS world - the common step behind both the
    /// startup <see cref="Hydrate"/> pass and <c>HydrateActorCommand</c> (3.7), which adds a
    /// quick-added monster to an encounter already in progress.</summary>
    internal void HydrateOne(ActorDocument actor)
    {
        // Idempotent: an actor hydrated twice (saved from two places while the table is live) keeps
        // its one entity and takes the newer document's components.
        if (!_actorEntities.TryGetValue(actor.Id, out var entity))
        {
            entity = World.CreateEntity();
        }

        foreach (var component in _componentRegistry.Hydrate(actor.State))
        {
            EntityComponentSync.SetBoxed(entity, component);
        }

        _actorEntities[actor.Id] = entity;
        _actorDocs[actor.Id] = actor;
        _hydratedIds[actor.Id] = 0;
        IndexLinks(actor.Id, actor.Sheet);
        RosterChanged();
    }

    // Bumped whenever who is at the table, or what players may know of them, changes; pages compare it to reload their list.
    private int _rosterVersion;

    internal void RosterChanged() => _rosterVersion++;

    /// <summary>Takes a new copy of an actor's document (its visibility changed, say) without touching its live state.</summary>
    internal void RefreshDocument(ActorDocument actor)
    {
        if (_actorDocs.TryGetValue(actor.Id, out var held))
        {
            // What the store has not taken yet (a failed write) is not in the document just read: it is carried over, for the next persist to write.
            // Who may see the actor is the document's news and stays.
            if (_pendingSheetWrites.TryGetValue(actor.Id, out var byDm))
            {
                var visibility = actor.Visibility;
                ActorFieldCopy.CopyEditableFields(actor, held, byDm, merged: true);
                actor.Visibility = visibility;
            }

            foreach (var key in _pendingSheetKeys.GetValueOrDefault(actor.Id) ?? Enumerable.Empty<string>())
            {
                if (held.Sheet.TryGetValue(key, out var value)) actor.Sheet[key] = value;
                else actor.Sheet.Remove(key);
            }

            _actorDocs[actor.Id] = actor;
            // The stored sheet may not have the counters this table added yet.
            SeedNewCounters(actor);
            IndexLinks(actor.Id, actor.Sheet);
            RosterChanged();
        }
    }

    // ---- Undo (R5) ----

    // The last change each creature took from an undoable command: its pools and conditions just before and just after.
    private readonly Dictionary<string, UndoPoint> _undo = new();

    // Every change made while an improvised move is open, in order: closing it makes one undo point of a creature's (CloseStory). Source is the change it came from: itself, or the
    // one that paid from this creature's pool.
    private readonly List<(string ActorId, UndoPoint Point, UndoPoint Source)> _story = new();

    // Order: the initiative order as it was before and after the change, when the change moved someone in it (a knock-out takes its place before the turn it fell in), so
    // undoing the blow takes the move back too.
    // Also: what else goes back with the change, outside the creature itself (the roll log's marks and totals).
    // Lender: another creature whose pool the change paid from (a companion's reroll paid with its owner's hero point), as it was before and after, so undoing the change gives it back.
    private sealed record UndoPoint(string Kind, ActorState Before, ActorState After, OrderChange? Order = null, (string ActorId, ActorState Before, ActorState After)? Lender = null, TurnChange? Turn = null, IReadOnlyList<Action>? Also = null);

    // The rounds in which the creature's turn last started and ended for its handlers and falling conditions, before and after the change: a turn boundary that is taken
    // back has not happened, so passing the turn again raises it again.
    private sealed record TurnChange((int Start, int End) Before, (int Start, int End) After);

    private (int Start, int End)? TurnRaised(string actorId) =>
        _activeEncounter?.Participants.FirstOrDefault(p => p.ActorId == actorId) is { } p ? (p.StartRaisedRound, p.EndRaisedRound) : null;

    /// <summary>One place in the initiative order as an undo point keeps it: who holds it, and the roll and tiebreak that put them there. Whether they have acted is not kept:
    /// the turns move on after a change, and taking it back must not take a turn back with it.</summary>
    private sealed record Seat(string ActorId, int Roll, int TieBreak);

    // Flags: the turn state and whether they had acted of the participants that change altered those for (a knock-out is moved ahead as having acted, its delay ended), as they were before.
    private sealed record OrderChange(IReadOnlyList<Seat> Before, IReadOnlyList<Seat> After, IReadOnlyDictionary<string, (TurnState State, bool HasActed)> Flags);

    private Dictionary<string, (TurnState State, bool HasActed)>? FlagsNow() =>
        _activeEncounter?.Participants.ToDictionary(p => p.ActorId, p => (p.State, p.HasActed), StringComparer.Ordinal);

    /// <summary>Set by <see cref="Undo"/>: the change was refused because it would give back another actor's point to someone who may not spend it.</summary>
    internal bool UndoRefused { get; private set; }

    /// <summary>Set by <see cref="Undo"/>: the actor whose point the undone change had paid, and that is now back; null otherwise.</summary>
    internal string? UndoneLenderId { get; private set; }

    /// <summary>Set by <see cref="Undo"/>: the creature's change had moved the order, and the order was not put back because someone was moved since.</summary>
    internal bool OrderNotRestored { get; private set; }

    private List<Seat>? OrderNow() => _activeEncounter?.Participants.Select(p => new Seat(p.ActorId, p.InitiativeRoll, p.TieBreak)).ToList();

    // An event's intents can change the sheet as well (a slot track, the sheet's conditions), so the state a change is undone to
    // includes the sheet, compared and put back key by key for the keys the change touched.
    internal sealed record ActorState(Dictionary<string, int> Pools, List<ActiveEffect> Effects, Dictionary<string, object>? Sheet = null)
    {
        public static ActorState Of(Entity entity, ActorDocument? doc = null) => new(
            entity.Has<ResourcePoolComponent>() ? new Dictionary<string, int>(entity.Get<ResourcePoolComponent>().Pools) : new Dictionary<string, int>(),
            entity.Has<ActiveEffectsComponent>() ? entity.Get<ActiveEffectsComponent>().Effects.ToList() : new List<ActiveEffect>(),
            doc == null ? null : new Dictionary<string, object>(doc.Sheet));

        public bool SameAs(ActorState other) =>
            Pools.Count == other.Pools.Count && Pools.All(p => other.Pools.TryGetValue(p.Key, out var v) && v == p.Value)
            && Effects.SequenceEqual(other.Effects);

        /// <summary>The sheet keys that differ between two states.</summary>
        public IReadOnlyList<string> SheetKeysChangedFrom(ActorState before) =>
            Sheet == null || before.Sheet == null ? Array.Empty<string>()
                : Sheet.Keys.Union(before.Sheet.Keys).Where(k => !YamlValues.SameValue(Sheet.GetValueOrDefault(k), before.Sheet.GetValueOrDefault(k))).ToList();

        public void Restore(Entity entity)
        {
            if (!entity.Has<ResourcePoolComponent>()) entity.Set(new ResourcePoolComponent());
            var pools = entity.Get<ResourcePoolComponent>().Pools;
            pools.Clear();
            foreach (var (key, value) in Pools) pools[key] = value;

            if (!entity.Has<ActiveEffectsComponent>()) entity.Set(new ActiveEffectsComponent());
            var effects = entity.Get<ActiveEffectsComponent>().Effects;
            effects.Clear();
            effects.AddRange(Effects);
        }
    }

    /// <summary>What the creature's last change was (an event type: "Damage"), while it can still be taken back: nothing has
    /// changed the creature since. Null otherwise.</summary>
    private string? UndoableKind(string actorId, Entity entity) =>
        _undo.TryGetValue(actorId, out var point) && point.After.SameAs(ActorState.Of(entity)) && SheetStillAfter(actorId, point.Before, point.After) && LenderStillAfter(point) ? point.Kind : null;

    // The keys the change wrote still hold what it wrote: nothing has changed them since.
    private bool SheetStillAfter(string actorId, ActorState before, ActorState after)
    {
        var keys = after.SheetKeysChangedFrom(before);
        if (keys.Count == 0) return true;
        var sheet = _actorDocs.GetValueOrDefault(actorId)?.Sheet;
        return sheet != null && keys.All(k => YamlValues.SameValue(sheet.GetValueOrDefault(k), after.Sheet!.GetValueOrDefault(k)));
    }

    // The creature whose pool the change paid from is as the change left it: giving its point back would otherwise wipe out what happened to it since.
    private bool LenderStillAfter(UndoPoint point) =>
        point.Lender is not { } lender
        || (_actorEntities.TryGetValue(lender.ActorId, out var entity) && lender.After.SameAs(ActorState.Of(entity)) && SheetStillAfter(lender.ActorId, lender.Before, lender.After));

    // The pool a command is paying from another creature's (its owner's), set from inside it: the creature, and its state before and after.
    private (string ActorId, ActorState Before, ActorState After)? _lenderInFlight;

    /// <summary>A command paid from <paramref name="lenderId"/>'s pool (a companion's reroll with its owner's hero point): the creature's undo point keeps both states, so undoing
    /// it gives the point back, and exists even when the creature's own state did not change.</summary>
    internal void NoteLender(string lenderId, ActorState before) =>
        _lenderInFlight = StateOf(lenderId) is { } after ? (lenderId, before, after) : null;

    /// <summary>Puts the creature's pools and conditions back as they were before its last change (R5). Returns the kind of
    /// change undone, or null when there is none or something has changed the creature since (a turn ticked its conditions,
    /// another hit landed): undoing then would wipe that out too. Effects the change ended on other creatures (a death ends
    /// what the dead one concentrated on) do not come back. <paramref name="withOrder"/> false leaves the initiative order to the caller.</summary>
    internal string? Undo(string actorId, string? userId = null, bool asGm = true, bool withOrder = true)
    {
        UndoRefused = false;
        UndoneLenderId = null;
        if (!_actorEntities.TryGetValue(actorId, out var entity) || UndoableKind(actorId, entity) is not { } kind)
        {
            return null;
        }

        var point = _undo[actorId];
        // Giving back a point that was another actor's takes it from the one asking too: only the GM, or a player who owns both, may (as they could have spent it).
        if (point.Lender is { } owed && !asGm
            && (userId == null || _actorDocs.GetValueOrDefault(actorId)?.OwnerUserId != userId || _actorDocs.GetValueOrDefault(owed.ActorId)?.OwnerUserId != userId))
        {
            UndoRefused = true;
            return null;
        }

        _scriptLines.Remove(actorId);
        point.Before.Restore(entity);
        if (_actorDocs.TryGetValue(actorId, out var doc))
        {
            foreach (var key in point.After.SheetKeysChangedFrom(point.Before))
            {
                if (point.Before.Sheet!.TryGetValue(key, out var was)) doc.Sheet[key] = was;
                else doc.Sheet.Remove(key);
                SheetKeyWritten(actorId, key);
            }
        }

        OrderNotRestored = withOrder && point.Order is { } moved && !RestoreOrder(moved);
        if (point.Turn is { } turn && TurnRaised(actorId) == turn.After && _activeEncounter?.Participants.First(p => p.ActorId == actorId) is { } holder)
        {
            (holder.StartRaisedRound, holder.EndRaisedRound) = turn.Before;
            MarkEncounterDirty();
        }

        if (point.Lender is { } lender)
        {
            // Like the creature itself: its pools and conditions go back whole (the guard found them as the change left them), but of the sheet only the keys the change
            // wrote, so what was edited on it since stays.
            if (_actorEntities.TryGetValue(lender.ActorId, out var lenderEntity)) lender.Before.Restore(lenderEntity);
            if (_actorDocs.TryGetValue(lender.ActorId, out var lenderDoc))
            {
                foreach (var key in lender.After.SheetKeysChangedFrom(lender.Before))
                {
                    if (lender.Before.Sheet!.TryGetValue(key, out var held)) lenderDoc.Sheet[key] = held;
                    else lenderDoc.Sheet.Remove(key);
                    SheetKeyWritten(lender.ActorId, key);
                }
            }

            _dirtyActorIds.Add(lender.ActorId);
            UndoneLenderId = lender.ActorId;
        }

        // Taking a spend on a roll back puts the roll as it was: no longer marked as rerolled (both rolls stay in the log), nothing added to it. The last done goes first.
        foreach (var also in (point.Also ?? Array.Empty<Action>()).Reverse()) also();

        _undo.Remove(actorId);
        // In an open move the change before this one can be taken back next: the GM steps back through what they tried.
        if (_story.RemoveAll(c => ReferenceEquals(c.Source, point)) > 0 && _story.FindLast(c => c.ActorId == actorId && ReferenceEquals(c.Point, c.Source)) is { Point: { } earlier }) _undo[actorId] = earlier;
        _offers.Remove(actorId);
        _dirtyActorIds.Add(actorId);
        return kind;
    }

    /// <summary>Keeps a change as the creature's last one, and as part of the improvised move when one is open. <paramref name="since"/>: how long the move's list was when the change
    /// began, so what was kept for the same creature inside it is not counted twice.</summary>
    private void KeepUndo(string actorId, UndoPoint point, int since)
    {
        _undo[actorId] = point;
        if (!Stories.IsOpen) return;
        for (var i = _story.Count - 1; i >= since; i--)
        {
            if (_story[i].ActorId == actorId) _story.RemoveAt(i);
        }

        _story.Add((actorId, point, point));
        if (point.Lender is { } lender) _story.Add((lender.ActorId, new UndoPoint(point.Kind, lender.Before, lender.After), point));
    }

    /// <summary>The improvised move is over: everything it changed on a creature becomes that creature's last change, from before the first to after the last. Pools and conditions go back whole;
    /// of the sheet only the keys the move wrote, so what was edited on it meanwhile stays. Returns the undo of all of it. The initiative order belongs to no creature: two knocked out in turn each moved it, so that undo
    /// puts it back once, for the whole move, and not creature by creature.</summary>
    internal SharedUndo CloseStory()
    {
        var wholeOrder = Merged(_story.Select(c => c.Point.Order));
        var changed = new List<(string, object)>();
        foreach (var part in _story.GroupBy(c => c.ActorId, c => c.Point).ToList())
        {
            if (StateOf(part.Key) is not { } now) continue;
            var sheet = now.Sheet == null ? null : new Dictionary<string, object>(now.Sheet);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, was) in part.SelectMany(p => p.After.SheetKeysChangedFrom(p.Before).Select(k => (k, p.Before.Sheet!.GetValueOrDefault(k)))))
            {
                if (sheet == null || !seen.Add(key)) continue;
                if (was == null) sheet.Remove(key);
                else sheet[key] = was;
            }

            var first = part.First().Before;
            var before = new ActorState(first.Pools, first.Effects, sheet);
            var order = Merged(part.Select(p => p.Order));
            var turns = part.Select(p => p.Turn).OfType<TurnChange>().ToList();
            var also = part.SelectMany(p => p.Also ?? Array.Empty<Action>()).ToList();
            if (now.SameAs(before) && now.SheetKeysChangedFrom(before).Count == 0 && order == null && also.Count == 0) continue;

            var whole = new UndoPoint("Story", before, now, order, Turn: turns.Count == 0 ? null : new TurnChange(turns[0].Before, turns[^1].After), Also: also);
            _undo[part.Key] = whole;
            changed.Add((part.Key, whole));
        }

        _story.Clear();
        return new SharedUndo(this, changed, wholeOrder == null ? null : () => RestoreOrder(wholeOrder));
    }

    /// <summary>Several changes to the order as one, followed back from the last as long as each found the order as an earlier one had left it: where someone was moved, or joined, by
    /// other means in between, it stops, so undoing it does not take that back too. Null when there is none.</summary>
    private static OrderChange? Merged(IEnumerable<OrderChange?> changes)
    {
        OrderChange? whole = null;
        foreach (var change in changes.OfType<OrderChange>().Reverse())
        {
            if (whole != null && !change.After.SequenceEqual(whole.Before)) continue;
            var flags = new Dictionary<string, (TurnState State, bool HasActed)>(whole?.Flags ?? change.Flags, StringComparer.Ordinal);
            foreach (var (actorId, was) in change.Flags) flags[actorId] = was;
            whole = new OrderChange(change.Before, whole?.After ?? change.After, flags);
        }

        return whole;
    }

    /// <summary>Puts the order back as a change found it, when nobody has been moved since (the order is still as the change left it). The turn stays with whoever is acting
    /// now, and who has acted is left alone: only the places, and the rolls that hold them, come back.</summary>
    private bool RestoreOrder(OrderChange change)
    {
        if (_activeEncounter is not { } encounter || OrderNow() is not { } now || !now.SequenceEqual(change.After)) return false;
        var acting = encounter.TurnIndex >= 0 && encounter.TurnIndex < encounter.Participants.Count ? encounter.Participants[encounter.TurnIndex] : null;
        var byId = encounter.Participants.ToDictionary(p => p.ActorId, StringComparer.Ordinal);
        var restored = new List<EncounterParticipant>();
        foreach (var seat in change.Before)
        {
            if (!byId.TryGetValue(seat.ActorId, out var participant)) continue;
            participant.InitiativeRoll = seat.Roll;
            participant.TieBreak = seat.TieBreak;
            if (change.Flags.TryGetValue(seat.ActorId, out var was)) (participant.State, participant.HasActed) = was;
            restored.Add(participant);
        }

        encounter.Participants.Clear();
        encounter.Participants.AddRange(restored);
        encounter.TurnIndex = acting == null ? 0 : Math.Max(0, encounter.Participants.IndexOf(acting));
        MarkEncounterDirty();
        return true;
    }

    // ---- Offers: a change the player may take in place of (a script's `offer` intent) ----

    // What the event handler changed to the creature, kept while the change is still its last: the state just before the handler ran (after the table's own damage) and just after.
    private sealed record OfferRecord(string Moment, ActorState Before, ActorState After);

    private readonly Dictionary<string, string> _notedOffers = new();
    private readonly Dictionary<string, OfferRecord> _pendingOffers = new();
    private readonly Dictionary<string, (UndoPoint Point, OfferRecord Offer)> _offers = new();

    /// <summary>The creature's pools, conditions and sheet as they are now, or null when it is not at the table.</summary>
    internal ActorState? StateOf(string actorId) => _actorEntities.TryGetValue(actorId, out var entity) ? ActorState.Of(entity, GetActorDocument(actorId)) : null;

    /// <summary>A handler's <c>offer</c> intent for the creature came back (<see cref="TableEvents"/>): the offer is made when the event ends (<see cref="CompleteOffer"/>).</summary>
    internal void NoteOffer(string actorId, string moment) => _notedOffers[actorId] = moment;

    /// <summary>Forgets an offer noted for a creature by an event that did not finish.</summary>
    internal void ForgetOfferNote(string actorId) => _notedOffers.Remove(actorId);

    /// <summary>The event on the creature is over: when its handler offered something, what the handler changed is kept from <paramref name="before"/> (the state when the event
    /// began) to now, and joins the creature's next undo point (<see cref="ApplyUndoably(string, string, Action)"/>).</summary>
    internal void CompleteOffer(string actorId, ActorState? before)
    {
        if (!_notedOffers.Remove(actorId, out var moment) || before == null || StateOf(actorId) is not { } after) return;
        _pendingOffers[actorId] = new OfferRecord(moment, before, after);
    }

    // The offer still stands: it is on the creature's last change, and nothing has changed the creature since.
    private bool OfferStands(string actorId, Entity entity) =>
        _offers.TryGetValue(actorId, out var held) && _undo.TryGetValue(actorId, out var point) && ReferenceEquals(held.Point, point) && UndoableKind(actorId, entity) != null;

    /// <summary>The moments the creature may take in place of its last change now (their buttons on its card): at most one, from the event that made that change.</summary>
    internal IReadOnlyList<string> OffersOf(string actorId, Entity entity) =>
        OfferStands(actorId, entity) ? new[] { _offers[actorId].Offer.Moment } : Array.Empty<string>();

    /// <summary>Takes the offer back for the creature: the handler's own changes are undone (the pools, conditions and sheet keys it changed, and nothing of what came before
    /// or after it: the damage, the turn's drops), so the caller can raise the moment's event in their place. False, and nothing changed, when the offer is gone or is
    /// another moment's: two people may press it, and the second finds it taken.</summary>
    internal bool TakeOffer(string actorId, string moment, out bool deathUndone)
    {
        deathUndone = false;
        if (!_actorEntities.TryGetValue(actorId, out var entity) || !OfferStands(actorId, entity)) return false;
        var offer = _offers[actorId].Offer;
        if (!string.Equals(offer.Moment, moment, StringComparison.OrdinalIgnoreCase)) return false;
        // The handler killed the creature (its dead condition came with it): what that ended on other creatures does not come back with it.
        var dead = System?.Vitals?.Down?.DeadCondition;
        deathUndone = dead != null && offer.After.Effects.Any(e => string.Equals(e.EffectId, dead, StringComparison.OrdinalIgnoreCase))
                      && !offer.Before.Effects.Any(e => string.Equals(e.EffectId, dead, StringComparison.OrdinalIgnoreCase));

        if (!entity.Has<ResourcePoolComponent>()) entity.Set(new ResourcePoolComponent());
        var pools = entity.Get<ResourcePoolComponent>().Pools;
        foreach (var key in offer.Before.Pools.Keys.Union(offer.After.Pools.Keys).ToList())
        {
            var had = offer.Before.Pools.TryGetValue(key, out var was);
            var has = offer.After.Pools.TryGetValue(key, out var now);
            if (had == has && was == now) continue;
            if (had) pools[key] = was;
            else pools.Remove(key);
        }

        if (!entity.Has<ActiveEffectsComponent>()) entity.Set(new ActiveEffectsComponent());
        var effects = entity.Get<ActiveEffectsComponent>().Effects;
        foreach (var effect in offer.After.Effects.Where(e => !offer.Before.Effects.Contains(e))) effects.Remove(effect);
        foreach (var effect in offer.Before.Effects.Where(e => !offer.After.Effects.Contains(e))) effects.Add(effect);

        if (_actorDocs.TryGetValue(actorId, out var doc))
        {
            foreach (var key in offer.After.SheetKeysChangedFrom(offer.Before))
            {
                if (offer.Before.Sheet!.TryGetValue(key, out var held)) doc.Sheet[key] = held;
                else doc.Sheet.Remove(key);
                SheetKeyWritten(actorId, key);
            }
        }

        _offers.Remove(actorId);
        _dirtyActorIds.Add(actorId);
        return true;
    }

    /// <summary>Puts the creature's pools, conditions and sheet keys back as <paramref name="state"/> had them (a choice that turned out to do nothing is taken back whole).</summary>
    internal void RestoreState(string actorId, ActorState state)
    {
        if (!_actorEntities.TryGetValue(actorId, out var entity)) return;
        var now = ActorState.Of(entity, GetActorDocument(actorId));
        state.Restore(entity);
        if (_actorDocs.TryGetValue(actorId, out var doc) && state.Sheet != null)
        {
            foreach (var key in now.SheetKeysChangedFrom(state))
            {
                if (state.Sheet.TryGetValue(key, out var held)) doc.Sheet[key] = held;
                else doc.Sheet.Remove(key);
                SheetKeyWritten(actorId, key);
            }
        }

        _dirtyActorIds.Add(actorId);
    }

    /// <summary>Moves a creature in the initiative order to directly before whoever is acting now (a knock-out: <c>getting-knocked-out</c>), and keeps the turn on the one acting.
    /// Nothing moves when no encounter runs, the creature is not in the order, it is the one acting, or it already stands directly before (the one before the first
    /// acts last in the round, so it is directly before it as well). The roll and tiebreak of the creature are those of the acting one, and the tiebreaks of that roll made
    /// to follow the order (<see cref="FixTieOrder"/>), as when a delayed creature acts. Returns the creature moved, or false.</summary>
    internal bool MoveBeforeCurrent(string actorId)
    {
        if (_activeEncounter is not { } encounter) return false;
        var index = encounter.Participants.FindIndex(p => p.ActorId == actorId);
        if (index < 0 || encounter.TurnIndex < 0 || encounter.TurnIndex >= encounter.Participants.Count) return false;

        var current = encounter.Participants[encounter.TurnIndex];
        var count = encounter.Participants.Count;
        if (current.ActorId == actorId || index == (encounter.TurnIndex + count - 1) % count) return false;

        var participant = encounter.Participants[index];
        // A knocked-out creature no longer delays or readies, and its place is now before the turn that is on: it has had its turn, as when a delayed creature acts.
        participant.State = TurnState.Normal;
        participant.HasActed = true;
        encounter.Participants.RemoveAt(index);
        encounter.Participants.Insert(encounter.Participants.IndexOf(current), participant);
        participant.InitiativeRoll = current.InitiativeRoll;
        participant.TieBreak = current.TieBreak;
        FixTieOrder(encounter, current.InitiativeRoll);
        encounter.TurnIndex = encounter.Participants.IndexOf(current);
        MarkEncounterDirty();
        return true;
    }

    /// <summary>The creature's last change as an identity, while it can still be taken back; null otherwise. A hazard keeps it to know, later, that this damage is still the
    /// creature's last change (<see cref="HazardLedger.Undo"/>).</summary>
    internal object? UndoToken(string actorId) =>
        _actorEntities.TryGetValue(actorId, out var entity) && UndoableKind(actorId, entity) != null ? _undo[actorId] : null;

    /// <summary>Applies an undoable command and keeps the creature's state from just before and just after it as its last change (R5), so the undo button
    /// takes it back. The loop does this for every undoable command it runs; a command that makes several changes itself (a hazard hitting each of its
    /// targets) calls it for each of them from inside <see cref="IRuntimeCommand.Apply"/>, so each creature's own undo still works.</summary>
    internal void ApplyUndoably(IUndoableCommand command) => ApplyUndoably(command.ActorId, command.UndoKind, () => command.Apply(this));

    /// <summary>Runs <paramref name="changes"/> (any number of changes to one creature) as one undoable change of kind <paramref name="kind"/>: the state from before the first
    /// and after the last is the creature's last change, so the undo button takes all of them back together (a hazard's two damage parts).</summary>
    internal void ApplyUndoably(string actorId, string kind, Action changes)
    {
        var target = GetEntity(actorId);
        var before = target is { } t ? ActorState.Of(t, GetActorDocument(actorId)) : null;
        var orderBefore = OrderNow();
        var flagsBefore = FlagsNow();
        var raisedBefore = TurnRaised(actorId);
        var storyBefore = _story.Count;
        _undoInFlight.Clear();
        _lenderInFlight = null;
        _pendingOffers.Remove(actorId);
        _scriptLines.Remove(actorId);
        changes();
        var also = _undoInFlight.ToArray();
        _undoInFlight.Clear();
        var lent = _lenderInFlight;
        _lenderInFlight = null;
        if (target is { IsAlive: true } changed && before != null)
        {
            var after = ActorState.Of(changed, GetActorDocument(actorId));
            var orderAfter = OrderNow();
            OrderChange? moved = null;
            if (orderBefore != null && orderAfter != null && flagsBefore != null && FlagsNow() is { } flagsAfter && !orderBefore.SequenceEqual(orderAfter))
            {
                moved = new OrderChange(orderBefore, orderAfter,
                    flagsBefore.Where(f => flagsAfter.TryGetValue(f.Key, out var now) && now != f.Value).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal));
            }

            if (!after.SameAs(before) || after.SheetKeysChangedFrom(before).Count > 0 || moved != null || lent != null || also.Length > 0)
            {
                var turn = raisedBefore is { } was && TurnRaised(actorId) is { } now && now != was ? new TurnChange(was, now) : null;
                var point = new UndoPoint(kind, before, after, moved, lent, turn, also);
                KeepUndo(actorId, point, storyBefore);
                // An offer the change's event made rides on the point that is the creature's last change: the outer one, not a turn drop's that came first.
                if (_pendingOffers.Remove(actorId, out var offer)) _offers[actorId] = (point, offer);
                else _offers.Remove(actorId);
            }
        }

        _dirtyActorIds.Add(actorId);
    }

    /// <summary>Lowers the valued conditions of one creature that fall at <paramref name="moment"/> (<c>turnEnd</c>, <c>turnStart</c>;
    /// <see cref="TableRules.DecreaseConditions"/>), and keeps what it changed as the creature's last change, so the undo button takes the drop back.
    /// A turn is not an undoable command itself, so the drop makes its own undo point (kind <c>TurnAdvance</c>). What it logged, or nothing.</summary>
    internal List<EventMessage> DecreaseConditionsUndoably(string actorId, string moment)
    {
        if (!_actorEntities.TryGetValue(actorId, out var entity)) return new List<EventMessage>();
        var doc = GetActorDocument(actorId);
        var before = ActorState.Of(entity, doc);
        var messages = TableRules.DecreaseConditions(this, actorId, entity, moment, nested: false);
        if (messages.Count == 0) return messages;
        var after = ActorState.Of(entity, doc);
        if (!after.SameAs(before) || after.SheetKeysChangedFrom(before).Count > 0) KeepUndo(actorId, new UndoPoint("TurnAdvance", before, after), _story.Count);
        _dirtyActorIds.Add(actorId);
        return messages;
    }

    /// <summary>Takes an actor out of the table: its entity goes, and so does its place in the
    /// initiative order. Used when the actor is deleted while the table is live.</summary>
    internal bool RemoveActor(string actorId)
    {
        if (!_actorEntities.Remove(actorId, out var entity))
        {
            return false;
        }

        entity.Dispose();
        _actorDocs.TryRemove(actorId, out _);
        _hydratedIds.TryRemove(actorId, out _);
        // Whoever linked to it now links to nobody: they are named by the next StateChanged. Its own links leave the index.
        if (_linkedBy.TryGetValue(actorId, out var linkers)) _alsoAffected.UnionWith(linkers);
        IndexLinks(actorId, null);
        _dirtyActorIds.Remove(actorId);
        _pendingSheetWrites.Remove(actorId);
        _pendingSheetKeys.Remove(actorId);
        _undo.Remove(actorId);
        _story.RemoveAll(c => c.ActorId == actorId);
        _offers.Remove(actorId);
        _pendingOffers.Remove(actorId);
        _notedOffers.Remove(actorId);
        Challenges.Left(actorId);
        // What it held up by concentrating, and what was counted on its turns, end with it leaving the table (R4).
        if (World.EndHeldBy(actorId).Count > 0)
        {
            MarkAllHydratedActorsDirty();
        }

        if (!RemoveParticipant(actorId))
        {
            TableRules.ExpireTurnsOf(this, actorId);
        }

        RosterChanged();
        return true;
    }

    /// <summary>The runtime's cached document for an actor (its sheet carries the stat block the
    /// table rules read: resistances, kind, hit dice); null for an actor it never hydrated.</summary>
    public ActorDocument? GetActorDocument(string actorId) => _actorDocs.GetValueOrDefault(actorId);

    /// <summary>The table changed this sheet key on the cached document (an event's intents): the next persist writes it.</summary>
    internal void SheetKeyWritten(string actorId, string key)
    {
        if (!_pendingSheetKeys.TryGetValue(actorId, out var keys)) _pendingSheetKeys[actorId] = keys = new HashSet<string>(StringComparer.Ordinal);
        keys.Add(key);
        _dirtyActorIds.Add(actorId);
        // What someone carries is worked out from the sheet a page loaded (armor class, load): the pages load it again.
        if (key == System?.SheetRules?.Inventory?.Key) RosterChanged();
    }

    /// <summary>True once <paramref name="actorId"/> has been hydrated into this runtime; safe from any thread.</summary>
    public bool HasActor(string actorId) => _hydratedIds.ContainsKey(actorId);

    /// <summary>The actor an entity belongs to, or null.</summary>
    internal string? ActorIdOf(Entity entity) => _actorEntities.FirstOrDefault(p => p.Value.Equals(entity)).Key;

    public Entity? GetEntity(string actorId) => _actorEntities.TryGetValue(actorId, out var entity) ? entity : null;

    /// <summary>Resolves an actor id to its display name for a command's <see cref="SessionEvent"/>
    /// description; falls back to the raw id for an actor the runtime never hydrated (e.g. a source
    /// id that names a trap or effect rather than a living actor).</summary>
    public string GetActorName(string actorId) => _actorDocs.TryGetValue(actorId, out var doc) ? doc.Name : actorId;

    /// <summary>An actor as a log message names it: a term each reader sees by the name they know (F20), or, for an id the
    /// table never hydrated (a source like "trap"), the text as it is.</summary>
    public object ActorTerm(string actorId) =>
        _actorDocs.TryGetValue(actorId, out var doc) ? EventTerm.Actor(actorId, doc.Name) : actorId;

    internal void MarkActorsDirty(IEnumerable<string> actorIds) => _dirtyActorIds.UnionWith(actorIds);

    internal void MarkAllHydratedActorsDirty()
    {
        foreach (var actorId in _actorEntities.Keys)
        {
            _dirtyActorIds.Add(actorId);
        }
    }

    /// <summary>Returns the live encounter, creating one and linking it into the active session
    /// if this is the first initiative roll of the session (3.5).</summary>
    internal EncounterDocument GetOrCreateEncounter()
    {
        if (_activeEncounter == null)
        {
            _activeEncounter = new EncounterDocument
            {
                Id = Guid.NewGuid().ToString(),
                CampaignId = CampaignId,
                SessionId = _activeSession?.Id ?? string.Empty
            };
            if (_activeSession != null)
            {
                _activeSession.EncounterIds.Add(_activeEncounter.Id);
                _pendingEncounterIds.Add(_activeEncounter.Id);
            }
        }

        return _activeEncounter;
    }

    internal void MarkEncounterDirty()
    {
        if (_activeEncounter is { } live && !_encountersToPersist.Contains(live)) _encountersToPersist.Add(live);
    }

    /// <summary>Closes the live encounter: it is saved once more with its end time and stops being
    /// the active one, so the next initiative roll starts a fresh order. Returns the encounter
    /// that ended, or null when none was running.</summary>
    internal EncounterDocument? EndEncounter()
    {
        if (_activeEncounter == null)
        {
            return null;
        }

        var ended = _activeEncounter;
        ended.EndedAt = DateTime.UtcNow;
        MarkEncounterDirty();
        _activeEncounter = null;
        Hazards.WriteBack(ended);
        // A complex hazard's actor lives only as long as its encounter (HAZARDS_DESIGN.md 3.3): it leaves the table now and is retired with the next persist, so the
        // place offers the hazard again in the next fight and the panel does not pile up rows of old ones.
        foreach (var hazardId in HazardActorDocs().Select(d => d.Id).ToList())
        {
            _retireOnPersist.Add(hazardId);
            RemoveActor(hazardId);
        }

        return ended;
    }

    /// <summary>Drops a participant from the order, keeping the turn pointer on whoever is acting now. When it was their own
    /// turn in a fight under way, the turn passes as "Next turn" passes it (R2): the dead are skipped and the next one begins
    /// their turn. Timed effects counted on their turns end, since those turns will not come (R4). Returns false when they
    /// were not in the order.</summary>
    internal bool RemoveParticipant(string actorId)
    {
        var encounter = _activeEncounter;
        if (encounter == null)
        {
            return false;
        }

        var index = encounter.Participants.FindIndex(p => p.ActorId == actorId);
        if (index < 0)
        {
            return false;
        }

        var removed = encounter.Participants[index];
        var heldTheTurn = index == encounter.TurnIndex
            && (encounter.Round > 1 || removed.TurnStarted || encounter.Participants.Any(p => p.HasActed));
        encounter.Participants.RemoveAt(index);
        if (index < encounter.TurnIndex)
        {
            encounter.TurnIndex--;
        }

        if (encounter.Participants.Count == 0)
        {
            encounter.TurnIndex = 0;
        }
        else if (encounter.TurnIndex >= encounter.Participants.Count)
        {
            // The last participant was removed on their own turn: the round is over.
            encounter.TurnIndex = 0;
            StartNewRound(encounter);
        }

        if (heldTheTurn && encounter.Participants.Count > 0)
        {
            MoveTurnOn(encounter, fromPointer: true);
        }

        TableRules.ExpireTurnsOf(this, actorId);
        MarkEncounterDirty();
        if (heldTheTurn && encounter.Participants.Count > 0)
        {
            // Whoever inherits the turn begins it as "Next turn" would have it, said as a turn event of its own.
            var next = encounter.Participants[encounter.TurnIndex].ActorId;
            Hazards.NoteTurnStart(next, RaiseTurnStart(next));
        }

        return true;
    }

    /// <summary>The cached documents of the complex hazards that are actors at this table (<see cref="ActorDocument.Hazard"/>).</summary>
    internal IEnumerable<ActorDocument> HazardActorDocs() => _actorDocs.Values.Where(d => d.Hazard != null);

    /// <summary>Puts a participant back in the order at the roll it had, keeping the turn on whoever is acting (the counterpart of <see cref="RemoveParticipant"/> for a
    /// complex hazard whose disarming or destruction was taken back). False when they are already in it or no encounter runs.</summary>
    internal bool RestoreParticipant(string actorId, int initiativeRoll, int tieBreak)
    {
        var encounter = _activeEncounter;
        if (encounter == null || encounter.Participants.Any(p => p.ActorId == actorId))
        {
            return false;
        }

        var underWay = encounter.Round > 1 || encounter.Participants.Any(p => p.HasActed);
        var current = underWay && encounter.TurnIndex < encounter.Participants.Count ? encounter.Participants[encounter.TurnIndex] : null;
        encounter.Participants.Add(new EncounterParticipant { ActorId = actorId, InitiativeRoll = initiativeRoll, TieBreak = tieBreak });
        SortParticipants(encounter);
        encounter.TurnIndex = current != null ? Math.Max(0, encounter.Participants.IndexOf(current)) : 0;
        MarkEncounterDirty();
        return true;
    }

    /// <summary>Moves the turn to the next participant still in the fight (R2, shared by "Next turn" and by removing whoever
    /// is acting): past the end of the order is a new round, the dead are passed over and count as having acted, and the one
    /// it lands on begins their turn. With <paramref name="fromPointer"/> the participant the pointer is on now is the first
    /// candidate, for when the one who held the turn has just left the order.</summary>
    internal void MoveTurnOn(EncounterDocument encounter, bool fromPointer)
    {
        for (var step = 0; step < encounter.Participants.Count; step++)
        {
            if (step > 0 || !fromPointer)
            {
                encounter.TurnIndex++;
                if (encounter.TurnIndex >= encounter.Participants.Count)
                {
                    encounter.TurnIndex = 0;
                    StartNewRound(encounter);
                }
            }

            var next = encounter.Participants[encounter.TurnIndex];
            if (GetEntity(next.ActorId) is { } e && TableRules.IsDead(this, e))
            {
                next.HasActed = true;
                continue;
            }

            BeginTurn(next);
            return;
        }
    }

    /// <summary>Moves the encounter into its next round: nobody has acted or begun a turn in it yet.</summary>
    internal static void StartNewRound(EncounterDocument encounter)
    {
        encounter.Round++;
        foreach (var participant in encounter.Participants)
        {
            participant.HasActed = false;
            participant.TurnStarted = false;
        }
    }

    /// <summary>Starts <paramref name="participant"/>'s turn: start-of-turn effects anchored to them tick,
    /// once per round however often the turn comes back to them.</summary>
    internal void BeginTurn(EncounterParticipant participant)
    {
        if (participant.TurnStarted)
        {
            return;
        }

        participant.TurnStarted = true;
        // Started in this round already, before a step back into the round before it.
        if (_activeEncounter is { } encounter)
        {
            if (participant.StartTickedRound >= encounter.Round) return;
            participant.StartTickedRound = encounter.Round;
        }

        participant.TurnStartedAt = DateTime.UtcNow;
        if (_actorEntities.ContainsKey(participant.ActorId))
        {
            TickEffects(participant.ActorId, EffectExpiry.StartOfTurn);
        }
    }

    /// <summary>An ability's script is running, so what it does is not told to other abilities (<see cref="TableScripts"/>). The command loop runs one command at a time.</summary>
    internal bool ScriptsRunning { get; set; }

    /// <summary>Told what each script returned, before it is checked (<see cref="ScriptTrial"/>).</summary>
    internal Action<AbilityRef, object?>? ScriptAnswered { get; set; }

    /// <summary>What each creature's ability scripts did in its last change, for its table card: the session's log is read after the game, and nobody would see it at the table. Gone
    /// with the creature's next change, and when that change is taken back.</summary>
    private readonly Dictionary<string, List<EventMessage>> _scriptLines = new(StringComparer.Ordinal);

    internal void KeepScriptLines(string actorId, IReadOnlyList<EventMessage> lines)
    {
        if (_scriptLines.TryGetValue(actorId, out var held)) held.AddRange(lines);
        else _scriptLines[actorId] = lines.ToList();
    }

    /// <summary>What a creature's turn starts with, once a round, besides the effects <see cref="BeginTurn"/> ticks: the system's <c>turnStart</c> event (a dying
    /// creature's recovery check) and the conditions that fall then. One change to the creature, which its undo takes back. Every way of handing the turn on
    /// calls it for whoever the turn lands on. Returns what to log.</summary>
    internal List<EventMessage> RaiseTurnStart(string actorId, IDiceSource? dice = null)
    {
        var messages = new List<EventMessage>();
        if (_activeEncounter is not { } encounter || encounter.Participants.FirstOrDefault(p => p.ActorId == actorId) is not { } participant
            || participant.StartRaisedRound >= encounter.Round) return messages;
        ApplyUndoably(actorId, "TurnAdvance", () => messages.AddRange(TurnStartEvents(participant, encounter, dice)));
        return messages;
    }

    /// <summary>The work of <see cref="RaiseTurnStart"/>, for a caller that is already inside the creature's undoable change.</summary>
    internal List<EventMessage> TurnStartEvents(EncounterParticipant participant, EncounterDocument encounter, IDiceSource? dice)
    {
        if (participant.StartRaisedRound >= encounter.Round) return new List<EventMessage>();
        participant.StartRaisedRound = encounter.Round;
        return TurnEvents(participant.ActorId, "turnStart", dice);
    }

    /// <summary>Ends the participant's turn for the timed effects counted on it, once a round. A turn that has ended has also started, so a creature that acts again
    /// in the round does not start it anew. Returns what to log.</summary>
    internal List<EventMessage> TickTurnEnd(EncounterParticipant participant, EncounterDocument encounter)
    {
        participant.StartTickedRound = Math.Max(participant.StartTickedRound, encounter.Round);
        participant.StartRaisedRound = Math.Max(participant.StartRaisedRound, encounter.Round);
        if (participant.EndTickedRound >= encounter.Round || !_actorEntities.ContainsKey(participant.ActorId)) return new List<EventMessage>();
        participant.EndTickedRound = encounter.Round;
        return TickEffects(participant.ActorId, EffectExpiry.EndOfTurn);
    }

    /// <summary>Ticks the timed effects counted on this boundary of the creature's turn, on whoever carries them, and marks those to be written: not the whole cast, which
    /// would be a load and a save for each actor of the campaign at every turn. Returns what the expired ones leave, to log.</summary>
    private List<EventMessage> TickEffects(string actorId, EffectExpiry boundary)
    {
        var ticked = new HashSet<Entity>();
        var messages = TableRules.StaysAfterExpiry(this, World.AdvanceTurn(actorId, boundary, ticked));
        foreach (var entity in ticked)
        {
            if (ActorIdOf(entity) is { } carrier) _dirtyActorIds.Add(carrier);
        }

        return messages;
    }

    /// <summary>What a creature's turn ends with, once a round, besides the ticks: the damage of the conditions that deal it then
    /// (<paramref name="dealt"/> takes its line for the log), the system's <c>turnEnd</c> event and the conditions that fall then. Called from inside the creature's undoable change.</summary>
    internal List<EventMessage> TurnEndEvents(EncounterParticipant participant, EncounterDocument encounter, IDiceSource? dice, List<SessionEvent> dealt)
    {
        if (participant.EndRaisedRound >= encounter.Round) return new List<EventMessage>();
        participant.EndRaisedRound = encounter.Round;
        if (GetEntity(participant.ActorId) is { } entity
            && TableRules.DealAtTurnEnd(this, participant.ActorId, entity, dice == null ? DiceRoller : new StandardDiceRoller(dice)) is { } line) dealt.Add(line);
        return TurnEvents(participant.ActorId, "turnEnd", dice);
    }

    private List<EventMessage> TurnEvents(string actorId, string boundary, IDiceSource? dice)
    {
        var messages = new List<EventMessage>();
        // A system with sheet kinds hears it; valued conditions fall on every system, with or without an events: handler.
        if (TableEvents.Handles(this, boundary)) messages.AddRange(TableEvents.Raise(this, actorId, new SheetEvent(boundary, new Dictionary<string, object?>()), dice).Messages);
        messages.AddRange(DecreaseConditionsUndoably(actorId, boundary));
        // After the drops, so a value an ability's script sets at this boundary does not fall at once.
        messages.AddRange(TableScripts.Raise(this, actorId, boundary == "turnStart" ? AbilityScripts.OnTurnStart : AbilityScripts.OnTurnEnd, dice: dice).Messages);
        return messages;
    }

    /// <summary>Deterministic initiative order: highest roll first, <see cref="EncounterParticipant.TieBreak"/>
    /// breaks a tied roll, and actor id breaks a tied tiebreak - two participants must never
    /// silently swap places between one render and the next.</summary>
    internal static void SortParticipants(EncounterDocument encounter)
    {
        encounter.Participants.Sort((a, b) =>
        {
            var byRoll = b.InitiativeRoll.CompareTo(a.InitiativeRoll);
            if (byRoll != 0)
            {
                return byRoll;
            }

            var byTieBreak = b.TieBreak.CompareTo(a.TieBreak);
            return byTieBreak != 0 ? byTieBreak : string.CompareOrdinal(a.ActorId, b.ActorId);
        });
    }

    /// <summary>Makes the tiebreaks of everyone on <paramref name="roll"/> strictly descending in their
    /// current list order, raising only those that need it, so a later <see cref="SortParticipants"/>
    /// keeps an order that was arranged by hand.</summary>
    internal static void FixTieOrder(EncounterDocument encounter, int roll)
    {
        int? below = null;
        for (var i = encounter.Participants.Count - 1; i >= 0; i--)
        {
            var participant = encounter.Participants[i];
            if (participant.InitiativeRoll != roll)
            {
                continue;
            }

            if (below is { } next && participant.TieBreak <= next)
            {
                participant.TieBreak = next + 1;
            }

            below = participant.TieBreak;
        }
    }

    /// <summary>Appends a roll to the live session's shared roll log (3.6); a no-op when no
    /// session is attached, matching <see cref="LogToSession"/>'s guard.</summary>
    /// <summary>The index of the session's system stamp this table runs under (<see cref="SessionDocument.SystemStamps"/>), which
    /// each roll it records carries; null when the system has no fingerprint.</summary>
    public int? SystemStampIndex { get; internal set; }

    internal void RecordRoll(RollLogEntry entry)
    {
        if (_activeSession == null) return;
        entry.SystemStamp ??= SystemStampIndex;
        _activeSession.RollLog.Add(entry);
        _pendingRolls.Add(entry);
    }

    /// <summary>A roll of the live session's log by its id; null when there is none (or no session).</summary>
    internal RollLogEntry? FindRoll(string id) => _activeSession?.RollLog.FirstOrDefault(r => r.Id == id);

    // Rolls of the live log changed since they were made (rerolled, added to), written over their stored rows with the next ones.
    private readonly List<RollLogEntry> _changedRolls = new();

    /// <summary>A roll of the live log was changed in place, so its stored row is written again.</summary>
    internal void RollChanged(RollLogEntry entry)
    {
        if (!_changedRolls.Contains(entry)) _changedRolls.Add(entry);
    }

    // What the undoable change now being made did outside its creature (to the roll log), kept with its undo point.
    private readonly List<Action> _undoInFlight = new();

    /// <summary>From inside an undoable change: what to do besides restoring the creature when the change is undone.</summary>
    internal void NoteUndo(Action restore) => _undoInFlight.Add(restore);

    /// <summary>The turn now: the encounter, its round and who is acting. Null when no encounter runs.</summary>
    internal string? TurnStamp =>
        _activeEncounter is { } e && e.TurnIndex >= 0 && e.TurnIndex < e.Participants.Count ? $"{e.Id}:{e.Round}:{e.Participants[e.TurnIndex].ActorId}" : null;

    /// <summary>Whether another roll the actor made in the turn of <paramref name="entry"/> already changed the actor's sheet through the <c>rolled</c> event. Outside an
    /// encounter there are no turns, so never.</summary>
    internal bool ChangedThisTurn(RollLogEntry entry) =>
        entry.Turn is { } turn && _activeSession?.RollLog.Any(r => r != entry && r.ActorId == entry.ActorId && r.Turn == turn && r.Changed is { Count: > 0 }) == true;

    /// <summary>Appends a quick note to the live session (3.7); a no-op when no session is
    /// attached, matching <see cref="LogToSession"/>'s guard.</summary>
    internal void AddSessionNote(SessionNote note)
    {
        if (_activeSession == null) return;
        note.Id = Guid.NewGuid().ToString("N");
        if (_activeEncounter is { Participants.Count: > 0 } encounter)
        {
            note.EncounterId = encounter.Id;
            note.Round = encounter.Round;
            note.TurnActorId = encounter.TurnIndex >= 0 && encounter.TurnIndex < encounter.Participants.Count
                ? encounter.Participants[encounter.TurnIndex].ActorId
                : null;
        }

        _activeSession.Notes.Add(note);
        _pendingNotes.Add(note);
    }

    /// <summary>Replaces a note's words and kind when <paramref name="editorId"/> may change it; returns the new note, or
    /// null when there is no such note or they may not. The note is replaced, never changed in place: the last
    /// snapshot still holds the old one and may be rendering it.</summary>
    internal SessionNote? EditSessionNote(string noteId, string editorId, bool editorIsDm, string text, NoteKind kind)
    {
        var index = FindEditableNote(noteId, editorId, editorIsDm);
        if (index < 0 || string.IsNullOrWhiteSpace(text)) return null;
        var old = _activeSession!.Notes[index];
        var edited = new SessionNote
        {
            Id = old.Id, AuthorId = old.AuthorId, Text = text, IsSecret = old.IsSecret, Kind = old.SpeakerActorId != null ? NoteKind.Note : kind,
            SpeakerActorId = old.SpeakerActorId, WithActorIds = old.WithActorIds.ToList(),
            EncounterId = old.EncounterId, Round = old.Round, TurnActorId = old.TurnActorId, Timestamp = old.Timestamp
        };
        _activeSession.Notes[index] = edited;
        _pendingNoteChanges.Add((noteId, edited));
        return edited;
    }

    /// <summary>Takes a note out when <paramref name="editorId"/> may; returns the removed note, or null.</summary>
    internal SessionNote? DeleteSessionNote(string noteId, string editorId, bool editorIsDm)
    {
        var index = FindEditableNote(noteId, editorId, editorIsDm);
        if (index < 0) return null;
        var removed = _activeSession!.Notes[index];
        _activeSession.Notes.RemoveAt(index);
        _pendingNoteChanges.Add((noteId, null));
        return removed;
    }

    private int FindEditableNote(string noteId, string editorId, bool editorIsDm) =>
        _activeSession == null || string.IsNullOrEmpty(noteId)
            ? -1
            : _activeSession.Notes.FindIndex(n => n.Id == noteId && SessionNotes.CanEdit(n, editorId, editorIsDm));

    /// <summary>
    /// Fires after a command's dirty actors are persisted, or could not be (3.3) - the runtime IS the "in-process
    /// per-campaign hub" the plan describes, since <see cref="CampaignRuntimeManager"/> already
    /// caches exactly one instance per live campaign. A Blazor circuit subscribes on entry (having
    /// resolved its own <see cref="CampaignAccess"/> first) and MUST unsubscribe in its own
    /// disposal - this event outlives any one circuit, and a component that forgets to detach leaks
    /// for as long as the campaign stays live. The payload is the actor ids this command actually
    /// touched, so a subscriber can re-project only what changed instead of re-rendering blind.
    /// </summary>
    public event Action<IReadOnlyCollection<string>>? StateChanged { add => _stateChanged.Add(value); remove => _stateChanged.Remove(value); }

    private readonly Codex.Localization.ReaderEvent<Action<IReadOnlyCollection<string>>> _stateChanged = new();

    /// <summary>Whether any page is subscribed to <see cref="StateChanged"/>: someone has the table (or the campaign) open.</summary>
    internal bool IsWatched => _stateChanged.Count > 0;

    /// <summary>Queues a command onto the single-writer loop and returns a task that completes once
    /// it has actually been applied and its dirty actors persisted - so a caller (the DM console)
    /// can await a definite result instead of firing and hoping. A <see cref="TableNotSavedException"/> means
    /// it was applied and is not stored yet; any other failure is the command's own.</summary>
    public Task EnqueueAsync(IRuntimeCommand command)
    {
        Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_commands.Writer.TryWrite(new QueuedCommand(command, completion)))
        {
            completion.TrySetException(Volatile.Read(ref _disposed) == 1
                ? new TableClosedException()
                : new InvalidOperationException($"Campaign runtime has {CommandQueueCapacity} commands waiting; this one was refused."));
        }

        return completion.Task;
    }

    private async Task RunLoopAsync()
    {
        try
        {
            await foreach (var queued in _commands.Reader.ReadAllAsync(_cts.Token))
            {
                try
                {
                    var failed = Apply(queued.Command);

                    // Snapshot before the persist clears it - this is exactly what this one
                    // command touched, which for AdvanceTurnCommand (MarkAllHydratedActorsDirty) is
                    // broader than its own AffectedActorIds.
                    // The actors whose sheets link to a changed actor are named too, so their cards re-evaluate.
                    var affectedActorIds = WithLinkers(_dirtyActorIds);

                    // A command that threw may have changed the table before it did. Nothing takes that back, so the consoles are shown it like any other
                    // change; it is written with the next command, and the caller gets the command's own failure.
                    if (failed == null && await PersistAsync(queued.Command) is { } unsaved) failed = new TableNotSavedException(unsaved);
                    PublishSnapshot();

                    // Raised before the caller's task completes, so an awaited EnqueueAsync means
                    // subscribers have already been told. A misbehaving subscriber (e.g. a circuit
                    // that throws while re-rendering) must neither take down the campaign's
                    // single-writer loop nor fail a command that already succeeded, so it is
                    // logged here instead of reaching the command-failure catch below.
                    try
                    {
                        _stateChanged.Raise(handler => handler(affectedActorIds));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "A StateChanged subscriber failed in campaign runtime {CampaignId}", CampaignId);
                    }

                    if (failed == null) queued.Completion.TrySetResult();
                    else Fail(queued, failed);
                }
                catch (Exception ex)
                {
                    Fail(queued, ex);
                }
            }

            // The table is ending: what a failed write left behind has no next command to go with.
            if (HasUnsaved) await PersistAsync(null);
        }
        catch (OperationCanceledException)
        {
            // Expected on DisposeAsync.
        }
    }

    private void Fail(QueuedCommand queued, Exception ex)
    {
        // A mistyped dice expression is the person's typo, which the page tells them; not a fault of the server.
        _logger.Log(ex is FormatException ? LogLevel.Information : LogLevel.Error, ex,
            "Command {Command} failed in campaign runtime {CampaignId}", queued.Command.GetType().Name, CampaignId);
        queued.Completion.TrySetException(ex);
    }

    /// <summary>Applies a command to the table and marks the actors it touched; returns what it threw, or null.</summary>
    private Exception? Apply(IRuntimeCommand command)
    {
        Exception? failed = null;
        try
        {
            // An undoable change keeps the creature's state from just before and just after it (R5).
            if (command is IUndoableCommand undoable) ApplyUndoably(undoable);
            else command.Apply(this);

            // A complex hazard that was disarmed or destroyed leaves the order, and comes back when that is taken back (HAZARDS_DESIGN.md 3.3).
            Hazards.SyncInitiative();
        }
        catch (Exception ex)
        {
            failed = ex;
        }

        foreach (var actorId in command.AffectedActorIds)
        {
            _dirtyActorIds.Add(actorId);
        }

        return failed;
    }

    private bool HasUnsaved => _dirtyActorIds.Count > 0 || _retireOnPersist.Count > 0 || _pendingCampaignKeys.Count > 0 || _pendingEvents.Count > 0 || _encountersToPersist.Count > 0;

    /// <summary>Writes what the table changed (and <paramref name="command"/>'s line in the log). Each part is written on its own and forgotten only once it is
    /// stored, so one the store refuses does not hold the others back and goes with the next command. Returns the first failure, or null.</summary>
    private async Task<Exception?> PersistAsync(IRuntimeCommand? command)
    {
        Exception? failed = null;
        async Task TryWrite(Func<Task> write)
        {
            try
            {
                await write();
            }
            catch (Exception ex)
            {
                failed ??= ex;
            }
        }

        await TryWrite(PersistDirtyAsync);
        await TryWrite(PersistCampaignObjectsAsync);
        var (leftOrReturned, inheritedTurn, inheritor) = Hazards.TakeSyncNotes();
        var hazardNotes = leftOrReturned.Concat(await Hazards.FlushAsync()).ToList();
        if (command is not (null or ISilentCommand { IsSilent: true })) LogToSession(command);
        if (hazardNotes.Count > 0) LogToSession(new HazardNoteCommand(hazardNotes));
        // The creature who inherited the turn begins it as "Next turn" would have it: a turn event of its own, which a player sees like any other.
        if (inheritedTurn.Count > 0) LogToSession(new HazardNoteCommand(inheritedTurn, "TurnAdvance", inheritor));
        if (_pendingEvents.Count > 0) await TryWrite(AppendSessionEventsAsync);
        await TryWrite(PersistEncountersAsync);
        return failed;
    }

    /// <summary>
    /// Writes each touched actor back as a patch of the stored document: <see cref="ActorDocument.State"/>
    /// and <see cref="ActorDocument.UpdatedAt"/> only, with the live resources and attributes mirrored
    /// onto <see cref="ActorDocument.Sheet"/> so the Cast and Overview lists (which read the sheet)
    /// agree with the table. The runtime's cached copy of the document is never stored whole - that
    /// reverted every edit made to the sheet since the table started (F2).
    /// </summary>
    private async Task PersistDirtyAsync()
    {
        if (_actorRepository == null)
        {
            _retireOnPersist.Clear();
            _dirtyActorIds.Clear();
            _pendingSheetWrites.Clear();
            _pendingSheetKeys.Clear();
            return;
        }

        foreach (var retiring in _retireOnPersist.ToList())
        {
            var at = DateTime.UtcNow;
            await _actorRepository.UpdateAsync(retiring, doc =>
            {
                doc.Retired = true;
                doc.RetiredAt ??= at;
            });
            _retireOnPersist.Remove(retiring);
        }

        if (_dirtyActorIds.Count == 0)
        {
            return;
        }

        // An actor that cannot be written stays dirty, with its pending sheet keys, and does not keep the others from being written.
        Exception? failed = null;
        foreach (var actorId in _dirtyActorIds.ToList())
        {
            try
            {
                await PersistActorAsync(actorId);
                _dirtyActorIds.Remove(actorId);
                _pendingSheetWrites.Remove(actorId);
                _pendingSheetKeys.Remove(actorId);
            }
            catch (Exception ex)
            {
                failed ??= ex;
            }
        }

        if (failed != null) global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    private async Task PersistActorAsync(string actorId)
    {
        if (_actorRepository == null || !_actorEntities.TryGetValue(actorId, out var entity) || !_actorDocs.TryGetValue(actorId, out var cached))
        {
            return;
        }

        var state = _componentRegistry.Snapshot(EntityComponentSync.SnapshotAll(entity, _componentRegistry.RegisteredComponents));
        var sheetEdit = _pendingSheetWrites.TryGetValue(actorId, out var editedByDm) ? (IsDm: editedByDm, Source: cached) : default;
        var sheetKeys = _pendingSheetKeys.TryGetValue(actorId, out var keys) ? keys.ToList() : new List<string>();
        var sheetNow = cached.Sheet;
        var now = DateTime.UtcNow;

        var stored = await _actorRepository.UpdateAsync(actorId, doc =>
        {
            if (sheetEdit.Source != null)
            {
                // The table's copy already holds the player's history merged with the stored one (ReplaceActor).
                ActorFieldCopy.CopyEditableFields(doc, sheetEdit.Source, sheetEdit.IsDm, merged: true);
            }

            foreach (var key in sheetKeys)
            {
                if (sheetNow.TryGetValue(key, out var value)) doc.Sheet[key] = value;
                else doc.Sheet.Remove(key);
            }

            doc.State = state;
            doc.UpdatedAt = now;
            var valuedBefore = ValuedConditionValues(doc.Sheet);
            ActorSheetSync.ApplyStateToSheet(doc, null, _componentRegistry);
            // A valued condition's value moved at the table (Exhaustion ended): what it granted the sheet's Number fields (speed -10, remembered
            // in granted__speed) is taken off or put on now, not left until the sheet page is next saved.
            if (ValuedConditionValues(doc.Sheet) != valuedBefore) SettleGranted(doc.Sheet);
        });

        if (stored != null)
        {
            _actorDocs[actorId] = stored;
        }
    }

    private async Task PersistCampaignObjectsAsync()
    {
        if (_pendingCampaignKeys.Count == 0) return;
        if (CampaignObjectsStore != null) await CampaignObjectsStore.WriteKeysAsync(CampaignId, Codex.Rules.CampaignObjects.Copy(_campaignObjects), _pendingCampaignKeys.ToList());
        _pendingCampaignKeys.Clear();
    }

    private static readonly HashSet<string> TableOwnedConditionKeys = new(StringComparer.Ordinal)
    {
        Codex.Rules.SheetModel.WaivedConditionsKey, Codex.Rules.SheetModel.ConditionReasonsKey, Codex.Rules.SheetModel.ConditionsKey
    };

    /// <summary>Applies a sheet save made while the table is live (see <c>ReplaceActorCommand</c>):
    /// the page's edits are merged onto the runtime's current copy - a field the editor did not change
    /// keeps its live value, so a stale sheet never reverts table damage - and the entity is
    /// re-hydrated from the result.</summary>
    internal void ReplaceActor(ActorDocument edited, IReadOnlyDictionary<string, object>? baselineSheet, CampaignAccess access, SystemDefinition? system)
    {
        if (!_actorDocs.TryGetValue(edited.Id, out var cached) || !_actorEntities.TryGetValue(edited.Id, out var entity))
        {
            throw new KeyNotFoundException($"Actor {edited.Id} is not part of this table.");
        }

        if (cached.CampaignId != access.CampaignId || (!access.IsDm && cached.OwnerUserId != access.UserId))
        {
            throw new UnauthorizedAccessException("Only the GM or the owning player can edit this sheet.");
        }

        // The table's own view of the character right now: cached document, live state, mirrored sheet.
        var liveState = _componentRegistry.Snapshot(EntityComponentSync.SnapshotAll(entity, _componentRegistry.RegisteredComponents));
        var live = new ActorDocument { Sheet = new Dictionary<string, object>(cached.Sheet), State = liveState };
        ActorSheetSync.ApplyStateToSheet(live, system, _componentRegistry);

        var merged = new Dictionary<string, object>();
        foreach (var (key, value) in edited.Sheet)
        {
            var carriedAlong = baselineSheet != null && baselineSheet.TryGetValue(key, out var was) && YamlValues.SameValue(was, value);
            // A condition key the table has since cleared (a waive lifted or undone, a condition removed) stays cleared when the editor only carried it along:
            // falling back to the page's copy would bring the old waive or reason back without a word in the log.
            if (carriedAlong && TableOwnedConditionKeys.Contains(key) && !live.Sheet.ContainsKey(key)) continue;
            merged[key] = !live.Sheet.TryGetValue(key, out var current) ? value
                : carriedAlong ? current
                : baselineSheet != null && !YamlValues.SameValue(baselineSheet.GetValueOrDefault(key), current) && SheetLists.Merges(system, edited.Sheet, key) ? SheetLists.Merge(baselineSheet.GetValueOrDefault(key), value, current)
                : value;
        }

        if (baselineSheet != null)
        {
            // Keys the editor never saw (a pool the table created since it opened) are not its to drop.
            foreach (var (key, value) in live.Sheet)
            {
                if (!merged.ContainsKey(key) && !baselineSheet.ContainsKey(key))
                {
                    merged[key] = value;
                }
            }

            // Hit points, pools and slots move at the table too: the editor's change is added to the live value, not put over it.
            SheetCounters.MergeByDelta(merged, edited.Sheet, baselineSheet, live.Sheet, system);
        }

        ActorFieldCopy.CopyEditableFields(cached, edited, access.IsDm);
        cached.Sheet = merged;
        IndexLinks(edited.Id, merged);
        cached.State = liveState;
        ActorSheetSync.ApplySheetToState(cached, system, _componentRegistry);

        foreach (var component in _componentRegistry.Hydrate(cached.State))
        {
            EntityComponentSync.SetBoxed(entity, component);
        }

        _pendingSheetWrites[edited.Id] = access.IsDm;
        _dirtyActorIds.Add(edited.Id);
    }

    /// <summary>The command log is the session log (3.2): every applied command's description
    /// becomes a <see cref="SessionEvent"/>, giving the recap raw material and an audit trail for
    /// free rather than a bolted-on separate logging path a DM console could forget to call.
    /// The row joins the live session at once and the stored one with <see cref="AppendSessionEventsAsync"/>.</summary>
    private void LogToSession(IRuntimeCommand command)
    {
        if (_sessionRepository == null || _activeSession == null)
        {
            _pendingRolls.Clear();
            _changedRolls.Clear();
            _pendingNotes.Clear();
            _pendingNoteChanges.Clear();
            _pendingEncounterIds.Clear();
            return;
        }

        SessionEvent logged;
        try
        {
            logged = command.Describe(this);
        }
        catch (Exception ex)
        {
            // The table is changed already: failing the command for its line would have it done twice.
            _logger.LogError(ex, "Command {Command} could not say what it did for the log", command.GetType().Name);
            return;
        }

        // The extra lines are worked out before anything is added, and a command that cannot say them loses only them: the command has already changed the table,
        // so its own line is still written, once, with the rest of the pending rows.
        IReadOnlyList<SessionEvent> followUps = Array.Empty<SessionEvent>();
        if (command is IFollowedByEvents more)
        {
            try
            {
                followUps = more.EventsAfter(this);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "A command's follow-up log lines could not be written");
            }
        }

        Stories.Logged(logged);
        _activeSession.Events.Add(logged);
        _pendingEvents.Add(logged);
        foreach (var after in followUps)
        {
            Stories.Logged(after);
            _activeSession.Events.Add(after);
            _pendingEvents.Add(after);
        }
    }

    private async Task AppendSessionEventsAsync()
    {
        // Append-only: the stored session gets these rows added to whatever it holds now, so a
        // recap or title the DM saved from the session page in the meantime survives (F3).
        var events = _pendingEvents.ToArray();
        var rolls = _pendingRolls.ToArray();
        var changedRolls = _changedRolls.ToArray();
        var notes = _pendingNotes.ToArray();
        var noteChanges = _pendingNoteChanges.ToArray();
        var encounterIds = _pendingEncounterIds.ToArray();
        await _sessionRepository!.UpdateAsync(_activeSession!.Id, stored =>
        {
            stored.Events.AddRange(events);
            stored.RollLog.AddRange(rolls);
            foreach (var changed in changedRolls)
            {
                if (stored.RollLog.FindIndex(r => r.Id == changed.Id) is >= 0 and var at) stored.RollLog[at] = changed;
            }

            stored.Notes.AddRange(notes);
            foreach (var (id, changed) in noteChanges)
            {
                var index = stored.Notes.FindIndex(n => n.Id == id);
                if (index < 0) continue;
                if (changed == null) stored.Notes.RemoveAt(index);
                else stored.Notes[index] = changed;
            }

            stored.EncounterIds.AddRange(encounterIds.Where(id => !stored.EncounterIds.Contains(id)));
        });

        _pendingEvents.Clear();
        _pendingRolls.Clear();
        _changedRolls.Clear();
        _pendingNotes.Clear();
        _pendingNoteChanges.Clear();
        _pendingEncounterIds.Clear();
    }

    private void PublishSnapshot()
    {
        PublishLinkedCopies();
        EncounterSnapshot? encounter = null;
        if (_activeEncounter is { } live)
        {
            encounter = new EncounterSnapshot(
                live.Id,
                live.Round,
                live.TurnIndex,
                live.Participants.Select(p => new ParticipantSnapshot(p.ActorId, p.InitiativeRoll, p.TieBreak, p.State, p.HasActed, p.TurnStartedAt)).ToArray(),
                live.LocationId,
                live.PreparedEncounterId,
                live.TakenOut.ToArray());
        }

        var actors = new Dictionary<string, ActorStateSnapshot>(_actorEntities.Count);
        var slotTracks = System?.SheetKinds.SelectMany(k => k.Tracks).Where(t => t.Holds != null || t.Display == "slots").Select(t => t.Key).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();
        foreach (var (actorId, entity) in _actorEntities)
        {
            IReadOnlyDictionary<string, int>? pools = entity.Has<ResourcePoolComponent>()
                ? new Dictionary<string, int>(entity.Get<ResourcePoolComponent>().Pools)
                : null;
            IReadOnlyList<EffectSnapshot> effects = entity.Has<ActiveEffectsComponent>()
                ? entity.Get<ActiveEffectsComponent>().Effects.Select(e => new EffectSnapshot(e.EffectId, e.SourceId, e.RoundsRemaining, e.Expiry, e.HeldBy, e.Reason, e.EndsAt, e.Damage, e.Escape, TableRules.ChecksToEnd(this, actorId, e.EffectId, e.Damage))).ToArray()
                : Array.Empty<EffectSnapshot>();
            IReadOnlyList<string>? sheetConditions = _actorDocs.TryGetValue(actorId, out var doc)
                ? SheetRuleEngine.RawList(doc.Sheet, SheetModel.ConditionsKey).ToArray()
                : null;
            // The sheet's waives and hand-set reasons, as the table has them (a copy: the page reads it long after the loop has moved on).
            var waived = doc == null ? null : new Dictionary<string, string>(Codex.Rules.SheetConditions.Waived(doc.Sheet), StringComparer.OrdinalIgnoreCase);
            var reasons = doc == null ? null : new Dictionary<string, string>(Codex.Rules.SheetConditions.Reasons(doc.Sheet), StringComparer.OrdinalIgnoreCase);
            actors[actorId] = new ActorStateSnapshot(pools, effects, UndoableKind(actorId, entity), TableRules.IsDead(this, entity), TableRules.IsDown(this, entity), sheetConditions,
                OffersOf(actorId, entity), waived, reasons, doc != null && System?.SheetRules?.Inventory is { } inventory ? SheetRuleEngine.RawList(doc.Sheet, inventory.Key).ToArray() : null)
            {
                SlotTracks = doc != null && slotTracks.Count > 0
                    ? slotTracks.ToDictionary(k => k, k => CopyOfSlots(doc.Sheet.GetValueOrDefault(k)), StringComparer.Ordinal) : null,
                ScriptLines = _scriptLines.TryGetValue(actorId, out var lines) ? lines.ToArray() : Array.Empty<EventMessage>()
            };
        }

        _snapshot = new RuntimeSnapshot(
            encounter,
            _activeSession?.RollLog.ToArray() ?? Array.Empty<RollLogEntry>(),
            _activeSession?.Notes.ToArray() ?? Array.Empty<SessionNote>(),
            actors,
            _rosterVersion,
            Codex.Rules.CampaignObjects.Copy(_campaignObjects),
            Hazards.Live(),
            Hazards.Undoable(),
            Challenges.Request(),
            Challenges.Outcome(),
            Stories.Now(),
            Stories.Told());
    }

    /// <summary>Write-through for the initiative tracker (3.5), mirroring
    /// <see cref="AppendSessionEventsAsync"/>'s cheap-command-rate reasoning - only actually hits
    /// Raven when a command marked the encounter dirty, so a pure-ECS command (damage, healing)
    /// doesn't pay for a save nothing changed.</summary>
    private async Task PersistEncountersAsync()
    {
        foreach (var encounter in _encountersToPersist.ToList())
        {
            if (_encounterRepository != null) await _encounterRepository.SaveAsync(encounter);
            _encountersToPersist.Remove(encounter);
        }
    }

    /// <summary>How long ending the table waits for commands already queued before it gives up on them.</summary>
    internal static TimeSpan DrainTimeout { get; set; } = TimeSpan.FromSeconds(10);

    private int _disposed;

    /// <summary>Stops taking commands and lets the loop finish those already queued: each has a caller awaiting it (a sheet
    /// save's spinner, a roll) that must get an answer, and cancelling the loop left them waiting forever (R6). A loop still
    /// busy after <see cref="DrainTimeout"/> is cancelled, and what is left fails as "no longer accepting commands".</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _commands.Writer.TryComplete();
        if (await Task.WhenAny(_loop, Task.Delay(DrainTimeout)) != _loop)
        {
            _cts.Cancel();
        }

        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
            // Expected when the drain timed out.
        }

        while (_commands.Reader.TryRead(out var left))
        {
            left.Completion.TrySetException(new TableClosedException());
        }

        World.Dispose();
        _cts.Dispose();
    }

    private sealed record QueuedCommand(IRuntimeCommand Command, TaskCompletionSource Completion);
}
