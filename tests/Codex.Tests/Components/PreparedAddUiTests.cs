using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// Adding a prepared encounter to the fight under way (ENCOUNTER_BUILDER_DESIGN.md 21), from the table: the console's "Add an encounter" toggle (the game master's, while a
/// fight runs), the picker in add mode (its words, its confirm and the call it makes), the add picker going when the fight ends, and focus returning to the order's heading.
/// A real table: a real runtime manager over the embedded database, so the messages are the ones a game master reads.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class PreparedAddUiTests : ComponentTestBase, IClassFixture<RavenDbFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;
    private readonly List<Flash> _messages = new();
    private int _started;

    private sealed record Table(PreparedEncounterService Service, CampaignRuntimeManager Manager, MemoryPlans Plans, CampaignDocument Campaign, CampaignAccess Dm, ActorDocument Pc,
        ActorDocument Npc, SystemDefinition System);

    public PreparedAddUiTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("AddUi_" + Guid.NewGuid());
        _actors = new ActorRepository(_db);
        // The container disposes what it built, so the database goes with the test.
        Services.AddSingleton(_ => _db);
        Services.AddSingleton<ILogger<PreparedEncounterPicker>>(NullLogger<PreparedEncounterPicker>.Instance);
        Services.AddSingleton<ILogger<CombatConsole>>(NullLogger<CombatConsole>.Instance);
        Services.AddSingleton<ILogger<HazardsTable>>(NullLogger<HazardsTable>.Instance);
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
    }

    private async Task<Table> OpenAsync()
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
        var npc = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Wendel Tarr", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known,
            Sheet = new Dictionary<string, object> { ["HP"] = 9L, ["HP_Max"] = 9L, ["dex"] = 12L } };
        foreach (var actor in new[] { pc, npc })
        {
            ActorSheetSync.ApplySheetToState(actor, system, components);
            await _actors.SaveAsync(actor);
        }

        await manager.GetOrStartAsync(campaign, dm);

        var homebrew = Substitute.For<IHomebrewRepository>();
        var brews = new List<HomebrewEntryDocument>
        {
            new() { CampaignId = campaignId, SystemId = "srd5e", Type = "monster", EntryId = "bandit", Name = "Bandit", Properties = { ["hitPoints"] = 11L, ["dexterity"] = 14L } }
        };
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => brews.AsEnumerable());
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var regions = Substitute.For<IRegionRepository>();
        regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<RegionDocument>().AsEnumerable());
        var registry = new ContentRegistry();
        var library = new CampaignLibrary(registry, homebrew, loader);
        var cast = new CastService(manager, registry, components, loader, _actors, wiki);
        var plans = new MemoryPlans();
        var service = new PreparedEncounterService(plans, regions, _actors, library, registry, cast, manager);
        Services.AddSingleton(service);
        Services.AddSingleton(manager);
        Services.AddSingleton<ISystemCatalog>(new NoOpSystemCatalog());
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(library);
        Services.AddSingleton(components);
        Services.AddSingleton<IActorRepository>(_actors);
        Services.AddSingleton<ISessionRepository>(sessions);
        Services.AddSingleton(regions);
        // Resolved once, so the container owns it and disposes it with the test.
        _ = Services.GetRequiredService<RavenDbService>();
        return new Table(service, manager, plans, campaign, dm, pc, npc, system);
    }

    private static PreparedLine Bandits(int count) => new()
    {
        Kind = PreparedLineKind.Creature, EntryType = "monster", EntryId = "bandit", IsHomebrew = true, Name = "Bandit", Count = count
    };

    private static async Task<PreparedEncounterDocument> PlanAsync(Table t, string name, params PreparedLine[] lines)
    {
        var plan = new PreparedEncounterDocument { CampaignId = t.Campaign.Id, Name = name, Status = PreparedStatus.Ready, Lines = lines.ToList() };
        Assert.True(await t.Plans.SaveAsync(plan, t.Dm));
        return plan;
    }

    /// <summary>A fight under way: the player character has rolled initiative.</summary>
    private static Task RunFightAsync(Table t) => t.Manager.TryGet(t.Campaign.Id)!.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", "owner"));

    // ---- The picker in add mode ----

    private IRenderedComponent<PreparedEncounterPicker> DrawPicker(Table t)
    {
        var cut = Render<PreparedEncounterPicker>(p => p
            .Add(x => x.Campaign, t.Campaign)
            .Add(x => x.Access, t.Dm)
            .Add(x => x.AddToRunning, true)
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, f => _messages.Add(f)))
            .Add(x => x.OnStarted, EventCallback.Factory.Create(this, () => _started++)));
        cut.WaitForState(() => cut.FindAll(Id("start-prepared-plan")).Count > 0, Patience);
        return cut;
    }

    private static void Confirm(IRenderedComponent<PreparedEncounterPicker> cut)
    {
        cut.Find(Id("start-prepared-plan")).Click();
        cut.WaitForState(() => cut.FindAll(Id("confirm-accept")).Count > 0, Patience);
    }

    [Fact]
    public async Task ThePicker_InAddMode_WordsItsButtonsAndConfirmForAdding_AndAddsToTheFight()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(2));
        await RunFightAsync(t);
        var cut = DrawPicker(t);

        Assert.Equal("Add Ambush to the fight", cut.Find(Id("start-prepared-plan")).GetAttribute("aria-label"));
        Confirm(cut);

        Assert.Equal("Add an encounter to the fight", cut.Find(".dialog-body h2").TextContent);
        Assert.Equal("Add Ambush to the fight? 2 creatures join and roll initiative. The fight keeps its place.", cut.Find(".dialog-body p").TextContent);
        Assert.Equal("Add", cut.Find(Id("confirm-accept")).TextContent.Trim());
        cut.Find(Id("confirm-accept")).Click();

        cut.WaitForAssertion(() => Assert.Equal(1, _started), Patience);
        var said = Assert.Single(_messages);
        Assert.Equal(FlashTone.Success, said.Tone);
        Assert.Equal("Ambush joined the fight.", said.Text);
        Assert.Equal(3, t.Manager.TryGet(t.Campaign.Id)!.ActiveEncounter!.Participants.Count);
    }

    [Fact]
    public async Task ThePicker_InAddMode_SaysWhyWhenNoFightRuns_AndMakesNothing()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(2));
        var cut = DrawPicker(t);

        Confirm(cut);
        cut.Find(Id("confirm-accept")).Click();

        cut.WaitForAssertion(() => Assert.Single(_messages), Patience);
        Assert.Equal(FlashTone.Error, _messages[0].Tone);
        Assert.Equal("There is no fight to add to.", _messages[0].Text);
        Assert.Equal(0, _started);
        Assert.Null(t.Manager.TryGet(t.Campaign.Id)!.ActiveEncounter);
        Assert.DoesNotContain((await _actors.GetVisibleForCampaignAsync(t.Dm)), a => a.Name.StartsWith("Bandit"));
    }

    [Fact]
    public async Task ThePicker_InAddMode_NamesWhoWasAlreadyInTheFight()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1), EncounterWorld.Cast(t.Npc.Id, t.Npc.Name));
        await t.Manager.TryGet(t.Campaign.Id)!.EnqueueAsync(new RollInitiativeCommand(t.Npc.Id, "1d20", "owner"));
        var cut = DrawPicker(t);

        Confirm(cut);
        cut.Find(Id("confirm-accept")).Click();

        cut.WaitForAssertion(() => Assert.Equal(2, _messages.Count), Patience);
        Assert.Equal("Ambush joined the fight.", _messages[0].Text);
        Assert.Equal(FlashTone.Info, _messages[1].Tone);
        Assert.Equal("Already in the fight: Wendel Tarr.", _messages[1].Text);
        Assert.Equal(1, _started);
    }

    [Fact]
    public async Task TheConfirm_LeavesOutACastMemberAlreadyFighting_AndNamesThem()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1), EncounterWorld.Cast(t.Npc.Id, t.Npc.Name));
        await RunFightAsync(t);
        var cut = DrawPicker(t);

        // Wendel is not in the order yet: both join, and nobody is named.
        Confirm(cut);
        Assert.Equal("Add Ambush to the fight? 2 creatures join and roll initiative. The fight keeps its place.", cut.Find(".dialog-body p").TextContent);
        cut.Find(".dialog-actions button").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(Id("confirm-accept"))), Patience);

        // Once Wendel is fighting, the count is the one who will join, and the sentence says who is already in.
        await t.Manager.TryGet(t.Campaign.Id)!.EnqueueAsync(new RollInitiativeCommand(t.Npc.Id, "1d20", "owner"));
        Confirm(cut);
        Assert.Equal("Add Ambush to the fight? One creature joins and rolls initiative. The fight keeps its place. Already in the fight: Wendel Tarr.", cut.Find(".dialog-body p").TextContent);
    }

    [Fact]
    public async Task WhenEveryoneInThePlanIsAlreadyFighting_NoConfirmIsAsked_AndTheGmIsToldWhy()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Just Wendel", EncounterWorld.Cast(t.Npc.Id, t.Npc.Name));
        await RunFightAsync(t);
        await t.Manager.TryGet(t.Campaign.Id)!.EnqueueAsync(new RollInitiativeCommand(t.Npc.Id, "1d20", "owner"));
        var cut = DrawPicker(t);

        cut.Find(Id("start-prepared-plan")).Click();

        cut.WaitForAssertion(() => Assert.Equal(2, _messages.Count), Patience);
        Assert.Empty(cut.FindAll(Id("confirm-accept")));
        Assert.Equal(FlashTone.Error, _messages[0].Tone);
        Assert.Equal("Nobody in this encounter could join the fight.", _messages[0].Text);
        Assert.Equal("Already in the fight: Wendel Tarr.", _messages[1].Text);
        Assert.Equal(0, _started);
        Assert.Equal(2, t.Manager.TryGet(t.Campaign.Id)!.ActiveEncounter!.Participants.Count);
    }

    [Fact]
    public async Task ADialogThatGoesAwayWhileAsking_AnswersNo_SoItsCallerIsNotLeftWaiting()
    {
        var cut = Render<ConfirmDialog>();
        var asking = cut.InvokeAsync(() => cut.Instance.ShowAsync("Title", "Body"));
        cut.WaitForState(() => cut.FindAll(Id("confirm-accept")).Count > 0, Patience);
        Assert.False(asking.IsCompleted);

        cut.Instance.Dispose();

        Assert.False(await asking.WaitAsync(Patience));
    }

    // ---- The console ----

    private IRenderedComponent<CombatConsole> DrawConsole(Table t, CampaignAccess? access = null) => Render<CombatConsole>(p => p
        .Add(x => x.CampaignId, t.Campaign.Id)
        .Add(x => x.Campaign, t.Campaign)
        .Add(x => x.Access, access ?? t.Dm)
        .Add(x => x.CurrentUserId, access?.UserId ?? "owner")
        .Add(x => x.Actors, new[] { t.Pc })
        .Add(x => x.AllActors, new[] { t.Pc })
        .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, f => _messages.Add(f)))
        .Add(x => x.Definition, t.System));

    [Fact]
    public async Task TheAddToggle_ShowsOnlyForTheGm_WhileAFightRuns()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1));

        // No fight: the bar offers the starts, and no add.
        var idle = DrawConsole(t);
        idle.WaitForAssertion(() => Assert.NotEmpty(idle.FindAll(Id("start-prepared"))), Patience);
        Assert.Empty(idle.FindAll(Id("add-prepared")));

        await RunFightAsync(t);

        var gm = DrawConsole(t);
        gm.WaitForAssertion(() => Assert.NotEmpty(gm.FindAll(Id("add-prepared"))), Patience);
        var toggle = gm.Find(Id("add-prepared"));
        Assert.Equal("Add an encounter", toggle.TextContent.Trim());
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        Assert.Equal("prepared-encounters", toggle.GetAttribute("aria-controls"));
        // The starts are not offered while a fight runs.
        Assert.Empty(gm.FindAll(Id("start-prepared")));

        var player = DrawConsole(t, new CampaignAccess(t.Campaign.Id, "player-1", CampaignRole.Player));
        player.WaitForAssertion(() => Assert.NotEmpty(player.FindAll(Id("initiative-header"))), Patience);
        Assert.Empty(player.FindAll(Id("add-prepared")));
        Assert.Empty(player.FindAll(Id("prepared-encounters")));
    }

    [Fact]
    public async Task TheToggleOpensTheAddPicker_AndCancelClosesIt()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1));
        await RunFightAsync(t);
        var cut = DrawConsole(t);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("add-prepared"))), Patience);

        cut.Find(Id("add-prepared")).Click();

        cut.WaitForState(() => cut.FindAll(Id("start-prepared-plan")).Count == 1, Patience);
        Assert.Equal("Add Ambush to the fight", cut.Find(Id("start-prepared-plan")).GetAttribute("aria-label"));
        Assert.Equal("true", cut.Find(Id("add-prepared")).GetAttribute("aria-expanded"));
        Assert.Equal("Cancel", cut.Find(Id("add-prepared")).TextContent.Trim());

        cut.Find(Id("add-prepared")).Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(Id("prepared-encounters"))), Patience);
        Assert.Equal("false", cut.Find(Id("add-prepared")).GetAttribute("aria-expanded"));
    }

    [Fact]
    public async Task TheAddPicker_ClosesWhenTheFightEnds_AndLeavesNoStalePickerOnTheEmptyBar()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1));
        await RunFightAsync(t);
        var cut = DrawConsole(t);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("add-prepared"))), Patience);
        cut.Find(Id("add-prepared")).Click();
        cut.WaitForState(() => cut.FindAll(Id("start-prepared-plan")).Count == 1, Patience);

        await t.Manager.TryGet(t.Campaign.Id)!.EnqueueAsync(new EndEncounterCommand());

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll(Id("prepared-encounters")));
            Assert.Empty(cut.FindAll(Id("add-prepared")));
            Assert.Equal("false", cut.Find(Id("start-prepared")).GetAttribute("aria-expanded"));
        }, Patience);

        // A later fight does not bring the add picker back.
        await RunFightAsync(t);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("add-prepared"))), Patience);
        Assert.Equal("false", cut.Find(Id("add-prepared")).GetAttribute("aria-expanded"));
        Assert.Empty(cut.FindAll(Id("prepared-encounters")));
    }

    [Fact]
    public async Task AfterAnAdd_ThePickerCloses_AndFocusMovesToTheOrdersHeading()
    {
        var t = await OpenAsync();
        await PlanAsync(t, "Ambush", Bandits(1));
        await RunFightAsync(t);
        var cut = DrawConsole(t);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("add-prepared"))), Patience);
        cut.Find(Id("add-prepared")).Click();
        cut.WaitForState(() => cut.FindAll(Id("start-prepared-plan")).Count == 1, Patience);
        cut.Find(Id("start-prepared-plan")).Click();
        cut.WaitForState(() => cut.FindAll(Id("confirm-accept")).Count > 0, Patience);
        // ElementReference.FocusAsync is how the browser is told to focus the console's order heading, the only element the console focuses that way.
        int Focuses() => JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus" && i.Arguments[0] is ElementReference);
        var before = Focuses();

        cut.Find(Id("confirm-accept")).Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(Id("prepared-encounters"))), Patience);
        Assert.Equal("Ambush joined the fight.", Assert.Single(_messages).Text);
        Assert.Equal(2, t.Manager.TryGet(t.Campaign.Id)!.ActiveEncounter!.Participants.Count);
        Assert.Equal("false", cut.Find(Id("add-prepared")).GetAttribute("aria-expanded"));
        cut.WaitForAssertion(() => Assert.Equal(before + 1, Focuses()), Patience);
    }
}
