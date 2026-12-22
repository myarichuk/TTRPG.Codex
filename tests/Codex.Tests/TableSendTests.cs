using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Localization;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What a page is told when a command does not go through cleanly: the table is closed, the change is made but not stored, or the command itself failed.</summary>
public class TableSendTests
{
    private readonly InMemoryTableStore _store = new();
    private readonly ComponentRegistry _registry = new();

    private CampaignRuntime Table()
    {
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
        var pool = new ResourcePoolComponent();
        pool.Set("uses_charm", 3);
        pool.Set("uses_charm_Max", 3);
        var actor = new ActorDocument { Id = "vex", CampaignId = "c", Name = "Vex", State = _registry.Snapshot(new object[] { pool }) };
        _store.Actors["vex"] = InMemoryTableStore.Clone(actor);
        var runtime = new CampaignRuntime("c", _store.ActorRepository(), _registry, NullLogger.Instance);
        runtime.Hydrate(new[] { actor });
        return runtime;
    }

    private static RollOptIn Ends(string condition) => new("o1", "Spend it", "+1", "Source", null, true, condition);

    [Fact]
    public async Task ATableThatWasEnded_SaysItIsClosed_NotThatItIsBusy()
    {
        var runtime = Table();
        await runtime.DisposeAsync();

        await Assert.ThrowsAsync<TableClosedException>(() => runtime.EnqueueAsync(new ApplyDamageCommand("vex", "HP", 1, "dm")));
    }

    [Fact]
    public async Task ACommandThatDoesNotGoThrough_BecomesAMessage_ThatSaysWhetherTheTableChanged()
    {
        var L = Localizer.For("en");
        var runtime = Table();

        Assert.Equal((true, null), await runtime.TrySendAsync(new AdjustResourceCommand("vex", "uses_charm", -1, "Lucky charm"), L, NullLogger.Instance));

        // A typo in the dice box is the person's own, and the table did nothing.
        var typo = await runtime.TrySendAsync(new RollDiceCommand("d?", null, "gm", false), L, NullLogger.Instance);
        Assert.False(typo.Done);
        Assert.NotEqual(L["Combat.CommandFailed"], typo.Problem!.Text);

        _store.BeforeActorWrite = _ => throw new IOException("the database is away");
        var unsaved = await runtime.TrySendAsync(new AdjustResourceCommand("vex", "uses_charm", -1, "Lucky charm"), L, NullLogger.Instance);
        Assert.True(unsaved.Done);
        Assert.Equal(L["Combat.NotSavedYet"], unsaved.Problem!.Text);

        await runtime.DisposeAsync();
        var closed = await runtime.TrySendAsync(new AdjustResourceCommand("vex", "uses_charm", -1, "Lucky charm"), L, NullLogger.Instance);
        Assert.False(closed.Done);
        Assert.Equal(L["Combat.TableClosed"], closed.Problem!.Text);
        Assert.Equal(L["Combat.TableClosed"], (await ((CampaignRuntime?)null).TrySendAsync(new NextTurnCommand(), L, NullLogger.Instance)).Problem!.Text);
    }

    [Fact]
    public async Task ASpendTheStoreDidNotTakeYet_IsSpent_SoTheSheetTakesTheTablesNumber()
    {
        await using var runtime = Table();
        _store.BeforeActorWrite = _ => throw new IOException("the database is away");
        var sheet = new Dictionary<string, object> { ["uses_charm"] = 3L };

        Assert.True(await RollBonusLive.SpendAsync(runtime, "vex", ("uses_charm", -1, "Lucky charm"), sheet));

        Assert.Equal(2, YamlValues.GetInt(sheet, "uses_charm"));
    }

    [Fact]
    public async Task ABonusThatEndsSeveralConditions_EndsThemAll_WhenTheStoreDidNotTakeTheFirst()
    {
        await using var runtime = Table();
        foreach (var condition in new[] { "Raging", "Hidden" })
        {
            await runtime.EnqueueAsync(new AddStatusEffectCommand("vex", condition, "x", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, "vex"));
        }

        _store.BeforeActorWrite = _ => throw new IOException("the database is away");

        Assert.Equal(2, await RollBonusLive.EndAtTableAsync(runtime, "vex", new[] { Ends("Raging"), Ends("Hidden") }));
        Assert.Empty(runtime.Snapshot.Actor("vex")!.Effects);
    }
}
