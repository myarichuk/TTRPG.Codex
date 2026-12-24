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
/// A Strike's critical effect at the table (the real four-degrees system): the roll that is a graded critical success carries the effect the attacker's card offered, in the roll log; a success, a failure
/// and a roll with no number it was against do not; and a roll made again for a hero point carries it only if the new roll is the critical one. A scripted die stands in for the host's.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class FourDegreesCriticalEffectRollTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _registry;
    private readonly PluginLoader _loader;

    public FourDegreesCriticalEffectRollTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("CriticalEffect_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(new ContentRegistry()));
    }

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _dbService.Dispose();

    private SystemDefinition System => _loader.GetDefinition("four-degrees")!;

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

    private static RollLogEffect Effect() => new() { Group = "sword", RuleType = "rule", RuleId = "critical-specialization", Conditions = { "Target is off-guard" } };

    private async Task<(CampaignRuntime Runtime, ActorDocument Hero)> TableAsync(params int[] faces)
    {
        var campaignId = Guid.NewGuid().ToString();
        var sheet = new Dictionary<string, object> { ["HP"] = 30L, ["HP_Max"] = 30L, ["level"] = 5L, ["heroPoints"] = 1L };
        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-brin", Sheet = sheet };
        ActorSheetSync.ApplySheetToState(hero, System, _registry);
        await _actors.SaveAsync(hero);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, new RavenEncounterRepository(_dbService), new ScriptedRoller(faces), System);
        runtime.Hydrate(new[] { hero });
        return (runtime, hero);
    }

    [Theory]
    [InlineData(20, "criticalSuccess", true)]  // 27 against 18: a natural 20 lifts a success
    [InlineData(12, "success", false)]         // 19
    [InlineData(5, "failure", false)]          // 12
    [InlineData(2, "failure", false)]          // 9: misses by 9
    public async Task OnlyACriticalSuccess_CarriesTheEffect_InTheLog(int face, string degree, bool carries)
    {
        var (runtime, hero) = await TableAsync(face);
        await using var _ = runtime;

        await runtime.EnqueueAsync(new RollDiceCommand("1d20+7", hero.Id, "player-brin", false, "Rapier: attack", Dc: 18, CriticalEffect: Effect()));

        var entry = Assert.Single(runtime.Snapshot.RollLog);
        Assert.Equal(degree, entry.Outcome);
        Assert.Equal(carries, entry.CriticalEffect != null);
        if (carries)
        {
            // Canonical data, never words: the group, the entry that says it, the system's own condition.
            Assert.Equal(("sword", "rule", "critical-specialization"), (entry.CriticalEffect!.Group, entry.CriticalEffect.RuleType, entry.CriticalEffect.RuleId));
            Assert.Equal(new[] { "Target is off-guard" }, entry.CriticalEffect.Conditions);
        }
    }

    [Fact]
    public async Task ARollWithNoNumberItWasAgainst_HasNoDegree_AndNoEffect_EvenOnANaturalTwenty()
    {
        var (runtime, hero) = await TableAsync(20);
        await using var _ = runtime;

        await runtime.EnqueueAsync(new RollDiceCommand("1d20+7", hero.Id, "player-brin", false, "Rapier: attack", CriticalEffect: Effect()));

        var entry = Assert.Single(runtime.Snapshot.RollLog);
        Assert.Null(entry.Outcome);
        Assert.Null(entry.CriticalEffect);
    }

    [Fact]
    public async Task ARollMadeAgain_CarriesTheEffect_OnlyWhenTheNewRollIsTheCriticalOne()
    {
        var (runtime, hero) = await TableAsync(5, 20);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new RollDiceCommand("1d20+7", hero.Id, "player-brin", false, "Rapier: attack", Dc: 18, CriticalEffect: Effect()));
        var first = Assert.Single(runtime.Snapshot.RollLog);
        Assert.Null(first.CriticalEffect);
        Assert.NotNull(first.Replay!.CriticalEffect); // the replay keeps what the card offered

        var command = new RollSpendCommand(hero.Id, first.Id, "heroPoint", "player-brin");
        await runtime.EnqueueAsync(command);

        Assert.Equal(RollSpendFailure.None, command.Failed);
        Assert.Equal("criticalSuccess", command.Made!.Outcome);
        Assert.Equal("sword", command.Made.CriticalEffect?.Group);
    }

    [Fact]
    public async Task ARollMadeAgain_AfterACritical_CarriesNoEffect_WhenTheNewRollIsNot()
    {
        var (runtime, hero) = await TableAsync(20, 6);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new RollDiceCommand("1d20+7", hero.Id, "player-brin", false, "Rapier: attack", Dc: 18, CriticalEffect: Effect()));
        var first = Assert.Single(runtime.Snapshot.RollLog);
        Assert.NotNull(first.CriticalEffect);

        var command = new RollSpendCommand(hero.Id, first.Id, "heroPoint", "player-brin");
        await runtime.EnqueueAsync(command);

        Assert.Equal("failure", command.Made!.Outcome);
        Assert.Null(command.Made.CriticalEffect);
    }
}
