using AngleSharp.Dom;
using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>An ability's text and what it does are two things (docs/WORLD_BUILDER.md, "Says and does"): the homebrew form says so when one changed without the other, and it can edit an
/// entry nobody saved yet.</summary>
public class HomebrewWizardTextTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();
    private readonly IHomebrewRepository _homebrew = Substitute.For<IHomebrewRepository>();
    private HomebrewEntryDocument? _saved;

    private IRenderedComponent<HomebrewWizard> Open(string culture, HomebrewEntryDocument entry)
    {
        Services.AddSingleton(Localizer.For(culture));
        var registry = new ContentRegistry();
        _homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>(Array.Empty<HomebrewEntryDocument>()));
        _homebrew.TrySaveAsync(Arg.Do<HomebrewEntryDocument>(e => _saved = e), Arg.Any<CampaignAccess>()).Returns(true);
        Services.AddSingleton(_homebrew);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddLogging();
        Services.AddSingleton(new CampaignLibrary(registry, _homebrew, Catalog));
        Services.AddSingleton(new CampaignConditionsService(Catalog, _homebrew, Microsoft.Extensions.Logging.Abstractions.NullLogger<CampaignConditionsService>.Instance));
        Services.AddSingleton(new AiFeatures(null!, registry, Catalog));
        Services.AddSingleton(new ArtService(null!, _homebrew, null!, null!, null!, null!));
        var context = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt" },
            Access = new CampaignAccess("c1", "dm", CampaignRole.DM),
            UserId = "dm",
            System = Catalog.GetLocalizedDefinition("srd5e", culture),
            Actors = [],
            AllActors = [],
            ReloadAsync = () => Task.CompletedTask,
            Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<HomebrewWizard>(p => p.AddCascadingValue(context));
        return cut;
    }

    private static HomebrewEntryDocument Feat() => new()
    {
        Id = "hb", CampaignId = "c1", SystemId = "srd5e", Type = "feat", EntryId = "gift", Name = "Hearth Gift", Description = "Heals you.", Properties = { ["category"] = "general" }
    };

    private static void ChangeWhatItTakes(IRenderedComponent<HomebrewWizard> cut)
    {
        cut.Find("[data-testid='wizard-step-cat-General']").Click();
        cut.Find("[data-testid='grant-takes']").Change("Reaction");
    }

    [Theory, InlineData("en"), InlineData("he"), InlineData("ru")]
    public void AnAbilityThatDoesSomethingElseUnderTheSameText_IsPointedOutOnce_AndNeverBlocks(string culture)
    {
        var cut = Open(culture, Feat());
        cut.InvokeAsync(() => cut.Instance.OpenAsync(Feat())).GetAwaiter().GetResult();
        ChangeWhatItTakes(cut);

        cut.Find("form.wizard").Submit();
        Assert.Contains("Hearth Gift", cut.Find("[data-testid='text-may-be-stale']").TextContent);
        Assert.Null(_saved);
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.NotNull(_saved));
    }

    [Fact]
    public void ANewTextOrAnotherField_IsNothingToPointOut()
    {
        var cut = Open("en", Feat());
        cut.InvokeAsync(() => cut.Instance.OpenAsync(Feat())).GetAwaiter().GetResult();
        cut.Find("[data-testid='homebrew-name']").Change("Ember Gift");
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.NotNull(_saved));
    }

    [Fact]
    public void AProposedEntry_GoesBackToTheProposal_AndIsNotSaved()
    {
        var entry = Feat();
        entry.Id = string.Empty;
        var cut = Open("en", entry);
        HomebrewEntryDocument? back = null;
        var waiting = false;
        cut.InvokeAsync(() => cut.Instance.OpenProposedAsync(entry, new Codex.Core.WorldBuilder.WorldBundle(), e =>
        {
            back = e;
            return Task.FromResult(waiting);
        })).GetAwaiter().GetResult();
        Assert.NotEmpty(cut.FindAll("[data-testid='grant-takes']")); // opens where the abilities are
        Assert.Empty(cut.FindAll("[data-testid='wizard-step-art']"));
        cut.Find("[data-testid='grant-takes']").Change("Reaction");
        cut.Find("form.wizard").Submit();
        cut.Find("form.wizard").Submit();
        Assert.Equal("Reaction", back!.Properties["takes"]);
        Assert.NotNull(cut.Find("[role=alert]")); // the proposal is gone: the form keeps what was typed
        waiting = true;
        cut.Find("form.wizard").Submit();
        Assert.Empty(cut.FindAll("form.wizard"));
        Assert.Null(_saved);
    }
}
