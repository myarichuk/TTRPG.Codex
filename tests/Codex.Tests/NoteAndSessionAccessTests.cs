using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>
/// A page keeps the access it resolved when it opened, for as long as its tab stays open. So adding a note, planning a session and editing one
/// read the caller's role from the campaign as stored, as every other write does (F13): someone removed from the campaign, or a co-GM who no
/// longer is one, writes nothing.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class NoteAndSessionAccessTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private const string Camp = "camp";

    private readonly RavenDbService _db;
    private readonly RavenNoteRepository _notes;
    private readonly RavenSessionRepository _sessions;

    public NoteAndSessionAccessTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("NoteSessionAccess_" + Guid.NewGuid());
        _notes = new RavenNoteRepository(_db);
        _sessions = new RavenSessionRepository(_db);
    }

    public void Dispose() => _db.Dispose();

    private CampaignAccess Access(string user, CampaignRole role) => TestAccess.Member(_db, Camp, user, role);

    private void Change(Action<CampaignDocument> change)
    {
        using var session = _db.Store.OpenSession();
        change(session.Load<CampaignDocument>(Camp));
        session.SaveChanges();
    }

    private static NoteDocument Note(string id, string text = "Hello") =>
        new() { Id = id, CampaignId = Camp, TargetId = "wiki:x", AuthorId = "p1", Content = text, Visibility = CommentVisibility.Public };

    private async Task<SessionDocument> PlannedAsync()
    {
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = Camp, Title = "Before", DmSummary = "Mine" };
        await _sessions.SaveAsync(session);
        return session;
    }

    [Fact]
    public async Task AMemberAddsANote_AsThemselves_InTheirCampaign_Async()
    {
        Access("gm", CampaignRole.DM);
        var player = Access("p1", CampaignRole.Player);
        var note = Note("n1");
        note.AuthorId = "gm";
        note.CampaignId = "someone-elses";

        Assert.True(await _notes.CreateNoteAsync(note, player));

        var stored = Assert.Single(await _notes.GetAllForCampaignAsync(Camp));
        Assert.Equal("p1", stored.AuthorId);
        Assert.Equal(CommentVisibility.Public, stored.Visibility);
    }

    [Fact]
    public async Task SomeoneRemovedFromTheCampaignAddsNoNote_Async()
    {
        Access("gm", CampaignRole.DM);
        var player = Access("p1", CampaignRole.Player);
        Change(c => c.Members.RemoveAll(m => m.UserId == "p1"));

        Assert.False(await _notes.CreateNoteAsync(Note("n1"), player));
        Assert.Empty(await _notes.GetAllForCampaignAsync(Camp));
    }

    [Fact]
    public async Task ANoteLongerThanATextMayBe_OrWithTheIdOfAnother_IsRefused_Async()
    {
        var gm = Access("gm", CampaignRole.DM);
        var player = Access("p1", CampaignRole.Player);

        Assert.False(await _notes.CreateNoteAsync(Note("long", new string('a', TextLimits.MaxChars + 1)), player));
        Assert.True(await _notes.CreateNoteAsync(Note("n1", "The GM's"), gm));
        Assert.False(await _notes.CreateNoteAsync(Note("n1", "Not any more"), player));

        Assert.Equal("The GM's", Assert.Single(await _notes.GetAllForCampaignAsync(Camp)).Content);
    }

    [Fact]
    public async Task OnlyAGmEditsASession_ByTheRoleTheyHaveNow_Async()
    {
        var gm = Access("gm", CampaignRole.DM);
        var player = Access("p1", CampaignRole.Player);
        var coGm = Access("co", CampaignRole.DM);
        var session = await PlannedAsync();

        Assert.Null(await _sessions.UpdateAsync(session.Id, player, s => s.Title = "Hijacked"));
        Change(c => c.Members.Single(m => m.UserId == "co").Role = CampaignRole.Player);
        Assert.Null(await _sessions.UpdateAsync(session.Id, coGm, s => s.Title = "Hijacked"));
        Assert.Equal("Before", (await _sessions.GetAsync(session.Id))!.Title);

        Assert.Equal("After", (await _sessions.UpdateAsync(session.Id, gm, s => s.Title = "After"))!.Title);
        Assert.Equal("After", (await _sessions.GetAsync(session.Id))!.Title);
        // The GM of another campaign is not this session's.
        Assert.Null(await _sessions.UpdateAsync(session.Id, TestAccess.Member(_db, "other", "gm2", CampaignRole.DM), s => s.Title = "Hijacked"));
        Assert.Equal("After", (await _sessions.GetAsync(session.Id))!.Title);
    }

    [Fact]
    public async Task OnlyAGmPlansASession_InTheirCampaign_AndNeverOverAnother_Async()
    {
        var gm = Access("gm", CampaignRole.DM);
        var player = Access("p1", CampaignRole.Player);
        var existing = await PlannedAsync();

        Assert.False(await _sessions.CreateAsync(new SessionDocument { Id = "s-player", CampaignId = Camp }, player));
        Assert.Null(await _sessions.GetAsync("s-player"));
        Assert.False(await _sessions.CreateAsync(new SessionDocument { Id = existing.Id, CampaignId = Camp, Title = "Over it" }, gm));
        Assert.Equal("Before", (await _sessions.GetAsync(existing.Id))!.Title);

        Assert.True(await _sessions.CreateAsync(new SessionDocument { Id = "s-gm", CampaignId = "someone-elses", Title = "Next" }, gm));
        Assert.Equal(Camp, (await _sessions.GetAsync("s-gm"))!.CampaignId);
    }
}
