using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A challenge at the table: one roll, what it does to everyone it lands on, one line in the log and one undo. Runs on srd5e.</summary>
public sealed class ChallengeTests
{
    internal const string Gm = "dm";
    internal const string Player = "player-1";

    /// <summary>Every expression comes to the total queued for it; a check's bonus is therefore not added again.</summary>
    internal sealed class Totals : IDiceRoller
    {
        public Queue<int> Next { get; } = new();
        public List<string> Expressions { get; } = new();

        public DiceRollResult Roll(string expression)
        {
            Expressions.Add(expression);
            var total = Next.Dequeue();
            return new DiceRollResult(expression, new[] { total }, Array.Empty<int>(), 0, total) { CheckDieIndex = 0 };
        }
    }

    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    internal sealed record Table(CampaignRuntime Runtime, Totals Dice, ActorDocument Grog, ActorDocument Snik, ActorDocument Snak, SessionDocument Session) : IAsyncDisposable
    {
        public int Hp(ActorDocument actor) => Runtime.Snapshot.Actor(actor.Id)!.Pool("HP")!.Value;
        public IReadOnlyList<EffectSnapshot> Effects(ActorDocument actor) => Runtime.Snapshot.Actor(actor.Id)!.Effects;
        public ValueTask DisposeAsync() => Runtime.DisposeAsync();

        public string LogFor(string userId) => string.Join("\n", SessionEventRedactor.ForViewer(Session.Events, new CampaignAccess("c", userId, CampaignRole.Player), new[] { Grog, Snik, Snak }).Select(e => e.Description));
    }

    /// <summary>srd5e as a homebrew might change it: a roll 10 over is critical, and one up to 5 under still does something.</summary>
    private static SystemDefinition WithDegrees()
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        system.Dice.CheckRoll = "graded";
        system.Dice.CriticalDamage = 3;
        system.Rolls.Add(new RollDefinition
        {
            Key = "graded", Dice = "1d20", Inputs = { new RollInputDefinition { Key = "bonus" }, new RollInputDefinition { Key = "target" } },
            Outcomes =
            {
                new RollOutcomeDefinition { Name = "criticalSuccess", When = "total >= target + 10", Mark = "critical" },
                new RollOutcomeDefinition { Name = "success", When = "total >= target" },
                new RollOutcomeDefinition { Name = "partial", When = "total >= target - 5", Passes = true },
                new RollOutcomeDefinition { Name = "failure" }
            }
        });
        return system;
    }

    internal static Table Open(SystemDefinition? system = null)
    {
        system ??= Srd;
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var store = new InMemoryTableStore();

        ActorDocument Seed(string name, ActorKind kind, Dictionary<string, object> sheet)
        {
            var doc = new ActorDocument { Id = name, CampaignId = "c", Name = name, Kind = kind, OwnerUserId = kind == ActorKind.PlayerCharacter ? Player : null, Visibility = ActorVisibility.Known, Sheet = sheet };
            ActorSheetSync.ApplySheetToState(doc, system, components);
            store.Actors[doc.Id] = InMemoryTableStore.Clone(doc);
            return doc;
        }

        Dictionary<string, object> Goblin() => new()
        {
            ["HP"] = 7L, ["HP_Max"] = 7L, ["str"] = 8L, ["dex"] = 14L, ["skills"] = "Stealth +6", [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod,
            [SheetRuleEngine.BasePrefix + "str"] = 8L, [SheetRuleEngine.BasePrefix + "dex"] = 14L
        };
        var grog = Seed("Grog", ActorKind.PlayerCharacter, new() { ["HP"] = 30L, ["HP_Max"] = 30L, ["level"] = 1L, ["str"] = 18L, ["dex"] = 10L });
        var snik = Seed("Snik", ActorKind.Monster, Goblin());
        var snak = Seed("Snak", ActorKind.Monster, Goblin());
        var session = new SessionDocument { Id = "s", CampaignId = "c", Status = SessionStatus.Live, Title = "Live" };
        store.Sessions[session.Id] = InMemoryTableStore.Clone(session);
        var dice = new Totals();
        var runtime = new CampaignRuntime("c", store.ActorRepository(), components, NullLogger.Instance, store.SessionRepository(), session, store.EncounterRepository(), dice, system);
        runtime.Hydrate(new[] { grog, snik, snak });
        return new Table(runtime, dice, grog, snik, snak, session);
    }

    internal static readonly CheckChoice Athletics = new(CheckKind.Skill, "athletics");

    /// <summary>The half-orc throws one goblin at two others.</summary>
    internal static ChallengePlan Fastball(Table t, int? dc = 15, ChallengeHarm? fails = null) => new("Goblin fastball", t.Grog.Id, new[] { new ChallengeRoll(Athletics, dc, dc == null ? Athletics : null) }, new[] { t.Snik.Id, t.Snak.Id },
        new ChallengeHarm(new EffectDamage("1d6", "bludgeoning"), "Prone", 0, new EffectEscape("Skill", "athletics", 14)), fails);

    [Fact]
    public async Task OneRoll_HitsEveryTarget_InOneLogLine_AndOneUndoTakesItAllBack()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(18);
        t.Dice.Next.Enqueue(4);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));

        Assert.Equal(new[] { "1d20+4", "1d6" }, t.Dice.Expressions); // the damage is thrown once for both
        Assert.Equal((3, 3, 30), (t.Hp(t.Snik), t.Hp(t.Snak), t.Hp(t.Grog)));
        Assert.All(new[] { t.Snik, t.Snak }, g => Assert.Equal(("Prone", "Goblin fastball", 14), (t.Effects(g).Single().EffectId, t.Effects(g).Single().Reason, t.Effects(g).Single().Escape!.Dc)));
        var line = Assert.Single(t.Session.Events);
        Assert.Equal("Improvise", line.Type);
        Assert.StartsWith("Grog tries something: Goblin fastball. Grog: Athletics 18 vs DC 15, success. Snik took 4 bludgeoning damage.", line.Description);
        Assert.DoesNotContain("Goblin fastball.", line.Description["Grog tries something: Goblin fastball.".Length..]);
        Assert.True(t.Runtime.Snapshot.ChallengeMade is { Worked: true, Totals: [18], Degree: null, CanUndo: true });

        await t.Runtime.EnqueueAsync(new UndoChallengeCommand(t.Runtime.Snapshot.ChallengeMade!.Plan.Id));

        Assert.Equal((7, 7), (t.Hp(t.Snik), t.Hp(t.Snak)));
        Assert.Empty(t.Effects(t.Snik).Concat(t.Effects(t.Snak)));
        Assert.Equal(2, t.Session.Events.Count);
        Assert.Null(t.Runtime.Snapshot.ChallengeMade);
    }

    [Fact]
    public async Task PlayersReadWhatHappened_WithoutAMonstersNumbers()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(18);
        t.Dice.Next.Enqueue(4);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));

        var read = t.LogFor("another-player");
        Assert.Contains("Goblin fastball", read);
        Assert.Contains("Athletics 18", read);
        Assert.DoesNotContain("4 bludgeoning", read);
        t.Snak.Visibility = ActorVisibility.Hidden;
        Assert.DoesNotContain("Snak", string.Join("\n", SessionEventRedactor.ForPlayers(t.Session.Events, new[] { t.Grog, t.Snik, t.Snak }).Select(e => e.Description)));
    }

    [Fact]
    public async Task ALogRedactedTwice_StillTellsAPlayerOfSomeoneElsesDamage()
    {
        // The session's store redacts what a player loads, and the session page redacts that again.
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 4, string.Empty));
        var access = new CampaignAccess("c", "another-player", CampaignRole.Player);
        var actors = new[] { t.Grog, t.Snik, t.Snak };

        var twice = SessionEventRedactor.ForViewer(SessionEventRedactor.ForViewer(t.Session.Events, access, actors), access, actors);

        var line = Assert.Single(twice);
        Assert.Contains("Snik", line.Description);
        Assert.DoesNotContain("4", line.Description);
    }

    [Fact]
    public async Task TheSkillRolled_IsNamedInEachReadersLanguage_ASecretOneToo()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(16);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, new ChallengePlan("Lasso", t.Snik.Id, new[] { new ChallengeRoll(Athletics, 12) }, new[] { t.Grog.Id }, new ChallengeHarm(Condition: "Restrained"))));

        Assert.Contains(t.Session.Events.Single().Parts.SelectMany(p => p.Inner), m => m.Kinds.Contains("skill:athletics"));
        Assert.DoesNotContain("Athletics", t.LogFor(Player));
    }

    [Fact]
    public async Task AMissedRoll_HurtsOnlyTheOneWhoTried_WhenTheGmSaidSo()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(9);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t, fails: new ChallengeHarm(new EffectDamage("5", "fire")))));

        Assert.Equal((7, 7, 25), (t.Hp(t.Snik), t.Hp(t.Snak), t.Hp(t.Grog)));
        Assert.Contains("failure", t.Session.Events.Single().Description);
        await t.Runtime.EnqueueAsync(new UndoChallengeCommand(t.Runtime.Snapshot.ChallengeMade!.Plan.Id));
        Assert.Equal(30, t.Hp(t.Grog));
    }

    [Fact]
    public async Task AgainstTheTargetsOwnRolls_OnlyThoseBeatenAreHit_AndATieIsNot()
    {
        await using var t = Open();
        foreach (var total in new[] { 12, 12, 11, 3 }) t.Dice.Next.Enqueue(total);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t, dc: null)));

        // The stat block prints no Athletics, so the goblins roll the attribute behind it (Strength 8).
        Assert.Equal(new[] { "1d20+4", "1d20-1", "1d20-1", "1d6" }, t.Dice.Expressions);
        Assert.Equal((7, 4), (t.Hp(t.Snik), t.Hp(t.Snak)));
        Assert.True(t.Session.RollLog[1].IsSecret);
        Assert.DoesNotContain("Athletics 11", t.LogFor("another-player"));
    }

    [Fact]
    public async Task APlayerIsAsked_AndTheirRollIsMadeOnce()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(18);
        t.Dice.Next.Enqueue(2);
        var plan = Fastball(t);
        await t.Runtime.EnqueueAsync(new AskChallengeCommand(plan));

        Assert.Equal(plan.Id, t.Runtime.Snapshot.ChallengeAsked!.Plan.Id);
        Assert.Empty(t.Session.Events);
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand("another-player", false, AskedId: plan.Id)));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, plan))); // only the GM makes one up
        Assert.Empty(t.Dice.Expressions);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, AskedId: plan.Id)));

        Assert.Null(t.Runtime.Snapshot.ChallengeAsked);
        Assert.Equal((5, 5), (t.Hp(t.Snik), t.Hp(t.Snak)));
        Assert.All(t.Session.RollLog, r => Assert.Equal((Player, false), (r.RollerUserId, r.IsSecret)));
    }

    private static readonly CheckChoice Acrobatics = new(CheckKind.Skill, "acrobatics");

    /// <summary>The monk runs at the burning goblin, then leaps off it to kick the other one.</summary>
    private static ChallengePlan Leap(Table t) => new("Burning leap", t.Grog.Id, new[] { new ChallengeRoll(Athletics, 12), new ChallengeRoll(Acrobatics, 15) }, new[] { t.Snak.Id },
        new ChallengeHarm(new EffectDamage("1d6")), new ChallengeHarm(new EffectDamage("2", "fire")));

    [Fact]
    public async Task RollsInARow_AllHaveToBeMade_AndAreOneLineAndOneUndo()
    {
        await using var t = Open();
        foreach (var total in new[] { 12, 15, 4 }) t.Dice.Next.Enqueue(total);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Leap(t)));

        Assert.Equal((3, 30), (t.Hp(t.Snak), t.Hp(t.Grog)));
        var line = Assert.Single(t.Session.Events).Description;
        Assert.Contains("Athletics 12 vs DC 12, success. Grog: Acrobatics 15 vs DC 15, success.", line);
        Assert.Equal(new[] { 12, 15 }, t.Runtime.Snapshot.ChallengeMade!.Totals);
        await t.Runtime.EnqueueAsync(new UndoChallengeCommand(t.Runtime.Snapshot.ChallengeMade!.Plan.Id));
        Assert.Equal(7, t.Hp(t.Snak));
    }

    [Fact]
    public async Task TheFirstMiss_EndsTheMove()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(11);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Leap(t)));

        Assert.Equal(new[] { "1d20+4" }, t.Dice.Expressions); // no second roll, no damage dice
        Assert.Equal((7, 28), (t.Hp(t.Snak), t.Hp(t.Grog)));
        Assert.DoesNotContain("Acrobatics", t.Session.Events.Single().Description);
    }

    [Fact]
    public async Task AnAskedPlayer_MakesTheRollsOneByOne_AndTheLogWaitsForTheLast()
    {
        await using var t = Open();
        foreach (var total in new[] { 14, 16, 5 }) t.Dice.Next.Enqueue(total);
        var plan = Leap(t);
        await t.Runtime.EnqueueAsync(new AskChallengeCommand(plan));

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id));

        var asked = t.Runtime.Snapshot.ChallengeAsked!;
        Assert.Equal((14, Acrobatics), (asked.Totals.Single(), asked.Next.Check));
        Assert.Empty(t.Session.Events);
        Assert.Null(t.Runtime.Snapshot.ChallengeMade);
        // The other press of the first button: it does not make the second roll.
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, AskedId: plan.Id)));
        Assert.Single(t.Dice.Expressions);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id, Made: 1));

        Assert.Null(t.Runtime.Snapshot.ChallengeAsked);
        Assert.Equal(2, t.Hp(t.Snak));
        var line = Assert.Single(t.Session.Events).Description;
        Assert.Contains("Athletics 14", line);
        Assert.Contains("Acrobatics 16", line);
    }

    [Fact]
    public async Task AContestInARow_GoesOnWithThoseItBeat()
    {
        await using var t = Open();
        foreach (var total in new[] { 13, 15, 10, 9, 5 }) t.Dice.Next.Enqueue(total); // the leap, the shove, both goblins, the damage
        var plan = Fastball(t) with { Rolls = new[] { new ChallengeRoll(Acrobatics, 10), new ChallengeRoll(Athletics, null, Athletics) } };

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, plan));

        Assert.Equal((2, 2), (t.Hp(t.Snik), t.Hp(t.Snak)));
        Assert.Contains("It works.", t.Session.Events.Single().Description);
    }

    [Theory]
    [InlineData(25, 1, true, "criticalSuccess")] // the 2 rolled, times the system's 3
    [InlineData(15, 5, true, null)]
    [InlineData(11, 6, true, "partial")] // what the GM said a partial success does
    [InlineData(9, 7, false, null)]
    public async Task TheSystemsOwnOutcomes_JudgeTheRoll(int total, int left, bool worked, string? degree)
    {
        await using var t = Open(WithDegrees());
        t.Dice.Next.Enqueue(total);
        t.Dice.Next.Enqueue(2);
        var plan = new ChallengePlan("Fastball", t.Grog.Id, new[] { new ChallengeRoll(Athletics, 15) }, new[] { t.Snik.Id }, new ChallengeHarm(new EffectDamage("1d6")),
            Degrees: new Dictionary<string, ChallengeHarm> { ["partial"] = new(new EffectDamage("1")) });

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, plan));

        Assert.Equal(left, t.Hp(t.Snik));
        Assert.Equal((worked, degree), (t.Runtime.Snapshot.ChallengeMade!.Worked, t.Runtime.Snapshot.ChallengeMade.Degree));
        Assert.DoesNotContain("criticalSuccess", t.Session.Events.Single().Description);
    }

    [Theory]
    [InlineData("srd5e", new string[0])]
    [InlineData("bfrd", new string[0])] // its natural 20 is for attacks
    [InlineData("four-degrees", new[] { "criticalSuccess", "criticalFailure" })]
    public void WhatElseACheckCanComeTo_IsTheSystemsToSay(string system, string[] outcomes) =>
        Assert.Equal(outcomes, ActorChecks.OtherOutcomes(SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", system, "system.yaml"))).Select(o => o.Key));

    [Fact]
    public async Task ARequest_CanBeTakenBack_AndGoesWithWhoeverLeaves()
    {
        await using var t = Open();
        var plan = Fastball(t);
        await t.Runtime.EnqueueAsync(new AskChallengeCommand(plan));
        await t.Runtime.EnqueueAsync(new CancelChallengeCommand(plan.Id));
        Assert.Null(t.Runtime.Snapshot.ChallengeAsked);

        await t.Runtime.EnqueueAsync(new AskChallengeCommand(plan));
        await t.Runtime.EnqueueAsync(new RemoveActorCommand(t.Grog.Id));
        Assert.Null(t.Runtime.Snapshot.ChallengeAsked);
    }

    [Fact]
    public async Task OnceACreatureChangedSince_NothingIsUndone()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(18);
        t.Dice.Next.Enqueue(2);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snak.Id, "HP", 1, string.Empty));

        Assert.False(t.Runtime.Snapshot.ChallengeMade!.CanUndo);
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new UndoChallengeCommand(t.Runtime.Snapshot.ChallengeMade!.Plan.Id)));

        Assert.Equal((5, 4), (t.Hp(t.Snik), t.Hp(t.Snak)));
    }

    [Fact]
    public async Task AMoveThatChangedNothing_DoesNotOfferToUndoAnEarlierChange()
    {
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Grog.Id, "HP", 3, string.Empty));
        t.Dice.Next.Enqueue(2);

        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));

        Assert.False(t.Runtime.Snapshot.ChallengeMade!.CanUndo);
        Assert.Equal(27, t.Hp(t.Grog));
    }

    [Fact]
    public async Task APlanTheTableCannotCarryOut_IsRefused_BeforeAnyDie()
    {
        await using var t = Open();
        var plan = Fastball(t, dc: null);
        foreach (var bad in new[] { plan with { TargetIds = new[] { t.Grog.Id } }, plan with { ActorId = "nobody" }, plan with { Rolls = new[] { new ChallengeRoll(Athletics, null) } }, plan with { Rolls = Array.Empty<ChallengeRoll>() }, plan with { Rolls = Enumerable.Repeat(new ChallengeRoll(Athletics, 5), 5).ToArray() }, plan with { Name = " " }, plan with { Rolls = new[] { plan.Rolls[0], new ChallengeRoll(new CheckChoice(CheckKind.Skill, "juggling"), 5) } } })
        {
            await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, bad)));
        }

        Assert.Empty(t.Dice.Expressions);
        Assert.Empty(t.Session.Events);
    }

    [Fact]
    public async Task ALassoedCharacter_BreaksFree_OnTheCheckItWasGiven()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(16);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, new ChallengePlan("Lasso", t.Snik.Id, new[] { new ChallengeRoll(Athletics, 12) }, new[] { t.Grog.Id },
            new ChallengeHarm(Condition: "Restrained", Escape: new EffectEscape("Skill", "athletics", 14)))));
        Assert.True(t.Session.RollLog.Single().IsSecret); // the GM's roll for a monster
        Assert.Contains("It works.", t.LogFor("another-player"));

        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new BreakFreeCommand(t.Grog.Id, "Restrained", "another-player", false)));
        t.Dice.Next.Enqueue(13);
        await t.Runtime.EnqueueAsync(new BreakFreeCommand(t.Grog.Id, "Restrained", Player, false));
        Assert.Single(t.Effects(t.Grog));
        t.Dice.Next.Enqueue(14);
        await t.Runtime.EnqueueAsync(new BreakFreeCommand(t.Grog.Id, "Restrained", Player, false));
        Assert.Empty(t.Effects(t.Grog));

        await t.Runtime.EnqueueAsync(new UndoLastChangeCommand(t.Grog.Id));
        Assert.Equal(14, t.Effects(t.Grog).Single().Escape!.Dc);
    }

    [Fact]
    public async Task TheWayOut_IsStoredWithTheCondition()
    {
        await using var t = Open();
        t.Dice.Next.Enqueue(16);
        t.Dice.Next.Enqueue(1);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));

        var stored = Newtonsoft.Json.JsonConvert.SerializeObject(t.Runtime.GetActorDocument(t.Snik.Id)!.State);

        Assert.Contains("athletics", stored);
    }

    /// <summary>A player who rolls on the table types what the die showed: the bonus is added here, the roll is judged like any other, and the log says the die was real.
    /// A face the die does not have (a total with the bonus in it) is refused, and the request goes on waiting.</summary>
    [Fact]
    public async Task APlayersOwnDie_IsTakenAtItsFace_AndSaidInTheLog()
    {
        await using var t = Open();
        var plan = Fastball(t) with { HiddenDc = true };
        await t.Runtime.EnqueueAsync(new AskChallengeCommand(plan));
        Assert.True(t.Runtime.Snapshot.ChallengeAsked!.Plan.HiddenDc);

        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id, Face: 24)));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id, Face: 0)));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, plan, Face: 12)));
        Assert.NotNull(t.Runtime.Snapshot.ChallengeAsked);
        Assert.Empty(t.Dice.Expressions);

        t.Dice.Next.Enqueue(2);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Player, false, AskedId: plan.Id, Face: 12));

        Assert.Equal(new[] { "1d6" }, t.Dice.Expressions); // the check's die was not thrown here
        Assert.True(t.Runtime.Snapshot.ChallengeMade!.Worked);
        Assert.Equal([16], t.Runtime.Snapshot.ChallengeMade.Totals); // 12 on the die and Grog's +4
        var logged = t.Session.RollLog[0];
        Assert.Equal(("1d20+4", 16, 12), (logged.Expression, logged.Total, logged.Kept[0]));
        Assert.Contains("the die showed 12", t.Session.Events[^1].Description);
    }
}
