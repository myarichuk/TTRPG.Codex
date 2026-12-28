using Bunit;
using Codex.Rules.Components;
using Codex.Rules.Models;
using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Microsoft.AspNetCore.Components;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Codex.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The table's roll log names whoever rolled, also an actor retired since: a complex hazard's actor is retired when its encounter ends, and the GM's log must still read
/// "Rolling Stone" for its secret roll, not the actor's id. The console is drawn against a real table (a real runtime manager over the embedded database).</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CombatConsoleRollNamesTests : ComponentTestBase, IClassFixture<RavenDbFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;

    public CombatConsoleRollNamesTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("ConsoleNames_" + Guid.NewGuid());
        _actors = new ActorRepository(_db);
        Services.AddSingleton(_ => _db);
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        Services.AddSingleton<ILogger<CombatConsole>>(NullLogger<CombatConsole>.Instance);
        Services.AddSingleton<ILogger<HazardsTable>>(NullLogger<HazardsTable>.Instance);
    }

    private sealed record Table(CampaignDocument Campaign, CampaignAccess Dm, ActorDocument Pc, ActorDocument Stone, SystemDefinition System, ActorDocument? Scout = null, ActorDocument? Ambusher = null);

    /// <summary>A live table with a player character and a hidden hazard actor that rolled its secret initiative and was then retired. With <paramref name="publicRolls"/>, also a
    /// visible character ("Tam") who rolled a public initiative and was then retired, and a Hidden monster ("Ambusher") that rolled a public initiative.</summary>
    private async Task<Table> OpenAsync(bool publicRolls = false)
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
        var stone = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Rolling Stone", Kind = ActorKind.Monster, Visibility = ActorVisibility.Hidden,
            Hazard = new HazardActorLink { RegionId = "r", LocationId = "p", Entry = "hazard/rolling-stone" },
            Sheet = new Dictionary<string, object> { ["HP"] = 100L, ["HP_Max"] = 100L } };
        ActorDocument? scout = null, ambusher = null;
        var all = new List<ActorDocument> { pc, stone };
        if (publicRolls)
        {
            scout = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Tam", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-2", Visibility = ActorVisibility.Known,
                Sheet = new Dictionary<string, object> { ["HP"] = 9L, ["HP_Max"] = 9L } };
            ambusher = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Ambusher", Kind = ActorKind.Monster, Visibility = ActorVisibility.Hidden,
                Sheet = new Dictionary<string, object> { ["HP"] = 9L, ["HP_Max"] = 9L } };
            all.AddRange(new[] { scout, ambusher });
        }

        foreach (var actor in all)
        {
            ActorSheetSync.ApplySheetToState(actor, system, components);
            await _actors.SaveAsync(actor);
        }

        var runtime = await manager.GetOrStartAsync(campaign, dm);
        await runtime.EnqueueAsync(new JoinInitiativeCommand(stone.Id, "1d20+8", "owner"));
        Assert.True(await manager.TryRetireActorAsync(stone.Id, dm));
        stone.Retired = true;
        if (scout != null && ambusher != null)
        {
            // Public rolls, as the console makes them: Tam's character rolled in the open and was then retired; the Hidden ambusher's roll is public too, but not for a player to see.
            await runtime.EnqueueAsync(new RollInitiativeCommand(scout.Id, "1d20", "player-2"));
            await runtime.EnqueueAsync(new RollInitiativeCommand(ambusher.Id, "1d20", "owner"));
            Assert.True(await manager.TryRetireActorAsync(scout.Id, dm));
            scout.Retired = true;
        }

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
        return new Table(campaign, dm, pc, stone, system, scout, ambusher);
    }

    private IRenderedComponent<CombatConsole> Draw(Table t, IEnumerable<ActorDocument> inPlay, IEnumerable<ActorDocument>? all) => Render<CombatConsole>(p => p
        .Add(x => x.CampaignId, t.Campaign.Id)
        .Add(x => x.Campaign, t.Campaign)
        .Add(x => x.Access, t.Dm)
        .Add(x => x.CurrentUserId, "owner")
        .Add(x => x.Actors, inPlay)
        .Add(x => x.AllActors, all)
        .Add(x => x.Definition, t.System));

    [Fact]
    public async Task ACreatureAddedMidFight_IsInTheOrderAtOnce()
    {
        var t = await OpenAsync();
        ((ContentRegistry)Services.GetRequiredService<IContentRegistry>()).RegisterActor(new ActorDefinition { Id = "ogre", SystemId = "srd5e", Name = "Ogre" }, 0);
        var runtime = await Services.GetRequiredService<CampaignRuntimeManager>().GetOrStartAsync(t.Campaign, t.Dm);
        await runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", "player-1"));
        var cut = Draw(t, new[] { t.Pc }, new[] { t.Pc, t.Stone });
        cut.WaitForElement("#monster-search", Patience).Input("ogre");

        cut.WaitForElement("ul[aria-labelledby=quick-add-creatures-heading] button", Patience).Click();

        cut.WaitForAssertion(() => Assert.Contains(runtime.Snapshot.RollLog, r => r.ActorId != t.Pc.Id && r.ActorId != t.Stone.Id && r.ActorId != null), Patience);
        cut.WaitForAssertion(() => Assert.Contains(runtime.Snapshot.Encounter!.Participants, p => p.ActorId != t.Pc.Id && p.ActorId != t.Stone.Id), Patience);
    }

    [Fact]
    public async Task ARollInTheDiceBox_IsNamedByTheCharacterItsPlayerPlays()
    {
        var t = await OpenAsync();
        var runtime = await Services.GetRequiredService<CampaignRuntimeManager>().GetOrStartAsync(t.Campaign, t.Dm);
        await runtime.EnqueueAsync(new RollDiceCommand("1d20+2", null, "player-1", false));

        var cut = Draw(t, new[] { t.Pc }, new[] { t.Pc, t.Stone });

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(Id("roll-log-entry")), e => e.QuerySelector("strong")!.TextContent == "Mira"), Patience);
    }

    [Fact]
    public async Task TheGms_RollLog_NamesARetiredActorsRoll_NotItsId()
    {
        var t = await OpenAsync();

        var cut = Draw(t, new[] { t.Pc }, new[] { t.Pc, t.Stone });

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("roll-log-entry"))), Patience);
        var entry = cut.Find(Id("roll-log-entry")).TextContent;
        Assert.Contains("Rolling Stone", entry);
        Assert.DoesNotContain(t.Stone.Id, entry);
    }

    // CC4: the console listens for a change of the campaign's rules (and its own conditions) while it is drawn, and stops when it goes.
    [Fact]
    public async Task TheConsole_ListensForRulesChanged_WhileDrawn_AndLetsGoOfItOnDispose()
    {
        var t = await OpenAsync();
        var manager = Services.GetRequiredService<CampaignRuntimeManager>();
        int Listeners() => manager.RulesListeners;
        var before = Listeners();

        var cut = Draw(t, new[] { t.Pc }, new[] { t.Pc, t.Stone });
        cut.WaitForAssertion(() => Assert.Equal(before + 1, Listeners()), Patience);

        await cut.Instance.DisposeAsync();
        Assert.Equal(before, Listeners());
    }

    // CC4: the page hands the console another definition when the campaign's own conditions change; the console builds its engine for it, and of two in quick succession ends on the newer.
    [Fact]
    public async Task TheConsole_BuildsItsEngineForANewDefinition_AndEndsOnTheNewestOfTwo()
    {
        var t = await OpenAsync();
        var cut = Draw(t, new[] { t.Pc }, new[] { t.Pc, t.Stone });
        SystemDefinition? BuiltFor() => (SystemDefinition?)typeof(CombatConsole).GetField("rulesFor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(cut.Instance);
        cut.WaitForAssertion(() => Assert.Same(t.System, BuiltFor()), Patience);

        var second = t.System.Localize("ru");
        var third = t.System.Localize("he");
        Assert.NotSame(second, third);
        cut.Render(p => p.Add(x => x.Definition, second));
        cut.Render(p => p.Add(x => x.Definition, third)); // while the load for the second may still be running

        cut.WaitForAssertion(() => Assert.Same(third, BuiltFor()), Patience);
        // Nothing is left running that would put the older one back.
        await Task.Delay(500);
        Assert.Same(third, BuiltFor());
    }

    [Fact]
    public async Task APlayersRollLog_NeverShowsTheHiddenHazardsSecretRoll_NorItsNameOrId()
    {
        var t = await OpenAsync();

        // A player's lists leave a Hidden actor out altogether, and a secret roll is the GM's.
        var cut = Render<CombatConsole>(p => p
            .Add(x => x.CampaignId, t.Campaign.Id)
            .Add(x => x.Campaign, t.Campaign)
            .Add(x => x.Access, new CampaignAccess(t.Campaign.Id, "player-1", CampaignRole.Player))
            .Add(x => x.CurrentUserId, "player-1")
            .Add(x => x.Actors, new[] { t.Pc })
            .Add(x => x.AllActors, new[] { t.Pc })
            .Add(x => x.Definition, t.System));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("table-card"))), Patience);
        Assert.Empty(cut.FindAll(Id("roll-log-entry")));
        Assert.DoesNotContain("Rolling Stone", cut.Markup);
        Assert.DoesNotContain(t.Stone.Id, cut.Markup);
    }

    private IRenderedComponent<CombatConsole> DrawForPlayer(Table t, IEnumerable<ActorDocument> inPlay, IEnumerable<ActorDocument> all) => Render<CombatConsole>(p => p
        .Add(x => x.CampaignId, t.Campaign.Id)
        .Add(x => x.Campaign, t.Campaign)
        .Add(x => x.Access, new CampaignAccess(t.Campaign.Id, "player-1", CampaignRole.Player))
        .Add(x => x.CurrentUserId, "player-1")
        .Add(x => x.Actors, inPlay)
        .Add(x => x.AllActors, all)
        .Add(x => x.Definition, t.System));

    [Fact]
    public async Task APlayersRollLog_NamesAPublicRollOfAVisibleActorRetiredSince_NotItsId()
    {
        var t = await OpenAsync(publicRolls: true);

        // Tam is retired, so the player's list of actors in play leaves them out; the full list the repository gives a player still has them.
        var cut = DrawForPlayer(t, new[] { t.Pc }, new[] { t.Pc, t.Scout! });

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("roll-log-entry"))), Patience);
        var entry = cut.Find(Id("roll-log-entry")).TextContent;
        Assert.Contains("Tam", entry);
        Assert.DoesNotContain(t.Scout!.Id, entry);
    }

    private IRenderedComponent<CombatConsole> DrawQuickAdd(Table t, List<Flash> said) => Render<CombatConsole>(p => p
        .Add(x => x.CampaignId, t.Campaign.Id)
        .Add(x => x.Campaign, t.Campaign)
        .Add(x => x.Access, t.Dm)
        .Add(x => x.CurrentUserId, "owner")
        .Add(x => x.Actors, new[] { t.Pc })
        .Add(x => x.AllActors, new[] { t.Pc })
        .Add(x => x.Definition, t.System)
        .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, f => said.Add(f))));

    [Fact]
    public async Task QuickAddOfACreatureInRussian_SaysItsRussianName_WhileTheActorKeepsTheEnglishOne()
    {
        Services.AddSingleton(Localizer.For("ru"));
        var t = await OpenAsync();
        var registry = (ContentRegistry)Services.GetRequiredService<IContentRegistry>();
        var type = t.System.EntityTypes.First(x => x.ActorBlueprint).Type;
        registry.RegisterEntry(new ContentEntry { Id = "quick-goblin", Type = type, Name = "Quick Goblin", SystemId = "srd5e", PackId = "p" }, 0);
        registry.RegisterActor(new ActorDefinition { Id = "quick-goblin", SystemId = "srd5e", PackId = "p", Name = "Quick Goblin", Tags = new List<string> { "monster" } }, 0);
        registry.RegisterTranslation("srd5e", type, "quick-goblin", "ru", "p-ru", new Dictionary<string, object> { ["name"] = "Быстрый гоблин" });
        var said = new List<Flash>();
        var cut = DrawQuickAdd(t, said);
        cut.WaitForElement("#monster-search", Patience);

        cut.Find("#monster-search").Input("Quick");
        cut.WaitForElement("button[aria-label*='Быстрый гоблин']", Patience).Click();

        cut.WaitForAssertion(() => Assert.Single(said), Patience);
        // The name the GM reads is Russian; the public name players see is the actor's stored one.
        Assert.Contains("Добавлено существо: Быстрый гоблин.", said[0].Text);
        Assert.Contains("по имени «Quick Goblin»", said[0].Text);
        var made = (await _actors.GetVisibleForCampaignAsync(t.Dm)).Single(a => a.BlueprintId == "srd5e:quick-goblin");
        Assert.Equal("Quick Goblin", made.Name);
    }

    [Fact]
    public async Task QuickAddOfAHazardInRussian_SaysItsRussianName_WhileTheActorKeepsTheEnglishOne()
    {
        Services.AddSingleton(Localizer.For("ru"));
        var t = await OpenAsync();
        var registry = (ContentRegistry)Services.GetRequiredService<IContentRegistry>();
        var type = t.System.EntityTypes.First(x => x.Hazard != null).Type;
        registry.RegisterEntry(new ContentEntry { Id = "quick-stone", Type = type, Name = "Quick Stone", SystemId = "srd5e", PackId = "p" }, 0);
        registry.RegisterActor(new ActorDefinition
        {
            Id = "quick-stone", SystemId = "srd5e", PackId = "p", Name = "Quick Stone", Tags = new List<string> { "hazard" },
            Properties = new Dictionary<string, object> { ["complex"] = true, ["initiative"] = 8L }
        }, 0);
        registry.RegisterTranslation("srd5e", type, "quick-stone", "ru", "p-ru", new Dictionary<string, object> { ["name"] = "Быстрый камень" });
        var said = new List<Flash>();
        var cut = DrawQuickAdd(t, said);
        cut.WaitForElement("#monster-search", Patience);

        cut.Find("#monster-search").Input("Quick");
        cut.WaitForElement("button[aria-label*='Быстрый камень']", Patience).Click();

        cut.WaitForAssertion(() => Assert.Single(said), Patience);
        Assert.Contains("Быстрый камень", said[0].Text);
        Assert.DoesNotContain("Quick Stone", said[0].Text);
        var made = (await _actors.GetVisibleForCampaignAsync(t.Dm)).Single(a => a.Hazard?.Entry == $"{type}/quick-stone");
        Assert.Equal("Quick Stone", made.Name);
    }

    [Fact]
    public async Task APlayersRollLog_NeverShowsAPublicRollOfAHiddenActor_NorItsNameOrId()
    {
        var t = await OpenAsync(publicRolls: true);

        // The repository leaves a Hidden actor out of a player's lists altogether, so it is in neither of them.
        var cut = DrawForPlayer(t, new[] { t.Pc }, new[] { t.Pc, t.Scout! });

        // Only Tam's roll is there: the ambusher's public roll is not listed at all, not even as "someone unseen".
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(Id("roll-log-entry"))), Patience);
        Assert.Contains("Tam", cut.Find(Id("roll-log-entry")).TextContent);
        Assert.DoesNotContain("Ambusher", cut.Markup);
        Assert.DoesNotContain(t.Ambusher!.Id, cut.Markup);
        Assert.DoesNotContain("Rolling Stone", cut.Markup);
        Assert.DoesNotContain(t.Stone.Id, cut.Markup);
    }

    // Round 1 of the simulated players: a player had to ask the GM to roll their initiative.
    [Fact]
    public async Task APlayer_RollsTheirOwnCharacterIn_OnceTheFightHasBegun_AndOnlyOnce()
    {
        var t = await OpenAsync(publicRolls: true); // the ambusher is in the order
        var runtime = Services.GetRequiredService<CampaignRuntimeManager>().TryGet(t.Campaign.Id)!;
        var cut = DrawForPlayer(t, new[] { t.Pc }, new[] { t.Pc });

        cut.WaitForElement(Id("table-roll-initiative"), Patience).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll(Id("table-roll-initiative")));
            Assert.Single(cut.FindAll($"{Id("table-card-initiative")} {Id("roll-beside")}"));
        }, Patience);
        var roll = runtime.Snapshot.Encounter!.Participants.Single(p => p.ActorId == t.Pc.Id).InitiativeRoll;

        // A second tap that was already on its way, or a second phone: refused by the table, whatever the page shows.
        await runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d1+99", "player-1") { ByPlayer = true });
        Assert.Equal(roll, runtime.Snapshot.Encounter!.Participants.Single(p => p.ActorId == t.Pc.Id).InitiativeRoll);
    }

    [Fact]
    public async Task APlayer_CannotStartAFight_RollForSomeoneElse_OrRollBackInAfterTheGmTookThemOut()
    {
        var t = await OpenAsync(publicRolls: true);
        var runtime = Services.GetRequiredService<CampaignRuntimeManager>().TryGet(t.Campaign.Id)!;
        bool InOrder() => runtime.Snapshot.Encounter?.Participants.Any(p => p.ActorId == t.Pc.Id) == true;
        Task Try(string user = "player-1") => runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", user) { ByPlayer = true });

        await Try("player-2");
        Assert.False(InOrder());

        await Try();
        Assert.True(InOrder());
        await runtime.EnqueueAsync(new RemoveParticipantCommand(t.Pc.Id));
        await Try();
        Assert.False(InOrder());
        var cut = DrawForPlayer(t, new[] { t.Pc }, new[] { t.Pc });
        cut.WaitForElement(Id("table-card"), Patience);
        Assert.Empty(cut.FindAll(Id("table-roll-initiative")));

        // The GM puts them back; once that is so, the list forgets them.
        await runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", "owner"));
        Assert.True(InOrder());
        Assert.Empty(runtime.Snapshot.Encounter!.TakenOut!);

        await runtime.EnqueueAsync(new EndEncounterCommand());
        await Try();
        Assert.False(InOrder());
    }
}
