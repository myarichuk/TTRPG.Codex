using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Models;
using Codex.Runtime;
using Codex.Web.Services;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// Adding a prepared encounter to the fight under way (ENCOUNTER_BUILDER_DESIGN.md 21): the command's add mode on a runtime built directly, and the service's
/// <c>AddToFightAsync</c> with a real table. The helpers are those of <see cref="PreparedEncounterStartTests"/> (this is the rest of that class).
/// </summary>
public partial class PreparedEncounterStartTests
{
    private static StartPreparedEncounterCommand Add(string planId, string? place, params ActorDocument[] who) =>
        new(planId, "Second wave", place, place == "hall" ? "Hall" : "", who.Select(a => a.Id).ToList(), "gm", null, AddToRunning: true);

    // ---- The command's add mode ----

    [Fact]
    public async Task Add_NewCreaturesJoinAndRoll_AndTheFightKeepsItsPlaceAndPlan_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14);
        var imp = await SeedAsync(campaignId, "Imp", 8);
        var wolf = await SeedAsync(campaignId, "Wolf", 20);
        var session = await SeedSessionAsync(campaignId);
        var dice = ScriptedDice();
        await using var runtime = Runtime(campaignId, session, dice);
        runtime.Hydrate(new[] { ogre, imp, wolf });
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre, imp));
        var encounterId = runtime.ActiveEncounter!.Id;
        var expected = ConsoleExpression(runtime, wolf);
        Assert.NotEqual(ConsoleExpression(runtime, ogre), expected);

        var add = Add("plan-2", "hall", wolf);
        await runtime.EnqueueAsync(add);

        Assert.Null(add.Refusal);
        Assert.Equal(encounterId, add.EncounterId);
        Assert.Equal(new[] { wolf.Id }, add.Joined);
        Assert.Empty(add.Skipped);
        Assert.Empty(add.AlreadyIn);
        Assert.Equal(3, runtime.ActiveEncounter.Participants.Count);
        // The fight keeps its place and its plan, in the live encounter and in what the page reads.
        Assert.Equal("cellar", runtime.ActiveEncounter.LocationId);
        Assert.Equal("plan-1", runtime.ActiveEncounter.PreparedEncounterId);
        Assert.Equal("plan-1", runtime.Snapshot.Encounter!.PreparedEncounterId);
        Assert.Equal("cellar", runtime.Snapshot.Encounter.LocationId);
        dice.Received(1).Roll(expected);
        Assert.Equal(3, session.RollLog.Count);
        Assert.Equal(TableInitiative.TieBreak(Srd, wolf.Sheet), runtime.ActiveEncounter.Participants.Single(p => p.ActorId == wolf.Id).TieBreak);
    }

    [Fact]
    public async Task Add_AnActorAlreadyInTheOrder_IsNotRolledAgain_AndIsAlreadyIn_NotSkipped_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14);
        var wolf = await SeedAsync(campaignId, "Wolf", 20);
        var session = await SeedSessionAsync(campaignId);
        var dice = ScriptedDice();
        await using var runtime = Runtime(campaignId, session, dice);
        runtime.Hydrate(new[] { ogre, wolf });
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre));
        var ogreExpression = ConsoleExpression(runtime, ogre);
        var ogreRoll = runtime.ActiveEncounter!.Participants.Single().InitiativeRoll;
        Assert.Single(session.RollLog);

        var add = new StartPreparedEncounterCommand("plan-2", "Second wave", "hall", "Hall", new[] { ogre.Id, wolf.Id, "ghost" }, "gm", null, AddToRunning: true);
        await runtime.EnqueueAsync(add);

        Assert.Null(add.Refusal);
        Assert.Equal(new[] { wolf.Id }, add.Joined);
        Assert.Equal(new[] { ogre.Id }, add.AlreadyIn);
        Assert.Equal(new[] { "ghost" }, add.Skipped);
        // The ogre's die was rolled once, at the start: no second roll, no second log entry, and its place in the order is as it was.
        dice.Received(1).Roll(ogreExpression);
        Assert.Equal(2, session.RollLog.Count);
        Assert.Single(session.RollLog, r => r.ActorId == ogre.Id);
        Assert.Equal(ogreRoll, runtime.ActiveEncounter.Participants.Single(p => p.ActorId == ogre.Id).InitiativeRoll);
        Assert.Equal(2, runtime.ActiveEncounter.Participants.Count);
    }

    [Fact]
    public async Task Add_WhenEveryoneIsAlreadyIn_IsRefusedAsNobodyAtTable_AndChangesNothing_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14);
        var session = await SeedSessionAsync(campaignId);
        var dice = ScriptedDice();
        await using var runtime = Runtime(campaignId, session, dice);
        runtime.Hydrate(new[] { ogre });
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre));

        var add = Add("plan-2", "hall", ogre);
        await runtime.EnqueueAsync(add);

        Assert.Equal(PreparedStartRefusal.NobodyAtTable, add.Refusal);
        Assert.Equal(new[] { ogre.Id }, add.AlreadyIn);
        Assert.Empty(add.Skipped);
        dice.Received(1).Roll(Arg.Any<string>());
        Assert.Single(runtime.ActiveEncounter!.Participants);
        Assert.Equal("plan-1", runtime.ActiveEncounter.PreparedEncounterId);
        Assert.Equal("Encounter.StartEmpty", session.Events.Last().Parts[0].Key);
    }

    [Fact]
    public async Task Add_KeepsTheTurnWithWhoeverHadIt_WhenAHigherRollJoinsMidRound_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14);
        var imp = await SeedAsync(campaignId, "Imp", 8);
        var wolf = await SeedAsync(campaignId, "Wolf", 20);
        var session = await SeedSessionAsync(campaignId);
        await using var runtime = Runtime(campaignId, session, ScriptedDice());
        runtime.Hydrate(new[] { ogre, imp, wolf });
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre, imp));
        // The ogre goes first (12 against 9); once it has acted the imp has the turn, and the fight is under way.
        await runtime.EnqueueAsync(new NextTurnCommand());
        Assert.Equal(imp.Id, runtime.ActiveEncounter!.Participants[runtime.ActiveEncounter.TurnIndex].ActorId);

        var add = Add("plan-2", "hall", wolf);
        await runtime.EnqueueAsync(add);

        Assert.Null(add.Refusal);
        // The wolf rolls highest and takes the top of the order, and the turn is still the imp's.
        Assert.Equal(new[] { wolf.Id, ogre.Id, imp.Id }, runtime.ActiveEncounter.Participants.Select(p => p.ActorId));
        Assert.Equal(imp.Id, runtime.ActiveEncounter.Participants[runtime.ActiveEncounter.TurnIndex].ActorId);
        Assert.Equal(imp.Id, runtime.Snapshot.Encounter!.Current!.ActorId);
    }

    [Fact]
    public async Task Add_IsRefusedAsNoEncounterRunning_WhenNoFightRuns_AndNeverStartsOne_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14);
        var session = await SeedSessionAsync(campaignId);
        var dice = ScriptedDice();
        await using var runtime = Runtime(campaignId, session, dice);
        runtime.Hydrate(new[] { ogre });

        var none = Add("plan-2", "hall", ogre);
        await runtime.EnqueueAsync(none);

        Assert.Equal(PreparedStartRefusal.NoEncounterRunning, none.Refusal);
        Assert.Null(none.EncounterId);
        Assert.Null(runtime.ActiveEncounter);
        Assert.Empty(session.RollLog);
        dice.DidNotReceive().Roll(Arg.Any<string>());
        var line = session.Events.Last();
        Assert.Equal("EncounterStarted", line.Type);
        Assert.Equal("Encounter.AddRefused", line.Parts[0].Key);
        Assert.StartsWith(EventTerm.GmOnlyKind + ":", line.Parts[0].Kinds[0]);

        // A fight that has been emptied is no fight either: nothing is rolled into the empty encounter.
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre));
        await runtime.EnqueueAsync(new RemoveParticipantCommand(ogre.Id));
        Assert.Empty(runtime.ActiveEncounter!.Participants);
        var emptied = Add("plan-2", "hall", ogre);
        await runtime.EnqueueAsync(emptied);

        Assert.Equal(PreparedStartRefusal.NoEncounterRunning, emptied.Refusal);
        Assert.Empty(runtime.ActiveEncounter.Participants);
        Assert.Single(session.RollLog);
    }

    [Fact]
    public async Task Add_LogsTheAddAsAGmOnlyLine_NamingThePlanNotThePlace_AndSaysNothingOfAHiddenHazardToAPlayer_Async()
    {
        var campaignId = Guid.NewGuid().ToString();
        var ogre = await SeedAsync(campaignId, "Ogre", 14, visibility: ActorVisibility.Unknown, publicName: "Ogre");
        var wolf = await SeedAsync(campaignId, "Wolf", 20, visibility: ActorVisibility.Unknown, publicName: "Wolf");
        var stone = await SeedAsync(campaignId, "Rolling stone", 10);
        var session = await SeedSessionAsync(campaignId);
        await using var runtime = Runtime(campaignId, session, ScriptedDice());
        runtime.Hydrate(new[] { ogre, wolf, stone });
        await runtime.EnqueueAsync(Start("plan-1", "cellar", ogre));

        // The stone joins, and so does a hazard the table does not hold: neither is in any line a player could count.
        var add = new StartPreparedEncounterCommand("plan-2", "Second wave", "hall", "Hall", new[] { wolf.Id }, "gm",
            new[] { new PreparedHazardJoin(stone.Id, 4), new PreparedHazardJoin("ghost", 4) }, AddToRunning: true);
        await runtime.EnqueueAsync(add);

        Assert.Null(add.Refusal);
        Assert.Equal(new[] { stone.Id }, add.JoinedHazards);
        Assert.Equal(new[] { "ghost" }, add.SkippedHazards);
        var line = Assert.Single(session.Events, e => e.Parts.Any(p => p.Key == "Encounter.Added"));
        Assert.Equal("EncounterStarted", line.Type);
        var part = Assert.Single(line.Parts);
        Assert.StartsWith(EventTerm.GmOnlyKind + ":", part.Kinds[0]);
        Assert.DoesNotContain(session.Events, e => e.Parts.Any(p => p.Key == "Encounter.NotJoined"));

        var gm = SessionEventRedactor.ForViewer(session.Events, new CampaignAccess(campaignId, "gm", CampaignRole.DM), new[] { ogre, wolf, stone });
        var shown = Assert.Single(gm, e => e.Parts.Any(p => p.Key == "Encounter.Added")).Description;
        Assert.Contains("Second wave", shown);
        Assert.DoesNotContain("Hall", shown);

        var seen = SessionEventRedactor.ForViewer(session.Events, new CampaignAccess(campaignId, "player-1", CampaignRole.Player), new[] { ogre, wolf });
        Assert.DoesNotContain(seen, e => e.Type is "Hazard" or "EncounterStarted");
        var said = string.Join(" ", seen.Select(e => e.Description));
        Assert.DoesNotContain("stone", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Second wave", said);
        Assert.Contains("Wolf", said);
    }

    [Theory]
    [InlineData("Bandit", "Bandit", 1)]
    [InlineData("Bandit 7", "Bandit", 7)]
    [InlineData("Bandit Captain", "Bandit", 0)]
    [InlineData("Bandit 0", "Bandit", 0)]
    [InlineData("Bandit -2", "Bandit", 0)]
    [InlineData("Bandits 2", "Bandit", 0)]
    [InlineData("Wolf 2", "Bandit", 0)]
    public void NumberOf_ReadsABareNameAsOne_AndANumberedCopyAsItsNumber_AndNothingElse(string actor, string baseName, int expected) =>
        Assert.Equal(expected, PreparedEncounterService.NumberOf(actor, baseName));

    // ---- Names in the GM's language ----

    [Fact]
    public async Task PackCreatures_JoinUnderTheirNameInTheGmsLanguage_AndAreNumberedAfterEnglishOnes_Async()
    {
        var t = await OpenAsync(live: true);
        t.Registry.RegisterEntry(new ContentEntry { Id = "ogre", Type = "monster", Name = "Ogre", SystemId = "srd5e", PackId = "p" }, 0);
        t.Registry.RegisterActor(new ActorDefinition { Id = "ogre", SystemId = "srd5e", PackId = "p", Name = "Ogre", Tags = new List<string> { "monster" } }, 0);
        t.Registry.RegisterTranslation("srd5e", "monster", "ogre", "he", "p-he", new Dictionary<string, object> { ["name"] = "אוגר" });
        PreparedLine Ogres(int count) => new() { Kind = PreparedLineKind.Creature, EntryType = "monster", EntryId = "ogre", Name = "Ogre", Count = count };
        var first = await PlanAsync(t, "First", lines: Ogres(2));
        var second = await PlanAsync(t, "Second", lines: Ogres(1));
        var third = await PlanAsync(t, "Third", lines: Ogres(1));

        var was = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en");
            Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("he");
            Assert.True((await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id)).Started);
            Assert.True((await t.Service.AddToFightAsync(t.Campaign, t.Dm, third.Id)).Started);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = was;
        }

        var ogres = (await CastOf(t)).Where(a => a.BlueprintId == "srd5e:ogre").ToList();
        Assert.Equal(new[] { "Ogre 1", "Ogre 2", "אוגר 3", "אוגר 4" }, ogres.Select(a => a.Name).Order(StringComparer.Ordinal));
        Assert.All(ogres, a => Assert.Equal(a.Name, a.PublicName));
    }

    // ---- The service's AddToFightAsync ----

    private static async Task<List<string>> NamesAsync(Table t, string prefix) =>
        (await CastOf(t)).Where(a => a.Name.StartsWith(prefix)).Select(a => a.Name).Order().ToList();

    [Fact]
    public async Task AddToFightAsync_NumbersTheNewCopiesAfterTheFightsVisibleOnes_AndTheHiddenOnesAfterEverything_Async()
    {
        var t = await OpenAsync(live: true);
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 2) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        var before = (await CastOf(t)).Select(a => a.Id).ToHashSet();
        // The hidden line is first, and the visible copies still come before it.
        var second = await PlanAsync(t, "Second", lines: new[] { Creature("bandit", "Bandit", 1, hidden: true), Creature("bandit", "Bandit", 2) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        Assert.Equal(3, result.Joined);
        var added = (await CastOf(t)).Where(a => !before.Contains(a.Id) && a.Name.StartsWith("Bandit")).ToList();
        Assert.Equal(new[] { "Bandit 3", "Bandit 4" }, added.Where(a => a.Visibility == ActorVisibility.Unknown).Select(a => a.Name).Order());
        var hidden = Assert.Single(added, a => a.Visibility == ActorVisibility.Hidden);
        Assert.Equal("Bandit 5", hidden.Name);
        // No name in the fight is repeated.
        var runtime = t.Manager.TryGet(t.Campaign.Id)!;
        var all = (await CastOf(t)).Where(a => runtime.ActiveEncounter!.Participants.Any(p => p.ActorId == a.Id)).Select(a => a.Name).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(5, runtime.ActiveEncounter!.Participants.Count);
    }

    [Fact]
    public async Task AddToFightAsync_ALoneNewCopy_IsNumbered_WhenOneOfItsKindAlreadyFights_Async()
    {
        var t = await OpenAsync(live: true);
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 1) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        Assert.Equal(new[] { "Bandit" }, await NamesAsync(t, "Bandit"));
        var second = await PlanAsync(t, "Second", lines: new[] { Creature("bandit", "Bandit", 1) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        Assert.Equal(new[] { "Bandit", "Bandit 2" }, await NamesAsync(t, "Bandit"));
    }

    [Fact]
    public async Task AddToFightAsync_AHiddenCopyAlreadyFighting_DoesNotMoveAVisibleNewCopysNumber_Async()
    {
        var t = await OpenAsync(live: true);
        // One visible bandit, which is not numbered, and two hidden ones: "Bandit", "Bandit 2" and "Bandit 3".
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 1), Creature("bandit", "Bandit", 2, hidden: true) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        var before = (await CastOf(t)).Select(a => a.Id).ToHashSet();
        Assert.Equal(new[] { "Bandit", "Bandit 2", "Bandit 3" }, await NamesAsync(t, "Bandit"));
        var second = await PlanAsync(t, "Second", lines: new[] { Creature("bandit", "Bandit", 1), Creature("bandit", "Bandit", 1, hidden: true) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        var added = (await CastOf(t)).Where(a => !before.Contains(a.Id) && a.Name.StartsWith("Bandit")).ToList();
        // The visible newcomer goes after the visible bandit only: "Bandit 2", as if no hidden one fought. It shares that name with a hidden one (the GM sees both; a player
        // sees one). The hidden newcomer goes after everything.
        var visible = Assert.Single(added, a => a.Visibility == ActorVisibility.Unknown);
        Assert.Equal("Bandit 2", visible.Name);
        Assert.Equal("Bandit 2", visible.PublicName);
        Assert.Equal("Bandit 4", Assert.Single(added, a => a.Visibility == ActorVisibility.Hidden).Name);
    }

    [Theory]
    [InlineData("Hooded figure")]
    [InlineData(null)]
    public async Task AddToFightAsync_AnUnknownActorsRealName_NeverMovesAVisibleNumber_OnlyWhatPlayersSeeCounts_Async(string? publicName)
    {
        var t = await OpenAsync(live: true);
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 1) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        // Players see this Unknown actor as "Hooded figure" (or as a stranger, with no public name); its real name is "Bandit".
        var stranger = Assert.Single(await CastOf(t), a => a.Name == "Bandit");
        stranger.PublicName = publicName;
        await _actors.SaveAsync(stranger);
        var before = (await CastOf(t)).Select(a => a.Id).ToHashSet();
        var second = await PlanAsync(t, "Second", lines: new[] { Creature("bandit", "Bandit", 1), Creature("bandit", "Bandit", 1, hidden: true) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        var added = (await CastOf(t)).Where(a => !before.Contains(a.Id) && a.Name.StartsWith("Bandit")).ToList();
        // Nothing players can see is a Bandit, so the visible newcomer is not "Bandit 2" (which would tell them the stranger is Bandit 1). The hidden one goes after everything.
        Assert.Equal("Bandit", Assert.Single(added, a => a.Visibility == ActorVisibility.Unknown).Name);
        Assert.Equal("Bandit 2", Assert.Single(added, a => a.Visibility == ActorVisibility.Hidden).Name);
    }

    [Theory]
    [InlineData(ActorVisibility.Hidden)]
    [InlineData(ActorVisibility.Unknown)]
    public async Task AddToFightAsync_ANewCopyBesideAHiddenOrUnknownBandit_ReadsTheSameToPlayersOnceRevealed_Async(ActorVisibility existing)
    {
        var t = await OpenAsync(live: true);
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 1, hidden: existing == ActorVisibility.Hidden) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        // The existing actor's real name is "Bandit"; an Unknown one reads as something else to players.
        var stranger = Assert.Single(await CastOf(t), a => a.Name == "Bandit");
        if (existing == ActorVisibility.Unknown)
        {
            stranger.PublicName = "Hooded figure";
            await _actors.SaveAsync(stranger);
        }

        var before = (await CastOf(t)).Select(a => a.Id).ToHashSet();
        var second = await PlanAsync(t, "Second", lines: new[] { Creature("bandit", "Bandit", 1) });
        Assert.True((await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id)).Started);

        var added = Assert.Single((await CastOf(t)).Where(a => !before.Contains(a.Id)));
        var read = added.NameFor(isDm: false);
        // The GM's "Who it is" or Cast's "Reveal" makes it Known, and players then read its real name: it must be what they read before (a bare "Bandit", no number that
        // would hint at a hidden bandit or at what the stranger really is).
        Assert.Equal("Bandit", read);
        added.Visibility = ActorVisibility.Known;
        Assert.Equal(read, added.NameFor(isDm: false));
    }

    [Fact]
    public async Task AddToFightAsync_WithNoFightRunning_IsRefused_AndMakesNothing_Async()
    {
        var t = await OpenAsync(live: true);
        var plan = await PlanAsync(t, "Bandits", lines: new[] { Creature("bandit", "Bandit", 2) });
        var count = (await CastOf(t)).Count;

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, plan.Id);

        Assert.False(result.Started);
        Assert.Equal(EncounterStartProblem.NoEncounterRunning, result.Problem);
        Assert.Equal("Combat.Prepared.Refused.NoEncounterRunning", result.ProblemKey);
        Assert.Equal(count, (await CastOf(t)).Count);
        Assert.Null(t.Manager.TryGet(t.Campaign.Id)!.ActiveEncounter);
        Assert.Equal(PreparedStatus.Ready, t.Plans.Held[plan.Id].Status);

        var dark = await OpenAsync(live: false);
        var darkPlan = await PlanAsync(dark, "Bandits", lines: new[] { Creature("bandit", "Bandit", 2) });
        Assert.Equal(EncounterStartProblem.NoTable, (await dark.Service.AddToFightAsync(dark.Campaign, dark.Dm, darkPlan.Id)).Problem);
        var player = new CampaignAccess(t.Campaign.Id, "player-1", CampaignRole.Player);
        Assert.Equal(EncounterStartProblem.NotAllowed, (await t.Service.AddToFightAsync(t.Campaign, player, plan.Id)).Problem);
    }

    [Fact]
    public async Task AddToFightAsync_RefusedOnTheLoop_DeletesOnlyTheCreaturesItMade_Async()
    {
        var t = await OpenAsync(live: true);
        var plan = await PlanAsync(t, "Bandit and Wendel", lines: new[] { Creature("bandit", "Bandit", 1), EncounterWorld.Cast(t.Npc.Id, t.Npc.Name) });
        var runtime = t.Manager.TryGet(t.Campaign.Id)!;
        await runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", "owner"));
        var count = (await CastOf(t)).Count;
        using var gate = new SemaphoreSlim(0);
        Task<EncounterStart>? add = null;
        try
        {
            // The fight is running when the add begins, and over by the time it reaches the loop.
            _ = runtime.EnqueueAsync(new Hold(gate));
            _ = runtime.EnqueueAsync(new EndEncounterCommand());
            add = t.Service.AddToFightAsync(t.Campaign, t.Dm, plan.Id);
            await WaitUntilAsync(async () => (await CastOf(t)).Any(a => a.Name == "Bandit"));
        }
        finally
        {
            gate.Release();
        }

        var result = await add!.WaitAsync(Patience);

        Assert.False(result.Started);
        Assert.Equal(EncounterStartProblem.NoEncounterRunning, result.Problem);
        var cast = await CastOf(t);
        Assert.DoesNotContain(cast, a => a.Name == "Bandit");
        Assert.Contains(cast, a => a.Id == t.Npc.Id);
        Assert.Equal(count, cast.Count);
        Assert.Null(runtime.ActiveEncounter);
        Assert.DoesNotContain(runtime.Snapshot.Actors.Keys, id => cast.All(a => a.Id != id));
        Assert.Equal(PreparedStatus.Ready, t.Plans.Held[plan.Id].Status);
    }

    [Fact]
    public async Task AddToFightAsync_ACastMemberAlreadyFighting_IsAlreadyIn_NotRolledAgain_AndNotNotJoined_Async()
    {
        var t = await OpenAsync(live: true);
        var first = await PlanAsync(t, "First", lines: new[] { Creature("bandit", "Bandit", 1), EncounterWorld.Cast(t.Npc.Id, t.Npc.Name) });
        Assert.True((await t.Service.StartAsync(t.Campaign, t.Dm, first.Id)).Started);
        var runtime = t.Manager.TryGet(t.Campaign.Id)!;
        var rolls = runtime.ActiveSession!.RollLog.Count;
        // The plan's own name for the line is not the actor's, so only the service's look at the order can name them.
        var second = await PlanAsync(t, "Second", lines: new[] { EncounterWorld.Cast(t.Npc.Id, "Old Wendel"), Creature("wolf", "Wolf", 1) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        Assert.Equal(1, result.Joined);
        Assert.Equal(new[] { "Old Wendel" }, result.AlreadyIn);
        Assert.Empty(result.NotJoined);
        Assert.Equal(rolls + 1, runtime.ActiveSession!.RollLog.Count);
        Assert.Single(runtime.ActiveSession.RollLog, r => r.ActorId == t.Npc.Id);

        // A plan whose only line is that cast member adds nobody: it is refused, names them, and makes no creature.
        var only = await PlanAsync(t, "Only Wendel", lines: new[] { EncounterWorld.Cast(t.Npc.Id, "Old Wendel") });
        var count = (await CastOf(t)).Count;
        var again = await t.Service.AddToFightAsync(t.Campaign, t.Dm, only.Id);

        Assert.False(again.Started);
        Assert.Equal(EncounterStartProblem.NobodyJoined, again.Problem);
        Assert.Equal(new[] { "Old Wendel" }, again.AlreadyIn);
        Assert.Equal(count, (await CastOf(t)).Count);
    }

    [Fact]
    public async Task AddToFightAsync_MarksThePlanRun_WithTheRunningEncountersId_AndLeavesTheFightsPlaceAndPlan_Async()
    {
        var t = await OpenAsync(live: true);
        var plan = await PlanAsync(t, "Bandits", lines: new[] { Creature("bandit", "Bandit", 1) });
        var started = await t.Service.StartAsync(t.Campaign, t.Dm, plan.Id);
        Assert.True(started.Started, started.ProblemKey);
        var runtime = t.Manager.TryGet(t.Campaign.Id)!;
        // A different fight, rolled at the console: no plan and no place. The plan is then added to it.
        await runtime.EnqueueAsync(new EndEncounterCommand());
        await runtime.EnqueueAsync(new RollInitiativeCommand(t.Pc.Id, "1d20", "owner"));
        var fightId = runtime.ActiveEncounter!.Id;
        Assert.NotEqual(started.EncounterId, fightId);

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, plan.Id);

        Assert.True(result.Started, result.ProblemKey);
        Assert.Equal(fightId, result.EncounterId);
        Assert.Equal(new[] { started.EncounterId, fightId }, t.Plans.Held[plan.Id].RunEncounterIds);
        Assert.Equal(PreparedStatus.Ran, t.Plans.Held[plan.Id].Status);
        Assert.Equal(2, runtime.ActiveEncounter.Participants.Count);
        Assert.Null(runtime.ActiveEncounter.PreparedEncounterId);
        Assert.Null(runtime.ActiveEncounter.LocationId);
    }

    [Fact]
    public async Task AddToFightAsync_JoinsThePlansHazards_WithTheirOwnPlacement_WhileTheFightStaysWhereItIs_Async()
    {
        var t = await OpenAsync(live: true, shape: WithHazards);
        var first = await PlanAsync(t, "Cellar ambush", lines: new[] { Creature("bandit", "Bandit", 1) });
        var started = await t.Service.StartAsync(t.Campaign, t.Dm, first.Id);
        Assert.True(started.Started, started.ProblemKey);
        Assert.Equal(2, started.JoinedHazards);
        var runtime = t.Manager.TryGet(t.Campaign.Id)!;
        var second = await PlanAsync(t, "Hall guard", place: "hall", lines: new[] { Creature("wolf", "Wolf", 1) });

        var result = await t.Service.AddToFightAsync(t.Campaign, t.Dm, second.Id);

        Assert.True(result.Started, result.ProblemKey);
        Assert.Equal(1, result.JoinedHazards);
        Assert.Equal(2, result.Joined);
        Assert.Empty(result.NotJoined);
        // The fight is still at the cellar; the hall's blade is an actor linked to the hall's own placement, with its own numbers and its own secret roll.
        Assert.Equal("cellar", runtime.ActiveEncounter!.LocationId);
        Assert.Equal(first.Id, runtime.ActiveEncounter.PreparedEncounterId);
        var hall = Assert.Single(await HazardActorsAsync(t), a => a.Hazard!.LocationId == "hall");
        Assert.Equal("r1", hall.Hazard!.RegionId);
        Assert.Equal("hazard/blade", hall.Hazard.Entry);
        Assert.Equal(ActorVisibility.Hidden, hall.Visibility);
        Assert.Equal(3, YamlValues.ToNumber(hall.Sheet["initiative"]));
        Assert.Contains(runtime.ActiveEncounter.Participants, p => p.ActorId == hall.Id);
        var roll = runtime.ActiveSession!.RollLog.Single(r => r.ActorId == hall.Id);
        Assert.True(roll.IsSecret);
        Assert.Equal("1d20+3", roll.Expression);

        // The cellar's hazards already have actors at the table, so adding the cellar's plan again offers them no second one.
        var again = await t.Service.AddToFightAsync(t.Campaign, t.Dm, first.Id);

        Assert.True(again.Started, again.ProblemKey);
        Assert.Equal(0, again.JoinedHazards);
        Assert.Equal(3, (await HazardActorsAsync(t)).Count);
    }
}
