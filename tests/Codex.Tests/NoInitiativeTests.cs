using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A system that rolls no initiative (Forged in the Dark) still has an order at the table: who joined when, with no die and no word of initiative.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class NoInitiativeTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _dbService;

    public NoInitiativeTests(RavenDbFixture fixture) => _dbService = fixture.Open("NoInitiative_" + Guid.NewGuid());

    public void Dispose() => _dbService.Dispose();

    private static SystemDefinition Load(string id) => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    [Theory]
    [InlineData("srd5e", true)]
    [InlineData("bfrd", true)]
    [InlineData("four-degrees", true)]
    [InlineData("street-sheet", true)]
    [InlineData("fitd-srd", false)]
    public void WhichSystemsRollInitiative(string id, bool rolls) => Assert.Equal(rolls, TableInitiative.Used(Load(id)));

    [Fact]
    public void ASystemThatNamesItsOwnInitiativeDie_RollsIt_EvenWithoutHitPoints()
    {
        var system = Load("fitd-srd");
        system.Dice.Initiative = "1d6";
        Assert.True(TableInitiative.Used(system));
        Assert.True(TableInitiative.Used(null));
    }

    [Fact]
    public async Task EachOneJoinsAtTheEnd_NothingIsRolled_AndTheLogSaysNothingOfInitiative()
    {
        var sessions = new RavenSessionRepository(_dbService);
        var campaignId = Guid.NewGuid().ToString();
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await sessions.SaveAsync(session);
        await using var runtime = new CampaignRuntime(campaignId, new ActorRepository(_dbService), new ComponentRegistry(), NullLogger.Instance, sessions, session);
        await runtime.EnqueueAsync(new UseDefinitionCommand(Load("fitd-srd")));

        // "z" first: with one shared number the ids would decide, and put it last.
        foreach (var id in new[] { "z", "m", "a", "z" }) await runtime.EnqueueAsync(new RollInitiativeCommand(id, "1d20", "gm"));
        await runtime.EnqueueAsync(new RemoveParticipantCommand("m"));

        Assert.Equal(new[] { "z", "a" }, runtime.Snapshot.Encounter!.Participants.Select(p => p.ActorId));
        Assert.Empty(runtime.Snapshot.RollLog);
        var events = (await sessions.GetAsync(session.Id))!.Events;
        Assert.Contains(events, e => e.Type == "OrderJoined");
        Assert.Contains(events, e => e.Type == "OrderLeft");
        Assert.DoesNotContain(events, e => e.Description.Contains("initiative", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("en", 1, "Start Ambush? One creature joins.")]
    [InlineData("en", 3, "Start Ambush? 3 creatures join.")]
    [InlineData("he", 2, "להתחיל את Ambush? שני יצורים מצטרפים.")]
    [InlineData("ru", 5, "Начать «Ambush»? Вступают 5 существ.")]
    public void TheConfirmSentence_PromisesNoRoll(string culture, int creatures, string expected) =>
        Assert.Equal(expected, PreparedConfirm.Text(Localizer.For(culture), "Ambush", creatures, 0, rolls: false));
}
