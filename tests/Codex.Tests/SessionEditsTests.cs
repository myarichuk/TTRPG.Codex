using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>
/// A session's page is open while the table runs it and while a co-GM edits it. Saving a corrected title from a page loaded before that must not put
/// the page's old status and recap back over what is stored now.
/// </summary>
public class SessionEditsTests
{
    private static readonly MentionDirectory Mentions = new(new[] { new ActorDocument { Id = "a1", Name = "Vex", Kind = ActorKind.PlayerCharacter } }, Array.Empty<LocationDocument>(), Array.Empty<MentionItem>(), true);

    // The mention holds the name Vex had when it was written; the box shows today's.
    private static SessionDocument Session() => new()
    {
        Title = "Frist night", Status = SessionStatus.Planned, Date = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), Recap = "[[actor:a1|Old name]] won.", DmSummary = "Secret"
    };

    private static SessionEdits Edits(SessionDocument loaded, string? title = null, SessionStatus? status = null, DateTime? date = null, string? recap = null, string? summary = null) =>
        SessionEdits.Between(loaded, title ?? loaded.Title, status ?? loaded.Status, date, recap ?? Mentions.ForEditing(loaded.Recap), summary ?? Mentions.ForEditing(loaded.DmSummary), Mentions);

    [Fact]
    public void ACorrectedTitleIsAllThatIsWritten()
    {
        var edits = Edits(Session(), title: " First night ");
        var stored = Session();
        stored.Status = SessionStatus.Live;
        stored.Recap = "A co-GM's recap";
        stored.DmSummary = "Theirs";

        edits.ApplyTo(stored);

        Assert.Equal("First night", stored.Title);
        Assert.Equal(SessionStatus.Live, stored.Status);
        Assert.Equal("A co-GM's recap", stored.Recap);
        Assert.Equal("Theirs", stored.DmSummary);
    }

    [Fact]
    public void EveryFieldThatWasChangedIsWritten()
    {
        var day = new DateTime(2026, 3, 8, 12, 0, 0, DateTimeKind.Utc);
        var stored = Session();

        Edits(Session(), "New", SessionStatus.Completed, day, "@Vex lost.", "").ApplyTo(stored);

        Assert.Equal("New", stored.Title);
        Assert.Equal(SessionStatus.Completed, stored.Status);
        Assert.Equal(day, stored.Date);
        Assert.Contains("[[actor:a1", stored.Recap);
        Assert.EndsWith("lost.", stored.Recap);
        Assert.Equal(string.Empty, stored.DmSummary); // cleared on purpose, which is not the same as left alone
    }

    [Fact]
    public void APageNobodyTypedInHasNoEdits()
    {
        Assert.False(Edits(Session()).Any);
        Assert.True(Edits(Session(), summary: "More").Any);
    }
}
