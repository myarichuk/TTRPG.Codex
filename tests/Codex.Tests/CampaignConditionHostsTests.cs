using Codex.Core;
using Codex.Core.WorldBuilder;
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
/// CC3 of docs/CAMPAIGN_CONDITIONS_DESIGN.md: <see cref="CampaignConditionsService"/> (the GM's view of the campaign's condition entries, merged and cached),
/// its invalidation through <see cref="IHomebrewRepository.HomebrewChanged"/> by every write path, the unique ids of new condition entries, and the hosts that take
/// the merged definition (a table that starts, the sheet page's choice, the Library). The real srd5e and fitd-srd systems; RavenDB underneath.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionHostsTests : IClassFixture<RavenDbFixture>, IAsyncLifetime
{
    // The shipped systems are loaded once for the class; nothing here changes a definition.
    private static readonly ContentRegistry Registry = new();
    private static readonly Lazy<Task<PluginLoader>> SharedLoader = new(async () =>
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(Registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return loader;
    });

    private readonly RavenDbService _db;
    private readonly ComponentRegistry _components;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly RavenEncounterRepository _encounters;
    private PluginLoader _loader = null!;
    private CampaignRepository _campaigns = null!;
    private CampaignConditionsService _service = null!;

    public CampaignConditionHostsTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("CampConds_" + Guid.NewGuid());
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
        // The repository knows the catalog, so it knows which type is the campaign conditions'.
        var homebrew = _homebrewWith = new RavenHomebrewRepository(_db, _loader);
        _service = new CampaignConditionsService(_loader, homebrew, NullLogger<CampaignConditionsService>.Instance);
        _campaigns = new CampaignRepository(_db, _loader, _actors, _sessions, new RavenNoteRepository(_db), new RegionRepository(_db), new FactRepository(_db),
            homebrew, _encounters, lifecycle: new CampaignLifecycleHooks());
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        return Task.CompletedTask;
    }

    private RavenHomebrewRepository _homebrewWith = null!;

    private sealed class Pack : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => Registry.GetEntries("srd5e", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => Registry.GetEntries("srd5e", type);
    }

    private async Task<(CampaignDocument Campaign, CampaignAccess Gm, CampaignAccess Player)> NewCampaignAsync(string systemId = "srd5e")
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = "Camp", SystemId = systemId };
        campaign.Members.Add(new CampaignMember { UserId = "player", Role = CampaignRole.Player });
        await _campaigns.SaveAsync(campaign);
        return (campaign, new CampaignAccess(campaign.Id, "gm", CampaignRole.DM), new CampaignAccess(campaign.Id, "player", CampaignRole.Player));
    }

    private static Dictionary<string, object> Modifiers(string target, long amount) => new()
    {
        ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = target, ["amount"] = amount } }
    };

    private static HomebrewEntryDocument Chill(string campaignId, string name = "Otherworldly chill", long amount = -2, bool published = false) => new()
    {
        CampaignId = campaignId, SystemId = "srd5e", Type = "condition", Name = name, Description = $"{name}, as the table reads it.", IsPublished = published,
        Properties = Modifiers("attack", amount)
    };

    private async Task<HomebrewEntryDocument> SaveAsync(HomebrewEntryDocument entry, CampaignAccess gm)
    {
        Assert.True(await _homebrewWith.TrySaveAsync(entry, gm));
        return entry;
    }

    private static string[] Names(SystemDefinition? system) => system!.CampaignConditions.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static int LongbowAttack(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) =>
        new SheetRuleEngine(system, new Pack()).Evaluate(sheet).Actions.Single(a => a.Entry.Id == "longbow").AttackBonus!.Value;

    private async Task<ActorDocument> HeroAsync(string campaignId, params string[] held)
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

        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Vex", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        ActorSheetSync.ApplySheetToState(hero, canonical, _components);
        await _actors.SaveAsync(hero);
        return hero;
    }

    private CampaignRuntimeManager Manager(bool withCampaignDefinitions = true)
    {
        var manager = new CampaignRuntimeManager(_actors, _sessions, _campaigns, _encounters, _components, _loader, NullLoggerFactory.Instance);
        manager.EntryResolvers = (_, _, _) => Task.FromResult<IEntryResolver>(new Pack());
        if (withCampaignDefinitions) manager.CampaignDefinitions = (campaign, baseDefinition) => _service.MergedAsync(campaign, baseDefinition);
        return manager;
    }

    // ---- The hosts ----

    [Fact]
    public async Task ATableStartedWithACampaignConditionHeld_ShowsLoweredNumbersOnTheCard_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SaveAsync(Chill(campaign.Id), gm); // unpublished: the table reads every entry
        var hero = await HeroAsync(campaign.Id, "Otherworldly chill");
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);

        var manager = Manager();
        var runtime = await manager.GetOrStartAsync(campaign, gm);
        await using var _ = manager;
        runtime.Resolver = new Pack();

        Assert.Equal(new[] { "Otherworldly chill" }, Names(runtime.System));
        var card = runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!);
        Assert.Equal(plain - 2, LongbowAttack(runtime.System!, card));

        // The same condition as a table status lowers it again, by the same amount.
        var held = await HeroAsync(campaign.Id);
        await manager.EvictAsync(campaign.Id);
        runtime = await manager.GetOrStartAsync(campaign, gm);
        runtime.Resolver = new Pack();
        await runtime.EnqueueAsync(new AddStatusEffectCommand(held.Id, "Otherworldly chill", held.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, held.Id));
        Assert.Equal(plain - 2, LongbowAttack(runtime.System!, runtime.LiveSheetOf(runtime.GetActorDocument(held.Id)!)));

        // Without the host's delegate the table has the catalog's definition, and the held name does nothing.
        await manager.EvictAsync(campaign.Id);
        var bare = Manager(withCampaignDefinitions: false);
        await using var _2 = bare;
        var bareRuntime = await bare.GetOrStartAsync(campaign, gm);
        Assert.Empty(bareRuntime.System!.CampaignConditions);
        Assert.Equal(plain, LongbowAttack(bareRuntime.System, bareRuntime.LiveSheetOf(bareRuntime.GetActorDocument(hero.Id)!)));
    }

    [Fact]
    public async Task ATableStartedAfterAChange_GetsTheMergedDefinitionOfThen_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var chill = await SaveAsync(Chill(campaign.Id), gm);
        var hero = await HeroAsync(campaign.Id, "Otherworldly chill");
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);
        var manager = Manager();
        await using var _ = manager;

        var first = await manager.GetOrStartAsync(campaign, gm);
        Assert.Equal(plain - 2, LongbowAttack(first.System!, first.LiveSheetOf(first.GetActorDocument(hero.Id)!)));

        chill.Properties = Modifiers("attack", -5);
        await SaveAsync(chill, gm);
        // A running table takes the change when it is told (CC4: the service tells it when an entry changes; here the manager is told by hand, as this service has no manager).
        await manager.ApplyCampaignConditionsAsync(campaign);
        Assert.Equal(plain - 5, LongbowAttack(first.System!, first.LiveSheetOf(first.GetActorDocument(hero.Id)!)));

        await manager.EvictAsync(campaign.Id);
        var second = await manager.GetOrStartAsync(campaign, gm);
        Assert.Equal(plain - 5, LongbowAttack(second.System!, second.LiveSheetOf(second.GetActorDocument(hero.Id)!)));
    }

    [Fact]
    public async Task TheSheetPagesNumbers_AreTheTables_RunningOrNot_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var chill = await SaveAsync(Chill(campaign.Id), gm);
        var hero = await HeroAsync(campaign.Id, "Otherworldly chill");
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);

        // No table: the page works from the campaign's merged definition, in the reader's language.
        var page = await _service.SheetDefinitionAsync(campaign, running: null, culture: "en");
        Assert.Equal(plain - 2, LongbowAttack(page!, hero.Sheet));
        Assert.Equal(new[] { "Otherworldly chill" }, Names(await _service.LocalizedAsync(campaign, "ru"))); // merged first, then localized: the campaign's conditions survive

        // A table runs: the page takes the table's definition, so its numbers are the table's even after the entry changed.
        var manager = Manager();
        await using var _ = manager;
        var runtime = await manager.GetOrStartAsync(campaign, gm);
        var table = LongbowAttack(runtime.System!, runtime.LiveSheetOf(runtime.GetActorDocument(hero.Id)!));
        chill.Properties = Modifiers("attack", -5);
        await SaveAsync(chill, gm);
        var running = await _service.SheetDefinitionAsync(campaign, runtime.System, "en");
        Assert.Equal(table, LongbowAttack(running!, hero.Sheet));
        Assert.Equal(plain - 5, LongbowAttack((await _service.SheetDefinitionAsync(campaign, null, "en"))!, hero.Sheet)); // no table: the new one
    }

    [Fact]
    public async Task APlayersPage_KnowsAnUnpublishedConditionTheGmApplied_WhileThePlayersLibraryDoesNotListIt_Async()
    {
        var (campaign, gm, player) = await NewCampaignAsync();
        await SaveAsync(Chill(campaign.Id, published: false), gm);
        var library = new CampaignLibrary(Registry, _homebrewWith, _loader, _service);

        // The page's definition (built without anyone's access) holds it, so the player's numbers are the GM's.
        var hero = await HeroAsync(campaign.Id, "Otherworldly chill");
        var plain = LongbowAttack(_loader.GetDefinition("srd5e")!, hero.Sheet);
        Assert.Equal(new[] { "Otherworldly chill" }, Names(await _service.LocalizedAsync(campaign)));
        Assert.Equal(plain - 2, LongbowAttack((await _service.LocalizedAsync(campaign, "en"))!, hero.Sheet));

        Assert.DoesNotContain(await library.SearchAsync(campaign, player, string.Empty, "condition"), i => i.Homebrew != null);
        Assert.Contains(await library.SearchAsync(campaign, gm, string.Empty, "condition"), i => i.Homebrew?.Name == "Otherworldly chill");
    }

    [Fact]
    public async Task ASystemWithNoFlaggedType_GetsTheCatalogsDefinitionBack_AndSavesAreUntouched_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync("fitd-srd");
        var catalogs = _loader.GetDefinition("fitd-srd")!;
        Assert.Null(CampaignConditions.TypeOf(catalogs));

        Assert.Same(catalogs, await _service.MergedAsync(campaign));
        Assert.Equal(catalogs.Localize("ru").Name, (await _service.LocalizedAsync(campaign, "ru"))!.Name);
        Assert.Same(_loader.GetDefinition("srd5e"), await _service.MergedAsync(campaign.Id, "srd5e")); // none stored: nothing merged either
        Assert.Null(await _service.MergedAsync(campaign.Id, "no-such-system"));

        // Two entries of one name keep the ids they have always had: no suffix outside the flagged type.
        var type = catalogs.EntityTypes.First().Type;
        var one = await SaveAsync(new HomebrewEntryDocument { Type = type, Name = "Curse" }, gm);
        var two = await SaveAsync(new HomebrewEntryDocument { Type = type, Name = "Curse" }, gm);
        Assert.Equal(("curse", "curse"), (one.EntryId, two.EntryId));
        Assert.Same(catalogs, await _service.MergedAsync(campaign));
    }

    // ---- Ids ----

    [Fact]
    public async Task SavingCurseTwice_GivesCurseAndCurse2_AndAnEditKeepsItsId_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        HomebrewEntryDocument Curse() => new() { Type = "condition", Name = "Curse", Properties = Modifiers("attack", -1) };

        var first = await SaveAsync(Curse(), gm);
        // Before the second is saved, the check says it clashes by name (the save itself still gives it an id of its own).
        Assert.Contains(await _service.CheckAsync(campaign, Curse()), p => p.Key == CampaignConditionProblems.NameClashCampaign);
        var second = await SaveAsync(Curse(), gm);
        var third = await SaveAsync(Curse(), gm);
        Assert.Equal(new[] { "curse", "curse-2", "curse-3" }, new[] { first.EntryId, second.EntryId, third.EntryId });

        // An id written by a caller that is already taken gets the same treatment; one that is free stays.
        Assert.Equal("curse-4", (await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Hex", EntryId = "curse", Properties = Modifiers("attack", -1) }, gm)).EntryId);
        Assert.Equal("my-hex", (await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Hex two", EntryId = "my-hex", Properties = Modifiers("attack", -1) }, gm)).EntryId);

        // Saving the second one again is an edit: it keeps curse-2.
        second.Description = "Worse.";
        await SaveAsync(second, gm);
        var stored = (await _homebrewWith.GetAllForCampaignAsync(campaign.Id)).Where(h => h.Type == "condition").Select(h => h.EntryId).OrderBy(i => i, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "curse", "curse-2", "curse-3", "curse-4", "my-hex" }, stored);

        // Another campaign's ids are its own, and another type's are not touched.
        var (other, otherGm, _) = await NewCampaignAsync();
        Assert.Equal("curse", (await SaveAsync(Curse(), otherGm)).EntryId);
        var spell1 = await SaveAsync(new HomebrewEntryDocument { Type = "spell", Name = "Curse" }, gm);
        var spell2 = await SaveAsync(new HomebrewEntryDocument { Type = "spell", Name = "Curse" }, gm);
        Assert.Equal(("curse", "curse"), (spell1.EntryId, spell2.EntryId));
        Assert.NotEqual(campaign.Id, other.Id);
    }

    // ---- The cache and its invalidation, by each write path ----

    // A condition the campaign already has, so what the cache held is a merge and not the catalog's own definition (which a no-op merge hands back, and which "drops" to itself).
    private Task<HomebrewEntryDocument> SeedAsync(CampaignAccess gm) => SaveAsync(Chill(gm.CampaignId, "Seed chill"), gm);

    private async Task AssertDropsAsync(CampaignDocument campaign, Func<Task> write, params string[] namesAfter)
    {
        var before = await _service.MergedAsync(campaign);
        Assert.NotSame(_loader.GetDefinition(campaign.SystemId), before); // a real merge is what is cached
        Assert.Same(before, await _service.MergedAsync(campaign)); // cached
        await write();
        var after = await _service.MergedAsync(campaign);
        Assert.NotSame(before, after);
        Assert.Equal(namesAfter.OrderBy(n => n, StringComparer.Ordinal), Names(after));
    }

    [Fact]
    public async Task TheCache_DropsAfterTheRepositorysSaveAndDelete_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        HomebrewEntryDocument? chill = null;
        await AssertDropsAsync(campaign, async () => chill = await SaveAsync(Chill(campaign.Id), gm), "Otherworldly chill", "Seed chill");
        await AssertDropsAsync(campaign, async () => { chill!.Name = "Deep chill"; await SaveAsync(chill, gm); }, "Deep chill", "Seed chill");
        await AssertDropsAsync(campaign, async () => Assert.True(await _homebrewWith.TryDeleteAsync(chill!.Id, gm)), "Seed chill");
    }

    [Fact]
    public async Task TheCache_DropsAfterDeleteAllForCampaign_AndTheEventIsRaisedEvenForAnEmptyCampaign_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        await AssertDropsAsync(campaign, async () => await _homebrewWith.DeleteAllForCampaignAsync(campaign.Id));

        var (empty, _, _) = await NewCampaignAsync();
        var raised = new List<(string Campaign, string Type)>();
        _homebrewWith.HomebrewChanged += (c, t) => raised.Add((c, t));
        await _homebrewWith.DeleteAllForCampaignAsync(empty.Id);
        Assert.Equal((empty.Id, string.Empty), Assert.Single(raised));
    }

    [Fact]
    public async Task TheCache_DropsAfterAPackImport_Async()
    {
        var (target, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        var entry = new ContentEntry { Id = "wither", Type = "condition", Name = "Wither", Description = "Leaves wither.", Properties = Modifiers("attack", -3) };
        var manifest = new PackManifest { Id = "homebrew-x", Name = "X homebrew", SystemId = "srd5e", Kind = "homebrew" };
        var zip = new MemoryStream(await new ContentPackExporter().ExportToZipBytesAsync(manifest, new[] { entry }));
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), Substitute.For<ICampaignAccessResolver>());

        await AssertDropsAsync(target, async () => Assert.Equal(1, (await import.ImportPackAsync(zip, target, gm)).Imported), "Seed chill", "Wither");
    }

    [Fact]
    public async Task TheCache_IsPerCampaign_AndArtDoesNotDropIt_Async()
    {
        var (one, gmOne, _) = await NewCampaignAsync();
        var (two, gmTwo, _) = await NewCampaignAsync();
        var chill = await SaveAsync(Chill(one.Id), gmOne);
        var (a, b) = (await _service.MergedAsync(one), await _service.MergedAsync(two));

        await SaveAsync(Chill(two.Id, "Hush"), gmTwo);
        Assert.Same(a, await _service.MergedAsync(one));
        Assert.NotSame(b, await _service.MergedAsync(two));

        Assert.True(await _homebrewWith.SetArtAsync(chill.Id, true, gmOne));
        Assert.Same(a, await _service.MergedAsync(one));
    }

    [Fact]
    public async Task AnImportOfACampaignsConditions_CountsTheOnesTheMergeLeavesOut_Async()
    {
        var (source, gmSource, _) = await NewCampaignAsync();
        var (target, gmTarget, _) = await NewCampaignAsync();
        var fine = await SaveAsync(Chill(source.Id, "Wither"), gmSource);
        var broken = Chill(source.Id, "Rot");
        broken.Properties = Modifiers("no-such-target", -1);
        await SaveAsync(broken, gmSource);
        var resolver = Substitute.For<ICampaignAccessResolver>();
        resolver.ResolveAsync(source.Id, "gm").Returns(gmSource);
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), resolver, _service);

        var report = await import.ImportWithReportAsync(source.Id, new[] { fine.Id, broken.Id }, target, gmTarget);

        // Both are stored (an import is not guarded), and the GM is told one of them is not in the rules.
        Assert.Equal(2, report.Copied);
        Assert.Equal(1, report.LeftOut);
        Assert.Equal(new[] { "Wither" }, Names(await _service.MergedAsync(target)));
    }

    [Fact]
    public async Task AnImport_CountsEveryConditionOfTheCampaignTheMergeLeavesOut_NotOnlyTheImportedOnes_Async()
    {
        var (source, gmSource, _) = await NewCampaignAsync();
        var (target, gmTarget, _) = await NewCampaignAsync();
        var fine = await SaveAsync(Chill(source.Id, "Wither"), gmSource);
        // The target already holds one the rules leave out; the import itself brings nothing broken.
        var older = Chill(target.Id, "Rot");
        older.Properties = Modifiers("no-such-target", -1);
        await SaveAsync(older, gmTarget);
        var resolver = Substitute.For<ICampaignAccessResolver>();
        resolver.ResolveAsync(source.Id, "gm").Returns(gmSource);
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), resolver, _service);

        var report = await import.ImportWithReportAsync(source.Id, new[] { fine.Id }, target, gmTarget);

        Assert.Equal(1, report.Copied);
        Assert.Equal(1, report.LeftOut);
    }

    [Fact]
    public async Task APackImportOfConditions_CountsTheOnesTheMergeLeavesOut_Async()
    {
        var (target, gm, _) = await NewCampaignAsync();
        var entries = new[]
        {
            new ContentEntry { Id = "wither", Type = "condition", Name = "Wither", Description = "Leaves wither.", Properties = Modifiers("attack", -3) },
            new ContentEntry { Id = "rot", Type = "condition", Name = "Rot", Description = "Fruit rots.", Properties = Modifiers("no-such-target", -3) }
        };
        var manifest = new PackManifest { Id = "homebrew-x", Name = "X homebrew", SystemId = "srd5e", Kind = "homebrew" };
        var zip = new MemoryStream(await new ContentPackExporter().ExportToZipBytesAsync(manifest, entries));
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), Substitute.For<ICampaignAccessResolver>(), _service);

        var result = await import.ImportPackAsync(zip, target, gm);

        Assert.Equal(2, result.Imported);
        Assert.Equal(1, result.LeftOut);
    }

    [Fact]
    public async Task AnImportWithNoConditionsService_CountsNoneLeftOut_Async()
    {
        var (target, gm, _) = await NewCampaignAsync();
        var manifest = new PackManifest { Id = "homebrew-x", Name = "X homebrew", SystemId = "srd5e", Kind = "homebrew" };
        var zip = new MemoryStream(await new ContentPackExporter().ExportToZipBytesAsync(manifest,
            new[] { new ContentEntry { Id = "rot", Type = "condition", Name = "Rot", Description = "Fruit rots.", Properties = Modifiers("no-such-target", -3) } }));
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), Substitute.For<ICampaignAccessResolver>());

        Assert.Equal(0, (await import.ImportPackAsync(zip, target, gm)).LeftOut);
    }

    [Fact]
    public async Task TheCache_DropsAfterAHomebrewImport_Async()
    {
        var (source, gmSource, _) = await NewCampaignAsync();
        var (target, gmTarget, _) = await NewCampaignAsync();
        var wither = await SaveAsync(Chill(source.Id, "Wither"), gmSource);
        var resolver = Substitute.For<ICampaignAccessResolver>();
        resolver.ResolveAsync(source.Id, "gm").Returns(gmSource);
        var import = new HomebrewImportService(_homebrewWith, Substitute.For<ICampaignRepository>(), resolver);

        await SeedAsync(gmTarget);
        await AssertDropsAsync(target, async () => Assert.Equal(1, await import.ImportAsync(source.Id, new[] { wither.Id }, target, gmTarget)), "Seed chill", "Wither");
    }

    [Fact]
    public async Task TheCache_DropsAfterTheWorldBuildersSave_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var library = new CampaignLibrary(Registry, _homebrewWith, _loader, _service);
        var builder = new WorldBuilderService(_loader, library, _homebrewWith, Substitute.For<IWikiRepository>(), Substitute.For<IFactRepository>(), null!,
            Substitute.For<IRegionRepository>(), Substitute.For<ICampaignRepository>(), Substitute.For<IActorRepository>(), null!, conditions: _service);
        var bundle = new WorldBundle();
        bundle.Drafts.Add(new WorldDraft
        {
            Ref = "d1", Kind = DraftKinds.Homebrew, Type = "condition", Name = "Wither", Pitch = "Leaves wither.",
            Properties = Modifiers("attack", -3)
        });

        await SeedAsync(gm);
        await AssertDropsAsync(campaign, async () => await builder.SaveAsync(campaign, gm, bundle), "Seed chill", "Wither");
    }

    [Fact]
    public async Task TheCache_DropsAfterACampaignImport_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var export = new CampaignExportService(_campaigns, _actors, _sessions, _encounters, new FactRepository(_db), new RavenNoteRepository(_db), new RegionRepository(_db), _homebrewWith);
        var entry = Chill(campaign.Id, "Wither");
        entry.Id = Guid.NewGuid().ToString();
        entry.EntryId = "wither";
        var bundle = new CampaignBundle { Campaign = await _campaigns.GetAsync(campaign.Id), Homebrew = { entry } };

        await SeedAsync(gm);
        await AssertDropsAsync(campaign, async () => Assert.True(await export.ImportAsync(bundle, "gm")), "Seed chill", "Wither");
    }

    [Fact]
    public async Task TheCache_DropsAfterACharacterIsBroughtInWithAnEntry_Async()
    {
        var (campaign, gm, player) = await NewCampaignAsync();
        var vault = new RavenVaultRepository(_db, _homebrewWith);
        var plague = new CarriedEntry { Type = "condition", EntryId = "plague", Name = "Plague", Properties = Modifiers("attack", -1) };
        var character = await vault.CreateAsync("player", "srd5e", "Skra", actor =>
        {
            actor.Sheet["class"] = "fighter";
            actor.Carried.Add(plague);
        });
        var request = (await vault.AskAsync(player, new CharacterRequestDocument
        {
            VaultActorId = character.Id, Name = "Skra", Sheet = character.Sheet, Brings = { new CarriedEntry { Type = "condition", EntryId = "plague" } }
        }))!;

        await SeedAsync(gm);
        await AssertDropsAsync(campaign, async () => Assert.NotNull(await vault.AcceptAsync(request.Id, gm, add: new[] { plague })), "Plague", "Seed chill");
    }

    // ---- Checking before a save, and what the merge left out ----

    [Fact]
    public async Task CheckAsync_SaysBeforeASave_WhatTheMergeWouldLeaveOut_AndLeftOutAsyncSaysWhatItDid_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var curse = await SaveAsync(Chill(campaign.Id, "Curse"), gm);

        // A second "Curse" is a name clash before it is saved; the first, edited, is no clash with itself.
        var second = Chill(campaign.Id, "Curse");
        Assert.Contains(await _service.CheckAsync(campaign, second), p => p.Key == CampaignConditionProblems.NameClashCampaign);
        Assert.Empty(await _service.CheckAsync(campaign, curse, editing: true));
        // An id already in use is told too (as a new entry), and an entry that is not of the condition type has nothing to check.
        Assert.Contains(await _service.CheckAsync(campaign, new HomebrewEntryDocument { Type = "condition", EntryId = curse.EntryId, Name = "Other" }), p => p.Key == CampaignConditionProblems.IdTaken);
        Assert.Empty(await _service.CheckAsync(campaign, new HomebrewEntryDocument { Type = "spell", Name = "Curse" }));
        var unknown = Chill(campaign.Id, "Rot");
        unknown.Properties = Modifiers("no-such-number", -1);
        Assert.Contains(await _service.CheckAsync(campaign, unknown), p => p.Key == CampaignConditionProblems.TargetUnknown);

        // The repository does not refuse it: it is saved (with an id of its own), and the merge leaves it out and says so.
        Assert.Empty(await _service.LeftOutAsync(campaign));
        await SaveAsync(second, gm);
        await SaveAsync(unknown, gm);
        Assert.Equal(new[] { "Curse" }, Names(await _service.MergedAsync(campaign)));
        var left = await _service.LeftOutAsync(campaign);
        Assert.Contains(left, p => p.Key == CampaignConditionProblems.NameClashCampaign && p.EntryId == "curse-2");
        Assert.Contains(left, p => p.Key == CampaignConditionProblems.TargetUnknown && p.EntryId == "rot");

        // A system with no campaign conditions has nothing to say.
        var (fitd, _, _) = await NewCampaignAsync("fitd-srd");
        Assert.Empty(await _service.LeftOutAsync(fitd));
        Assert.Empty(await _service.CheckAsync(fitd, new HomebrewEntryDocument { Type = "condition", Name = "Poisoned" }));
    }

    [Fact]
    public async Task AnEditThatChangesTheTypeOrTheId_GetsAnIdOfItsOwn_AndTheEntrysOwnDocumentIsNotAnotherEntry_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Curse", Properties = Modifiers("attack", -1) }, gm); // curse
        var spell = await SaveAsync(new HomebrewEntryDocument { Type = "spell", Name = "Curse" }, gm);
        Assert.Equal("curse", spell.EntryId);

        // A spell changed into a condition takes the next free id, not the one a condition already has.
        spell.Type = "condition";
        await SaveAsync(spell, gm);
        Assert.Equal("curse-2", spell.EntryId);

        // An edit that changes the id onto a taken one gets the next free id too; saved again unchanged, it keeps it.
        var hex = await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Hex", Properties = Modifiers("attack", -1) }, gm);
        Assert.Equal("hex", hex.EntryId);
        hex.EntryId = "curse";
        await SaveAsync(hex, gm);
        Assert.Equal("curse-3", hex.EntryId);
        hex.Description = "Worse.";
        await SaveAsync(hex, gm);
        Assert.Equal("curse-3", hex.EntryId);

        // An id changed to one nobody has is kept as written.
        hex.EntryId = "hex-of-the-moor";
        await SaveAsync(hex, gm);
        Assert.Equal("hex-of-the-moor", hex.EntryId);
        var stored = (await _homebrewWith.GetAllForCampaignAsync(campaign.Id)).Select(h => h.EntryId).OrderBy(i => i, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "curse", "curse-2", "hex-of-the-moor" }, stored);
    }

    [Fact]
    public async Task IdsAreTakenByTheirValueKey_NotTheirSpelling_ByASaveAndByACharacterBroughtIn_Async()
    {
        var (campaign, gm, player) = await NewCampaignAsync();
        await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Hex", EntryId = "my-hex", Properties = Modifiers("attack", -1) }, gm);
        // "my_hex" and "My-Hex" are the same key, condition_homebrew_my_hex.
        Assert.Equal("my_hex-2", (await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Hex two", EntryId = "my_hex", Properties = Modifiers("attack", -1) }, gm)).EntryId);
        Assert.Equal(CampaignConditions.KeyOf("my-hex"), CampaignConditions.KeyOf("My-Hex"));

        // Two carried condition entries with one key: only one is stored, and none that the campaign already has.
        var vault = new RavenVaultRepository(_db, _homebrewWith);
        CarriedEntry Carried(string id) => new() { Type = "condition", EntryId = id, Name = id, Properties = Modifiers("attack", -1) };
        var carried = new[] { Carried("pl-ague"), Carried("pl_ague"), Carried("my-hex"), Carried("rot") };
        var character = await vault.CreateAsync("player", "srd5e", "Skra", actor => { actor.Sheet["class"] = "fighter"; actor.Carried.AddRange(carried); });
        var request = (await vault.AskAsync(player, new CharacterRequestDocument
        {
            VaultActorId = character.Id, Name = "Skra", Sheet = character.Sheet, Brings = carried.Select(c => new CarriedEntry { Type = c.Type, EntryId = c.EntryId }).ToList()
        }))!;
        Assert.NotNull(await vault.AcceptAsync(request.Id, gm, add: carried));

        var keys = (await _homebrewWith.GetAllForCampaignAsync(campaign.Id)).Select(h => CampaignConditions.KeyOf(h.EntryId)).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(keys.Distinct().Count(), keys.Length);
        Assert.Equal(new[] { "my-hex", "my_hex-2", "pl-ague", "rot" }, (await _homebrewWith.GetAllForCampaignAsync(campaign.Id)).Select(h => h.EntryId).OrderBy(i => i, StringComparer.Ordinal).ToArray());
    }

    // ---- The cache under a race, a switch of system, a vault sheet, and a non-condition type ----

    [Fact]
    public async Task AChangeWhileALoadIsInFlight_MakesTheMergeAgain_NotKeepWhatWasRead_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        var calls = 0;
        _service.AfterLoad = async _ => { if (calls++ == 0) await SaveAsync(Chill(campaign.Id, "Late chill"), gm); };

        var merged = await _service.MergedAsync(campaign);

        Assert.Equal(new[] { "Late chill", "Seed chill" }, Names(merged));
        Assert.Same(merged, await _service.MergedAsync(campaign)); // and that one is kept
    }

    [Fact]
    public async Task AVaultSheet_GetsTheCatalogsDefinition_AndASystemSwitchWhileALoadIsInFlight_KeepsEachSystemsOwn_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        var srd = _loader.GetDefinition("srd5e")!;
        var vaultCampaign = VaultService.CampaignFor("srd5e");
        Assert.Same(srd, await _service.MergedAsync(vaultCampaign));
        Assert.Empty((await _service.SheetDefinitionAsync(vaultCampaign, null, "en"))!.CampaignConditions);
        Assert.Empty(await _service.LeftOutAsync(vaultCampaign));

        // The campaign is switched to another system while its merge for the first is still loading: each system has its own, neither is the other's.
        SystemDefinition? other = null;
        _service.AfterLoad = async id => { _service.AfterLoad = null; other = await _service.MergedAsync(id, "four-degrees"); };
        var merged = await _service.MergedAsync(campaign);
        Assert.Equal(new[] { "Seed chill" }, Names(merged));
        Assert.Equal("four-degrees", other!.Id);
        Assert.NotSame(merged, other);
        Assert.Same(merged, await _service.MergedAsync(campaign));
        Assert.Same(other, await _service.MergedAsync(campaign.Id, "four-degrees"));
    }

    [Fact]
    public async Task ASaveOfAnotherType_DoesNotDropTheCache_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SeedAsync(gm);
        var before = await _service.MergedAsync(campaign);
        await SaveAsync(new HomebrewEntryDocument { Type = "spell", Name = "Zap" }, gm);
        Assert.Same(before, await _service.MergedAsync(campaign));
    }

    [Fact]
    public async Task AnEntryThatFailsItsChecks_IsLeftOutOfTheMerge_AndTheRestStay_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await SaveAsync(Chill(campaign.Id), gm);
        await SaveAsync(new HomebrewEntryDocument { Type = "condition", Name = "Poisoned", Properties = Modifiers("attack", -1) }, gm); // a book name

        Assert.Equal(new[] { "Otherworldly chill" }, Names(await _service.MergedAsync(campaign)));
    }
}
