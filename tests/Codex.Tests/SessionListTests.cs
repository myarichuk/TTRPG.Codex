using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>A page that lists the campaign's sessions asks the database for what the list shows, not for every event and roll of every night played.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class SessionListTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db;
    private readonly RavenSessionRepository _sessions;

    public SessionListTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("SessionList_" + Guid.NewGuid());
        _sessions = new RavenSessionRepository(_db);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task TheListHoldsWhatItShows_LatestFirst_AndASessionJustAddedIsInIt_Async()
    {
        var played = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        await _sessions.SaveAsync(new SessionDocument
        {
            Id = "s1", CampaignId = "camp", Title = "Long night", Date = played, Status = SessionStatus.Completed,
            Events = Enumerable.Range(0, 2000).Select(i => new SessionEvent { Type = "Combat", Description = "Hit " + i }).ToList()
        });
        await _sessions.SaveAsync(new SessionDocument { Id = "elsewhere", CampaignId = "other", Title = "Not ours" });

        var asked = new List<string>();
        _db.Store.OnBeforeQuery += (_, e) => asked.Add(e.QueryCustomization.ToString()!);
        Assert.Equal(new SessionSummary { Id = "s1", Title = "Long night", Date = played, Status = SessionStatus.Completed, EventCount = 2000 }, Assert.Single(await _sessions.ListForCampaignAsync("camp")));
        // The fields are picked by the server; without a "select" it sends whole documents.
        Assert.Contains("select", Assert.Single(asked), StringComparison.OrdinalIgnoreCase);

        var gm = TestAccess.Member(_db, "camp", "gm", CampaignRole.DM);
        Assert.True(await _sessions.CreateAsync(new SessionDocument { Id = "s2", Title = "Next", Date = played.AddDays(7) }, gm));
        Assert.Equal(new[] { "s2", "s1" }, (await _sessions.ListForCampaignAsync("camp")).Select(s => s.Id));
    }
}
