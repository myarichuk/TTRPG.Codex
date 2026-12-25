using System.Text.Json;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Codex.Tests;

/// <summary>The daily backup is the only one a server on the free licence has, so whatever it leaves out is lost with the database: it holds what people made, or
/// its backup.json says that it does not. Maps ride in the campaign's own file, so they come back with a restore; the other files are kept to copy from.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BackupCoverageTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private static readonly byte[] Picture = [0x89, 0x50, 0x4E, 0x47, 7];

    private readonly RavenDbService _db;
    private readonly CampaignRepository _campaigns;
    private readonly RegionRepository _regions;
    private readonly RavenMapRepository _maps;
    private readonly CampaignExportService _export;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "codex-coverage-" + Guid.NewGuid().ToString("N")[..8]);

    public BackupCoverageTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("BackupCoverage_" + Guid.NewGuid());
        var (actors, sessions, encounters, facts) = (new ActorRepository(_db), new RavenSessionRepository(_db), new RavenEncounterRepository(_db), new FactRepository(_db));
        var (notes, homebrew) = (new RavenNoteRepository(_db), new RavenHomebrewRepository(_db));
        _regions = new RegionRepository(_db);
        _maps = new RavenMapRepository(_db);
        _campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), actors, sessions, notes, _regions, facts, homebrew, encounters);
        _export = new CampaignExportService(_campaigns, actors, sessions, encounters, facts, notes, _regions, homebrew, maps: _maps);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private async Task<CampaignAccess> CampaignAsync(string name = "Kept")
    {
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = name, SystemId = "srd5e" };
        await _campaigns.SaveAsync(campaign);
        return new CampaignAccess(campaign.Id, "gm", CampaignRole.DM);
    }

    private async Task StoreAsync(object document, string id, string? attachment = null)
    {
        using var session = _db.Store.OpenAsyncSession();
        await session.StoreAsync(document, id);
        if (attachment != null) session.Advanced.Attachments.Store(id, attachment, new MemoryStream(Picture), "image/png");
        await session.SaveChangesAsync();
    }

    /// <summary>A region with a tower and a cellar, and a map of the region with a pin on the tower and a picture.</summary>
    private async Task<(RegionDocument Region, MapDocument Map)> MappedAsync(CampaignAccess gm)
    {
        var region = new RegionDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = gm.CampaignId, Name = "The Vale",
            Locations = { new LocationDocument { Id = Guid.NewGuid().ToString(), Name = "Tower" }, new LocationDocument { Id = Guid.NewGuid().ToString(), Name = "Cellar" } }
        };
        Assert.True(await _regions.SaveAsync(region, gm));
        var map = new MapDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = gm.CampaignId, RegionId = region.Id, Name = "Vale at war", Label = "After the fire", Current = true,
            ShownToPlayers = true, Grid = new MapGrid { Kind = MapGridKind.HexRows, CellSize = 64, Unit = "1 mile" },
            Image = new MapImage { Width = 800, Height = 600, ContentType = "image/png", Version = 3 }, Version = 5,
            Markers = { new MapMarker { Id = "m1", LocationId = region.Locations[0].Id, Points = { new MapPoint(120, 80) } } }
        };
        await StoreAsync(map, map.Id, MapDocument.ImageAttachment);
        return (region, map);
    }

    private Task<BackupResult> BackUpAsync() => new JsonBackups(_db, _campaigns, _export).WriteAsync(_root, DateTime.UtcNow);

    [Fact]
    public async Task ACampaignsMaps_AreInItsFile_AndTheirPicturesBesideIt()
    {
        var gm = await CampaignAsync();
        var (_, map) = await MappedAsync(gm);

        var folder = Path.Combine((await BackUpAsync()).Folder, "campaigns", gm.CampaignId);

        var bundle = CampaignExportService.Deserialize(await File.ReadAllTextAsync(Path.Combine(folder, "campaign.json")))!;
        Assert.Equal("Vale at war", Assert.Single(bundle.Maps).Name);
        Assert.Equal(Picture, await File.ReadAllBytesAsync(Path.Combine(folder, "images", map.Id, "map.png")));
    }

    [Fact]
    public async Task ThePersonalExport_HoldsTheMapsPicturesToo()
    {
        var gm = await CampaignAsync();
        var (_, map) = await MappedAsync(gm);
        var buffer = new MemoryStream();
        await new PersonalExport(_db, _campaigns, new RavenVaultRepository(_db), _export).WriteAsync("gm", "me", buffer);
        buffer.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(buffer);
        Assert.NotNull(zip.GetEntry($"campaigns/Kept/images/{map.Id}/map.png"));
    }

    [Fact]
    public async Task AMap_ComesBack_InACampaignRestoredAsANewOne()
    {
        var gm = await CampaignAsync();
        var (region, map) = await MappedAsync(gm);
        var file = CampaignExportService.Deserialize(CampaignExportService.Serialize((await _export.ExportAsync(gm))!));

        var id = await _export.ImportAsNewAsync(file, "gm");

        var copy = new CampaignAccess(id!, "gm", CampaignRole.DM);
        var restored = Assert.Single(await _maps.ListForCampaignAsync(copy));
        var restoredRegion = Assert.Single(await _regions.GetVisibleForCampaignAsync(copy));
        Assert.NotEqual(map.Id, restored.Id);
        Assert.NotEqual(region.Id, restored.RegionId);
        Assert.Equal(restoredRegion.Id, restored.RegionId);
        Assert.Equal(("Vale at war", "After the fire", true, true), (restored.Name, restored.Label, restored.Current, restored.ShownToPlayers));
        Assert.Equal((MapGridKind.HexRows, 64d, "1 mile"), (restored.Grid.Kind, restored.Grid.CellSize, restored.Grid.Unit));
        var marker = Assert.Single(restored.Markers);
        Assert.Equal(new MapPoint(120, 80), Assert.Single(marker.Points));
        Assert.Equal(restoredRegion.Locations.Single(l => l.Name == "Tower").Id, marker.LocationId);
        // The picture does not travel in the file: the map says it has none, rather than naming one that is not there.
        Assert.Null(restored.Image);
        // The original is untouched.
        Assert.NotNull((await _maps.GetAsync(map.Id, gm))!.Image);
    }

    [Fact]
    public async Task AMergedMap_KeepsItsPicture_AndTheFilesVersionIsTheCurrentOne()
    {
        var gm = await CampaignAsync();
        var (_, map) = await MappedAsync(gm);
        var file = CampaignExportService.Deserialize(CampaignExportService.Serialize((await _export.ExportAsync(gm))!));
        // Since the export: renamed, and another version made the current one.
        Assert.True(await _maps.RenameAsync(map.Id, "Renamed", null, gm));
        var newer = (await _maps.CopyAsNewVersionAsync(map.Id, "Rebuilt", gm))!;
        Assert.True(await _maps.SetCurrentAsync(newer.Id, gm));

        Assert.True(await _export.ImportAsync(file, "gm"));

        var merged = (await _maps.GetAsync(map.Id, gm))!;
        Assert.Equal("Vale at war", merged.Name);
        Assert.Equal((800, 600, 3), (merged.Image!.Width, merged.Image.Height, merged.Image.Version));
        using (var picture = await _maps.OpenImageAsync(map.Id, gm)) Assert.Equal(Picture.Length, picture!.Size);
        Assert.Equal(map.Id, Assert.Single(await _maps.ListForCampaignAsync(gm), m => m.Current).Id);
    }

    [Fact]
    public async Task AFileFromBeforeMapsWereKept_StillImports_AndLeavesTheStoredMaps()
    {
        var gm = await CampaignAsync();
        var (_, map) = await MappedAsync(gm);
        var node = System.Text.Json.Nodes.JsonNode.Parse(CampaignExportService.Serialize((await _export.ExportAsync(gm))!))!.AsObject();
        node.Remove("Maps");

        Assert.True(await _export.ImportAsync(CampaignExportService.Deserialize(node.ToJsonString()), "gm"));

        Assert.NotNull(await _maps.GetAsync(map.Id, gm));
    }

    [Fact]
    public async Task AFilesMap_NeverLandsOnAnotherCampaignsMap_NorInItsRegion()
    {
        var (mine, victim) = (await CampaignAsync("Mine"), await CampaignAsync("Theirs"));
        var (region, map) = await MappedAsync(victim);
        var file = (await _export.ExportAsync(mine))!;
        file.Maps.Add(new MapDocument { Id = map.Id, CampaignId = mine.CampaignId, RegionId = region.Id, Name = "taken" });
        var stray = Guid.NewGuid().ToString();
        file.Maps.Add(new MapDocument { Id = stray, CampaignId = mine.CampaignId, RegionId = region.Id, Name = "stray" });

        Assert.True(await _export.ImportAsync(file, "gm"));

        Assert.Equal("Vale at war", (await _maps.GetAsync(map.Id, victim))!.Name);
        using var session = _db.Store.OpenAsyncSession();
        Assert.Null(await session.LoadAsync<MapDocument>(stray)); // maps are found by region: one stored in another campaign's region would get in its way
    }

    [Fact]
    public async Task VaultsBookWorkChatsRequestsAndSettings_AreInTheBackup()
    {
        var gm = await CampaignAsync();
        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), OwnerUserId = "player/1", SystemId = "srd5e", Kind = ActorKind.PlayerCharacter, Name = "Vault hero", Sheet = { ["level"] = 9 } };
        await StoreAsync(hero, hero.Id, RavenMediaStore.ActorPortrait);
        await StoreAsync(new BookArtDocument { Id = BookArtDocument.IdFor(gm.CampaignId), CampaignId = gm.CampaignId, Pictures = { new BookArtPicture { Slot = "SLOT-1", Attachment = "book-party-1" } } },
            BookArtDocument.IdFor(gm.CampaignId), "book-party-1");
        var theme = (await new RavenBookDraftRepository(_db).SaveThemeAsync(gm, null, "Parchment", ".MY_THEME{}", true, ["en"], new Dictionary<string, Dictionary<string, string>>(), true, 0)).Theme!;
        await StoreAsync(new WorldChatDocument { Id = "chat-1", CampaignId = gm.CampaignId, OwnerUserId = "gm", Title = "About the vale" }, "chat-1");
        await StoreAsync(new CharacterRequestDocument { Id = "ask-1", CampaignId = gm.CampaignId, UserId = "player/1", VaultActorId = hero.Id, Name = "May I" }, "ask-1");
        await new RavenServerSettingsStore(_db).UpdateAsync(s => s.FetchSites = ["fonts.kept.example"]);

        var written = await BackUpAsync();

        var folder = Path.Combine(written.Folder, "campaigns", gm.CampaignId);
        var art = JsonSerializer.Deserialize<BookArtDocument>(await File.ReadAllTextAsync(Path.Combine(folder, "book-art.json")))!;
        Assert.Equal(("SLOT-1", "book-party-1"), (Assert.Single(art.Pictures).Slot, art.Pictures[0].Attachment));
        Assert.True(File.Exists(Path.Combine(folder, "images", "bookart_" + gm.CampaignId, "book-party-1.png")));
        var themes = JsonSerializer.Deserialize<List<BookThemeDocument>>(await File.ReadAllTextAsync(Path.Combine(folder, "book-themes.json")))!;
        Assert.Equal((theme.Id, ".MY_THEME{}"), (Assert.Single(themes).Id, themes[0].Css));
        Assert.Contains("About the vale", await File.ReadAllTextAsync(Path.Combine(folder, "world-chats.json")));
        Assert.Contains("May I", await File.ReadAllTextAsync(Path.Combine(folder, "character-requests.json")));
        Assert.Contains("fonts.kept.example", await File.ReadAllTextAsync(Path.Combine(written.Folder, "server-settings.json")));

        // The vault's file is the one the Vault page imports.
        var vault = Path.Combine(written.Folder, "vaults", "player_1");
        Assert.Equal(Picture, await File.ReadAllBytesAsync(Path.Combine(vault, "images", hero.Id, "portrait.png")));
        await using var file = File.OpenRead(Path.Combine(vault, "vault.json"));
        var again = new RavenVaultRepository(_db);
        Assert.Equal((1, 0), await new PersonalExport(_db, _campaigns, again, _export).ImportVaultAsync("someone", file, _ => true));
        var back = Assert.Single(await again.GetAllAsync("someone"));
        Assert.Equal("Vault hero", back.Name);
        Assert.Equal(9L, Convert.ToInt64(back.Sheet["level"]));
    }

    [Fact]
    public async Task NoFileHoldsAnAiKey_AndOnlyTheAccountsHoldAPasswordHash()
    {
        var gm = await CampaignAsync();
        await MappedAsync(gm);
        await StoreAsync(new ActorDocument { Id = "v-1", OwnerUserId = "gm", SystemId = "srd5e", Name = "Hero" }, "v-1");
        var provider = new AiProviderConfig { Name = "Mine", ProtectedApiKey = "PROTECTED-SECRET" };
        await new RavenUserRepository(_db).CreateUserAsync(new UserDocument { Id = "gm", Username = "gm", PasswordHash = "HASH-MARK", AiProviders = { provider }, ImageProviders = { provider } });
        await new RavenServerSettingsStore(_db).UpdateAsync(s => s.SetupDone = true);

        var written = await BackUpAsync();

        var files = Directory.GetFiles(written.Folder, "*.json", SearchOption.AllDirectories);
        Assert.True(files.Length > 6);
        foreach (var file in files)
        {
            var text = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain("PROTECTED-SECRET", text);
            Assert.Equal(Path.GetFileName(file) == "users.json", text.Contains("HASH-MARK"));
        }
    }

    [Fact]
    public async Task TheBackupSaysWhatItCovers_AndNamesACampaignItSkipped()
    {
        var kept = await CampaignAsync();
        // Stored without an owner, which the export refuses: there is no GM to make it for.
        var orphan = Guid.NewGuid().ToString();
        await StoreAsync(new CampaignDocument { Id = orphan, Name = "Nobody's table" }, orphan);
        var log = Substitute.For<ILogger<BackupService>>();
        var status = new BackupStatus { Folder = _root };

        Assert.True(await new BackupService(new JsonBackups(_db, _campaigns, _export), status, log).RunIfDueAsync(DateTime.UtcNow));

        var folder = Assert.Single(Directory.GetDirectories(_root));
        Assert.True(Directory.Exists(Path.Combine(folder, "campaigns", kept.CampaignId)));
        var about = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "backup.json"))).RootElement;
        Assert.Equal(1, about.GetProperty("Campaigns").GetInt32());
        var skipped = Assert.Single(about.GetProperty("Skipped").EnumerateArray());
        Assert.Equal((orphan, "Nobody's table"), (skipped.GetProperty("CampaignId").GetString(), skipped.GetProperty("CampaignName").GetString()));
        Assert.Contains("owner", skipped.GetProperty("Reason").GetString());
        // The log is read by nobody: the About page names it, from the status and from the folder after a restart.
        Assert.Equal(["Nobody's table"], status.LeftOut);
        Assert.Equal(["Nobody's table"], JsonBackups.LeftOut(_root));
        Assert.Contains(about.GetProperty("Covers").EnumerateArray(), c => c.GetString()!.Contains("maps"));
        Assert.Contains(about.GetProperty("NotCovered").EnumerateArray(), c => c.GetString()!.Contains("AI keys"));
        Assert.NotEmpty(about.GetProperty("Notes").EnumerateArray());
        Assert.Contains(log.ReceivedCalls(), c => c.GetArguments().Any(a => a is LogLevel.Warning) && c.GetArguments().Any(a => a?.ToString()?.Contains("Nobody's table") == true));
    }
}
