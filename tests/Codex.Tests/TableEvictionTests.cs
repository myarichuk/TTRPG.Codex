using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// Ending a table while something else is going on: a start pressed before the old table has written its last command, and a store that fails while the
/// session is being closed.
/// </summary>
public class TableEvictionTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly CampaignAccess Gm = new("c", "gm", CampaignRole.DM);

    private readonly InMemoryTableStore _store = new();
    private readonly ICampaignRepository _campaigns = Substitute.For<ICampaignRepository>();
    private readonly CampaignDocument _campaign = new() { Id = "c", OwnerId = "gm", Name = "Salt", SystemId = "none" };
    private readonly CampaignRuntimeManager _manager;

    public TableEvictionTests()
    {
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<ActiveEffectsComponent>();
        var pool = new ResourcePoolComponent();
        pool.Set("HP", 30);
        pool.Set("HP_Max", 30);
        _store.Actors["goblin"] = new ActorDocument { Id = "goblin", CampaignId = "c", Name = "Goblin", State = registry.Snapshot(new object[] { pool }) };
        _campaigns.GetAsync("c").Returns(_ => Task.FromResult<CampaignDocument?>(InMemoryTableStore.Clone(_campaign)));
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, registry, Substitute.For<IContentPackLoader>());
        _manager = new CampaignRuntimeManager(_store.ActorRepository(), _store.SessionRepository(), _campaigns, _store.EncounterRepository(), registry, loader, NullLoggerFactory.Instance);
    }

    [Fact]
    public async Task AStartWhileTheOldTableIsStillWriting_WaitsForIt_AndRunsASessionThatStaysLive()
    {
        var old = await _manager.GetOrStartAsync(_campaign, Gm);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.BeforeActorWrite = _ =>
        {
            writing.TrySetResult();
            return release.Task;
        };
        var hit = old.EnqueueAsync(new ApplyDamageCommand("goblin", "HP", 10, "gm"));
        await writing.Task.WaitAsync(Patience);

        var ending = _manager.EvictAsync("c");
        var starting = _manager.GetOrStartAsync(_campaign, Gm);
        await Task.WhenAny(starting, Task.Delay(300));
        var startedEarly = starting.IsCompleted;
        release.SetResult();

        await hit.WaitAsync(Patience);
        Assert.True(await ending.WaitAsync(Patience));
        var started = await starting.WaitAsync(Patience);

        Assert.False(startedEarly);
        Assert.Equal(20, started.Snapshot.Actor("goblin")!.Pool("HP"));
        Assert.Equal(SessionStatus.Completed, _store.Sessions[old.ActiveSession!.Id].Status);
        Assert.Equal(SessionStatus.Live, _store.Sessions[started.ActiveSession!.Id].Status);
        await _manager.EvictAsync("c");
    }

    [Fact]
    public async Task ATableWhoseSessionCannotBeClosed_StillTellsEveryOpenPageItEnded()
    {
        await _manager.GetOrStartAsync(_campaign, Gm);
        var told = new List<string>();
        _manager.RuntimeChanged += told.Add;
        _campaigns.GetAsync("c").Returns<Task<CampaignDocument?>>(_ => throw new IOException("the database is away"));

        await Assert.ThrowsAsync<IOException>(() => _manager.EvictAsync("c"));

        Assert.Equal(new[] { "c" }, told);
        Assert.Null(_manager.TryGet("c"));
    }
}
