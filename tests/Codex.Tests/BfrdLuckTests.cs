using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Luck on the real Black Flag system (Playing the Game, "Luck"): a failed attack or save gives it once per turn, spending it adds to the roll or makes it again, what a
/// failure gave cannot pay for that roll, and undo takes each of these back. Scripted dice stand in for the host's.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BfrdLuckTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _registry;
    private readonly ContentRegistry _content = new();
    private readonly PluginLoader _loader;

    public BfrdLuckTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("BfrdLuck_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_content));
    }

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _dbService.Dispose();

    private SystemDefinition System => _loader.GetDefinition("bfrd")!;

    private sealed class ScriptedRoller(params int[] faces) : IDiceRoller
    {
        private readonly Queue<int> _faces = new(faces);

        public DiceRollResult Roll(string expression)
        {
            var bonus = int.Parse(Regex.Match(expression, @"[+-]\d+$").Value, CultureInfo.InvariantCulture);
            var face = _faces.Dequeue();
            return new DiceRollResult(expression, new List<int> { face }, Array.Empty<int>(), bonus, face + bonus) { CheckDieIndex = 0 };
        }
    }

    private async Task<(CampaignRuntime Runtime, ActorDocument Hero)> TableAsync(int luck, int[] faces, string[]? talents = null, bool encounter = true)
    {
        var campaignId = Guid.NewGuid().ToString();
        var sheet = new Dictionary<string, object> { ["HP"] = 30L, ["HP_Max"] = 30L, ["level"] = 5L, ["luck"] = (long)luck };
        if (talents != null) sheet["grantedTalents"] = talents.Cast<object>().ToList();
        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "brin", Sheet = sheet };
        var foe = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Ogre", Kind = ActorKind.Monster, OwnerUserId = "gm", Sheet = new() { ["kind"] = "creature", ["HP"] = 30L, ["HP_Max"] = 30L } };
        foreach (var actor in new[] { hero, foe })
        {
            ActorSheetSync.ApplySheetToState(actor, System, _registry);
            await _actors.SaveAsync(actor);
        }

        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, new RavenEncounterRepository(_dbService), new ScriptedRoller(faces), System) { Resolver = new Pack(_content) };
        runtime.Hydrate(new[] { hero, foe });
        if (encounter)
        {
            await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 20));
            await runtime.EnqueueAsync(new SetInitiativeCommand(foe.Id, 10));
        }

        return (runtime, hero);
    }

    private static int Luck(CampaignRuntime runtime, ActorDocument hero) => runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>().Get("luck");

    private static RollDiceCommand Attack(ActorDocument hero, int dc = 15, string kind = CheckGrading.Attack, bool secret = false, int d4 = 1, int? criticalFrom = null) =>
        new("1d20+5", hero.Id, "brin", secret, "Longsword", Dc: dc, Kind: kind, CriticalFrom: criticalFrom) { Dice = new SequenceDiceSource(new[] { d4 }) };

    private static RollLogEntry Last(CampaignRuntime runtime) => runtime.Snapshot.RollLog[^1];

    private static async Task<RollSpendCommand> SpendAsync(CampaignRuntime runtime, ActorDocument hero, string key, int? amount = null)
    {
        var command = new RollSpendCommand(hero.Id, Last(runtime).Id, key, "brin", Amount: amount, Dice: new SequenceDiceSource(new[] { 1 }));
        await runtime.EnqueueAsync(command);
        return command;
    }

    [Theory]
    [InlineData(CheckGrading.Attack, 1)]
    [InlineData(CheckGrading.Save, 1)]
    [InlineData(CheckGrading.Check, 0)]
    public async Task AFailedAttackOrSave_GivesALuck_AndACheckDoesNot(string kind, int gained)
    {
        var (runtime, hero) = await TableAsync(0, [5]);

        await runtime.EnqueueAsync(Attack(hero, kind: kind));

        Assert.Equal("failure", Last(runtime).Outcome);
        Assert.Equal(gained, Luck(runtime, hero));
    }

    [Fact]
    public async Task ASuccess_ARollWithNoNumber_AndASecretRoll_GiveNone()
    {
        var (runtime, hero) = await TableAsync(0, [10, 2, 2], encounter: false);

        await runtime.EnqueueAsync(Attack(hero));
        await runtime.EnqueueAsync(Attack(hero) with { Dc = null });
        await runtime.EnqueueAsync(Attack(hero, secret: true));

        Assert.Equal(0, Luck(runtime, hero));
    }

    [Fact]
    public async Task ItIsOncePerTurn_OfAnyCreature_AndUnlimitedWithNoEncounter()
    {
        var (runtime, hero) = await TableAsync(0, [2, 2, 2]);
        await runtime.EnqueueAsync(Attack(hero));
        await runtime.EnqueueAsync(Attack(hero));
        Assert.Equal(1, Luck(runtime, hero));

        // The ogre's turn: a failed save in it counts anew.
        await runtime.EnqueueAsync(new NextTurnCommand());
        await runtime.EnqueueAsync(Attack(hero, kind: CheckGrading.Save));
        Assert.Equal(2, Luck(runtime, hero));

        var (free, other) = await TableAsync(0, [2, 2], encounter: false);
        await free.EnqueueAsync(Attack(other));
        await free.EnqueueAsync(Attack(other));
        Assert.Equal(2, Luck(free, other));
    }

    [Theory]
    [InlineData(4, null, 5)]
    [InlineData(5, null, 3)]
    [InlineData(5, "touch-of-luck", 4)]
    [InlineData(1, "touch-of-luck", 3)]
    public async Task FiveIsTheMost_AndOneMoreRollsAFourSidedDie(int held, string? talent, int after)
    {
        var (runtime, hero) = await TableAsync(held, [2], talent == null ? null : [talent]);

        await runtime.EnqueueAsync(Attack(hero, d4: 3));

        Assert.Equal(after, Luck(runtime, hero));
    }

    [Fact]
    public async Task SpendingLuck_AddsToTheRoll_TakesBackWhatTheFailureGave_AndUndoPutsItAllBack()
    {
        var (runtime, hero) = await TableAsync(3, [8]);
        await runtime.EnqueueAsync(Attack(hero));
        Assert.Equal(4, Luck(runtime, hero));

        var spent = await SpendAsync(runtime, hero, "luck", 2);

        Assert.Equal(RollSpendFailure.None, spent.Failed);
        Assert.Equal((15, 2, "success"), (Last(runtime).Total, Last(runtime).Added, Last(runtime).Outcome));
        Assert.Equal(1, Luck(runtime, hero));
        // The stored log holds the roll as it is now.
        Assert.Equal(15, Assert.Single((await _sessions.GetAsync(runtime.ActiveSession!.Id))!.RollLog).Total);

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));

        Assert.Equal((13, 0, "failure"), (Last(runtime).Total, Last(runtime).Added, Last(runtime).Outcome));
        Assert.Equal(4, Luck(runtime, hero));
        // The gain is the roll's again, so it still cannot pay for it.
        Assert.Equal(RollSpendFailure.Short, (await SpendAsync(runtime, hero, "luck", 4)).Failed);
        Assert.Equal(4, Luck(runtime, hero));
    }

    [Fact]
    public async Task UndoingAMiss_TakesBackTheLuck_AndTheNextMissOfTheTurnGivesItAgain()
    {
        var (runtime, hero) = await TableAsync(0, [2, 2]);
        await runtime.EnqueueAsync(Attack(hero));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Equal(0, Luck(runtime, hero));

        await runtime.EnqueueAsync(Attack(hero));
        Assert.Equal(1, Luck(runtime, hero));
    }

    [Fact]
    public async Task ARollStillFailedAfterSpending_GivesItsLuckAgain_AndCanBeAddedToAgain()
    {
        var (runtime, hero) = await TableAsync(4, [5]);
        await runtime.EnqueueAsync(Attack(hero));
        Assert.Equal(5, Luck(runtime, hero));

        await SpendAsync(runtime, hero, "luck", 1);
        Assert.Equal((11, 4), (Last(runtime).Total, Luck(runtime, hero)));

        await SpendAsync(runtime, hero, "luck", 2);
        Assert.Equal((13, 2), (Last(runtime).Total, Luck(runtime, hero)));
    }

    [Theory]
    [InlineData(18, "success", 1)]
    [InlineData(3, "failure", 2)]
    public async Task ThreeLuck_RollsAgain_AndTheNewResultDecidesTheGain(int second, string outcome, int left)
    {
        var (runtime, hero) = await TableAsync(4, [2, second]);
        await runtime.EnqueueAsync(Attack(hero));

        Assert.Equal(RollSpendFailure.None, (await SpendAsync(runtime, hero, "luckReroll")).Failed);
        Assert.Equal((outcome, left), (Last(runtime).Outcome, Luck(runtime, hero)));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Equal(5, Luck(runtime, hero));
        Assert.Null(runtime.Snapshot.RollLog[0].RerolledBy);
    }

    [Fact]
    public async Task LuckCanBeAddedToASecondRoll()
    {
        var (runtime, hero) = await TableAsync(5, [2, 9]);
        await runtime.EnqueueAsync(Attack(hero));
        await SpendAsync(runtime, hero, "luckReroll");

        Assert.Equal(RollSpendFailure.NotOffered, (await SpendAsync(runtime, hero, "luckReroll")).Failed);
        Assert.Equal(RollSpendFailure.None, (await SpendAsync(runtime, hero, "luck", 1)).Failed);
        Assert.Equal(("success", 1), (Last(runtime).Outcome, Luck(runtime, hero)));
    }

    [Theory]
    // An attack: a 1 misses and a 20 hits whatever the numbers, and a wider critical range still has to hit.
    [InlineData(CheckGrading.Attack, 1, 2, null, "criticalFailure")]
    [InlineData(CheckGrading.Attack, 20, 40, null, "criticalSuccess")]
    [InlineData(CheckGrading.Attack, 19, 20, null, "success")]
    [InlineData(CheckGrading.Attack, 19, 20, 19, "criticalSuccess")]
    [InlineData(CheckGrading.Attack, 19, 30, 19, "failure")]
    // A save has neither.
    [InlineData(CheckGrading.Save, 1, 2, null, "success")]
    [InlineData(CheckGrading.Save, 20, 40, null, "failure")]
    public async Task OnlyAnAttack_HasACriticalMissAndHit(string kind, int face, int dc, int? criticalFrom, string outcome)
    {
        var (runtime, hero) = await TableAsync(0, [face]);

        await runtime.EnqueueAsync(Attack(hero, dc, kind, criticalFrom: criticalFrom));

        Assert.Equal(outcome, Last(runtime).Outcome);
    }

    [Fact]
    public async Task LuckCannotStopACriticalMiss_NorMakeACriticalHit()
    {
        var (runtime, hero) = await TableAsync(5, [1, 18]);
        await runtime.EnqueueAsync(Attack(hero, dc: 8));
        await SpendAsync(runtime, hero, "luck", 3);
        Assert.Equal((9, "criticalFailure"), (Last(runtime).Total, Last(runtime).Outcome));

        await runtime.EnqueueAsync(Attack(hero, dc: 25));
        await SpendAsync(runtime, hero, "luck", 2);
        Assert.Equal((25, "success"), (Last(runtime).Total, Last(runtime).Outcome));
    }

    [Fact]
    public async Task GainLuck_IsAButtonOfTheCharacter()
    {
        var (runtime, hero) = await TableAsync(1, []);

        await runtime.EnqueueAsync(new RaiseEventCommand(hero.Id, "gainLuck", new Dictionary<string, object?>()));

        Assert.Equal(2, Luck(runtime, hero));
        Assert.True(Assert.Single(System.Moments).IsActorScoped);
        Assert.Empty(SheetLayout.Problems(System));
        // Beside every tab of the sheet, with the hit points. A creature's sheet has neither.
        var beside = SheetLayout.For(System, hero.Sheet).Where(x => x.Aside).SelectMany(x => x.Widgets).Select(w => w.Widget).ToList();
        Assert.Equal(["hit-points", "armor-class", "track", "moments"], beside.Take(4));
        // Attacks and spells to press: without the widget an equipped weapon shows nowhere on the sheet.
        Assert.Contains("actions", beside);
        Assert.DoesNotContain(SheetLayout.For(System, new Dictionary<string, object> { ["kind"] = "creature" }).SelectMany(x => x.Widgets), w => w.Widget is "track" or "moments");
    }

    [Theory]
    [InlineData("mental-fortitude", "Frightened", 1)]
    [InlineData("mental-fortitude", "Poisoned", 0)]
    [InlineData("physical-fortitude", "Poisoned", 1)]
    public async Task FortitudeTalents_GiveLuckAtTheStartOfATurnUnderTheirConditions(string talent, string condition, int gained)
    {
        var (runtime, hero) = await TableAsync(0, [], [talent]);
        await runtime.EnqueueAsync(new AddStatusEffectCommand(hero.Id, condition, "x", 10, EffectExpiry.EndOfTurn, hero.Id));

        await runtime.EnqueueAsync(new NextTurnCommand());
        await runtime.EnqueueAsync(new NextTurnCommand());

        Assert.Equal(gained, Luck(runtime, hero));
    }

    [Fact]
    public async Task ACreature_HasNoLuck()
    {
        var (runtime, hero) = await TableAsync(0, [2]);
        var ogreId = runtime.Snapshot.Actors.Keys.Single(id => id != hero.Id);

        await runtime.EnqueueAsync(new RollDiceCommand("1d20+5", ogreId, "gm", false, "Club", Dc: 15, Kind: CheckGrading.Attack));

        Assert.Empty(RollSpends.Offered(System, Last(runtime), runtime.GetActorDocument(ogreId)!.Sheet));
        Assert.Null(Last(runtime).Changed);
    }

    private sealed class Pack(ContentRegistry registry) : Codex.Rules.IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("bfrd", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("bfrd", type);
    }
}
