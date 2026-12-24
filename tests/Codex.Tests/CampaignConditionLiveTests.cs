using Codex.Core;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// CC4 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.4 and 3.7): a running table takes a change to the campaign's own conditions (a <see cref="UseDefinitionCommand"/> on its own loop, told by
/// <see cref="CampaignConditionsService"/> when an entry changes), and a campaign condition that someone holds is neither renamed nor deleted, by the homebrew form's guard or the world builder's.
/// The real srd5e system; RavenDB underneath.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionLiveTests : IClassFixture<RavenDbFixture>, IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly ContentRegistry Registry = new();
    private static readonly Lazy<Task<PluginLoader>> SharedLoader = new(async () =>
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(Registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return loader;
    });

    private const string Chill = "Otherworldly chill";
    private const string Curse = "Fairy curse";

    private readonly RavenDbService _db;
    private readonly ComponentRegistry _components;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly RavenEncounterRepository _encounters;
    private PluginLoader _loader = null!;
    private RavenHomebrewRepository _homebrew = null!;
    private CampaignRepository _campaigns = null!;
    private CampaignConditionsService _service = null!;
    private CampaignRuntimeManager _manager = null!;

    public CampaignConditionLiveTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("CampLive_" + Guid.NewGuid());
        _components = new ComponentRegistry();
        _components.Register<ResourcePoolComponent>();
        _components.Register<ActiveEffectsComponent>();
        _actors = new ActorRepository(_db);
        _sessions = new RavenSessionRepository(_db);
        _encounters = new RavenEncounterRepository(_db);
    }

    public async Task InitializeAsync()
    {
        _loader = await SharedLoader.Value;
        _homebrew = new RavenHomebrewRepository(_db, _loader);
        _campaigns = new CampaignRepository(_db, _loader, _actors, _sessions, new RavenNoteRepository(_db), new RegionRepository(_db), new FactRepository(_db),
            _homebrew, _encounters, lifecycle: new CampaignLifecycleHooks());
        _manager = new CampaignRuntimeManager(_actors, _sessions, _campaigns, _encounters, _components, _loader, NullLoggerFactory.Instance);
        _manager.EntryResolvers = (_, _, _) => Task.FromResult<IEntryResolver>(new Pack());
        // The host's wiring (Program.cs): the service merges, the table asks it, and it tells the table when an entry changes.
        _service = new CampaignConditionsService(_loader, _homebrew, NullLogger<CampaignConditionsService>.Instance, _actors, (campaignId, userId) => new CampaignAccessResolver(_campaigns).ResolveAsync(campaignId, userId), _components, _manager);
        _manager.CampaignDefinitions = (campaign, baseDefinition) => _service.MergedAsync(campaign, baseDefinition);
    }

    public async Task DisposeAsync()
    {
        await _manager.DisposeAsync();
        _db.Dispose();
    }

    private sealed class Pack : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => Registry.GetEntries("srd5e", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => Registry.GetEntries("srd5e", type);
    }

    private async Task<(CampaignDocument Campaign, CampaignAccess Gm)> NewCampaignAsync()
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = "Camp", SystemId = "srd5e" };
        campaign.Members.Add(new CampaignMember { UserId = "player", Role = CampaignRole.Player });
        await _campaigns.SaveAsync(campaign);
        return (campaign, new CampaignAccess(campaign.Id, "gm", CampaignRole.DM));
    }

    private static Dictionary<string, object> Modifiers(string target, object amount) => new()
    {
        ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = target, ["amount"] = amount } }
    };

    private static HomebrewEntryDocument Condition(string campaignId, string name, Dictionary<string, object> properties) => new()
    {
        CampaignId = campaignId, SystemId = "srd5e", Type = "condition", Name = name, Description = $"{name}, as the table reads it.", IsPublished = false, Properties = properties
    };

    private async Task<HomebrewEntryDocument> SaveAsync(HomebrewEntryDocument entry, CampaignAccess gm)
    {
        Assert.True(await _homebrew.TrySaveAsync(entry, gm));
        return entry;
    }

    private static int LongbowAttack(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) =>
        new SheetRuleEngine(system, new Pack()).Evaluate(sheet).Actions.Single(a => a.Entry.Id == "longbow").AttackBonus!.Value;

    private async Task<ActorDocument> HeroAsync(string campaignId, string name = "Vex", params string[] held)
    {
        var canonical = _loader.GetDefinition("srd5e")!;
        var engine = new SheetRuleEngine(canonical, new Pack());
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var attribute in new[] { "str", "dex", "con", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + attribute] = 10L;
        sheet[SheetRuleEngine.BasePrefix + "int"] = 16L;
        sheet["class"] = "wizard";
        sheet["species"] = "human";
        sheet["level"] = 5L;
        sheet["inventory"] = new List<object> { "longbow|equipped:1" };
        engine.Recompute(sheet);
        if (held.Length > 0) sheet[SheetModel.ConditionsKey] = held.Cast<object>().ToList();

        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = name, Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        ActorSheetSync.ApplySheetToState(hero, canonical, _components);
        await _actors.SaveAsync(hero);
        return hero;
    }

    /// <summary>Runs <paramref name="change"/> and waits until the table has been told (the service tells it on its own, after the entry's change, and raises <c>RulesChanged</c> last).</summary>
    private async Task UntilToldAsync(string campaignId, Func<Task> change)
    {
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(string id, IReadOnlyCollection<string> _) { if (id == campaignId) told.TrySetResult(); }
        _manager.RulesChanged += Handler;
        try
        {
            await change();
            await told.Task.WaitAsync(Patience);
        }
        finally
        {
            _manager.RulesChanged -= Handler;
        }
    }

    // ---- A running table takes the change ----

    [Fact]
    public async Task ANewCondition_SavedWhileTheTableRuns_WorksThereWithoutARestart_AndAnEditChangesTheNumber_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var hero = await HeroAsync(campaign.Id, "Vex", Chill);
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        runtime.Resolver = new Pack();
        Assert.Empty(runtime.System!.CampaignConditions);
        Assert.Equal(plain, LongbowAttack(runtime.System, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!))); // the name means nothing yet

        HomebrewEntryDocument chill = null!;
        await UntilToldAsync(campaign.Id, async () => chill = await SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm));

        Assert.Same(runtime, _manager.TryGet(campaign.Id)); // the same table: no restart
        Assert.Equal(new[] { Chill }, runtime.System!.CampaignConditions.Select(c => c.Name));
        Assert.Equal(plain - 2, LongbowAttack(runtime.System, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!)));

        chill.Properties = Modifiers("attack", -5L);
        await UntilToldAsync(campaign.Id, () => SaveAsync(chill, gm));
        Assert.Equal(plain - 5, LongbowAttack(runtime.System, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!)));

        // Taken out again, it does nothing there either.
        await UntilToldAsync(campaign.Id, async () => Assert.True(await _homebrew.TryDeleteAsync(chill.Id, gm)));
        Assert.Empty(runtime.System!.CampaignConditions);
        Assert.Equal(plain, LongbowAttack(runtime.System, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!)));
    }

    [Fact]
    public async Task APageWithNoTable_IsToldToo_AndAnOtherTypesSaveIsNot_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var seen = new List<string>();
        _manager.RulesChanged += (id, _) => { lock (seen) seen.Add(id); };
        await _service.MergedAsync(campaign); // a page has read the campaign's definition, so the service holds one to drop

        await UntilToldAsync(campaign.Id, () => SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm)); // no table runs: the pages still hear it
        Assert.Null(_manager.TryGet(campaign.Id));

        // Another type's save tells no one, though a merge is cached (so it is the type, not an empty cache, that holds it back).
        await _service.MergedAsync(campaign);
        await SaveAsync(new HomebrewEntryDocument { CampaignId = campaign.Id, SystemId = "srd5e", Type = "spell", Name = "Zap" }, gm);

        // A change that does tell comes after it, and changes are told in order: when this one has been heard, the one before it would have been too.
        await _service.MergedAsync(campaign);
        await UntilToldAsync(campaign.Id, () => SaveAsync(Condition(campaign.Id, "Second chill", Modifiers("attack", -1L)), gm));
        lock (seen) Assert.Equal(new[] { campaign.Id, campaign.Id }, seen);
    }

    [Fact]
    public async Task TheCommand_IsNotUndoable_AndWritesNoLogLine_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var hero = await HeroAsync(campaign.Id);
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        await runtime.EnqueueAsync(new AddStatusEffectCommand(hero.Id, "Prone", hero.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, hero.Id));
        var logged = runtime.ActiveSession!.Events.Count;
        var storedBefore = (await _sessions.GetAsync(runtime.ActiveSession.Id))!.Events.Count;

        var command = new UseDefinitionCommand(_loader.GetDefinition("srd5e")!);
        Assert.False(command is IUndoableCommand);
        await runtime.EnqueueAsync(command);

        Assert.Same(command.Definition, runtime.System);
        Assert.Equal(logged, runtime.ActiveSession.Events.Count);
        Assert.Equal(storedBefore, (await _sessions.GetAsync(runtime.ActiveSession.Id))!.Events.Count);
        // The creature's own last change is still the one an undo takes back: the command left no undo point of its own and did not spoil the earlier one.
        Assert.Equal("Prone", runtime.Snapshot.Actor(hero.Id)!.Effects.Single().EffectId);
        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Empty(runtime.Snapshot.Actor(hero.Id)!.Effects);
    }

    [Fact]
    public async Task TwoQuickSaves_EndOnTheNewestDefinition_AtARunningTable_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var hero = await HeroAsync(campaign.Id, "Vex", Chill);
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        var heard = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _manager.RulesChanged += (id, _) => { if (id == campaign.Id && Interlocked.Increment(ref heard) == 2) both.TrySetResult(); };

        var chill = await SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm);
        chill.Properties = Modifiers("attack", -5L);
        await SaveAsync(chill, gm); // straight after, with the first still being taken
        await both.Task.WaitAsync(Patience);

        Assert.Equal(plain - 5, LongbowAttack(runtime.System!, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!)));
    }

    [Fact]
    public async Task AfterASystemReload_AnApply_KeepsTheTableOnItsOldBase_WithTheNewConditionAdded_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        // The catalog the service reads is another load of the same system: the objects differ from the ones the table started with.
        var reloaded = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(new ContentRegistry()));
        await reloaded.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var tableBase = _loader.GetPlugin("srd5e")!.Definition;
        Assert.NotSame(tableBase, reloaded.GetDefinition("srd5e"));

        var manager = new CampaignRuntimeManager(_actors, _sessions, _campaigns, _encounters, _components, _loader, NullLoggerFactory.Instance);
        await using var _ = manager;
        manager.EntryResolvers = (_, _, _) => Task.FromResult<IEntryResolver>(new Pack());
        var service = new CampaignConditionsService(reloaded, _homebrew, NullLogger<CampaignConditionsService>.Instance, runtimes: manager);
        manager.CampaignDefinitions = (c, baseDefinition) => service.MergedAsync(c, baseDefinition);
        var runtime = await manager.GetOrStartAsync(campaign, gm);
        Assert.Same(tableBase, runtime.BaseSystem);

        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.RulesChanged += (id, _) => { if (id == campaign.Id) told.TrySetResult(); };
        await SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm); // nothing is cached: it is the table's own system that says it is told
        await told.Task.WaitAsync(Patience);

        Assert.Equal(new[] { Chill }, runtime.System!.CampaignConditions.Select(c => c.Name));
        Assert.Same(tableBase, runtime.BaseSystem);
        Assert.Same(tableBase.Attributes, runtime.System.Attributes); // the merge is onto the table's base, not the reloaded catalog's
        Assert.NotSame(reloaded.GetDefinition("srd5e")!.Attributes, runtime.System.Attributes);
    }

    [Fact]
    public async Task AValuedCondition_NewWhileTheTableRuns_StepsFromTheSheetsValue_NotFromNothing_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var hero = await HeroAsync(campaign.Id, "Ash");
        var curse = Condition(campaign.Id, Curse, Valued());
        curse.EntryId = "fairy-curse";
        var key = CampaignConditions.KeyOf(curse.EntryId);
        await _actors.UpdateAsync(hero.Id, doc => doc.Sheet[key] = 2L); // the sheet is at 2 already
        var runtime = await _manager.GetOrStartAsync(campaign, gm); // the condition is not there yet: the table starts without its pool

        await UntilToldAsync(campaign.Id, () => SaveAsync(curse, gm));
        await runtime.EnqueueAsync(new AdjustConditionCommand(hero.Id, Curse, 1));

        Assert.Equal(3, runtime.Snapshot.Actor(hero.Id)!.Pools![key]);
    }

    [Fact]
    public async Task AValuedCondition_HeldAsALivePool_AndAsAStoredPool_BlocksRenameAndDelete_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var curse = await SaveAsync(Condition(campaign.Id, Curse, Valued()), gm);
        var key = CampaignConditions.KeyOf(curse.EntryId);
        var live = await HeroAsync(campaign.Id, "Ash");
        var stored = await HeroAsync(campaign.Id, "Bram");
        var runtime = await _manager.GetOrStartAsync(campaign, gm);

        // Ash holds it at the table only: a live pool, which the sheet and the stored state have not heard of.
        await runtime.EnqueueAsync(new AdjustConditionCommand(live.Id, Curse, 1));
        Assert.Equal(new[] { "Ash" }, await _service.HoldersAsync(campaign, Curse));

        // Bram holds it in his stored state alone: a pool saved with the actor, with no table involved.
        var pool = new ResourcePoolComponent();
        pool.Set(key, 2);
        await _actors.UpdateAsync(stored.Id, doc => doc.State = _components.Snapshot(new object[] { pool }));
        await _manager.EvictAsync(campaign.Id);
        await _actors.UpdateAsync(live.Id, doc => { doc.Sheet.Remove(key); doc.State = _components.Snapshot(Array.Empty<object>()); });
        Assert.Equal(new[] { "Bram" }, await _service.HoldersAsync(campaign, Curse));
        Assert.Equal(new[] { "Bram" }, await _service.HeldAgainstChangeAsync(campaign, curse.Id, "condition", curse.EntryId, "Deep curse"));
        Assert.Equal(new[] { "Bram" }, await _service.HeldAgainstChangeAsync(campaign, curse.Id, null, null, null));

        await _actors.UpdateAsync(stored.Id, doc => doc.State = _components.Snapshot(Array.Empty<object>()));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, curse.Id, "condition", curse.EntryId, "Deep curse"));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, curse.Id, null, null, null));
    }

    [Fact]
    public async Task AChangeOfType_OrOfEntryId_OfAHeldCondition_IsHeldToo_AndARetiredActorStillHoldsIt_Async()
    {
        var (campaign, _, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash", Chill);

        Assert.Equal(new[] { "Ash" }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, "feat", entry.EntryId, entry.Name));
        Assert.Equal(new[] { "Ash" }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", "another-id", entry.Name));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, entry.Name));

        // Held by someone at the table: the plain refusal.
        var (plainKey, plainArgs) = await _service.HeldMessageAsync(campaign, new[] { "Ash" });
        Assert.Equal(CampaignConditionsService.HeldKey, plainKey);
        Assert.Equal(new object?[] { CampaignConditionsService.HeldNames(new[] { "Ash" }) }, plainArgs);

        await _actors.UpdateAsync(hero.Id, doc => doc.Retired = true);
        Assert.Equal(new[] { "Ash" }, await _service.HoldersAsync(campaign, Chill));
        Assert.Equal(new[] { "Ash" }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, "feat", entry.EntryId, entry.Name));

        // A retired holder is named as retired, so the GM knows to restore it first.
        var (key, args) = await _service.HeldMessageAsync(campaign, new[] { "Ash" });
        Assert.Equal(CampaignConditionsService.HeldRetiredKey, key);
        Assert.Equal(new object?[] { CampaignConditionsService.HeldNames(new[] { "Ash" }), CampaignConditionsService.HeldNames(new[] { "Ash" }) }, args);
    }

    [Fact]
    public async Task GainingOrLosingAValue_OfAHeldCondition_IsHeldLikeARename_Async()
    {
        // A plain status held by Ash: giving the condition a value would make its chip and its stepper disagree.
        var (campaign, _, plain) = await WithChillAsync();
        await HeroAsync(campaign.Id, "Ash", Chill);
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, plain.Id, "condition", plain.EntryId, plain.Name, newHasValue: false));
        Assert.Equal(new[] { "Ash" }, await _service.HeldAgainstChangeAsync(campaign, plain.Id, "condition", plain.EntryId, plain.Name, newHasValue: true));

        // A valued one held at 2 on a sheet: taking the value away would leave a number nothing shows and nothing can lower.
        var (campaign2, gm2) = await NewCampaignAsync();
        var curse = await SaveAsync(Condition(campaign2.Id, Curse, Valued()), gm2);
        var key = CampaignConditions.KeyOf(curse.EntryId);
        var bram = await HeroAsync(campaign2.Id, "Bram");
        await _actors.UpdateAsync(bram.Id, doc => doc.Sheet[key] = 2L);
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign2, curse.Id, "condition", curse.EntryId, curse.Name, newHasValue: true));
        Assert.Equal(new[] { "Bram" }, await _service.HeldAgainstChangeAsync(campaign2, curse.Id, "condition", curse.EntryId, curse.Name, newHasValue: false));
    }

    [Fact]
    public async Task AStoredValueOfFalse_IsNotValued_SoMakingItValuedIsHeld_AndKeepingItFalseIsNot_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var props = Modifiers("attack", -2L);
        props["value"] = false;
        var entry = await SaveAsync(Condition(campaign.Id, Chill, props), gm);
        await HeroAsync(campaign.Id, "Ash", Chill);

        Assert.True(entry.Properties.ContainsKey("value"));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, entry.Name, newHasValue: false));
        Assert.Equal(new[] { "Ash" }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, entry.Name, newHasValue: true));
    }

    [Fact]
    public async Task TheWorldBuilder_RefusesToTakeTheValueOfAHeldValuedCondition_EvenWhenItIsWrittenAsFalse_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var curse = await SaveAsync(Condition(campaign.Id, Curse, Valued()), gm);
        var bram = await HeroAsync(campaign.Id, "Bram");
        await _actors.UpdateAsync(bram.Id, doc => doc.Sheet[CampaignConditions.KeyOf(curse.EntryId)] = 2L);
        var library = new CampaignLibrary(Registry, _homebrew, _loader, _service);
        var builder = new WorldBuilderService(_loader, library, _homebrew, Substitute.For<IWikiRepository>(), Substitute.For<IFactRepository>(), null!,
            Substitute.For<IRegionRepository>(), Substitute.For<ICampaignRepository>(), Substitute.For<IActorRepository>(), null!, conditions: _service);
        var draft = new WorldDraft { Ref = "e1", Kind = DraftKinds.Edit, Name = Curse, Target = $"homebrew:condition/{curse.EntryId}" };
        draft.Properties["value"] = false;
        var bundle = new WorldBundle();
        bundle.Drafts.Add(draft);

        var refused = await Assert.ThrowsAsync<LocalizedException>(() => builder.SaveAsync(campaign, gm, bundle));

        Assert.Equal((CampaignConditionsService.HeldKey, CampaignConditionsService.HeldNames(new[] { "Bram" })), (refused.Key, refused.Args.Single()));
        Assert.IsNotType<bool>((await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition")).Single().Properties["value"]);
    }

    [Fact]
    public async Task APagesDefinition_IsInThePagesOwnLanguage_WhateverLanguageTheChangeWasMadeIn_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        await SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm);
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            // The call that tells the pages is made in English (the GM's save); a page that opened in Russian passes its own culture on every reload, with a table running or not.
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en");
            var english = await _service.SheetDefinitionAsync(campaign, runtime.System);
            var russianAtTable = await _service.SheetDefinitionAsync(campaign, runtime.System, "ru");
            var russianNoTable = await _service.SheetDefinitionAsync(campaign, null, "ru");

            Assert.NotEqual(english!.Attributes[0].Label, russianAtTable!.Attributes[0].Label);
            Assert.Equal(russianAtTable.Attributes[0].Label, russianNoTable!.Attributes[0].Label);
            Assert.Contains(Chill, russianAtTable.CampaignConditions.Select(c => c.Name)); // the campaign's own condition is in it, in whatever language
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }

    private static Dictionary<string, object> Valued() => new()
    {
        ["value"] = new Dictionary<string, object> { ["max"] = 3L },
        ["modifiers"] = Modifiers("check", "-value")["modifiers"]
    };


    // ---- Rename and delete are refused while held ----

    private async Task<(CampaignDocument Campaign, CampaignAccess Gm, HomebrewEntryDocument Entry)> WithChillAsync()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var entry = await SaveAsync(Condition(campaign.Id, Chill, Modifiers("attack", -2L)), gm);
        return (campaign, gm, entry);
    }

    private async Task AssertHeldThenFreeAsync(CampaignDocument campaign, HomebrewEntryDocument entry, string holder, Func<Task> release)
    {
        Assert.Equal(new[] { holder }, await _service.HoldersAsync(campaign, entry.Name));
        Assert.Equal(new[] { holder }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, "Deep chill")); // a rename
        Assert.Equal(new[] { holder }, await _service.HeldAgainstChangeAsync(campaign, entry.Id, null, null, null)); // a delete
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, "  " + entry.Name + " ")); // the same name: an edit of something else
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, "no-such-doc", null, null, null));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, null, "condition", "new-one", "New one")); // a new entry

        await release();
        Assert.Empty(await _service.HoldersAsync(campaign, entry.Name));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, entry.Id, "condition", entry.EntryId, "Deep chill"));
        Assert.Empty(await _service.HeldAgainstChangeAsync(campaign, entry.Id, null, null, null));
    }

    [Fact]
    public async Task AStatusAtTheTable_HoldsIt_UntilItIsRemoved_Async()
    {
        var (campaign, gm, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash");
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        await runtime.EnqueueAsync(new AddStatusEffectCommand(hero.Id, Chill, hero.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, hero.Id));

        await AssertHeldThenFreeAsync(campaign, entry, "Ash", () => runtime.EnqueueAsync(new RemoveStatusEffectCommand(hero.Id, Chill)));
    }

    [Fact]
    public async Task AStatusStoredInTheActorsState_HoldsIt_WithNoTableRunning_Async()
    {
        var (campaign, gm, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash");
        var runtime = await _manager.GetOrStartAsync(campaign, gm);
        await runtime.EnqueueAsync(new AddStatusEffectCommand(hero.Id, Chill, hero.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, hero.Id));
        await _manager.EvictAsync(campaign.Id);
        Assert.Null(_manager.TryGet(campaign.Id));

        await AssertHeldThenFreeAsync(campaign, entry, "Ash", async () =>
        {
            var again = await _manager.GetOrStartAsync(campaign, gm);
            await again.EnqueueAsync(new RemoveStatusEffectCommand(hero.Id, Chill));
            await _manager.EvictAsync(campaign.Id);
        });
    }

    [Fact]
    public async Task ANameInTheSheetsConditionsList_HoldsIt_Async()
    {
        var (campaign, _, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash", Chill);
        await HeroAsync(campaign.Id, "Bram"); // holds nothing

        await AssertHeldThenFreeAsync(campaign, entry, "Ash", async () => await _actors.UpdateAsync(hero.Id, doc => doc.Sheet.Remove(SheetModel.ConditionsKey)));
    }

    [Fact]
    public async Task AValueAboveZero_HoldsAValuedCondition_UnderItsKey_Async()
    {
        var (campaign, gm) = await NewCampaignAsync();
        var curse = await SaveAsync(Condition(campaign.Id, Curse, new Dictionary<string, object>
        {
            ["value"] = new Dictionary<string, object> { ["max"] = 3L }, ["modifiers"] = Modifiers("check", "-value")["modifiers"]
        }), gm);
        var hero = await HeroAsync(campaign.Id, "Ash");
        var key = CampaignConditions.KeyOf(curse.EntryId);
        await _actors.UpdateAsync(hero.Id, doc => doc.Sheet[key] = 2L);

        await AssertHeldThenFreeAsync(campaign, curse, "Ash", async () => await _actors.UpdateAsync(hero.Id, doc => doc.Sheet[key] = 0L));
    }

    [Fact]
    public async Task TheWorldBuilder_RefusesToRenameOrDeleteAHeldCondition_AndDoesBothOnceItIsFree_Async()
    {
        var (campaign, gm, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash", Chill);
        var library = new CampaignLibrary(Registry, _homebrew, _loader, _service);
        var builder = new WorldBuilderService(_loader, library, _homebrew, Substitute.For<IWikiRepository>(), Substitute.For<IFactRepository>(), null!,
            Substitute.For<IRegionRepository>(), Substitute.For<ICampaignRepository>(), Substitute.For<IActorRepository>(), null!, conditions: _service);

        WorldBundle Edit(Action<WorldDraft> shape)
        {
            var draft = new WorldDraft { Ref = "e1", Kind = DraftKinds.Edit, Name = Chill, Target = $"homebrew:condition/{entry.EntryId}" };
            shape(draft);
            var bundle = new WorldBundle();
            bundle.Drafts.Add(draft);
            return bundle;
        }

        var rename = await Assert.ThrowsAsync<LocalizedException>(() => builder.SaveAsync(campaign, gm, Edit(d => d.Rename = "Deep chill")));
        Assert.Equal((CampaignConditionsService.HeldKey, CampaignConditionsService.HeldNames(new[] { "Ash" })), (rename.Key, rename.Args.Single()));
        var delete = await Assert.ThrowsAsync<LocalizedException>(() => builder.SaveAsync(campaign, gm, Edit(d => d.Remove = true)));
        Assert.Equal(CampaignConditionsService.HeldKey, delete.Key);
        Assert.Equal(Chill, (await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition")).Single().Name);

        await _actors.UpdateAsync(hero.Id, doc => doc.Sheet.Remove(SheetModel.ConditionsKey));
        await builder.SaveAsync(campaign, gm, Edit(d => d.Rename = "Deep chill"));
        Assert.Equal("Deep chill", (await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition")).Single().Name);
        await builder.SaveAsync(campaign, gm, Edit(d => d.Remove = true));
        Assert.Empty(await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition"));
    }

    [Fact]
    public async Task TheWorldBuilder_RefusesToGiveAHeldPlainConditionAValue_AndDoesOnceItIsFree_Async()
    {
        var (campaign, gm, entry) = await WithChillAsync();
        var hero = await HeroAsync(campaign.Id, "Ash", Chill);
        var library = new CampaignLibrary(Registry, _homebrew, _loader, _service);
        var builder = new WorldBuilderService(_loader, library, _homebrew, Substitute.For<IWikiRepository>(), Substitute.For<IFactRepository>(), null!,
            Substitute.For<IRegionRepository>(), Substitute.For<ICampaignRepository>(), Substitute.For<IActorRepository>(), null!, conditions: _service);
        WorldBundle Edit()
        {
            var draft = new WorldDraft { Ref = "e1", Kind = DraftKinds.Edit, Name = Chill, Target = $"homebrew:condition/{entry.EntryId}" };
            draft.Properties["value"] = new Dictionary<string, object> { ["max"] = 3L };
            var bundle = new WorldBundle();
            bundle.Drafts.Add(draft);
            return bundle;
        }

        var refused = await Assert.ThrowsAsync<LocalizedException>(() => builder.SaveAsync(campaign, gm, Edit()));
        Assert.Equal((CampaignConditionsService.HeldKey, CampaignConditionsService.HeldNames(new[] { "Ash" })), (refused.Key, refused.Args.Single()));
        Assert.False((await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition")).Single().Properties.ContainsKey("value"));

        await _actors.UpdateAsync(hero.Id, doc => doc.Sheet.Remove(SheetModel.ConditionsKey));
        await builder.SaveAsync(campaign, gm, Edit());
        Assert.True((await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition")).Single().Properties.ContainsKey("value"));
    }
}
