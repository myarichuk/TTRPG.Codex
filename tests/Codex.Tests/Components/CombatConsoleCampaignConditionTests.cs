using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// CC6 of docs/CAMPAIGN_CONDITIONS_DESIGN.md at the whole console: the GM picks a campaign condition for a monster from its own panel and leaves "Lasts" where the entry puts it,
/// the table takes the entry's ending, and the monster's own rest button (the console hands every panel the table's rests: a full rest, not the party bar's) ends it. A condition with no
/// <c>ends</c> is indefinite. RavenDB underneath, as <see cref="CombatConsoleMomentEndingTests"/>.
/// </summary>
[Collection("RavenDb")]
public class CombatConsoleCampaignConditionTests : ComponentTestBase, IClassFixture<RavenDbFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private const string Chill = "Otherworldly chill";
    private const string Homesick = "Homesick";

    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;
    private readonly MemoryPlans _plans = new();
    private readonly List<RegionDocument> _regionList = new();

    public CombatConsoleCampaignConditionTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("ConsoleCampaignCondition_" + Guid.NewGuid());
        _actors = new ActorRepository(_db);
        Services.AddSingleton(_ => _db);
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        Services.AddSingleton<ILogger<CombatConsole>>(NullLogger<CombatConsole>.Instance);
        Services.AddSingleton<ILogger<HazardsTable>>(NullLogger<HazardsTable>.Instance);
    }

    private async Task<(CampaignRuntime Runtime, CampaignDocument Campaign, CampaignAccess Dm, ActorDocument Pc, ActorDocument Goblin, SystemDefinition System)> OpenAsync(bool join = true)
    {
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var sessions = new RavenSessionRepository(_db);
        var encounters = new RavenEncounterRepository(_db);
        var hooks = new CampaignLifecycleHooks();
        var campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), _actors, sessions, new RavenNoteRepository(_db), new RegionRepository(_db),
            new FactRepository(_db), new RavenHomebrewRepository(_db), encounters, lifecycle: hooks);
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, components, Substitute.For<IContentPackLoader>());
        await loader.LoadAndInitializeAsync(Path.Combine(TestPaths.ContentRoot, "systems"));
        var book = loader.GetDefinition("srd5e")!;
        var system = book.WithCampaignConditions(new[]
        {
            (new CampaignConditionDefinition { EntryId = "chill", Name = Chill, Ends = new ConditionEnding { Moment = "Long Rest" } }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "homesick", Name = Homesick }, new ConditionEffectDefinition())
        });
        var manager = new CampaignRuntimeManager(_actors, sessions, campaigns, encounters, components, loader, NullLoggerFactory.Instance, hooks);

        var campaignId = Guid.NewGuid().ToString();
        var campaign = new CampaignDocument { Id = campaignId, OwnerId = "owner", Name = "Salt", SystemId = "srd5e" };
        await campaigns.SaveAsync(campaign);
        var dm = new CampaignAccess(campaignId, "owner", CampaignRole.DM);
        var pc = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Mira", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-1", Visibility = ActorVisibility.Known,
            Sheet = new Dictionary<string, object> { ["HP"] = 12L, ["HP_Max"] = 12L, ["dex"] = 14L } };
        var goblin = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Goblin", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known,
            Sheet = new Dictionary<string, object> { ["HP"] = 7L, ["HP_Max"] = 7L } };
        foreach (var actor in new[] { pc, goblin })
        {
            ActorSheetSync.ApplySheetToState(actor, system, components);
            await _actors.SaveAsync(actor);
        }

        var runtime = await manager.GetOrStartAsync(campaign, dm);
        // The table takes the campaign's conditions, as the console does when the campaign saves one (CC4).
        await runtime.EnqueueAsync(new UseDefinitionCommand(system));
        if (join)
        {
            await runtime.EnqueueAsync(new JoinInitiativeCommand(pc.Id, "1d20", "owner"));
            await runtime.EnqueueAsync(new JoinInitiativeCommand(goblin.Id, "1d20", "owner"));
        }

        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<HomebrewEntryDocument>().AsEnumerable());
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var regions = Substitute.For<IRegionRepository>();
        regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => _regionList.ToList().AsEnumerable());
        var registry = new ContentRegistry();
        var library = new CampaignLibrary(registry, homebrew, loader);
        var cast = new CastService(manager, registry, components, loader, _actors, wiki);
        Services.AddSingleton(new PreparedEncounterService(_plans, regions, _actors, library, registry, cast, manager));
        Services.AddSingleton(manager);
        Services.AddSingleton<ISystemCatalog>(new NoOpSystemCatalog());
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(library);
        Services.AddSingleton(components);
        Services.AddSingleton<IActorRepository>(_actors);
        Services.AddSingleton<ISessionRepository>(sessions);
        Services.AddSingleton(regions);
        _ = Services.GetRequiredService<RavenDbService>();
        return (runtime, campaign, dm, pc, goblin, system);
    }

    private IRenderedComponent<CombatConsole> Draw(CampaignDocument campaign, CampaignAccess dm, SystemDefinition system, params ActorDocument[] actors) => Render<CombatConsole>(p => p
        .Add(x => x.CampaignId, campaign.Id)
        .Add(x => x.Campaign, campaign)
        .Add(x => x.Access, dm)
        .Add(x => x.CurrentUserId, "owner")
        .Add(x => x.Actors, actors)
        .Add(x => x.AllActors, actors)
        .Add(x => x.Definition, system));

    private static void OpenPanelOf(IRenderedComponent<CombatConsole> cut, ActorDocument actor) =>
        cut.Find($"[data-testid='participant-row'][data-actor-id='{actor.Id}'] [data-testid='select-participant']").Click();

    [Fact]
    public async Task AMonstersPanel_AddsACampaignConditionAtItsDefault_AndTheMonstersOwnLongRestButtonEndsIt()
    {
        var t = await OpenAsync();
        var cut = Draw(t.Campaign, t.Dm, t.System, t.Pc, t.Goblin);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("table-card"))), Patience);
        OpenPanelOf(cut, t.Goblin);

        // Left where the entry puts it: the table takes the entry's own ending.
        cut.Find(Id("condition-input")).Input(Chill);
        Assert.Equal("moment:Long Rest", cut.Find(Id("condition-lasts-select")).GetAttribute("value"));
        await cut.Find(Id("condition-add-btn")).ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Chill), Patience);
        var status = Assert.Single(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Chill);
        Assert.Equal(new EffectEnd("Long Rest"), status.EndsAt);
        Assert.True(status.IsIndefinite);

        // The monster's own panel carries the rest: a full rest of this creature only, with no party bar involved.
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("rest-long-rest"))), Patience);
        cut.Find(Id("rest-long-rest")).Click();

        cut.WaitForAssertion(() => Assert.DoesNotContain(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Chill), Patience);
    }

    /// <summary>CC9: a fight started from a prepared encounter at a place offers what the plan, the place and the place around it list, to the GM only, and a press adds it with the entry's own ending.</summary>
    [Fact]
    public async Task ASceneStartedFromAPlan_OffersWhatItsPlanAndPlacesList_ToTheGm_AndAPressAddsItAtItsDefault()
    {
        var t = await OpenAsync(join: false);
        var wood = new LocationDocument { Id = "wood", Name = "Greywood", Conditions = { Homesick, "homebrew:homesick", "Blinded" } };
        var glade = new LocationDocument { Id = "glade", Name = "Glade", ParentId = "wood", Conditions = { "homebrew:gone-for-good", "Prone" } };
        _regionList.Add(new RegionDocument { Id = "r1", CampaignId = t.Campaign.Id, Name = "Vale", Locations = { wood, glade } });
        var plan = new PreparedEncounterDocument { Id = "preparedencounters/plan-1", CampaignId = t.Campaign.Id, Name = "Glade ambush", Conditions = { "homebrew:chill", "Prone" } };
        _plans.Held[plan.Id] = plan;
        await t.Runtime.EnqueueAsync(new StartPreparedEncounterCommand(plan.Id, plan.Name, "glade", "Glade", new[] { t.Goblin.Id, t.Pc.Id }, "owner"));
        // Not the table's state: what the scene lists is nowhere in the snapshot the table (and every player) shares.
        Assert.Equal(("glade", plan.Id), (t.Runtime.ActiveEncounter!.LocationId, t.Runtime.ActiveEncounter.PreparedEncounterId));
        var cut = Draw(t.Campaign, t.Dm, t.System, t.Pc, t.Goblin);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("table-card"))), Patience);
        OpenPanelOf(cut, t.Goblin);

        var row = cut.WaitForElement(Id("scene-suggestions"), Patience);

        Assert.Equal("group", row.GetAttribute("role"));
        Assert.Contains("Glade ambush", cut.Find(Id("scene-label")).TextContent); // the plan's name, not the place's
        // The plan's, then the glade's, then the wood's; a deleted entry skipped, a repeat once.
        var names = cut.FindAll(Id("scene-suggestion")).Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(new[] { Chill, "Prone", Homesick, "Blinded" }, names);
        await cut.FindAll(Id("scene-suggestion")).First(b => b.TextContent.Trim() == Chill).ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Chill), Patience);
        Assert.Equal(new EffectEnd("Long Rest"), Assert.Single(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Chill).EndsAt);
        // The console has built its scene and a press has landed; "Blinded" was only listed, never added, and the shared state (what every player is sent) never carries a list.
        Assert.DoesNotContain("Blinded", System.Text.Json.JsonSerializer.Serialize(t.Runtime.Snapshot));

        // A player's console of the same fight has no row: what the scene lists is the GM's.
        var player = Render<CombatConsole>(p => p
            .Add(x => x.CampaignId, t.Campaign.Id).Add(x => x.Campaign, t.Campaign)
            .Add(x => x.Access, new CampaignAccess(t.Campaign.Id, "player-1", CampaignRole.Player)).Add(x => x.CurrentUserId, "player-1")
            .Add(x => x.Actors, new[] { t.Pc, t.Goblin }).Add(x => x.AllActors, new[] { t.Pc, t.Goblin }).Add(x => x.Definition, t.System));
        player.WaitForAssertion(() => Assert.NotEmpty(player.FindAll(Id("table-card"))), Patience);
        // The command panel is the GM's alone: the table gives a player no select button on their own character's row, so no panel (and no row of the scene) can open for them.
        var ownRow = player.Find($"[data-testid='participant-row'][data-actor-id='{t.Pc.Id}']");
        Assert.Empty(ownRow.QuerySelectorAll("[data-testid='select-participant']"));
        Assert.Empty(player.FindAll(Id("command-panel")));
        Assert.Empty(player.FindAll(Id("scene-suggestions")));
        Assert.DoesNotContain("Blinded", player.Markup); // nor does the scene's list show anywhere else on a player's table
    }

    [Fact]
    public async Task AFightWithoutAPlanOrPlace_OffersNoSuggestions_ToTheGm()
    {
        var t = await OpenAsync();
        var plain = Draw(t.Campaign, t.Dm, t.System, t.Pc, t.Goblin);
        plain.WaitForAssertion(() => Assert.NotEmpty(plain.FindAll(Id("table-card"))), Patience);
        OpenPanelOf(plain, t.Goblin);
        // The panel is open and the refresh a click forces has had time to run (it reads the plan and the places, then renders); the encounter was joined by hand: no place, no plan.
        plain.WaitForAssertion(() => Assert.NotEmpty(plain.FindAll(Id("condition-input"))), Patience);
        await Task.Delay(500);
        Assert.Empty(plain.FindAll(Id("scene-suggestions")));
    }

    [Fact]
    public async Task ACampaignConditionWithNoEnds_LeftAtItsDefault_IsIndefinite_WhereAStaleOneRoundWithTheFlagWouldNotBe()
    {
        var t = await OpenAsync();
        var cut = Draw(t.Campaign, t.Dm, t.System, t.Pc, t.Goblin);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("table-card"))), Patience);
        OpenPanelOf(cut, t.Goblin);

        cut.Find(Id("condition-input")).Input(Homesick);
        Assert.Equal("removed", cut.Find(Id("condition-lasts-select")).GetAttribute("value"));
        await cut.Find(Id("condition-add-btn")).ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Homesick), Patience);
        var status = Assert.Single(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == Homesick);
        Assert.True(status.IsIndefinite);
        Assert.Null(status.EndsAt);

        // Why the panel sends rounds 0 with it: the flag replaces Rounds only when the entry has an ending, so a stale 1 would have made this a one-round status.
        await t.Runtime.EnqueueAsync(new AddStatusEffectCommand(t.Pc.Id, Homesick, string.Empty, 1, EffectExpiry.EndOfTurn, t.Pc.Id, UseDefaultEnding: true));
        Assert.Equal(1, Assert.Single(t.Runtime.Snapshot.Actor(t.Pc.Id)!.Effects, e => e.EffectId == Homesick).RoundsRemaining);
    }
}
