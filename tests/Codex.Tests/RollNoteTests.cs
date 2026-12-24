using Codex.Web.Components.Shared;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>The one note on a roll of the table's log: written by whoever rolled or the GM, kept with the stored roll, and never a change to the roll.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class RollNoteTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _dbService;

    public RollNoteTests(RavenDbFixture fixture) => _dbService = fixture.Open("RollNote_" + Guid.NewGuid());

    public void Dispose() => _dbService.Dispose();

    private async Task<(CampaignRuntime Runtime, Func<Task<SessionDocument>> Stored)> TableAsync()
    {
        var sessions = new RavenSessionRepository(_dbService);
        var campaignId = Guid.NewGuid().ToString();
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, new ActorRepository(_dbService), new ComponentRegistry(), NullLogger.Instance, sessions, session);
        return (runtime, async () => (await sessions.GetAsync(session.Id))!);
    }

    [Fact]
    public async Task TheRollerAndTheGm_WriteTheNote_TheLastOneStays_AndTheRollDoesNotChange()
    {
        var (runtime, stored) = await TableAsync();
        await using var _ = runtime;
        await runtime.EnqueueAsync(new RollDiceCommand("1d20+3", null, "player", false));
        var roll = runtime.Snapshot.RollLog.Single();
        var (total, result) = (roll.Total, roll.Result);

        await runtime.EnqueueAsync(new SetRollNoteCommand(roll.Id, "player", false, "  for the rope swing "));
        Assert.Equal(new RollNoteText("for the rope swing", "player", Edited: false), Assert.Single((await stored()).RollLog).Note);

        // Another player's words are ignored.
        await runtime.EnqueueAsync(new SetRollNoteCommand(roll.Id, "someone-else", false, "cheater"));
        Assert.Equal("for the rope swing", Assert.Single((await stored()).RollLog).Note!.Text);

        await runtime.EnqueueAsync(new SetRollNoteCommand(roll.Id, "gm", true, new string('a', 500)));
        var kept = Assert.Single((await stored()).RollLog);
        Assert.Equal((RollNoteText.MaxChars, "gm", true), (kept.Note!.Text.Length, kept.Note.AuthorId, kept.Note.Edited));
        Assert.Equal((total, result), (kept.Total, kept.Result));

        await runtime.EnqueueAsync(new SetRollNoteCommand(roll.Id, "player", false, " "));
        Assert.Null(Assert.Single((await stored()).RollLog).Note);
    }

    [Fact]
    public async Task ANoteOnASecretRoll_IsNotToldToThePlayers_AndNoLineRepeatsItsWords()
    {
        var (runtime, stored) = await TableAsync();
        await using var _ = runtime;
        await runtime.EnqueueAsync(new RollDiceCommand("1d20", null, "gm", true));
        await runtime.EnqueueAsync(new SetRollNoteCommand(runtime.Snapshot.RollLog.Single().Id, "gm", true, "the butler lies"));

        var session = await stored();
        Assert.Equal("the butler lies", Assert.Single(session.RollLog).Note!.Text);
        Assert.Equal("Note.AddedSecret", session.Events[^1].Parts[0].Key);
        Assert.DoesNotContain(session.Events, e => e.Description.Contains("butler", StringComparison.Ordinal));
        Assert.Empty(TableVisibility.Rolls(session.RollLog, isDm: false, new HashSet<string>()));
    }
}
