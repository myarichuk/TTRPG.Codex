using System.Collections.Concurrent;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Microsoft.Extensions.Logging;

namespace Codex.Runtime;

/// <summary>
/// Starts, caches, and evicts one <see cref="CampaignRuntime"/> per live campaign (3.1). A DI
/// singleton - the cache of runtimes needs to outlive any single Blazor circuit, since two players
/// and the DM in the same campaign must share one runtime, not one each.
/// </summary>
public sealed class CampaignRuntimeManager : IAsyncDisposable
{
    private readonly IActorRepository actorRepository;
    private readonly ISessionRepository sessionRepository;
    private readonly ICampaignRepository campaignRepository;
    private readonly IEncounterRepository encounterRepository;
    private readonly ComponentRegistry componentRegistry;
    private readonly PluginLoader pluginLoader;
    private readonly ILoggerFactory loggerFactory;
    private readonly ICampaignObjectsRepository? campaignObjects;
    private readonly IRegionRepository? places;
    private readonly ConcurrentDictionary<string, CampaignRuntime> _runtimes = new();

    /// <param name="lifecycle">When given, a campaign's runtime is stopped just before the campaign is
    /// deleted, so the table can't write actors and sessions back into a campaign that no longer exists.</param>
    public CampaignRuntimeManager(
        IActorRepository actorRepository,
        ISessionRepository sessionRepository,
        ICampaignRepository campaignRepository,
        IEncounterRepository encounterRepository,
        ComponentRegistry componentRegistry,
        PluginLoader pluginLoader,
        ILoggerFactory loggerFactory,
        CampaignLifecycleHooks? lifecycle = null,
        ICampaignObjectsRepository? campaignObjects = null,
        IRegionRepository? places = null)
    {
        this.places = places;
        this.campaignObjects = campaignObjects;
        this.actorRepository = actorRepository;
        this.sessionRepository = sessionRepository;
        this.campaignRepository = campaignRepository;
        this.encounterRepository = encounterRepository;
        this.componentRegistry = componentRegistry;
        this.pluginLoader = pluginLoader;
        this.loggerFactory = loggerFactory;
        lifecycle?.OnDeleting(EvictAsync);
    }

    /// <summary>
    /// Fires with the campaign id when a table starts or stops, so a player's already-open table
    /// page can attach to the runtime without a reload (the gap the Phase 3 test worked around).
    /// </summary>
    public event Action<string>? RuntimeChanged { add => _runtimeChanged.Add(value); remove => _runtimeChanged.Remove(value); }

    private readonly Codex.Localization.ReaderEvent<Action<string>> _runtimeChanged = new();

    /// <summary>Loads the campaign's library for the rules a table runs (packs and homebrew), set by the host. The table reads
    /// it when it starts, and again when the campaign's homebrew changes (<see cref="RefreshEntriesAsync"/>). None: the table knows no entries.</summary>
    public Func<CampaignDocument, CampaignAccess, SystemDefinition, Task<Codex.Rules.IEntryResolver>>? EntryResolvers { get; set; }

    /// <summary>The system as the campaign reads it: the catalog's definition with the campaign's own conditions merged in (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.7), set by the host
    /// because Runtime cannot reach the homebrew merge. It is given the base definition to merge onto (the plugin's, as the table started with it; null: the catalog's current one).
    /// A table reads it when it starts, and again when the campaign's conditions change (<see cref="ApplyCampaignConditionsAsync(CampaignDocument)"/>), always on its own base.
    /// None, or null back: the plugin's own definition.</summary>
    public Func<CampaignDocument, SystemDefinition?, Task<SystemDefinition?>>? CampaignDefinitions { get; set; }

    public CampaignRuntime? TryGet(string campaignId) => _runtimes.GetValueOrDefault(campaignId);

    /// <summary>How many tables have a session running.</summary>
    public int LiveTables => _runtimes.Values.Count(r => r.ActiveSession != null);

    /// <summary>Fires with the campaign id and its switched-off rules (<c>CampaignDocument.RulesOff</c>) after the GM changed them, so a page that already loaded the campaign's
    /// rules (a sheet, the table console, the items page) takes the new set instead of working out the old rules until it is reloaded.</summary>
    public event Action<string, IReadOnlyCollection<string>>? RulesChanged { add => _rulesChanged.Add(value); remove => _rulesChanged.Remove(value); }

    private readonly Codex.Localization.ReaderEvent<Action<string, IReadOnlyCollection<string>>> _rulesChanged = new();

    /// <summary>How many pages and components listen to <see cref="RulesChanged"/>, for the diagnostics that check a closed page let go.</summary>
    public int RulesListeners => _rulesChanged.Count;

    /// <summary>Tells the running table, and every open page, that the campaign's switched-off rules changed. The table's rules were loaded when it started, so its resolver is
    /// built again from <paramref name="campaign"/> (the stored one, with the new set); a table started with no library has none to rebuild. Done before the actors are settled, so
    /// what the table works out while they are is the new rules. The runtime reads its resolver afresh for each engine it builds, so work already under way finishes on the old one.</summary>
    public async Task ApplyRulesOffAsync(CampaignDocument campaign, CampaignAccess access)
    {
        // Under the start gate, so a homebrew refresh that read the campaign before the change cannot end after this and put the old rules back.
        var gate = GateFor(campaign.Id);
        await gate.WaitAsync();
        try
        {
            if (TryGet(campaign.Id) is { System: { } system } runtime && runtime.Resolver is not NullEntryResolver && EntryResolvers != null)
            {
                runtime.Resolver = await EntryResolvers(campaign, access, system);
            }
        }
        finally
        {
            gate.Release();
        }

        _rulesChanged.Raise(handler => handler(campaign.Id, campaign.RulesOff.ToList()));
    }

    // Campaigns with a refresh that has not read the library yet: a change that comes meanwhile is read by it.
    private readonly ConcurrentDictionary<string, byte> _refreshing = new();

    /// <summary>The campaign's homebrew changed: the running table, if any, reads the library again, so an ability's corrected script (or a new counter) works from the next command on
    /// and not from the next table. Through a <see cref="UseEntriesCommand"/> on the table's loop: not undoable, and nothing is logged. A proposal that saves twenty entries asks twenty
    /// times and is read once or twice. A failure is logged and the table keeps the library it has.</summary>
    public async Task RefreshEntriesAsync(string campaignId)
    {
        if (EntryResolvers == null || TryGet(campaignId) == null || !_refreshing.TryAdd(campaignId, 0)) return;
        var waiting = true;
        try
        {
            var gate = GateFor(campaignId);
            await gate.WaitAsync();
            try
            {
                _refreshing.TryRemove(campaignId, out _);
                waiting = false;
                if (TryGet(campaignId) is not { System: { } system } runtime || runtime.Resolver is NullEntryResolver) return;
                if (await campaignRepository.GetAsync(campaignId) is not { } campaign) return;
                var entries = await EntryResolvers(campaign, new CampaignAccess(campaign.Id, campaign.OwnerId, CampaignRole.DM), system);
                await runtime.EnqueueAsync(new UseEntriesCommand(entries));
            }
            finally
            {
                gate.Release();
            }
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger<CampaignRuntimeManager>().LogError(ex, "Campaign {CampaignId}: the table could not take the changed homebrew", campaignId);
        }
        finally
        {
            if (waiting) _refreshing.TryRemove(campaignId, out _);
        }
    }

    /// <summary>The campaign's own conditions changed (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.7): the running table, if any, takes the campaign's conditions as <see cref="CampaignDefinitions"/>
    /// merges them onto the base definition the table started with (never the catalog's current one: a table does not change system version mid-session), through a
    /// <see cref="UseDefinitionCommand"/> on its own loop (no command sees half of the change; it is not undoable and logs nothing). The resolver is not rebuilt: the merge changes
    /// no entry it loads. Then <see cref="RulesChanged"/> is raised, with a table or without one, and also if the apply failed, so every open page takes the new definition. Done under
    /// the campaign's start gate, so two changes land in the order they were read and a start in flight is waited for. Without a <see cref="CampaignDefinitions"/> delegate the table
    /// keeps its definition.</summary>
    public async Task ApplyCampaignConditionsAsync(CampaignDocument campaign)
    {
        try
        {
            var gate = GateFor(campaign.Id);
            await gate.WaitAsync();
            try
            {
                if (TryGet(campaign.Id) is { } runtime && CampaignDefinitions != null && await CampaignDefinitions(campaign, runtime.BaseSystem) is { } definition)
                {
                    await runtime.EnqueueAsync(new UseDefinitionCommand(definition));
                }
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            _rulesChanged.Raise(handler => handler(campaign.Id, campaign.RulesOff.ToList()));
        }
    }

    /// <summary>As <see cref="ApplyCampaignConditionsAsync(CampaignDocument)"/>, for a caller that has the id only; a campaign that no longer exists changes nothing.</summary>
    public async Task ApplyCampaignConditionsAsync(string campaignId)
    {
        if (await campaignRepository.GetAsync(campaignId) is { } campaign) await ApplyCampaignConditionsAsync(campaign);
    }

    /// <summary>Starts a campaign's runtime if it isn't already running, hydrating it from every
    /// actor the DM can see (the runtime is server-authoritative and must never be visibility-
    /// filtered the way a player's own queries are). Only the DM can start a campaign - there is no
    /// concept of a player unilaterally spinning up table state.</summary>
    /// <param name="sessionId">The session to run: a planned one the DM picked, or a completed one to
    /// reopen. Null runs the campaign's current session if it is live or planned, else a new one.</param>
    public async Task<CampaignRuntime> GetOrStartAsync(CampaignDocument campaign, CampaignAccess dmAccess, string? sessionId = null)
    {
        if (TryGetRunning(campaign.Id, sessionId) is { } running)
        {
            return running;
        }

        if (!dmAccess.IsDm)
        {
            throw new InvalidOperationException("Only the campaign's GM can start its runtime.");
        }

        // A table runs the system's rules; with the system gone there are none to run, and the campaign is read-only.
        if (dmAccess.SystemMissing)
        {
            throw new Codex.Localization.LocalizedException("Campaign.SystemMissing", campaign.SystemId);
        }

        // One start (or end) per campaign at a time (R6): two "Start table" clicks used to both open a session and both
        // patch the campaign before one of them lost the race to publish its runtime.
        var gate = GateFor(campaign.Id);
        await gate.WaitAsync();
        try
        {
            if (TryGetRunning(campaign.Id, sessionId) is { } started)
            {
                return started;
            }

            var session = await OpenSessionAsync(campaign, sessionId);
            var encounter = await FindOpenEncounterAsync(session);
            var plugin = pluginLoader.GetPlugin(campaign.SystemId);
            session = await StampSessionAsync(session, campaign.SystemId);
            // The campaign's own conditions are in the rules the table starts with.
            var definition = (CampaignDefinitions != null ? await CampaignDefinitions(campaign, plugin?.Definition) : null) ?? plugin?.Definition;

            var runtime = new CampaignRuntime(
                campaign.Id,
                actorRepository,
                componentRegistry,
                loggerFactory.CreateLogger<CampaignRuntime>(),
                sessionRepository,
                session,
                encounterRepository,
                plugin?.GetDiceRoller(),
                definition,
                encounter);
            runtime.BaseSystem = plugin?.Definition;
            // Every roll says which of the session's systems it was made under; a session reopened after the rules changed
            // has two, and its rolls are told apart.
            if (session.SystemStamps.Count > 0 && session.SystemStamps[^1].SystemId == campaign.SystemId) runtime.SystemStampIndex = session.SystemStamps.Count - 1;

            // Built whole before anyone can see it (R6): published first, a command could walk the actors while they were
            // still being added, and a failed hydrate left a half-built table cached that nothing announced.
            try
            {
                if (plugin != null)
                {
                    pluginLoader.InitializePlugins(new[] { plugin }, runtime.World);
                }

                // A table reads the campaign's library when its system has features to work out: a sheet kind's, or sheetRules'
                // (counters of uses). Without it a system's counters would wait for each sheet to be opened and saved.
                if (EntryResolvers != null && definition != null && (definition.SheetKinds.Count > 0 || definition.SheetRules is { Features.Count: > 0 }))
                {
                    runtime.Resolver = await EntryResolvers(campaign, dmAccess, definition);
                }

                runtime.Places = places;
                runtime.Hydrate((await actorRepository.GetVisibleForCampaignAsync(dmAccess)).Where(a => !a.Retired));
                if (campaignObjects != null)
                {
                    runtime.CampaignObjectsStore = campaignObjects;
                    runtime.HydrateCampaignObjects((await campaignObjects.GetDocumentAsync(campaign.Id))?.State);
                }
            }
            catch
            {
                await runtime.DisposeAsync();
                throw;
            }

            _runtimes[campaign.Id] = runtime;
            _runtimeChanged.Raise(handler => handler(campaign.Id));
            return runtime;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The GM changing the campaign's clocks and tables (overhaul step 7): through the table when it is live, so the
    /// change is the table's and in its log, else straight to the stored objects. <paramref name="edit"/> returns false to change
    /// nothing, and may run more than once on the stored path (once per write that lost a race). Returns whether it changed
    /// anything; false for anyone but the GM.</summary>
    public async Task<bool> TryChangeCampaignObjectsAsync(CampaignAccess access, Func<Dictionary<string, object>, bool> edit, EventMessage said)
    {
        if (!access.IsDm || access.SystemMissing) return false;
        if (TryGet(access.CampaignId) is { } runtime)
        {
            var command = new EditCampaignObjectsCommand(edit, said);
            await runtime.EnqueueAsync(command);
            return command.Changed;
        }

        if (campaignObjects == null) return false;
        var changed = false;
        var saved = await campaignObjects.TryChangeAsync(access, state => changed = edit(state));
        return saved != null && changed;
    }

    /// <summary>Raises an event that is the campaign's (a clock ticked, or a declared event with no actor): at the table when it
    /// is live, else on the stored objects alone (what it asks of actors waits for a table). Returns why it could not, or null.
    /// GM only.</summary>
    public async Task<string?> RaiseCampaignEventAsync(CampaignAccess access, SystemDefinition system, string type, IReadOnlyDictionary<string, object?> fields)
    {
        if (!access.IsDm || access.SystemMissing) return "Only the GM changes the campaign's objects.";
        if (TryGet(access.CampaignId) is { } runtime)
        {
            var command = new CampaignEventCommand(type, fields);
            await runtime.EnqueueAsync(command);
            return command.Failed;
        }

        if (campaignObjects == null) return "The campaign's objects are not stored here.";
        string? failed = null;
        await campaignObjects.TryChangeAsync(access, state =>
        {
            try
            {
                var raised = Codex.Rules.SheetEvents.Raise(system, Codex.Rules.NullEntryResolver.Instance, new Dictionary<string, object>(),
                    new Codex.Rules.SheetEvent(type, fields), null, state);
                return raised.Campaign is { Changed.Count: > 0 };
            }
            catch (Exception ex) when (ex is Codex.Rules.SheetEventException or Codex.Rules.FormulaException)
            {
                failed = ex.Message;
                return false;
            }
        });
        return failed;
    }

    private CampaignRuntime? TryGetRunning(string campaignId, string? sessionId)
    {
        if (!_runtimes.TryGetValue(campaignId, out var existing))
        {
            return null;
        }

        if (sessionId != null && existing.ActiveSession?.Id != sessionId)
        {
            throw new InvalidOperationException("The table is already running another session. End it first.");
        }

        return existing;
    }

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    private SemaphoreSlim GateFor(string campaignId) => _gates.GetOrAdd(campaignId, _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Saves a character sheet. While the campaign's table is live and has hydrated the actor, the
    /// save goes through the runtime (<see cref="ReplaceActorCommand"/>) so it is merged with the
    /// table's current state instead of overwriting it; otherwise it is an ordinary guarded save.
    /// Returns false when <paramref name="access"/> may not edit the actor.
    /// </summary>
    /// <param name="baselineSheet">The sheet as the editor loaded it, so fields it did not change keep their live value.</param>
    public async Task<bool> TrySaveActorAsync(ActorDocument edited, IReadOnlyDictionary<string, object>? baselineSheet, CampaignAccess access, SystemDefinition? system)
    {
        // The repository refuses this access too (NowAsync); the live-table path below reads the role itself, so it checks here.
        if (access.SystemMissing) return false;

        var runtime = TryGet(access.CampaignId);
        if (runtime == null || !runtime.HasActor(edited.Id))
        {
            return await actorRepository.TrySaveAsync(edited, access);
        }

        // The table writes what it is given without asking the store, so the role is read here, as every repository write
        // reads it (F13): a co-DM demoted with the sheet open saves as a player, someone removed saves nothing.
        var campaign = await campaignRepository.GetAsync(access.CampaignId);
        if (campaign == null || CampaignAccessResolver.RoleOf(campaign, access.UserId) is not { } role)
        {
            return false;
        }

        access = role == access.Role ? access : new CampaignAccess(access.CampaignId, access.UserId, role, access.SystemMissing);
        // The table plays the definition it started with (overhaul step 10): a system reloaded since is not the one its rules
        // run, so the save is merged under the table's, in the reader's language as the page sent it.
        if (runtime.System != null) system = runtime.System.Localize(System.Globalization.CultureInfo.CurrentUICulture.Name);
        try
        {
            await runtime.EnqueueAsync(new ReplaceActorCommand(edited, baselineSheet, access, system));
            return true;
        }
        catch (TableNotSavedException)
        {
            // The table has the edits and writes them with its next change. Said as a failed save they would be saved again, and what is merged by its
            // difference (hit points, pools) counted twice.
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (KeyNotFoundException)
        {
            // The actor was deleted while this save was queued. Not a fall-back to the repository:
            // with nothing stored, that save would create the actor again.
            return false;
        }
        catch (InvalidOperationException) when (TryGet(access.CampaignId) != runtime)
        {
            // The table ended while this save was queued: nothing live left to merge with.
            return await actorRepository.TrySaveAsync(edited, access);
        }
    }

    /// <summary>
    /// Saves a new actor and, while the campaign's table is live, hydrates it into the runtime at
    /// once - wherever it was created from (the cast, the bestiary, the library, the AI), so it can
    /// be put in initiative and take damage straight away (F10). Returns false when
    /// <paramref name="access"/> may not create it.
    /// </summary>
    public async Task<bool> TryCreateActorAsync(ActorDocument actor, CampaignAccess access)
    {
        if (!await actorRepository.TrySaveAsync(actor, access))
        {
            return false;
        }

        if (TryGet(access.CampaignId) is { } runtime)
        {
            try
            {
                await runtime.EnqueueAsync(new HydrateActorCommand(actor));
            }
            catch (Exception ex) when (ex is InvalidOperationException or TableNotSavedException)
            {
                // The table ended in between; the actor is saved and will be hydrated next start. Or it has the actor and could not write its log.
            }
        }

        return true;
    }

    /// <summary>Deletes an actor and takes it off the live table (its entity and its place in the
    /// initiative order). Returns false when <paramref name="access"/> may not delete it.</summary>
    public async Task<bool> TryDeleteActorAsync(string actorId, CampaignAccess access)
    {
        if (!await actorRepository.TryDeleteAsync(actorId, access))
        {
            return false;
        }

        if (TryGet(access.CampaignId) is { } runtime && runtime.HasActor(actorId))
        {
            try
            {
                await runtime.EnqueueAsync(new RemoveActorCommand(actorId));
            }
            catch (Exception ex) when (ex is InvalidOperationException or TableNotSavedException)
            {
                // The table ended in between; nothing live is left to detach from. Or it is detached and the table could not write its log.
            }
        }

        return true;
    }

    /// <summary>Takes an actor out of play (D17) and off the live table. Its document stays, so everything that mentions it
    /// still names it. Returns false when <paramref name="access"/> may not retire it.</summary>
    public async Task<bool> TryRetireActorAsync(string actorId, CampaignAccess access)
    {
        if (await actorRepository.TryRetireAsync(actorId, access) == null)
        {
            return false;
        }

        await DetachAsync(access.CampaignId, actorId);
        return true;
    }

    /// <summary>Brings a retired actor back, onto the live table too when one is running. The DM only.</summary>
    public async Task<bool> TryRestoreActorAsync(string actorId, CampaignAccess access)
    {
        if (await actorRepository.TryRestoreAsync(actorId, access) is not { } restored)
        {
            return false;
        }

        await SendIfLiveAsync(access.CampaignId, new HydrateActorCommand(restored));
        return true;
    }

    /// <summary>Changes who among the players may see an actor (R1). While the table is live, every open table page learns
    /// of it at once and reloads who it may see. The DM only.</summary>
    public async Task<bool> TrySetVisibilityAsync(string actorId, ActorVisibility visibility, CampaignAccess access)
    {
        if (await actorRepository.TrySetVisibilityAsync(actorId, visibility, access) is not { } stored)
        {
            return false;
        }

        if (TryGet(access.CampaignId) is { } runtime && runtime.HasActor(actorId))
        {
            await SendIfLiveAsync(access.CampaignId, new RefreshActorCommand(stored, visibility));
        }

        return true;
    }

    /// <summary>Hands items or coins over (<see cref="IActorRepository.TryMoveItemAsync"/>). While the table is live it takes the changed sheets at once, and its log says who got what.</summary>
    public async Task<ItemMoveResult> MoveItemAsync(ItemMove move, Codex.Plugin.Abstractions.InventoryRules rules, CampaignAccess access, Action<ActorDocument>? settle = null)
    {
        var result = await actorRepository.TryMoveItemAsync(move, rules, access, settle);
        if (result != ItemMoveResult.Moved || TryGet(access.CampaignId) == null) return result;
        var changed = await actorRepository.GetForRulesAsync(access, new[] { move.FromActorId, move.ToActorId }.OfType<string>().Where(id => id != ItemMove.Stash));
        await SendIfLiveAsync(access.CampaignId, new ItemHandedCommand(move, changed));
        return result;
    }

    /// <summary>The dice the campaign's system rolls with (R8): its plugin's roller, the standard one otherwise. A sheet rolling
    /// away from the table uses this too, so it rolls as the table would.</summary>
    public IDiceRoller DiceRollerFor(string systemId) => pluginLoader.GetPlugin(systemId)?.GetDiceRoller() ?? StandardDiceRoller.Instance;

    private async Task DetachAsync(string campaignId, string actorId)
    {
        if (TryGet(campaignId) is { } runtime && runtime.HasActor(actorId))
        {
            await SendIfLiveAsync(campaignId, new RemoveActorCommand(actorId));
        }
    }

    private async Task SendIfLiveAsync(string campaignId, IRuntimeCommand command)
    {
        if (TryGet(campaignId) is not { } runtime)
        {
            return;
        }

        try
        {
            await runtime.EnqueueAsync(command);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TableNotSavedException)
        {
            // The table ended in between; the stored actor is what the next start reads. Or the table took the change and could not write its log.
        }
    }

    /// <summary>
    /// The session the table runs (3.2 - the command log needs somewhere to append to before the
    /// first command arrives). An explicit <paramref name="sessionId"/> is opened as it is: a planned
    /// session starts, a completed one resumes. Otherwise the campaign's current session is resumed
    /// while it is live or planned; once it is completed, a new session begins rather than
    /// appending a second evening's events to the first (F4).
    /// </summary>
    private async Task<SessionDocument> OpenSessionAsync(CampaignDocument campaign, string? sessionId)
    {
        SessionDocument? session = null;
        if (sessionId != null)
        {
            session = await sessionRepository.GetAsync(sessionId);
            if (session == null || session.CampaignId != campaign.Id)
            {
                throw new InvalidOperationException("That session does not belong to this campaign.");
            }
        }
        else if (campaign.CurrentSessionId != null)
        {
            var current = await sessionRepository.GetAsync(campaign.CurrentSessionId);
            if (current is { Status: SessionStatus.Live } && LastActivity(current) is { } last && DateTime.UtcNow - last > StaleLiveSession
                && await FindOpenEncounterAsync(current) == null) // a fight left open is waiting for the same table, however long
            {
                // A table left idle (evicted with its session still Live) and only started again days
                // later is a new evening, not more of the old one: close the old one out.
                await sessionRepository.UpdateAsync(current.Id, stored =>
                {
                    if (stored.Status == SessionStatus.Live)
                    {
                        stored.Status = SessionStatus.Completed;
                    }
                });
                current = null;
            }

            session = current is { Status: not SessionStatus.Completed } ? current : null;
        }

        if (session == null)
        {
            session = new SessionDocument
            {
                Id = Guid.NewGuid().ToString(),
                CampaignId = campaign.Id,
                Title = $"Session - {DateTime.UtcNow:yyyy-MM-dd}",
                Status = SessionStatus.Live
            };
            await sessionRepository.SaveAsync(session);
        }
        else if (session.Status != SessionStatus.Live)
        {
            session = await sessionRepository.UpdateAsync(session.Id, stored => stored.Status = SessionStatus.Live) ?? session;
        }

        if (campaign.CurrentSessionId != session.Id)
        {
            // Patch just the pointer: the campaign we were handed was loaded when the DM's page
            // opened, and storing it whole would drop members who joined since (F8).
            var id = session.Id;
            await campaignRepository.UpdateAsync(campaign.Id, stored => stored.CurrentSessionId = id);
            campaign.CurrentSessionId = id;
        }

        return session;
    }

    /// <summary>Records on the session the system the table starts under, when it is not the one it last ran under (overhaul
    /// section 6, "Determinism"). The table keeps this system until it ends, whatever is reloaded meanwhile.</summary>
    private async Task<SessionDocument> StampSessionAsync(SessionDocument session, string systemId)
    {
        if (pluginLoader.GetFingerprint(systemId) is not { } fingerprint) return session;
        if (session.SystemStamps.LastOrDefault() is { } last && last.ChangesTo(systemId, fingerprint).Count == 0 && last.SystemId == systemId) return session;
        var stamp = SystemStamp.Of(systemId, fingerprint, DateTime.UtcNow);
        return await sessionRepository.UpdateAsync(session.Id, stored => stored.SystemStamps.Add(stamp)) ?? session;
    }

    /// <summary>How long a Live session may sit without anything logged before a plain start treats it as over.</summary>
    internal static readonly TimeSpan StaleLiveSession = TimeSpan.FromHours(12);

    /// <summary>When anything was last logged to the session; null when nothing ever was.</summary>
    private static DateTime? LastActivity(SessionDocument session) =>
        session.Events.Select(e => e.Timestamp)
            .Concat(session.RollLog.Select(r => r.Timestamp))
            .Concat(session.Notes.Select(n => n.Timestamp))
            .DefaultIfEmpty()
            .Max() is var last && last != default ? last : null;

    /// <summary>The session's last encounter, when it was never ended: the table picks it up where
    /// it left off instead of wiping the initiative order on every start (F9).</summary>
    private async Task<EncounterDocument?> FindOpenEncounterAsync(SessionDocument session)
    {
        for (var i = session.EncounterIds.Count - 1; i >= 0; i--)
        {
            var encounter = await encounterRepository.GetAsync(session.EncounterIds[i]);
            if (encounter == null)
            {
                continue;
            }

            return encounter.EndedAt == null ? encounter : null;
        }

        return null;
    }

    /// <summary>Stops and disposes a campaign's runtime, and closes out its live session. Called
    /// when the DM ends the table, just before a campaign is deleted, and by
    /// <see cref="EvictIdleAsync"/>.</summary>
    /// <summary>Ends the campaign's table. The session is marked complete unless a fight is still open: then it stays
    /// open, so the next start of the table picks the initiative order back up (D6). Returns whether it was completed.</summary>
    public Task<bool> EvictAsync(string campaignId) => EvictAsync(campaignId, completeSession: true);

    /// <param name="completeSession">False leaves the session Live, so the next start resumes it instead of
    /// opening a new one: what idle eviction wants, since a quiet table is not a finished evening.</param>
    private async Task<bool> EvictAsync(string campaignId, bool completeSession)
    {
        // Waits for a start under way, so a campaign deleted mid-start does not get its table published afterwards. Held until the old table has written its last
        // command and its session is closed: a start in between would read the store before that write, and run a session that is then completed under it.
        // Nothing in here takes the gate again: the loop being drained never does.
        var gate = GateFor(campaignId);
        await gate.WaitAsync();
        CampaignRuntime? runtime = null;
        try
        {
            if (!_runtimes.TryRemove(campaignId, out runtime))
            {
                return false;
            }

            await runtime.DisposeAsync();
            // A system DLL replaced while this table ran may now have nothing left using its old load context.
            Codex.Rules.Systems.FolderLoadContexts.Sweep();

            completeSession &= runtime.ActiveEncounter is not { EndedAt: null, Participants.Count: > 0 };
            var campaign = completeSession ? await campaignRepository.GetAsync(campaignId) : null;
            if (campaign?.CurrentSessionId is { } sessionId)
            {
                await sessionRepository.UpdateAsync(sessionId, stored =>
                {
                    if (stored.Status == SessionStatus.Live)
                    {
                        stored.Status = SessionStatus.Completed;
                    }
                });
            }

            return completeSession;
        }
        finally
        {
            gate.Release();
            // Also when the session could not be closed: the table is gone, and an open page would stay attached to it.
            if (runtime != null) _runtimeChanged.Raise(handler => handler(campaignId));
        }
    }

    /// <summary>Evicts every runtime that has taken no command for <paramref name="idleFor"/> and that no open page is
    /// watching, so a table nobody ended doesn't stay in memory forever. A table with pages open on it is in use however
    /// quiet (four players roleplaying for two hours send no commands) and is left alone (R6). The session stays Live: a
    /// long stretch of play without commands must not end the evening, and the next start resumes it. The manager owns no
    /// timer; a hosted service calls this. Returns the campaigns it stopped.</summary>
    public async Task<IReadOnlyList<string>> EvictIdleAsync(TimeSpan idleFor, DateTime utcNow)
    {
        var idle = _runtimes.Where(r => !r.Value.IsWatched && utcNow - r.Value.LastActivityUtc >= idleFor).Select(r => r.Key).ToList();
        foreach (var campaignId in idle)
        {
            await EvictAsync(campaignId, completeSession: false);
        }

        return idle;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var runtime in _runtimes.Values)
        {
            await runtime.DisposeAsync();
        }

        _runtimes.Clear();
    }
}
