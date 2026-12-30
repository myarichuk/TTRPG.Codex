using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>A campaign's changes to its books' entries in the store: who may write them, whom it tells, and that they travel with the campaign and go with it.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public sealed class EntryChangesStoreTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService db;
    private readonly RavenHomebrewRepository homebrew;
    private readonly CampaignRepository campaigns;
    private readonly CampaignExportService export;

    public EntryChangesStoreTests(RavenDbFixture fixture)
    {
        db = fixture.Open("EntryChanges_" + Guid.NewGuid());
        homebrew = new RavenHomebrewRepository(db);
        var (actors, sessions, notes, regions, facts, encounters, wiki) =
            (new ActorRepository(db), new RavenSessionRepository(db), new RavenNoteRepository(db), new RegionRepository(db), new FactRepository(db), new RavenEncounterRepository(db), new RavenWikiRepository(db));
        campaigns = new CampaignRepository(db, new NoOpSystemCatalog(), actors, sessions, notes, regions, facts, homebrew, encounters, wiki);
        export = new CampaignExportService(campaigns, actors, sessions, encounters, facts, notes, regions, homebrew, wiki);
    }

    public void Dispose() => db.Dispose();

    private async Task<CampaignAccess> CampaignAsync()
    {
        var id = Guid.NewGuid().ToString();
        await campaigns.SaveAsync(new CampaignDocument
        {
            Id = id, OwnerId = "gm", Name = "Changed", SystemId = "srd5e",
            Members = { new CampaignMember { UserId = "gm", Role = CampaignRole.DM }, new CampaignMember { UserId = "ann", Role = CampaignRole.Player } }
        });
        return new CampaignAccess(id, "gm", CampaignRole.DM);
    }

    private static EntryChange Hp(string now) => new() { Field = "hitPoints", Was = "10", Now = now };

    private Task<bool> SaveAsync(CampaignAccess access, params EntryChange[] changes) =>
        homebrew.TryChangeEntryAsync(access, "monster", "goblin-warrior", "Goblin Warrior", _ => changes);

    [Fact]
    public async Task OnlyTheGmChangesAnEntry_AndTheCampaignIsTold()
    {
        var gm = await CampaignAsync();
        var told = new List<(string, string)>();
        homebrew.HomebrewChanged += (campaign, type) => told.Add((campaign, type));

        // A page that still thinks its reader is the GM is no GM either.
        Assert.False(await SaveAsync(new CampaignAccess(gm.CampaignId, "ann", CampaignRole.DM), Hp("15")));
        Assert.Null(await homebrew.GetEntryChangesAsync(gm.CampaignId));
        Assert.Empty(told);

        Assert.True(await SaveAsync(gm, Hp("15")));
        Assert.Equal([(gm.CampaignId, "monster")], told);
        var change = Assert.Single(Assert.Single((await homebrew.GetEntryChangesAsync(gm.CampaignId))!.Entries).Changes);
        Assert.Equal(("gm", 15L), (change.By, change.New()));
        Assert.True(change.At > DateTime.UtcNow.AddMinutes(-5));

        Assert.True(await SaveAsync(gm));
        Assert.Empty((await homebrew.GetEntryChangesAsync(gm.CampaignId))!.Entries);
    }

    [Fact]
    public async Task TwoSavedAtOnce_AreBothKept()
    {
        var gm = await CampaignAsync();
        var saved = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => homebrew.TryChangeEntryAsync(gm, "spell", "s" + i, "S", _ => [Hp("1")])));

        Assert.All(saved, Assert.True);
        Assert.Equal(5, (await homebrew.GetEntryChangesAsync(gm.CampaignId))!.Entries.Count);
    }

    [Fact]
    public async Task TheyTravelWithTheCampaign_RestoredOrAsACopy_AndGoWithIt()
    {
        var gm = await CampaignAsync();
        await SaveAsync(gm, new EntryChange { Field = "actions", Row = "Scimitar", Was = "{\"name\":\"Scimitar\"}", Now = "{\"name\":\"Scimitar\",\"bonus\":6}" });
        var file = CampaignExportService.Serialize((await export.ExportAsync(gm))!);

        var copy = await export.ImportAsNewAsync(CampaignExportService.Deserialize(file), "gm");
        Assert.NotNull(copy);
        var row = (IDictionary<string, object>)(await homebrew.GetEntryChangesAsync(copy))!.Find("monster", "goblin-warrior")!.Changes[0].New()!;
        Assert.Equal(6L, row["bonus"]);

        await SaveAsync(gm);
        Assert.True(await export.ImportAsync(CampaignExportService.Deserialize(file), "gm"));
        Assert.Single((await homebrew.GetEntryChangesAsync(gm.CampaignId))!.Entries);

        await homebrew.DeleteAllForCampaignAsync(gm.CampaignId);
        Assert.Null(await homebrew.GetEntryChangesAsync(gm.CampaignId));
        Assert.NotNull(await homebrew.GetEntryChangesAsync(copy));
    }
}
