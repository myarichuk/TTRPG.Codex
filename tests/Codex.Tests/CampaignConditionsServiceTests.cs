using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>CC3 of docs/CAMPAIGN_CONDITIONS_DESIGN.md: the cache of <see cref="CampaignConditionsService"/> against a counting repository (no database): what drops it, what does not,
/// a failed load, a reloaded system, and the GM's secret blocks that the merge never carries.</summary>
public class CampaignConditionsServiceTests
{
    private static SystemDefinition Shipped() => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static HomebrewEntryDocument Chill(string? description = "Cold.") => new()
    {
        CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "chill", Name = "Chill", Description = description,
        Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -2L } } }
    };

    private static (CampaignConditionsService Service, IHomebrewRepository Repo, ISystemCatalog Catalog, CampaignDocument Campaign) Build(SystemDefinition? system = null, params HomebrewEntryDocument[] entries)
    {
        var repo = Substitute.For<IHomebrewRepository>();
        repo.GetOfTypeForCampaignAsync("c1", "condition").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(entries));
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("srd5e").Returns(system ?? Shipped());
        return (new CampaignConditionsService(catalog, repo, NullLogger<CampaignConditionsService>.Instance), repo, catalog, new CampaignDocument { Id = "c1", SystemId = "srd5e" });
    }

    private static void Raise(IHomebrewRepository repo, string campaignId, string type) => repo.HomebrewChanged += NSubstitute.Raise.Event<Action<string, string>>(campaignId, type);

    private static int Loads(IHomebrewRepository repo) => repo.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IHomebrewRepository.GetOfTypeForCampaignAsync));

    [Fact]
    public async Task OnlyAChangeToTheFlaggedType_OrAWholeCampaignGone_DropsTheMerge_Async()
    {
        var (service, repo, _, campaign) = Build(null, Chill());
        var merged = await service.MergedAsync(campaign);
        Assert.Equal("Chill", Assert.Single(merged!.CampaignConditions).Name);
        Assert.Same(merged, await service.MergedAsync(campaign));
        Assert.Equal(1, Loads(repo));

        Raise(repo, "c1", "spell");           // another type
        Raise(repo, "other-campaign", "condition"); // another campaign
        Assert.Same(merged, await service.MergedAsync(campaign));
        Assert.Equal(1, Loads(repo));

        Raise(repo, "c1", "Condition");       // the flagged type, however it is spelled
        Assert.NotSame(merged, await service.MergedAsync(campaign));
        Assert.Equal(2, Loads(repo));

        Raise(repo, "c1", string.Empty);      // a campaign deleted
        await service.MergedAsync(campaign);
        Assert.Equal(3, Loads(repo));
    }

    [Fact]
    public async Task AFailedLoad_IsNotCached_Async()
    {
        var (service, repo, _, campaign) = Build(null, Chill());
        repo.GetOfTypeForCampaignAsync("c1", "condition").Returns(Task.FromException<IEnumerable<HomebrewEntryDocument>>(new InvalidOperationException("db down")), Task.FromResult<IEnumerable<HomebrewEntryDocument>>(new[] { Chill() }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.MergedAsync(campaign));
        var merged = await service.MergedAsync(campaign);

        Assert.Equal("Chill", Assert.Single(merged!.CampaignConditions).Name);
        Assert.Equal(2, Loads(repo));
    }

    [Fact]
    public async Task AReloadedSystem_BuildsTheMergeAgain_Async()
    {
        var (service, repo, catalog, campaign) = Build(null, Chill());
        var first = await service.MergedAsync(campaign);
        Assert.Same(first, await service.MergedAsync(campaign));

        var reloaded = Shipped(); // the catalog's next load is a new object
        catalog.GetDefinition("srd5e").Returns(reloaded);
        var second = await service.MergedAsync(campaign);

        Assert.NotSame(first, second);
        Assert.Equal(2, Loads(repo));
        Assert.Same(second, await service.MergedAsync(campaign));
        Assert.Equal(reloaded.Version, second!.Version);
    }

    [Fact]
    public async Task AGmsSecretBlock_IsNotInTheMergedDefinition_ButTheEntryKeepsIt_Async()
    {
        var entry = Chill("Visible.\n:::dm\nThe fairy owes the baron.\n:::");
        var (service, _, _, campaign) = Build(null, entry);

        var condition = Assert.Single((await service.MergedAsync(campaign))!.CampaignConditions);
        Assert.Contains("Visible.", condition.Description);
        Assert.DoesNotContain("baron", condition.Description);
        Assert.DoesNotContain(":::dm", condition.Description);
        Assert.Contains("baron", entry.Description); // the stored entry (the Library card) is not touched

        var (none, _, _, _) = Build(null, Chill(description: null));
        Assert.Null(Assert.Single((await none.MergedAsync(campaign))!.CampaignConditions).Description);
    }

    [Fact]
    public async Task AGmsSecretBlock_InTheNameOrATagOrATextProperty_IsNotInTheMergedDefinition_Either_Async()
    {
        var entry = Chill("Visible.");
        entry.Name = "Chill\n:::dm\nthe baron\n:::";
        entry.Tags = new List<string> { "cold\n:::dm\nthe baron\n:::" };
        var (service, _, _, campaign) = Build(null, entry);

        var merged = await service.MergedAsync(campaign);
        var condition = Assert.Single(merged!.CampaignConditions);
        Assert.DoesNotContain("baron", condition.Name);
        Assert.DoesNotContain(":::dm", condition.Name);
        Assert.Contains("baron", entry.Name); // the stored entry is not touched
    }

    [Fact]
    public async Task ASystemWithNoCampaignConditions_OrNoCampaign_IsNeverLoaded_Async()
    {
        var (service, repo, catalog, campaign) = Build(null, Chill());
        Assert.Same(catalog.GetDefinition("srd5e"), await service.MergedAsync(string.Empty, "srd5e"));
        Assert.Null(await service.MergedAsync(campaign.Id, "gone"));
        Assert.Equal(0, Loads(repo));
    }

    [Fact]
    public async Task WhoseSheetNamesAnEntry_IsKnownBeforeItIsDeleted_Async()
    {
        ActorDocument Actor(string name, object value, bool retired = false) => new() { Id = name, CampaignId = "c1", Name = name, Retired = retired, Sheet = new Dictionary<string, object> { ["x"] = value } };
        var actors = Substitute.For<IActorRepository>();
        actors.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(new[]
        {
            Actor("Species", "cinder"), Actor("Carrier", new List<object> { "rope", "cinder|equipped:1" }), Actor("Other", "cinder-block"), Actor("Gone", "cinder", retired: true)
        });
        var service = new CampaignConditionsService(Substitute.For<ISystemCatalog>(), Substitute.For<IHomebrewRepository>(), NullLogger<CampaignConditionsService>.Instance, actors,
            (campaignId, userId) => Task.FromResult<CampaignAccess?>(new CampaignAccess(campaignId, userId!, CampaignRole.DM)));

        Assert.Equal(new[] { "Carrier", "Species" }, await service.UsedByAsync(new CampaignDocument { Id = "c1", OwnerId = "gm" }, "cinder"));
    }
}
