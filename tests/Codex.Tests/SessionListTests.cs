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

    [Fact]
    public async Task ASearchThroughTheWriting_ReadsNoLog_AndItsCopiesAreNeverSaved_Async()
    {
        var played = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        await _sessions.SaveAsync(new SessionDocument
        {
            Id = "w1", CampaignId = "writing", Title = "Long night", Date = played, Status = SessionStatus.Completed, Recap = "They met [[actor:mara]].", DmSummary = "Mara lied.",
            Notes = [new SessionNote { Id = "n1", AuthorId = "gm", Text = "A secret about [[actor:mara]].", IsSecret = true, SpeakerActorId = "mara", Timestamp = played }],
            Events = [new SessionEvent { Type = "Combat", Description = "Hit" }], RollLog = [new RollLogEntry()]
        });
        await _sessions.SaveAsync(new SessionDocument { Id = "w2", CampaignId = "writing", Title = "Next", Date = played.AddDays(7) });

        var asked = new List<string>();
        _db.Store.OnBeforeQuery += (_, e) => asked.Add(e.QueryCustomization.ToString()!);
        var read = await _sessions.GetWritingForCampaignAsync("writing");

        // The log and the rolls stay in the database: the query names what it wants.
        Assert.Contains("select", Assert.Single(asked), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { "w2", "w1" }, read.Select(s => s.Id));
        var first = read[1];
        Assert.Equal(("writing", "Long night", played, SessionStatus.Completed, "They met [[actor:mara]].", "Mara lied."),
            (first.CampaignId, first.Title, first.Date, first.Status, first.Recap, first.DmSummary));
        var note = Assert.Single(first.Notes);
        Assert.Equal(("n1", "gm", "A secret about [[actor:mara]].", true, "mara", played), (note.Id, note.AuthorId, note.Text, note.IsSecret, note.SpeakerActorId, note.Timestamp));
        Assert.Empty(first.Events);
        Assert.Empty(first.RollLog);

        // Saved, such a copy would empty the log.
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sessions.SaveAsync(first));
        Assert.Single((await _sessions.GetAsync("w1"))!.Events);
    }
}
