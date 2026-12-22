using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A turn that passes writes the actors it changed, not the campaign's whole cast: each write is a load and a save, one after the other, on the loop
/// every command waits for.</summary>
public class TurnPersistTests
{
    private static readonly SystemDefinition System = SystemDefinitionLoader.Parse("""
        id: turn-persist
        name: Turn persist
        sheetKinds:
          - kind: hero
            label: Hero
            tracks:
              - { key: stress, max: 9 }
        events:
          turnEnd:
            - { when: "stress > 0", intents: [{ adjust: { actor: "'bystander'", track: stress, by: 1 } }] }
          damage:
            - { intents: [{ counter: { actor: "'bystander'", key: marks, by: 1 } }] }
        """);

    private readonly InMemoryTableStore _store = new();
    private readonly ComponentRegistry _registry = new();

    public TurnPersistTests()
    {
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    private async Task<CampaignRuntime> FightAsync(int stressOfA = 0)
    {
        var actors = new[] { "a", "b", "bystander" }.Concat(Enumerable.Range(0, 47).Select(i => $"cast-{i}")).Select(id =>
        {
            var doc = new ActorDocument { Id = id, CampaignId = "c", Name = id };
            doc.Sheet["kind"] = "hero";
            doc.Sheet["stress"] = id == "a" ? (long)stressOfA : 0L;
            ActorSheetSync.ApplySheetToState(doc, System, _registry);
            _store.Actors[id] = InMemoryTableStore.Clone(doc);
            return doc;
        }).ToArray();
        var runtime = new CampaignRuntime("c", _store.ActorRepository(), _registry, NullLogger.Instance, system: System);
        runtime.Hydrate(actors);
        await runtime.EnqueueAsync(new SetInitiativeCommand("a", 20));
        await runtime.EnqueueAsync(new SetInitiativeCommand("b", 10));
        return runtime;
    }

    [Fact]
    public async Task APassedTurn_WritesOnlyWhoItsTurnAndEffectsAreAbout_InACampaignOfFifty()
    {
        await using var runtime = await FightAsync();
        // A's effect on one of the cast ticks at the end of A's turn; B's own at the start of B's.
        await runtime.EnqueueAsync(new AddStatusEffectCommand("cast-7", "Cursed", "a", 3, EffectExpiry.EndOfTurn, "a"));
        await runtime.EnqueueAsync(new AddStatusEffectCommand("cast-9", "Blessed", "b", 3, EffectExpiry.StartOfTurn, "b"));
        _store.ActorWrites.Clear();

        await runtime.EnqueueAsync(new NextTurnCommand());

        Assert.Equal(new[] { "a", "b", "cast-7", "cast-9" }, _store.ActorWrites.OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(2, Rounds("cast-7"));
        Assert.Equal(2, Rounds("cast-9"));
    }

    [Fact]
    public async Task WhatATurnsHandlerDoesToSomeoneElse_IsWrittenToo()
    {
        await using var runtime = await FightAsync(stressOfA: 1);

        await runtime.EnqueueAsync(new NextTurnCommand());

        Assert.Equal(1, runtime.Snapshot.Actor("bystander")!.Pool("stress"));
        Assert.Equal(1, YamlValues.GetInt(_store.Actors["bystander"].Sheet, "stress"));
    }

    [Fact]
    public async Task WhatDamagesHandlerDoesToSomeoneElse_IsWrittenAtOnce_NotWithTheNextTurn()
    {
        await using var runtime = await FightAsync();

        await runtime.EnqueueAsync(new ApplyDamageCommand("a", "stress", 1, "gm"));

        Assert.Equal(1, runtime.Snapshot.Actor("bystander")!.Pool("marks"));
        Assert.Equal(1, _registry.Hydrate(_store.Actors["bystander"].State).OfType<ResourcePoolComponent>().Single().Get("marks"));
    }

    // The rounds left on the actor's one effect, as stored.
    private int Rounds(string id) =>
        _registry.Hydrate(_store.Actors[id].State).OfType<ActiveEffectsComponent>().Single().Effects.Single().RoundsRemaining;
}
