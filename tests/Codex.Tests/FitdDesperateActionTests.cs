using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>"When you make a desperate action roll, mark 1 xp in the attribute for the action you rolled": the real Forged in the Dark system, with the roll made
/// as the app makes it (not an event written by hand, which is how a handler for an event nobody raised once passed its test).</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class FitdDesperateActionTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private static readonly SystemDefinition Fitd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "fitd-srd", "system.yaml"));

    private readonly RavenDbService _dbService;

    public FitdDesperateActionTests(RavenDbFixture fixture) => _dbService = fixture.Open("FitdDesperate_" + Guid.NewGuid());

    public void Dispose() => _dbService.Dispose();

    private static Dictionary<string, object> Scoundrel() => new()
    {
        ["kind"] = "scoundrel",
        ["actions"] = new Dictionary<string, object> { ["prowl"] = new Dictionary<string, object> { ["rating"] = 2L }, ["hunt"] = new Dictionary<string, object> { ["rating"] = 1L } }
    };

    private static SheetRollRequest Action(string action, string? position)
    {
        var inputs = new Dictionary<string, object?> { ["action"] = action };
        if (position != null) inputs["position"] = position;
        return new SheetRollRequest { Definition = "action", Inputs = inputs };
    }

    private async Task<(CampaignRuntime Runtime, ActorDocument Actor, SessionDocument Session)> TableAsync()
    {
        var actors = new ActorRepository(_dbService);
        var sessions = new RavenSessionRepository(_dbService);
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<ActiveEffectsComponent>();
        var campaignId = Guid.NewGuid().ToString();
        var actor = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Nadja", Kind = ActorKind.PlayerCharacter, Sheet = Scoundrel() };
        ActorSheetSync.ApplySheetToState(actor, Fitd, registry);
        await actors.SaveAsync(actor);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, actors, registry, NullLogger.Instance, sessions, session, system: Fitd);
        runtime.Hydrate(new[] { actor });
        return (runtime, actor, session);
    }

    private static int Marks(CampaignRuntime runtime, ActorDocument actor, string track) => runtime.GetEntity(actor.Id)!.Value.Get<ResourcePoolComponent>().Get(track);

    /// <summary>The table card's own buttons: a track nobody marked before and harm written down reach the snapshot every page draws from, and undo takes the last one back.</summary>
    [Fact]
    public async Task StressAndHarm_ChangedAtTheTable_AreInTheSnapshotsSheet()
    {
        var (runtime, actor, _) = await TableAsync();
        await using var __ = runtime;
        Dictionary<string, object> Live() => runtime.Snapshot.Actor(actor.Id)!.LiveView(Fitd, Scoundrel());
        static SheetIntent Intent(string kind, params (string, object?)[] fields) => new(kind, null, fields.ToDictionary(f => f.Item1, f => f.Item2));

        await runtime.EnqueueAsync(new ChangeTrackCommand(actor.Id, Intent(SheetEvents.SetKind, ("track", "stress"), ("to", 3))));
        Assert.Equal(3L, Live()["stress"]);

        await runtime.EnqueueAsync(new ChangeTrackCommand(actor.Id, Intent(SheetEvents.MarkKind, ("track", "harm"), ("text", "Cracked rib"), ("level", 1))));
        Assert.True(Live().ContainsKey("harm"));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(actor.Id));
        Assert.False(Live().ContainsKey("harm"));
        Assert.Equal(3L, Live()["stress"]);
    }

    [Theory]
    [InlineData("prowl", "xp_prowess")]
    [InlineData("hunt", "xp_insight")]
    public async Task ADesperateAction_MarksItsAttribute_SaysSo_AndUndoTakesItBack(string action, string track)
    {
        var (runtime, actor, session) = await TableAsync();
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MakeRollCommand(actor.Id, "player", Action(action, "desperate"), Dice: new SequenceDiceSource([1, 1])));

        Assert.Equal(1, Marks(runtime, actor, track));
        Assert.Equal(1, new[] { "xp_insight", "xp_prowess", "xp_resolve", "xp_playbook" }.Sum(t => Marks(runtime, actor, t)));
        Assert.Contains((await new RavenSessionRepository(_dbService).GetAsync(session.Id))!.Events, e => e.Description.Contains("0 → 1"));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(actor.Id));
        Assert.Equal(0, Marks(runtime, actor, track));
    }

    [Theory]
    [InlineData("risky")]
    [InlineData("controlled")]
    [InlineData(null)]
    public async Task AnyOtherPosition_MarksNothing(string? position)
    {
        var (runtime, actor, _) = await TableAsync();
        await using var __ = runtime;

        var command = new MakeRollCommand(actor.Id, "player", Action("prowl", position), Dice: new SequenceDiceSource([6, 6]));
        await runtime.EnqueueAsync(command);

        Assert.Null(command.Failed);
        Assert.Equal(0, Marks(runtime, actor, "xp_prowess"));
    }

    [Fact]
    public async Task AResistanceRoll_StillOnlyCostsStress()
    {
        var (runtime, actor, session) = await TableAsync();
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MakeRollCommand(actor.Id, "player",
            new SheetRollRequest { Definition = "resistance", Inputs = new Dictionary<string, object?> { ["attribute"] = "prowess" } }, Dice: new SequenceDiceSource([4])));

        Assert.Equal(2, Marks(runtime, actor, "stress"));
        Assert.DoesNotContain((await new RavenSessionRepository(_dbService).GetAsync(session.Id))!.Events, e => e.Description.Contains("could not"));
    }

    [Theory]
    [InlineData("desperate", 1)]
    [InlineData("risky", null)]
    public void OffTheTable_TheSheetsOwnRollRaisesTheSameEvent(string position, int? marks)
    {
        var sheet = Scoundrel();
        var roll = SheetRolls.Roll(Fitd, NullEntryResolver.Instance, sheet, Action("prowl", position), new SequenceDiceSource([5, 2]));

        SheetEvents.Raise(Fitd, NullEntryResolver.Instance, sheet, SheetEvent.Rolled(Fitd, roll));

        Assert.Equal(marks, YamlValues.GetInt(sheet, "xp_prowess"));
    }

    [Fact]
    public async Task TheLogSaysWhichActionWasRolled_AndHow()
    {
        var (runtime, actor, session) = await TableAsync();
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MakeRollCommand(actor.Id, "player", Action("prowl", null), Dice: new SequenceDiceSource([5, 2])));

        var stored = (await new RavenSessionRepository(_dbService).GetAsync(session.Id))!;
        Assert.Equal(["Prowl", "risky", "standard"], Assert.Single(stored.RollLog).Choices);
        Assert.Contains(stored.Events, e => e.Description.StartsWith("Nadja rolled Action roll: Prowl, risky, standard: partial", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMoment_IsOneSentence_AndWhatItsRuleChangedAnother()
    {
        var (runtime, actor, session) = await TableAsync();
        await using var _ = runtime;
        runtime.GetEntity(actor.Id)!.Value.Get<ResourcePoolComponent>().Set("armor", 1);

        await runtime.EnqueueAsync(new MomentCommand(actor.Id, "loadChosen"));

        // The boxes that were empty already are not said to have changed.
        Assert.Equal("Load chosen for Nadja. Nadja: Armor 1 \u2192 0.", (await new RavenSessionRepository(_dbService).GetAsync(session.Id))!.Events[^1].Description);
    }
}
