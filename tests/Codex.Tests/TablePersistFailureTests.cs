using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// A store that fails after a command has already changed the table. The change is not taken back, so every console must see it, the caller must be told it
/// was made (a plain "failed" makes the game master enter the damage again), and it is written with the next command, once.
/// </summary>
public class TablePersistFailureTests
{
    private readonly InMemoryTableStore _store = new();
    private readonly ComponentRegistry _registry = new();
    private readonly SessionDocument _session = new() { Id = "sessions/1", CampaignId = "c", Status = SessionStatus.Live };

    public TablePersistFailureTests()
    {
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
        _store.Sessions[_session.Id] = InMemoryTableStore.Clone(_session);
    }

    private ActorDocument Actor(string id, int hp = 30)
    {
        var pool = new ResourcePoolComponent();
        pool.Set("HP", hp);
        pool.Set("HP_Max", hp);
        var doc = new ActorDocument { Id = id, CampaignId = "c", Name = id, State = _registry.Snapshot(new object[] { pool }) };
        doc.Sheet["HP"] = (long)hp;
        doc.Sheet["HP_Max"] = (long)hp;
        _store.Actors[id] = InMemoryTableStore.Clone(doc);
        return doc;
    }

    private CampaignRuntime Table(params ActorDocument[] actors)
    {
        var runtime = new CampaignRuntime("c", _store.ActorRepository(), _registry, NullLogger.Instance, _store.SessionRepository(), _session, _store.EncounterRepository());
        runtime.Hydrate(actors);
        return runtime;
    }

    // Fails the first write that matches, as a database hiccup does.
    private static Func<string, Task> Once(Func<string, bool>? only = null)
    {
        var failed = false;
        return id =>
        {
            if (failed || only?.Invoke(id) == false) return Task.CompletedTask;
            failed = true;
            throw new IOException("the database is away");
        };
    }

    private long? StoredHp(string id) => (long?)YamlValues.ToNumber(_store.Actors[id].Sheet.GetValueOrDefault("HP"));

    [Fact]
    public async Task AFailedActorWrite_ShowsTheChange_TellsTheConsoles_SaysItIsUnsaved_AndTheNextCommandWritesItOnce()
    {
        await using var runtime = Table(Actor("goblin"), Actor("ogre"));
        var told = new List<IReadOnlyCollection<string>>();
        runtime.StateChanged += told.Add;
        _store.BeforeActorWrite = Once();

        await Assert.ThrowsAsync<TableNotSavedException>(() => runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 10, "dm")));

        Assert.Equal(20, runtime.Snapshot.Actor("goblin")!.Pool("HP"));
        Assert.Contains("goblin", Assert.Single(told));
        Assert.Equal(30, StoredHp("goblin"));

        // Another creature's command: the goblin's damage goes with it, once, and both lines are in the log once.
        await runtime.EnqueueAsync(new ApplyDamageCommand("ogre", "HP", 1, "dm"));
        Assert.Equal(20, StoredHp("goblin"));
        Assert.Equal(29, StoredHp("ogre"));
        Assert.Equal(20, runtime.Snapshot.Actor("goblin")!.Pool("HP"));
        Assert.Equal(2, _store.Sessions[_session.Id].Events.Count);
    }

    [Fact]
    public async Task AFailedLogWrite_IsUnsavedToo_AndTheNextCommandWritesBothLines()
    {
        await using var runtime = Table(Actor("goblin"));
        _store.BeforeSessionWrite = Once();

        await Assert.ThrowsAsync<TableNotSavedException>(() => runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 10, "dm")));
        Assert.Equal(20, runtime.Snapshot.Actor("goblin")!.Pool("HP"));

        await runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 1, "dm"));
        Assert.Equal(19, StoredHp("goblin"));
        Assert.Equal(2, _store.Sessions[_session.Id].Events.Count);
    }

    [Fact]
    public async Task AFailedEncounterWrite_IsWrittenWithTheNextCommand()
    {
        await using var runtime = Table(Actor("goblin"));
        _store.BeforeEncounterWrite = Once();

        await Assert.ThrowsAsync<TableNotSavedException>(() => runtime.EnqueueAsync(new SetInitiativeCommand("goblin", 12)));
        Assert.Single(runtime.Snapshot.Encounter!.Participants);
        Assert.Empty(_store.Encounters);

        await runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 1, "dm"));
        Assert.Equal(12, Assert.Single(Assert.Single(_store.Encounters).Value.Participants).InitiativeRoll);
    }

    [Fact]
    public async Task AFailedWriteOfTheCampaignsClocks_IsWrittenWithTheNextCommand()
    {
        await using var runtime = Table(Actor("goblin"));
        var written = new List<string>();
        var failed = false;
        var objects = Substitute.For<ICampaignObjectsRepository>();
        objects.WriteKeysAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, object>>(), Arg.Any<IReadOnlyCollection<string>>()).ReturnsForAnyArgs(call =>
        {
            if (!failed)
            {
                failed = true;
                throw new IOException("the database is away");
            }

            written.AddRange(call.ArgAt<IReadOnlyCollection<string>>(2));
            return Task.CompletedTask;
        });
        runtime.CampaignObjectsStore = objects;

        await Assert.ThrowsAsync<TableNotSavedException>(() => runtime.EnqueueAsync(new Writes(r =>
        {
            r.CampaignObjectState["doom"] = 1L;
            r.CampaignKeyWritten("doom");
        })));
        Assert.Empty(written);

        await runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 1, "dm"));
        Assert.Equal(new[] { "doom" }, written);
    }

    [Fact]
    public async Task WhatIsStillUnsavedWhenTheTableEnds_IsWrittenAsItEnds()
    {
        var runtime = Table(Actor("goblin"));
        _store.BeforeActorWrite = Once();
        await Assert.ThrowsAsync<TableNotSavedException>(() => runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 10, "dm")));

        await runtime.DisposeAsync();

        Assert.Equal(20, StoredHp("goblin"));
    }

    [Fact]
    public async Task ACommandThatThrowsHalfWay_StillShowsWhatItChanged_AndFailsAsItself()
    {
        await using var runtime = Table(Actor("goblin"));
        var told = 0;
        runtime.StateChanged += _ => told++;

        await Assert.ThrowsAsync<FormatException>(() => runtime.EnqueueAsync(new Writes(r =>
        {
            r.GetEntity("goblin")!.Value.Get<ResourcePoolComponent>().Set("HP", 5);
            throw new FormatException("d?");
        })));

        Assert.Equal(5, runtime.Snapshot.Actor("goblin")!.Pool("HP"));
        Assert.Equal(1, told);
    }

    [Fact]
    public async Task AnUnsavedSheetEdit_SurvivesTheDocumentBeingReadAgain()
    {
        var goblin = Actor("goblin");
        await using var runtime = Table(goblin);
        _store.BeforeActorWrite = Once();
        var edited = InMemoryTableStore.Clone(goblin);
        edited.Sheet["notes"] = "Hates fire";
        await Assert.ThrowsAsync<TableNotSavedException>(() =>
            runtime.EnqueueAsync(new ReplaceActorCommand(edited, goblin.Sheet, new CampaignAccess("c", "dm", CampaignRole.DM), null)));

        // The GM shows the goblin to the players: the table takes the stored document, which does not have the edit yet.
        _store.Actors["goblin"].Visibility = ActorVisibility.Known;
        await runtime.EnqueueAsync(new RefreshActorCommand(InMemoryTableStore.Clone(_store.Actors["goblin"]), ActorVisibility.Known));
        await runtime.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 1, "dm"));

        Assert.Equal("Hates fire", _store.Actors["goblin"].Sheet["notes"]);
        Assert.Equal(ActorVisibility.Known, _store.Actors["goblin"].Visibility);
    }

    private sealed record Writes(Action<CampaignRuntime> Change) : IRuntimeCommand
    {
        public IReadOnlyCollection<string> AffectedActorIds { get; } = new[] { "goblin" };
        public void Apply(CampaignRuntime runtime) => Change(runtime);
        public SessionEvent Describe(CampaignRuntime runtime) => new() { Type = "Test", Description = "test" };
    }
}
