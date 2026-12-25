using System.IO.Compression;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Codex.Tests;

/// <summary>A database session allows 30 requests, and a document can hold far more pictures than that (a book, a campaign's pack art), so reading them all
/// may not go through one session. And one campaign that cannot be backed up must not cost every other campaign its backup.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BackupManyAttachmentsTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private const int Many = 40;

    private readonly RavenDbService _db;
    private readonly CampaignRepository _campaigns;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "codex-many-" + Guid.NewGuid().ToString("N")[..8]);

    public BackupManyAttachmentsTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("ManyAttachments_" + Guid.NewGuid());
        _campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), new ActorRepository(_db), new RavenSessionRepository(_db), new RavenNoteRepository(_db),
            new RegionRepository(_db), new FactRepository(_db), new RavenHomebrewRepository(_db), new RavenEncounterRepository(_db));
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private CampaignExportService Export(INoteRepository? notes = null) => new(_campaigns, new ActorRepository(_db), new RavenSessionRepository(_db),
        new RavenEncounterRepository(_db), new FactRepository(_db), notes ?? new RavenNoteRepository(_db), new RegionRepository(_db), new RavenHomebrewRepository(_db));

    private async Task<string> CampaignAsync(string name)
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = name, SystemId = "srd5e" };
        await _campaigns.SaveAsync(campaign);
        return campaign.Id;
    }

    private static byte[] Picture(int n) => [0x89, 0x50, 0x4E, 0x47, (byte)n];

    private async Task AttachManyAsync(string documentId)
    {
        using var session = _db.Store.OpenAsyncSession();
        for (var i = 0; i < Many; i++) session.Advanced.Attachments.Store(documentId, $"art-{i:00}", new MemoryStream(Picture(i)), "image/png");
        await session.SaveChangesAsync();
    }

    [Fact]
    public async Task TheBackup_WritesEveryPictureOfADocumentWithFortyOfThem()
    {
        var id = await CampaignAsync("Illustrated");
        await AttachManyAsync(id);

        var written = await new JsonBackups(_db, _campaigns, Export()).WriteAsync(_root, DateTime.UtcNow);

        var images = Path.Combine(written.Folder, "campaigns", id, "images", id);
        Assert.Equal(Many, Directory.GetFiles(images).Length);
        Assert.Equal(Many, written.Images);
        Assert.Equal(Picture(0), await File.ReadAllBytesAsync(Path.Combine(images, "art-00.png")));
        Assert.Equal(Picture(39), await File.ReadAllBytesAsync(Path.Combine(images, "art-39.png")));
    }

    [Fact]
    public async Task ThePersonalExport_HoldsEveryPictureOfADocumentWithFortyOfThem()
    {
        var id = await CampaignAsync("Illustrated");
        await AttachManyAsync(id);

        var buffer = new MemoryStream();
        await new PersonalExport(_db, _campaigns, new RavenVaultRepository(_db), Export()).WriteAsync("gm", "me", buffer);
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);

        Assert.Equal(Many, zip.Entries.Count(e => e.FullName.StartsWith($"campaigns/Illustrated/images/{id}/", StringComparison.Ordinal)));
        using var last = new MemoryStream();
        await using (var stream = zip.GetEntry($"campaigns/Illustrated/images/{id}/art-39.png")!.Open()) await stream.CopyToAsync(last);
        Assert.Equal(Picture(39), last.ToArray());
    }

    [Fact]
    public async Task ABookAndATheme_ReadBackFortyWebCopies_InTheOrderTheyWereKept()
    {
        var gm = new CampaignAccess(await CampaignAsync("Styled"), "gm", CampaignRole.DM);
        var drafts = new RavenBookDraftRepository(_db);
        var files = Enumerable.Range(0, Many)
            .Select(i => new BookCssWebFile($"https://themes.example/{Many - i:00}.png", BookCssWebKind.Picture, "image/png", Picture(i))).ToList();
        var none = new HashSet<string>();

        Assert.NotNull(await drafts.CreateAsync(gm, "party", "en", [new BookDraftGenerated("cast", "Cast", "# Cast", "k1")]));
        Assert.Equal(BookDraftSave.Saved, await drafts.SaveWebAsync(gm, "party", "en", files, none));
        var draft = (await drafts.WebAsync(gm, "party", "en")).Files;
        Assert.Equal(files.Select(f => f.Url), draft.Select(f => f.Url));
        Assert.Equal(files.Last().Bytes, draft.Last().Bytes);

        var theme = (await drafts.SaveThemeAsync(gm, null, "T", ".a{}", true, ["en"], new Dictionary<string, Dictionary<string, string>>(), true, 0)).Theme!;
        Assert.Equal(BookDraftSave.Saved, await drafts.SaveThemeWebAsync(gm, theme.Key, files, none));
        var themed = (await drafts.ThemeWebAsync(gm, theme.Key)).Files;
        Assert.Equal(files.Select(f => f.Url), themed.Select(f => f.Url));
        Assert.Equal(files.Last().Bytes, themed.Last().Bytes);
    }

    [Fact]
    public async Task OneCampaignThatFails_DoesNotStopTheOthers_AndIsNotReportedAsASuccess()
    {
        // Saved last, so it is read first (the newest change comes first): the others come after the failure.
        var before = await CampaignAsync("Before");
        var after = await CampaignAsync("After");
        var broken = await CampaignAsync("Broken table");
        var notes = Substitute.For<INoteRepository>();
        notes.GetAllForCampaignAsync(Arg.Any<string>()).Returns(Array.Empty<NoteDocument>());
        notes.GetAllForCampaignAsync(broken).ThrowsAsync(new InvalidOperationException("the notes cannot be read"));
        var status = new BackupStatus { Folder = _root };
        var service = new BackupService(new JsonBackups(_db, _campaigns, Export(notes)), status, NullLogger<BackupService>.Instance);

        Assert.False(await service.RunIfDueAsync(new DateTime(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc)));

        Assert.Contains("Broken table", status.LastError);
        Assert.Contains("the notes cannot be read", status.LastError);
        Assert.Null(status.LastWrittenAt);
        Assert.Null(JsonBackups.LastWrittenAt(_root)); // nor after a restart
        var folder = Assert.Single(Directory.GetDirectories(_root));
        foreach (var id in new[] { before, after }) Assert.True(File.Exists(Path.Combine(folder, "campaigns", id, "campaign.json")));
        Assert.Contains("the notes cannot be read", await File.ReadAllTextAsync(Path.Combine(folder, "backup.json")));
        Assert.True(File.Exists(Path.Combine(folder, "users.json")));

        // An hour later nothing is written: everything else is in the folder already, and copying it all again every hour helps nobody.
        Assert.False(await service.RunIfDueAsync(new DateTime(2026, 11, 1, 4, 0, 0, DateTimeKind.Utc)));
        Assert.StartsWith("2026-11-01_030000", Path.GetFileName(Assert.Single(Directory.GetDirectories(_root))));

        // Six hours later: still broken, so it is tried again, and the newer attempt replaces the older instead of piling up.
        Assert.False(await service.RunIfDueAsync(new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc)));
        Assert.StartsWith("2026-11-01_090000", Path.GetFileName(Assert.Single(Directory.GetDirectories(_root))));

        // Repaired: "Back up now" does not wait for the next try. A whole backup, which is the only one left, and no error.
        notes.GetAllForCampaignAsync(broken).Returns(Array.Empty<NoteDocument>());
        Assert.True(await service.RunNowAsync(new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc)));
        Assert.Null(status.LastError);
        Assert.Empty(status.LeftOut);
        Assert.Equal("2026-11-01_100000", Path.GetFileName(Assert.Single(Directory.GetDirectories(_root))));
    }
}
