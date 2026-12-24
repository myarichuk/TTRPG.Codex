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

/// <summary>CC5 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (4.2): a moment that is not a rest is the party bar's button, and a condition that ends at it matters to whoever holds it, a monster too.
/// With no player character holding a dawn counter the bar had no Dawn button at all, and a goblin's "until dawn" never ended.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CombatConsoleMomentEndingTests : ComponentTestBase, IClassFixture<RavenDbFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;

    public CombatConsoleMomentEndingTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("ConsoleMoment_" + Guid.NewGuid());
        _actors = new ActorRepository(_db);
        Services.AddSingleton(_ => _db);
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        Services.AddSingleton<ILogger<CombatConsole>>(NullLogger<CombatConsole>.Instance);
        Services.AddSingleton<ILogger<HazardsTable>>(NullLogger<HazardsTable>.Instance);
    }

    private async Task<(CampaignRuntime Runtime, CampaignDocument Campaign, CampaignAccess Dm, ActorDocument Pc, ActorDocument Goblin, SystemDefinition System)> OpenAsync()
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
        var system = loader.GetDefinition("srd5e")!;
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
        await runtime.EnqueueAsync(new JoinInitiativeCommand(pc.Id, "1d20", "owner"));
        await runtime.EnqueueAsync(new JoinInitiativeCommand(goblin.Id, "1d20", "owner"));

        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<HomebrewEntryDocument>().AsEnumerable());
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var regions = Substitute.For<IRegionRepository>();
        regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<RegionDocument>().AsEnumerable());
        var registry = new ContentRegistry();
        var library = new CampaignLibrary(registry, homebrew, loader);
        var cast = new CastService(manager, registry, components, loader, _actors, wiki);
        Services.AddSingleton(new PreparedEncounterService(new MemoryPlans(), regions, _actors, library, registry, cast, manager));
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

    [Fact]
    public async Task AGoblinHoldingAnUntilDawnStatus_MakesTheDawnButtonShow_AndTheMomentReachesIt()
    {
        var t = await OpenAsync();
        var cut = Draw(t.Campaign, t.Dm, t.System, t.Pc, t.Goblin);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("table-card"))), Patience);
        Assert.Empty(cut.FindAll(Id("party-dawn"))); // nothing at the table needs dawn

        await t.Runtime.EnqueueAsync(new AddStatusEffectCommand(t.Goblin.Id, "Dazzled", string.Empty, 0, EffectExpiry.EndOfTurn, t.Goblin.Id, EndsAt: new EffectEnd("dawn")));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("party-dawn"))), Patience);
        cut.Find(Id("party-dawn")).Click();

        cut.WaitForAssertion(() => Assert.DoesNotContain(t.Runtime.Snapshot.Actor(t.Goblin.Id)!.Effects, e => e.EffectId == "Dazzled"), Patience);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(Id("party-dawn"))), Patience);
    }
}
