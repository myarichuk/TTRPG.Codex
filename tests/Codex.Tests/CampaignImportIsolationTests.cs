using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>The ids in an imported file are the file's claim: whoever may import into campaign A must not be able to write over campaign B's documents, or
/// over another kind of document, by naming their ids. What the app exported itself must still come back, merged, restored and copied.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignImportIsolationTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db;
    private readonly CampaignRepository _campaigns;
    private readonly RavenPreparedEncounterRepository _plans;
    private readonly RavenCampaignObjectsRepository _objects;
    private readonly RavenConsistencyDismissalRepository _dismissals;
    private readonly CampaignExportService _export;

    public CampaignImportIsolationTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("ImportIsolation_" + Guid.NewGuid());
        var (actors, sessions, encounters, facts) = (new ActorRepository(_db), new RavenSessionRepository(_db), new RavenEncounterRepository(_db), new FactRepository(_db));
        var (notes, regions, homebrew, wiki) = (new RavenNoteRepository(_db), new RegionRepository(_db), new RavenHomebrewRepository(_db), new RavenWikiRepository(_db));
        var templates = new RavenTemplateRepository(_db);
        _plans = new RavenPreparedEncounterRepository(_db);
        _objects = new RavenCampaignObjectsRepository(_db);
        _dismissals = new RavenConsistencyDismissalRepository(_db);
        _campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), actors, sessions, notes, regions, facts, homebrew, encounters, wiki,
            templateRepository: templates, campaignObjectsRepository: _objects, consistencyDismissalRepository: _dismissals, preparedEncounterRepository: _plans);
        _export = new CampaignExportService(_campaigns, actors, sessions, encounters, facts, notes, regions, homebrew, wiki, templates, _objects, _dismissals, _plans);
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Every kind of document a bundle lists by id.</summary>
    public static TheoryData<string> Kinds => new() { "actor", "session", "encounter", "fact", "note", "region", "homebrew", "wiki", "plan" };

    private static object Document(string kind, string id, string campaignId, string text) => kind switch
    {
        "actor" => new ActorDocument { Id = id, CampaignId = campaignId, Name = text },
        "session" => new SessionDocument { Id = id, CampaignId = campaignId, Title = text },
        "encounter" => new EncounterDocument { Id = id, CampaignId = campaignId, SessionId = text },
        "fact" => new FactDocument { Id = id, CampaignId = campaignId, Summary = text },
        "note" => new NoteDocument { Id = id, CampaignId = campaignId, TargetId = "wiki:x", Content = text },
        "region" => new RegionDocument { Id = id, CampaignId = campaignId, Name = text },
        "homebrew" => new HomebrewEntryDocument { Id = id, CampaignId = campaignId, Type = "feat", EntryId = "x", Name = text },
        "wiki" => new WikiPageDocument { Id = id, CampaignId = campaignId, Slug = "x", Title = text },
        "plan" => new PreparedEncounterDocument { Id = id, CampaignId = campaignId, Name = text },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static string TextOf(object document) => document switch
    {
        ActorDocument d => d.Name,
        SessionDocument d => d.Title,
        EncounterDocument d => d.SessionId,
        FactDocument d => d.Summary,
        NoteDocument d => d.Content,
        RegionDocument d => d.Name,
        HomebrewEntryDocument d => d.Name,
        WikiPageDocument d => d.Title,
        PreparedEncounterDocument d => d.Name,
        _ => throw new ArgumentOutOfRangeException(nameof(document))
    };

    private static void Add(CampaignBundle bundle, object document)
    {
        switch (document)
        {
            case ActorDocument d: bundle.Actors.Add(d); break;
            case SessionDocument d: bundle.Sessions.Add(d); break;
            case EncounterDocument d: bundle.Encounters.Add(d); break;
            case FactDocument d: bundle.Facts.Add(d); break;
            case NoteDocument d: bundle.Notes.Add(d); break;
            case RegionDocument d: bundle.Regions.Add(d); break;
            case HomebrewEntryDocument d: bundle.Homebrew.Add(d); break;
            case WikiPageDocument d: bundle.Wiki.Add(d); break;
            case PreparedEncounterDocument d: bundle.PreparedEncounters.Add(d); break;
        }
    }

    private async Task StoreAsync(object document, string id)
    {
        using var session = _db.Store.OpenAsyncSession();
        await session.StoreAsync(document, id);
        await session.SaveChangesAsync();
    }

    private async Task<object?> LoadAsync(string id)
    {
        using var session = _db.Store.OpenAsyncSession();
        return await session.LoadAsync<object>(id);
    }

    /// <summary>What is stored at the id: its change vector moves on every write, so an equal one means the document was not written at all.</summary>
    private async Task<string> VersionAsync(string id)
    {
        using var session = _db.Store.OpenAsyncSession();
        return session.Advanced.GetChangeVectorFor(await session.LoadAsync<object>(id));
    }

    private async Task<string> CampaignAsync(string owner)
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = owner, Name = "Table of " + owner, SystemId = "srd5e" };
        await _campaigns.SaveAsync(campaign);
        return campaign.Id;
    }

    private async Task<CampaignBundle> FileOfAsync(string campaignId, string gm) =>
        CampaignExportService.Deserialize(CampaignExportService.Serialize((await _export.ExportAsync(new CampaignAccess(campaignId, gm, CampaignRole.DM)))!))!;

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AFileNamingAnotherCampaignsDocument_LeavesItAsItIs(string kind)
    {
        var (a, b) = (await CampaignAsync("mallory"), await CampaignAsync("victim"));
        var id = Guid.NewGuid().ToString();
        await StoreAsync(Document(kind, id, b, "B's own"), id);
        var before = await VersionAsync(id);

        var file = await FileOfAsync(a, "mallory");
        Add(file, Document(kind, id, a, "taken"));
        // Ids are compared without case by the database, so another spelling names the same document.
        Add(file, Document(kind, id.ToUpperInvariant(), a, "taken"));

        Assert.True(await _export.ImportAsync(file, "mallory"));

        Assert.Equal(before, await VersionAsync(id));
        Assert.Equal("B's own", TextOf((await LoadAsync(id))!));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnEntryAtAnotherKindsId_WritesNothing_AndTheRestOfTheFileIsImported(string kind)
    {
        var a = await CampaignAsync("gm");
        var (id, other) = (Guid.NewGuid().ToString(), kind == "session" ? "actor" : "session");
        await StoreAsync(Document(other, id, a, "Kept"), id);
        var file = await FileOfAsync(a, "gm");
        file.Actors.Clear();
        file.Sessions.Clear();
        Add(file, Document(kind, id, a, "crafted"));
        var fine = Guid.NewGuid().ToString();
        Add(file, Document(kind, fine, a, "Fine"));
        var before = await VersionAsync(id);

        Assert.True(await _export.ImportAsync(file, "gm"));

        Assert.Equal(before, await VersionAsync(id));
        Assert.Equal("Fine", TextOf((await LoadAsync(fine))!));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnEntryAtAFreeIdNoSuchDocumentCanHave_WritesNothing(string kind)
    {
        var (a, b) = (await CampaignAsync("mallory"), await CampaignAsync("victim"));
        // B has none of these yet; a document of another kind there would make B's first save of them fail. The last two are not ids at all but
        // requests for the database to number the document.
        var ids = new[] { "CampaignObjects/" + b, "CampaignTemplates/" + b, "ConsistencyDismissals/" + b, "bookart/" + b, "server/settings", "Raven/Hilo/ActorDocuments" };
        var file = await FileOfAsync(a, "mallory");
        foreach (var id in ids.Concat(["things/", "things|"])) Add(file, Document(kind, id, a, "crafted"));

        Assert.True(await _export.ImportAsync(file, "mallory"));

        foreach (var id in ids) Assert.Null(await LoadAsync(id));
        var after = await FileOfAsync(a, "mallory");
        Assert.Equal(0, after.Actors.Count + after.Sessions.Count + after.Encounters.Count + after.Facts.Count + after.Notes.Count + after.Regions.Count
            + after.Homebrew.Count + after.Wiki.Count + after.PreparedEncounters.Count);
    }

    [Fact]
    public async Task TwoKindsClaimingOneFreeId_TheFirstIsWritten_AndTheImportGoesOn()
    {
        var a = await CampaignAsync("gm");
        var (id, fine) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var file = await FileOfAsync(a, "gm");
        foreach (var kind in Kinds) Add(file, Document(kind, id, a, "from " + kind));
        Add(file, Document("wiki", fine, a, "Fine"));

        Assert.True(await _export.ImportAsync(file, "gm"));

        Assert.Equal("from actor", TextOf((await LoadAsync(id))!));
        Assert.Equal("Fine", TextOf((await LoadAsync(fine))!));
    }

    [Fact]
    public async Task AFileWhoseCampaignIdIsNotACampaigns_IsRefused_AndWritesNothing()
    {
        var b = await CampaignAsync("victim");
        var actor = Guid.NewGuid().ToString();
        await StoreAsync(Document("actor", actor, b, "B's own"), actor);
        var before = await VersionAsync(actor);

        foreach (var id in new[] { actor, "CampaignObjects/" + b })
        {
            var file = new CampaignBundle { Campaign = new CampaignDocument { Id = id, OwnerId = "mallory", Name = "Forged", SystemId = "srd5e" } };
            Assert.False(await _export.ImportAsync(file, "mallory"));
        }

        Assert.Equal(before, await VersionAsync(actor));
        Assert.Null(await LoadAsync("CampaignObjects/" + b));
    }

    /// <summary>More documents than one session may make requests for: what is stored is looked up in batches.</summary>
    [Fact]
    public async Task AMerge_UpdatesTheCampaignsOwnDocumentsOfEveryKind_HoweverMany()
    {
        var a = await CampaignAsync("gm");
        var ids = new Dictionary<string, string>();
        foreach (var kind in Kinds)
        {
            ids[kind] = Guid.NewGuid().ToString();
            await StoreAsync(Document(kind, ids[kind], a, "before"), ids[kind]);
        }

        var file = await FileOfAsync(a, "gm");
        file.Actors[0].Name = file.Sessions[0].Title = file.Encounters[0].SessionId = file.Facts[0].Summary = file.Notes[0].Content = "after";
        file.Regions[0].Name = file.Homebrew[0].Name = file.Wiki[0].Title = file.PreparedEncounters[0].Name = "after";
        var many = Enumerable.Range(0, 1100).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var id in many) Add(file, Document("note", id, a, "one of many"));

        Assert.True(await _export.ImportAsync(file, "gm"));

        foreach (var kind in Kinds) Assert.Equal("after", TextOf((await LoadAsync(ids[kind]))!));
        Assert.Equal(1101, (await FileOfAsync(a, "gm")).Notes.Count);
    }

    /// <summary>A campaign's documents come back under their own ids once it is deleted: GUIDs as the app makes them, and the numbered ids the database gives
    /// a document with none.</summary>
    [Fact]
    public async Task ARestoreOfADeletedCampaign_AndACopy_BringEveryKindBack()
    {
        var a = await CampaignAsync("gm");
        var ids = new List<string>();
        foreach (var kind in Kinds)
        {
            ids.Add(Guid.NewGuid().ToString());
            await StoreAsync(Document(kind, ids[^1], a, kind), ids[^1]);
        }

        using (var session = _db.Store.OpenAsyncSession())
        {
            var numbered = new FactDocument { Id = null!, CampaignId = a, Summary = "numbered" };
            await session.StoreAsync(numbered);
            await session.SaveChangesAsync();
            Assert.Matches("^FactDocuments/[0-9]+-A$", numbered.Id);
            ids.Add(numbered.Id);
        }

        var json = CampaignExportService.Serialize(await FileOfAsync(a, "gm"));
        Assert.Equal(CampaignDeleteResult.Deleted, await _campaigns.DeleteAsync(a, "gm"));
        foreach (var id in ids) Assert.Null(await LoadAsync(id));

        Assert.True(await _export.ImportAsync(CampaignExportService.Deserialize(json), "gm"));
        foreach (var id in ids) Assert.NotNull(await LoadAsync(id));

        var copied = await _export.ImportAsNewAsync(CampaignExportService.Deserialize(json), "gm");
        var copy = await FileOfAsync(copied!, "gm");
        Assert.Equal([1, 1, 1, 2, 1, 1, 1, 1, 1], new[] { copy.Actors.Count, copy.Sessions.Count, copy.Encounters.Count, copy.Facts.Count, copy.Notes.Count, copy.Regions.Count,
            copy.Homebrew.Count, copy.Wiki.Count, copy.PreparedEncounters.Count });
    }

    /// <summary>The export blanks the invite, so a merge that took any of it from the file would leave the live code with no expiry and no single-use rule.</summary>
    [Fact]
    public async Task AMerge_KeepsTheInviteAsStored_ItsExpiryAndItsSingleUseIncluded()
    {
        var a = await CampaignAsync("gm");
        var expired = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await _campaigns.UpdateAsync(a, c => { c.InviteExpiresAt = expired; c.InviteSingleUse = true; c.InviteUsedBy = "p1"; });
        var code = (await _campaigns.GetAsync(a))!.InviteCode;

        Assert.True(await _export.ImportAsync(await FileOfAsync(a, "gm"), "gm"));

        var after = (await _campaigns.GetAsync(a))!;
        Assert.Equal((code, expired, true, "p1"), (after.InviteCode, after.InviteExpiresAt, after.InviteSingleUse, after.InviteUsedBy));
    }
}
