using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// CC7 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (7.2), at the Library's own host: a campaign condition's page says what it does for everyone, and why the table's rules left it out for the
/// GM only. (That a player's page never asks <c>LeftOutAsync</c> is not observable from outside, since the same merge is built for the effect words; what is observable, and tested,
/// is that no reason reaches a player's page.)
/// </summary>
public class LibraryBrowserConditionTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();
    private readonly IHomebrewRepository _homebrew = Substitute.For<IHomebrewRepository>();

    private IRenderedComponent<LibraryBrowser> Browse(CampaignRole role, bool listOnly = false, params HomebrewEntryDocument[] entries)
    {
        var broken = new HomebrewEntryDocument
        {
            Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "broken", Name = "Broken chill", Description = "Cold.",
            Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "notATarget", ["amount"] = -2L } } }
        };
        var stored = entries.Length > 0 ? entries : new[] { broken };
        _homebrew.GetOfTypeForCampaignAsync("c1", "condition").Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>(stored));
        _homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>(stored));
        _homebrew.GetVisibleAsync("doc1", Arg.Any<CampaignAccess>()).Returns(Task.FromResult<HomebrewEntryDocument?>(broken));
        var registry = new ContentRegistry();
        var conditions = new CampaignConditionsService(Catalog, _homebrew, NullLogger<CampaignConditionsService>.Instance);
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddSingleton(new CampaignLibrary(registry, _homebrew, Catalog, conditions));
        return Render<LibraryBrowser>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt", OwnerId = "dm" })
            .Add(x => x.Access, new CampaignAccess("c1", role == CampaignRole.DM ? "dm" : "p1", role))
            .Add(x => x.BasePath, "/c/c1/library")
            .Add(x => x.RouteType, listOnly ? null : "condition")
            .Add(x => x.RouteId, listOnly ? null : "broken"));
    }

    [Fact]
    public void TheGMs_ListRow_SaysAConditionIsLeftOut()
    {
        var gm = Browse(CampaignRole.DM, listOnly: true);
        gm.WaitForAssertion(() => Assert.Contains("Broken chill", gm.Markup), TimeSpan.FromSeconds(10));
        gm.WaitForAssertion(() => Assert.Single(gm.FindAll("[data-testid=library-left-out]")), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void TwoEntriesFightingForOneId_WithTheSameName_OnlyTheOneLeftOutGetsTheBadge()
    {
        HomebrewEntryDocument Hex(string doc, string entryId) => new()
        {
            Id = doc, CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = entryId, Name = "Hex", Description = "A curse.",
            Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -1L } } }
        };

        // my-hex and My_Hex are one id (the same slug): the second is "id taken". Both read "Hex".
        var gm = Browse(CampaignRole.DM, listOnly: true, Hex("doc-a", "my-hex"), Hex("doc-b", "My_Hex"));

        gm.WaitForAssertion(() => Assert.Equal(2, gm.FindAll("[data-testid=library-item]").Count), TimeSpan.FromSeconds(10));
        gm.WaitForAssertion(() => Assert.Single(gm.FindAll("[data-testid=library-left-out]")), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void APlayersListRow_SaysNothingOfIt()
    {
        var player = Browse(CampaignRole.Player, listOnly: true);
        player.WaitForAssertion(() => Assert.Contains("Broken chill", player.Markup), TimeSpan.FromSeconds(10));
        Assert.Empty(player.FindAll("[data-testid=library-left-out]"));
    }

    [Fact]
    public void TheGM_SeesWhyTheRulesLeftAConditionOut_AndThePlayerDoesNot()
    {
        var gm = Browse(CampaignRole.DM);
        gm.WaitForAssertion(() => Assert.Contains("is not a number this system's sheet has", gm.Find("[data-testid=condition-left-out]").TextContent), TimeSpan.FromSeconds(10));
        Assert.NotEmpty(gm.FindAll("[data-testid=condition-effects-words] li"));
    }

    [Fact]
    public void APlayer_SeesTheEffectWords_ButNoReasonItWasLeftOut()
    {
        var player = Browse(CampaignRole.Player);
        player.WaitForAssertion(() => Assert.NotEmpty(player.FindAll("[data-testid=condition-effects-words] li")), TimeSpan.FromSeconds(10));
        Assert.Empty(player.FindAll("[data-testid=condition-left-out]"));
        Assert.DoesNotContain("is not a number this system's sheet has", player.Markup);
    }
}
