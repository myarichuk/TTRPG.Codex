using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A creature's turn starts once and ends once in a round, however the pointer gets there: a step back to correct a misclick, a delayed creature that acts
/// now, or the one acting leaving the fight. The timed effects, the system's turnStart/turnEnd handlers and the conditions that fall then all count once.
/// </summary>
public class TurnBoundaryTests
{
    private static readonly SystemDefinition System = SystemDefinitionLoader.Parse("""
        id: turn-boundaries
        name: Turn boundaries
        conditionEffects:
          Shaken:
            value: { max: 9, decrease: { on: turnEnd, by: 1 } }
          Slowed:
            value: { max: 9, decrease: { on: turnStart, by: 1 } }
        sheetKinds:
          - kind: hero
            label: Hero
            tracks:
              - { key: started, max: 99 }
              - { key: ended, max: 99 }
        events:
          turnStart:
            - { intents: [{ adjust: { track: started, by: 1 } }] }
          turnEnd:
            - { intents: [{ adjust: { track: ended, by: 1 } }] }
        """);

    private readonly InMemoryTableStore _store = new();
    private readonly ComponentRegistry _registry = new();

    public TurnBoundaryTests()
    {
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    // A fight of the named creatures, in that order. Each is Shaken 5 and Slowed 5, and holds a ten-round effect on the start and on the end of its own turn.
    private async Task<CampaignRuntime> FightAsync(params string[] ids)
    {
        var actors = ids.Select(id =>
        {
            var doc = new ActorDocument { Id = id, CampaignId = "c", Name = id, Kind = ActorKind.PlayerCharacter };
            doc.Sheet["kind"] = "hero";
            doc.Sheet["started"] = 0L;
            doc.Sheet["ended"] = 0L;
            ActorSheetSync.ApplySheetToState(doc, System, _registry);
            _store.Actors[id] = InMemoryTableStore.Clone(doc);
            return doc;
        }).ToArray();
        var session = new SessionDocument { Id = "sessions/1", CampaignId = "c", Status = SessionStatus.Live };
        _store.Sessions[session.Id] = InMemoryTableStore.Clone(session);
        var runtime = new CampaignRuntime("c", _store.ActorRepository(), _registry, NullLogger.Instance, _store.SessionRepository(), session, _store.EncounterRepository(), system: System);
        runtime.Hydrate(actors);
        for (var i = 0; i < ids.Length; i++)
        {
            await runtime.EnqueueAsync(new AdjustConditionCommand(ids[i], "Shaken", 5));
            await runtime.EnqueueAsync(new AdjustConditionCommand(ids[i], "Slowed", 5));
            await runtime.EnqueueAsync(new AddStatusEffectCommand(ids[i], "AtStart", "x", 10, EffectExpiry.StartOfTurn, ids[i]));
            await runtime.EnqueueAsync(new AddStatusEffectCommand(ids[i], "AtEnd", "x", 10, EffectExpiry.EndOfTurn, ids[i]));
            await runtime.EnqueueAsync(new SetInitiativeCommand(ids[i], 30 - i));
        }

        return runtime;
    }

    // How many turns the creature has started and ended, by each of the three things that count them; the three must agree.
    private static (int Started, int Ended) Turns(CampaignRuntime runtime, string id)
    {
        var actor = runtime.Snapshot.Actor(id)!;
        var started = actor.Pool("started")!.Value;
        var ended = actor.Pool("ended")!.Value;
        Assert.Equal((started, started), (5 - actor.Pool("condition_slowed"), 10 - actor.Effects.Single(e => e.EffectId == "AtStart").RoundsRemaining));
        Assert.Equal((ended, ended), (5 - actor.Pool("condition_shaken"), 10 - actor.Effects.Single(e => e.EffectId == "AtEnd").RoundsRemaining));
        return (started, ended);
    }

    private static string Acting(CampaignRuntime runtime) => runtime.Snapshot.Encounter!.Participants[runtime.Snapshot.Encounter.TurnIndex].ActorId;

    private static async Task DoAsync(CampaignRuntime runtime, params IRuntimeCommand[] commands)
    {
        foreach (var command in commands) await runtime.EnqueueAsync(command);
    }

    [Fact]
    public async Task ASteppedBackTurn_PassedAgain_CountsOnce()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        await DoAsync(runtime, new NextTurnCommand(), new PreviousTurnCommand(), new NextTurnCommand());

        Assert.Equal("b", Acting(runtime));
        Assert.Equal((0, 1), Turns(runtime, "a"));
        Assert.Equal((1, 0), Turns(runtime, "b"));
    }

    [Fact]
    public async Task ASteppedBackTurn_AcrossTheEndOfARound_CountsOnce()
    {
        await using var runtime = await FightAsync("a", "b");

        await DoAsync(runtime, new NextTurnCommand(), new NextTurnCommand(), new PreviousTurnCommand(), new NextTurnCommand());

        Assert.Equal("a", Acting(runtime));
        Assert.Equal(2, runtime.Snapshot.Encounter!.Round);
        Assert.Equal((1, 1), Turns(runtime, "a"));
        Assert.Equal((1, 1), Turns(runtime, "b"));
    }

    [Fact]
    public async Task ADelayedCreatureThatActsNow_DoesNotCountTheRoundTwice_ForEither()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        // A delays and the turn passes to B; A acts now, before B, and hands the turn back.
        await DoAsync(runtime, new SetTurnStateCommand("a", TurnState.Delayed), new NextTurnCommand(), new ActNowCommand("a"), new NextTurnCommand());

        Assert.Equal("b", Acting(runtime));
        Assert.Equal((0, 1), Turns(runtime, "a"));
        Assert.Equal((1, 0), Turns(runtime, "b"));
    }

    [Fact]
    public async Task ACreatureThatActsNow_BeforeItsTurnCame_StartsItsTurn_Once()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        // C readied before its turn came round, and acts during B's.
        await DoAsync(runtime, new SetTurnStateCommand("c", TurnState.Readied), new NextTurnCommand(), new ActNowCommand("c"));
        Assert.Equal((1, 0), Turns(runtime, "c"));

        await DoAsync(runtime, new NextTurnCommand());
        Assert.Equal((1, 1), Turns(runtime, "c"));
        Assert.Equal((1, 0), Turns(runtime, "b"));
    }

    [Fact]
    public async Task AnUndoneTurnEnd_SteppedBackAndPassedAgain_CountsOnce()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        await DoAsync(runtime, new NextTurnCommand(), new UndoLastChangeCommand("a"));
        Assert.Equal(5, runtime.Snapshot.Actor("a")!.Pool("condition_shaken")); // the undo gave back what the end of the turn took

        await DoAsync(runtime, new PreviousTurnCommand(), new NextTurnCommand());

        Assert.Equal((0, 1), Turns(runtime, "a"));
        Assert.Equal((1, 0), Turns(runtime, "b"));
    }

    [Fact]
    public async Task AFightOfSeveralRounds_CountsEveryTurn()
    {
        await using var runtime = await FightAsync("a", "b");

        for (var i = 0; i < 6; i++) await runtime.EnqueueAsync(new NextTurnCommand());

        Assert.Equal(4, runtime.Snapshot.Encounter!.Round);
        Assert.Equal((3, 3), Turns(runtime, "a"));
        Assert.Equal((3, 3), Turns(runtime, "b"));
    }

    [Fact]
    public async Task ACreatureAloneInTheOrder_CountsEachRound()
    {
        await using var runtime = await FightAsync("a");

        await DoAsync(runtime, new NextTurnCommand(), new NextTurnCommand());

        Assert.Equal((2, 2), Turns(runtime, "a"));
    }

    // ---- Who inherits the turn of one that leaves ----

    [Fact]
    public async Task RemovingTheOneActing_StartsTheNextOnesTurn_Once_AndSaysSo()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        await DoAsync(runtime, new NextTurnCommand(), new RemoveParticipantCommand("b"));

        Assert.Equal("c", Acting(runtime));
        Assert.Equal((1, 0), Turns(runtime, "c"));
        var log = _store.Sessions["sessions/1"].Events;
        Assert.Contains(log, e => e.Type == "TurnAdvance" && e.Description.Contains("c: Slowed drops to 4.", StringComparison.Ordinal));

        await DoAsync(runtime, new NextTurnCommand());
        Assert.Equal((1, 1), Turns(runtime, "c"));
        Assert.Equal((1, 1), Turns(runtime, "a"));
    }

    [Fact]
    public async Task TakingTheOneActingOffTheTable_StartsTheNextOnesTurn_Once()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        await DoAsync(runtime, new NextTurnCommand(), new RemoveActorCommand("b"));

        Assert.Equal("c", Acting(runtime));
        Assert.Equal((1, 0), Turns(runtime, "c"));
    }

    [Fact]
    public async Task RemovingOneWhoJumpedIn_HandsTheTurnBack_WithoutStartingItAgain()
    {
        await using var runtime = await FightAsync("a", "b", "c");

        await DoAsync(runtime, new SetTurnStateCommand("a", TurnState.Delayed), new NextTurnCommand(), new ActNowCommand("a"), new RemoveParticipantCommand("a"));

        Assert.Equal("b", Acting(runtime));
        Assert.Equal((1, 0), Turns(runtime, "b"));
    }
}
