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
/// CC9 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.4, 6.1) against RavenDB: the conditions a place or a prepared encounter lists are the GM's, so no player read returns them; they travel with
/// the campaign (export, then import as a new campaign keeps the same entries named); and deleting a campaign condition takes it off every list that names it, in one server-side sweep that
/// both the homebrew form and the world builder call, after the CC4 "held" refusal.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionListLiveTests : IClassFixture<RavenDbFixture>, IAsyncLifetime
{
    private static readonly ContentRegistry Registry = new();
    private static readonly Lazy<Task<PluginLoader>> SharedLoader = new(async () =>
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(Registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return loader;
    });

    private const string Chill = "Otherworldly chill";

    private readonly RavenDbService _db;
    private readonly ComponentRegistry _components;
    private readonly ActorRepository _actors;
    private readonly RegionRepository _regions;
    private readonly RavenPreparedEncounterRepository _plans;
    private readonly RavenWikiRepository _wiki;
    private PluginLoader _loader = null!;
    private RavenHomebrewRepository _homebrew = null!;
    private CampaignRepository _campaigns = null!;
    private CampaignConditionsService _service = null!;
    private CampaignExportService _export = null!;

    public CampaignConditionListLiveTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("CampLists_" + Guid.NewGuid());
        _components = new ComponentRegistry();
        _components.Register<ResourcePoolComponent>();
        _components.Register<ActiveEffectsComponent>();
        _actors = new ActorRepository(_db);
        _regions = new RegionRepository(_db);
        _plans = new RavenPreparedEncounterRepository(_db);
        _wiki = new RavenWikiRepository(_db);
    }

    public async Task InitializeAsync()
    {
        _loader = await SharedLoader.Value;
        _homebrew = new RavenHomebrewRepository(_db, _loader);
        var sessions = new RavenSessionRepository(_db);
        var encounters = new RavenEncounterRepository(_db);
        _campaigns = new CampaignRepository(_db, _loader, _actors, sessions, new RavenNoteRepository(_db), _regions, new FactRepository(_db), _homebrew, encounters, _wiki,
            preparedEncounterRepository: _plans, lifecycle: new CampaignLifecycleHooks());
        _service = new CampaignConditionsService(_loader, _homebrew, NullLogger<CampaignConditionsService>.Instance, _actors,
            (campaignId, userId) => new CampaignAccessResolver(_campaigns).ResolveAsync(campaignId, userId), _components, null, _regions, _plans);
        _export = new CampaignExportService(_campaigns, _actors, sessions, encounters, new FactRepository(_db), new RavenNoteRepository(_db), _regions, _homebrew, _wiki, preparedEncounters: _plans);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        return Task.CompletedTask;
    }

    private async Task<(CampaignDocument Campaign, CampaignAccess Gm, CampaignAccess Player)> NewCampaignAsync()
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = "Camp", SystemId = "srd5e" };
        campaign.Members.Add(new CampaignMember { UserId = "player", Role = CampaignRole.Player });
        await _campaigns.SaveAsync(campaign);
        return (campaign, new CampaignAccess(campaign.Id, "gm", CampaignRole.DM), new CampaignAccess(campaign.Id, "player", CampaignRole.Player));
    }

    private async Task<HomebrewEntryDocument> ChillAsync(CampaignDocument campaign, CampaignAccess gm)
    {
        var entry = new HomebrewEntryDocument
        {
            CampaignId = campaign.Id, SystemId = "srd5e", Type = "condition", Name = Chill, Description = "Cold.", IsPublished = false,
            Properties = new Dictionary<string, object>
            {
                ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -2L } }
            }
        };
        Assert.True(await _homebrew.TrySaveAsync(entry, gm));
        return entry;
    }

    /// <summary>Two regions; the first has a revealed cellar and a hidden attic nested in it, the second a place of its own; each lists the condition and Prone, but for the second region's other place.</summary>
    private async Task<(RegionDocument First, RegionDocument Second)> PlacesAsync(CampaignDocument campaign, CampaignAccess gm, string reference)
    {
        var first = new RegionDocument { Id = "r-" + Guid.NewGuid(), CampaignId = campaign.Id, Name = "Vale" };
        var second = new RegionDocument { Id = "r-" + Guid.NewGuid(), CampaignId = campaign.Id, Name = "Coast" };
        Assert.True(await _regions.SaveAsync(first, gm));
        Assert.True(await _regions.SaveAsync(second, gm));
        Assert.True(await _regions.UpsertLocationAsync(first.Id, new LocationDocument { Id = "cellar", Name = "Cellar", Visibility = ActorVisibility.Known, Description = "Damp.", Conditions = { reference, "Prone" } }, gm));
        Assert.True(await _regions.UpsertLocationAsync(first.Id, new LocationDocument { Id = "attic", Name = "Attic", ParentId = "cellar", Visibility = ActorVisibility.Hidden, Conditions = { "Prone", reference } }, gm));
        Assert.True(await _regions.UpsertLocationAsync(second.Id, new LocationDocument { Id = "pier", Name = "Pier", Visibility = ActorVisibility.Known, Conditions = { reference } }, gm));
        Assert.True(await _regions.UpsertLocationAsync(second.Id, new LocationDocument { Id = "quay", Name = "Quay", Visibility = ActorVisibility.Known, Conditions = { "Blinded" } }, gm));
        return (first, second);
    }

    private async Task<PreparedEncounterDocument> PlanAsync(CampaignDocument campaign, CampaignAccess gm, string name, params string[] listed)
    {
        var plan = new PreparedEncounterDocument { CampaignId = campaign.Id, Name = name, Status = PreparedStatus.Ready, UpdatedAt = DateTime.UtcNow, Conditions = listed.ToList() };
        Assert.True(await _plans.SaveAsync(plan, gm));
        return plan;
    }

    private static IEnumerable<string> Lists(IEnumerable<RegionDocument> regions) => regions.SelectMany(r => r.Locations).SelectMany(l => l.Conditions);

    // ---- A player never receives a list ----

    [Fact]
    public async Task APlayer_NeverReceivesAPlacesOrAnEncountersList_ThoughTheGmDoes_Async()
    {
        var (campaign, gm, player) = await NewCampaignAsync();
        var (first, _) = await PlacesAsync(campaign, gm, "homebrew:chill");
        var plan = await PlanAsync(campaign, gm, "Ambush", "homebrew:chill", "Prone");

        // Every way a player reads a region: the campaign's list, and one region by id.
        var visible = (await _regions.GetVisibleForCampaignAsync(player)).ToList();
        var cellar = visible.SelectMany(r => r.Locations).Single(l => l.Id == "cellar");
        Assert.Equal("Damp.", cellar.Description); // the revealed place still shows what it shows
        Assert.Empty(Lists(visible));
        Assert.Empty(Lists(new[] { (await _regions.GetAsync(first.Id, player))! }));
        // The prepared encounter is the GM's alone.
        Assert.Null(await _plans.GetAsync(plan.Id, player));
        Assert.Empty(await _plans.ListAsync(player));

        // The GM's own reads still have them.
        Assert.Contains("homebrew:chill", Lists(await _regions.GetVisibleForCampaignAsync(gm)));
        Assert.Equal(new[] { "homebrew:chill", "Prone" }, (await _plans.GetAsync(plan.Id, gm))!.Conditions);
    }

    [Fact]
    public async Task APlanAndAPlaceSavedBackWhole_ThroughTheRepositories_KeepTheirLists_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var (first, _) = await PlacesAsync(campaign, gm, "homebrew:chill");
        var plan = await PlanAsync(campaign, gm, "Ambush", "homebrew:chill", "Prone");

        // The encounter editor saves a copy of what it read, with the list in it.
        var copy = (await _plans.GetAsync(plan.Id, gm))!;
        copy.Name = "Cellar ambush";
        Assert.True(await _plans.SaveAsync(copy, gm));
        Assert.Equal(new[] { "homebrew:chill", "Prone" }, (await _plans.GetAsync(plan.Id, gm))!.Conditions);

        // The place form saves its copy of the place the same way.
        var place = (await _regions.GetAsync(first.Id, gm))!.Locations.Single(l => l.Id == "cellar");
        place.Description = "Damp and cold.";
        Assert.True(await _regions.UpsertLocationAsync(first.Id, place, gm));
        Assert.Equal(new[] { "homebrew:chill", "Prone" }, (await _regions.GetAsync(first.Id, gm))!.Locations.Single(l => l.Id == "cellar").Conditions);
    }

    // ---- Export, then import ----

    [Fact]
    public async Task ExportThenImportAsANewCampaign_KeepsTheLists_AndTheyStillNameTheSameEntries_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var entry = await ChillAsync(campaign, gm);
        var reference = CampaignConditions.ListReference(entry.EntryId);
        await PlacesAsync(campaign, gm, reference);
        await PlanAsync(campaign, gm, "Ambush", reference, "Prone");

        var newId = await _export.ImportAsNewAsync(CampaignExportService.Deserialize(CampaignExportService.Serialize((await _export.ExportAsync(gm))!)), "gm");

        Assert.NotNull(newId);
        Assert.NotEqual(campaign.Id, newId);
        var copy = new CampaignAccess(newId, "gm", CampaignRole.DM);
        var copyRegions = (await _regions.GetVisibleForCampaignAsync(copy)).ToList();
        var copyPlan = (await _plans.ListAsync(copy)).Single();
        Assert.Equal(new[] { reference, "Prone" }, copyPlan.Conditions);
        Assert.Equal(new[] { reference, "Prone" }, copyRegions.SelectMany(r => r.Locations).Single(l => l.Id == "cellar").Conditions);
        Assert.Equal(new[] { reference }, copyRegions.SelectMany(r => r.Locations).Single(l => l.Id == "pier").Conditions);
        // The entry the lists name is in the copy under the same entry id (the document id is new).
        var copied = (await _homebrew.GetVisibleForCampaignAsync(copy)).Single(h => h.Type == "condition");
        Assert.Equal(entry.EntryId, copied.EntryId);
        Assert.NotEqual(entry.Id, copied.Id);
        var merged = (await _service.MergedAsync(newId, "srd5e"))!;
        Assert.All(new[] { copyPlan.Conditions[0] }.Concat(Lists(copyRegions).Where(c => c.StartsWith("homebrew:"))),
            item => Assert.True(ConditionLists.Resolve(merged, item).Resolves, item));
    }

    // ---- The sweep ----

    [Fact]
    public async Task TheSweep_TakesTheConditionOffEveryPlaceAndEncounterThatListsIt_AndNothingElse_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var entry = await ChillAsync(campaign, gm);
        var reference = CampaignConditions.ListReference(entry.EntryId);
        await PlacesAsync(campaign, gm, reference);
        var plan = await PlanAsync(campaign, gm, "Ambush", reference, "Prone");
        var other = await PlanAsync(campaign, gm, "Quiet night", "Blinded");
        var stamp = (await _plans.GetAsync(plan.Id, gm))!.UpdatedAt;

        // What the confirm names: the places (including the nested one, in another region too) and the encounters, in name order.
        var listed = (await _service.ListedByAsync(campaign, entry.Id))!;
        Assert.Equal(new[] { "Attic", "Cellar", "Pier" }, listed.Places);
        Assert.Equal(new[] { "Ambush" }, listed.Encounters);

        var changed = await _service.TakeOffListsAsync(campaign, entry.EntryId);

        Assert.Equal(4, changed); // three places and one plan
        var after = (await _regions.GetVisibleForCampaignAsync(gm)).SelectMany(r => r.Locations).ToDictionary(l => l.Id, l => l.Conditions);
        Assert.Equal(new[] { "Prone" }, after["cellar"]);
        Assert.Equal(new[] { "Prone" }, after["attic"]);
        Assert.Empty(after["pier"]);
        Assert.Equal(new[] { "Blinded" }, after["quay"]);
        var swept = (await _plans.GetAsync(plan.Id, gm))!;
        Assert.Equal(new[] { "Prone" }, swept.Conditions);
        // The sweep is not an edit of the plan: its stamp (a world builder review's guard) is what it was.
        Assert.Equal(stamp, swept.UpdatedAt);
        Assert.Equal(new[] { "Blinded" }, (await _plans.GetAsync(other.Id, gm))!.Conditions);
        Assert.Null(await _service.ListedByAsync(campaign, "no-such-entry"));
        Assert.Equal(0, await _service.TakeOffListsAsync(campaign, entry.EntryId));
    }

    [Fact]
    public async Task AListedRefThatDiffersFromTheEntryIdByMoreThanCase_IsStillFound_AndSwept_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var entry = await ChillAsync(campaign, gm);
        // The engine tells ids apart by their value key, so "-" and "_" are one id; a list written that way names the entry too.
        var spelled = CampaignConditions.ListReference(entry.EntryId.Replace('-', '_').ToUpperInvariant());
        Assert.NotEqual(entry.EntryId, spelled["homebrew:".Length..], StringComparer.OrdinalIgnoreCase);
        Assert.True(CampaignConditions.SameId(entry.EntryId, spelled["homebrew:".Length..]));
        await PlacesAsync(campaign, gm, spelled);
        var plan = await PlanAsync(campaign, gm, "Ambush", spelled, "Prone");

        var listed = (await _service.ListedByAsync(campaign, entry.Id))!;
        Assert.Equal(new[] { "Attic", "Cellar", "Pier" }, listed.Places);
        Assert.Equal(new[] { "Ambush" }, listed.Encounters);

        Assert.Equal(4, await _service.TakeOffListsAsync(campaign, entry.EntryId));
        Assert.Equal(new[] { "Prone" }, (await _plans.GetAsync(plan.Id, gm))!.Conditions);
        Assert.DoesNotContain(spelled, Lists(await _regions.GetVisibleForCampaignAsync(gm)));
    }

    [Fact]
    public async Task ASweepLeavesTheRefsAlone_WhileAnotherEntryWithTheSameSluggedIdSurvives_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var first = await ChillAsync(campaign, gm);
        // Another entry whose id is the same once slugged ("-" and "_" are one id): the refs that name the id name it too.
        var second = new HomebrewEntryDocument
        {
            CampaignId = campaign.Id, SystemId = "srd5e", Type = "condition", EntryId = first.EntryId.Replace('-', '_').ToUpperInvariant(), Name = "Colder chill", Description = "Colder.",
            Properties = new Dictionary<string, object> { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -3L } } }
        };
        // The repository gives a new entry an unused id, so such a pair comes from outside it (an older store, a campaign import): written straight to the store.
        using (var session = _db.Store.OpenAsyncSession())
        {
            await session.StoreAsync(second);
            await session.SaveChangesAsync();
        }

        Assert.NotEqual(first.EntryId, second.EntryId);
        Assert.True(CampaignConditions.SameId(first.EntryId, second.EntryId));
        var reference = CampaignConditions.ListReference(first.EntryId);
        await PlacesAsync(campaign, gm, reference);

        // The first is deleted: its confirm names nothing, and the sweep takes nothing off.
        var listed = (await _service.ListedByAsync(campaign, first.Id))!;
        Assert.False(listed.Any);
        Assert.True(await _homebrew.TryDeleteAsync(first.Id, gm));
        Assert.Equal(0, await _service.TakeOffListsAsync(campaign, first.EntryId));
        Assert.Contains(reference, Lists(await _regions.GetVisibleForCampaignAsync(gm)));

        // The second is the last of its id: now the refs go.
        Assert.True(await _homebrew.TryDeleteAsync(second.Id, gm));
        Assert.Equal(3, await _service.TakeOffListsAsync(campaign, second.EntryId));
        Assert.DoesNotContain(reference, Lists(await _regions.GetVisibleForCampaignAsync(gm)));
    }

    [Fact]
    public async Task ANewConditionOfTheSameName_DoesNotTakeTheIdOfADeletedOneThatAListStillNames_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var old = await ChillAsync(campaign, gm);
        var reference = CampaignConditions.ListReference(old.EntryId);
        var (first, _) = await PlacesAsync(campaign, gm, reference);

        // Deleted and swept; then an undone delete of a place (or a form that was open during it) brings the old reference back.
        Assert.True(await _homebrew.TryDeleteAsync(old.Id, gm));
        await _service.TakeOffListsAsync(campaign, old.EntryId);
        Assert.DoesNotContain(reference, Lists(await _regions.GetVisibleForCampaignAsync(gm)));
        Assert.True(await _regions.UpsertLocationAsync(first.Id, new LocationDocument { Id = "cellar", Name = "Cellar", Visibility = ActorVisibility.Known, Conditions = { reference } }, gm));

        // A new condition with the same name gets another id, so the stale reference does not name it.
        var again = await ChillAsync(campaign, gm);

        Assert.NotEqual(old.EntryId, again.EntryId);
        Assert.Equal(old.EntryId + "-2", again.EntryId);
        var merged = (await _service.MergedAsync(campaign.Id, "srd5e"))!;
        Assert.False(ConditionLists.Resolve(merged, reference).Resolves);
    }

    [Fact]
    public async Task AConditionWhoseNameNoListUses_KeepsItsSlugAsItsId_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        await PlacesAsync(campaign, gm, "homebrew:something-else");

        var entry = await ChillAsync(campaign, gm);

        Assert.Equal("otherworldly-chill", entry.EntryId);
    }

    [Fact]
    public async Task ADeleteAskedAfterNobodyListsIt_HasNothingToName_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var entry = await ChillAsync(campaign, gm);

        var listed = (await _service.ListedByAsync(campaign, entry.Id))!;

        Assert.False(listed.Any);
    }

    // ---- The world builder's removal ----

    private WorldBuilderService Builder()
    {
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var facts = Substitute.For<IFactRepository>();
        facts.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>(), Arg.Any<IReadOnlySet<string>>()).Returns(_ => Array.Empty<FactDocument>().AsEnumerable());
        var library = new CampaignLibrary(Registry, _homebrew, _loader, _service);
        return new WorldBuilderService(_loader, library, _homebrew, wiki, facts, null!, _regions, Substitute.For<ICampaignRepository>(), _actors, null!, conditions: _service);
    }

    [Fact]
    public async Task TheWorldBuildersRemoval_NamesWhatItTakesItOff_RefusesAHeldOneFirst_AndSweepsOnceFree_Async()
    {
        var (campaign, gm, _) = await NewCampaignAsync();
        var entry = await ChillAsync(campaign, gm);
        var reference = CampaignConditions.ListReference(entry.EntryId);
        await PlacesAsync(campaign, gm, reference);
        var plan = await PlanAsync(campaign, gm, "Ambush", reference);
        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaign.Id, Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { Chill } } };
        await _actors.SaveAsync(hero);
        var builder = Builder();
        var proposal = $$"""{"entries": [{"ref": "d", "kind": "edit", "target": "existing:homebrew:condition/{{entry.EntryId}}", "delete": true}]}""";

        // The review card names the places and encounters it will be taken off.
        var check = await builder.CheckAsync(campaign, gm, proposal);
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        var removal = check.Bundle.Drafts.Single();
        Assert.Equal(new[] { "Attic", "Cellar", "Pier", "Ambush" }, removal.TakenOffNames);
        removal.Selected = true;

        // Held: refused, and nothing is taken off anything.
        var refused = await Assert.ThrowsAsync<LocalizedException>(() => builder.SaveAsync(campaign, gm, check.Bundle));
        Assert.Equal(CampaignConditionsService.HeldKey, refused.Key);
        Assert.Contains(reference, Lists(await _regions.GetVisibleForCampaignAsync(gm)));
        Assert.Equal(new[] { reference }, (await _plans.GetAsync(plan.Id, gm))!.Conditions);

        // Free: deleted, and the same sweep as the form's.
        await _actors.UpdateAsync(hero.Id, doc => doc.Sheet.Remove(SheetModel.ConditionsKey));
        var fresh = await builder.CheckAsync(campaign, gm, proposal);
        fresh.Bundle.Drafts.Single().Selected = true;
        await builder.SaveAsync(campaign, gm, fresh.Bundle);

        Assert.Empty(await _homebrew.GetOfTypeForCampaignAsync(campaign.Id, "condition"));
        Assert.DoesNotContain(reference, Lists(await _regions.GetVisibleForCampaignAsync(gm)));
        Assert.Empty((await _plans.GetAsync(plan.Id, gm))!.Conditions);
        Assert.Contains("Prone", Lists(await _regions.GetVisibleForCampaignAsync(gm))); // what else the lists held stays
    }
}
