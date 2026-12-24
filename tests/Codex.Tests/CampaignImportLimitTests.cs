using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>A 20 MB file can list hundreds of thousands of tiny documents, each a write of its own. A file with more than any campaign has is refused before
/// anything is written, in the way every other file that may not be imported is.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignImportLimitTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    [Fact]
    public async Task AFileWithTooManyDocuments_IsRefused_AndNothingIsWritten()
    {
        using var db = fixture.Open("import-limit-" + Guid.NewGuid().ToString("N")[..8]);
        var campaigns = new CampaignRepository(db, new NoOpSystemCatalog(), null!, null!, null!, null!, null!, null!, null!);
        var export = new CampaignExportService(campaigns, new ActorRepository(db), new RavenSessionRepository(db), new RavenEncounterRepository(db), new FactRepository(db),
            new RavenNoteRepository(db), new RegionRepository(db), new RavenHomebrewRepository(db), new RavenWikiRepository(db));
        CampaignBundle File(int documents)
        {
            var bundle = new CampaignBundle { Campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = "Big", SystemId = "s" } };
            // Over two kinds, since the limit is on all of them together. They name another campaign, so where the file is let in none is written and the test is quick.
            for (var i = 0; i < documents; i++)
            {
                if (i % 2 == 0) bundle.Facts.Add(new FactDocument { Id = "f-" + i, CampaignId = "other", Summary = "x" });
                else bundle.Maps.Add(new MapDocument { Id = "m-" + i, CampaignId = "other" });
            }

            return bundle;
        }

        var tooBig = File(CampaignExportService.MaxDocuments + 1);
        Assert.False(await export.ImportAsync(tooBig, "gm"));
        Assert.Null(await campaigns.GetAsync(tooBig.Campaign!.Id));
        Assert.Null(await export.ImportAsNewAsync(tooBig, "gm"));
        Assert.Empty(await campaigns.GetAllAsync());

        var most = File(CampaignExportService.MaxDocuments);
        Assert.True(await export.ImportAsync(most, "gm"));
        Assert.NotNull(await campaigns.GetAsync(most.Campaign!.Id));
    }
}
