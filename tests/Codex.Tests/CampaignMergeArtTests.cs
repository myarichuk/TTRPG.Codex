using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>Pictures are attachments of the stored documents and do not travel in an export. Restored where nothing is stored, a document has none; merged into the
/// campaign it came from, the document still has its own, so its picture must not vanish from the pages while it goes on counting against the storage limit.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignMergeArtTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db;
    private readonly CampaignRepository _campaigns;
    private readonly CampaignExportService _export;
    private readonly string _id = Guid.NewGuid().ToString();

    public CampaignMergeArtTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("MergeArt_" + Guid.NewGuid());
        var (actors, sessions, encounters, facts) = (new ActorRepository(_db), new RavenSessionRepository(_db), new RavenEncounterRepository(_db), new FactRepository(_db));
        var (notes, regions, homebrew, wiki) = (new RavenNoteRepository(_db), new RegionRepository(_db), new RavenHomebrewRepository(_db), new RavenWikiRepository(_db));
        _campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), actors, sessions, notes, regions, facts, homebrew, encounters, wiki);
        _export = new CampaignExportService(_campaigns, actors, sessions, encounters, facts, notes, regions, homebrew, wiki);
    }

    public void Dispose() => _db.Dispose();

    private async Task StoreAsync(params (string Id, object Document, string? Attachment)[] documents)
    {
        using var session = _db.Store.OpenAsyncSession();
        foreach (var (id, document, attachment) in documents)
        {
            await session.StoreAsync(document, id);
            if (attachment != null) session.Advanced.Attachments.Store(id, attachment, new MemoryStream([1, 2, 3]), "image/png");
        }

        await session.SaveChangesAsync();
    }

    private async Task<T> LoadAsync<T>(string id)
    {
        using var session = _db.Store.OpenAsyncSession();
        return await session.LoadAsync<T>(id);
    }

    private async Task EditAsync<T>(string id, Action<T> change)
    {
        using var session = _db.Store.OpenAsyncSession();
        change(await session.LoadAsync<T>(id));
        await session.SaveChangesAsync();
    }

    private async Task SeedAsync() => await StoreAsync(
        (_id, new CampaignDocument { Id = _id, OwnerId = "gm", Name = "Table", SystemId = "srd5e", Members = { new CampaignMember { UserId = "gm", Role = CampaignRole.DM } }, HasCover = true, CoverVersion = 2, PackArt = { ["monster/ogre"] = 4 } }, RavenMediaStore.CampaignCover),
        ("a-1", new ActorDocument { Id = "a-1", CampaignId = _id, Name = "Vex", HasPortrait = true, PortraitVersion = 3 }, RavenMediaStore.ActorPortrait),
        ("a-2", new ActorDocument { Id = "a-2", CampaignId = _id, Name = "Plain" }, null),
        ("r-1", new RegionDocument
        {
            Id = "r-1", CampaignId = _id, Name = "Vale",
            Locations = { new LocationDocument { Id = "tower", Name = "Tower", HasArt = true, ArtVersion = 5 }, new LocationDocument { Id = "mill", Name = "Mill", HasArt = true, ArtVersion = 1 } }
        }, RavenMediaStore.LocationArtName("tower")),
        ("h-1", new HomebrewEntryDocument { Id = "h-1", CampaignId = _id, Type = "feat", EntryId = "x", Name = "Feat", HasArt = true, ArtVersion = 6 }, RavenMediaStore.EntryArt),
        ("w-1", new WikiPageDocument { Id = "w-1", CampaignId = _id, Slug = "x", Title = "Page", HasArt = true, ArtVersion = 7 }, RavenMediaStore.EntryArt));

    private async Task<CampaignBundle> FileAsync() =>
        CampaignExportService.Deserialize(CampaignExportService.Serialize((await _export.ExportAsync(new CampaignAccess(_id, "gm", CampaignRole.DM)))!))!;

    [Fact]
    public async Task MergedIntoItsOwnCampaign_EveryPictureStays_AsItIsStoredNow()
    {
        await SeedAsync();
        var file = await FileAsync();
        // Since the export: a new portrait, art on the actor that had none, and new pack art.
        await EditAsync<ActorDocument>("a-1", a => a.PortraitVersion = 9);
        await EditAsync<ActorDocument>("a-2", a => (a.HasPortrait, a.PortraitVersion) = (true, 1));
        await EditAsync<CampaignDocument>(_id, c => c.PackArt["monster/troll"] = 1);
        await EditAsync<ActorDocument>("a-1", a => a.Name = "Renamed since");

        Assert.True(await _export.ImportAsync(file, "gm"));

        var campaign = await LoadAsync<CampaignDocument>(_id);
        Assert.Equal((true, 2), (campaign.HasCover, campaign.CoverVersion));
        Assert.Equal(new Dictionary<string, int> { ["monster/ogre"] = 4, ["monster/troll"] = 1 }, campaign.PackArt);
        var vex = await LoadAsync<ActorDocument>("a-1");
        Assert.Equal(("Vex", true, 9), (vex.Name, vex.HasPortrait, vex.PortraitVersion));
        var plain = await LoadAsync<ActorDocument>("a-2");
        Assert.Equal((true, 1), (plain.HasPortrait, plain.PortraitVersion));
        var tower = (await LoadAsync<RegionDocument>("r-1")).Locations.Single(l => l.Id == "tower");
        Assert.Equal((true, 5), (tower.HasArt, tower.ArtVersion));
        var feat = await LoadAsync<HomebrewEntryDocument>("h-1");
        Assert.Equal((true, 6), (feat.HasArt, feat.ArtVersion));
        var page = await LoadAsync<WikiPageDocument>("w-1");
        Assert.Equal((true, 7), (page.HasArt, page.ArtVersion));

        using var session = _db.Store.OpenAsyncSession();
        Assert.True(await session.Advanced.Attachments.ExistsAsync("a-1", RavenMediaStore.ActorPortrait)); // the picture itself was never touched
    }

    [Fact]
    public async Task APlaceDeletedOrAddedSinceTheExport_KeepsTheRuleForRemovedArt()
    {
        await SeedAsync();
        var file = await FileAsync();
        var at = DateTime.UtcNow.AddMinutes(-5);
        await EditAsync<RegionDocument>("r-1", r =>
        {
            // Deleted a moment ago: its art waits on the region for an undo. And one more place with art of its own.
            r.Locations.RemoveAll(l => l.Id == "tower");
            r.RemovedArt["tower"] = at;
            r.Locations.Add(new LocationDocument { Id = "new", Name = "New", HasArt = true, ArtVersion = 1 });
        });

        Assert.True(await _export.ImportAsync(file, "gm"));

        var region = await LoadAsync<RegionDocument>("r-1");
        Assert.True(region.Locations.Single(l => l.Id == "tower").HasArt); // back, with the art that was still there
        // The place the file does not have is gone, so its art is swept as a deleted place's is, not kept for good against the limit.
        Assert.Equal(["new"], region.RemovedArt.Keys);
    }

    [Fact]
    public async Task RestoredWhereNothingIsStored_NothingClaimsAPicture()
    {
        await SeedAsync();
        var file = await FileAsync();
        file.Regions.Single().RemovedArt["gone"] = DateTime.UtcNow;

        var id = (await _export.ImportAsNewAsync(file, "gm"))!;

        var campaign = await LoadAsync<CampaignDocument>(id);
        Assert.False(campaign.HasCover);
        Assert.Empty(campaign.PackArt);
        var copy = (await _export.ExportAsync(new CampaignAccess(id, "gm", CampaignRole.DM)))!;
        Assert.Equal(2, copy.Actors.Count);
        Assert.All(copy.Actors, a => Assert.False(a.HasPortrait));
        Assert.All(copy.Regions.Single().Locations, l => Assert.False(l.HasArt));
        Assert.Empty(copy.Regions.Single().RemovedArt);
        Assert.False(copy.Homebrew.Single().HasArt);
        Assert.False(copy.Wiki.Single().HasArt);
    }
}
