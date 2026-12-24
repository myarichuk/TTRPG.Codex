using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// CC4 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.4), in the homebrew form: a campaign condition that someone holds is not renamed, not given another type and not deleted, whatever
/// the form's type field says now (the guard looks at the entry as stored). The refusal says who holds it; once nobody does, all three go through. The real srd5e system and its
/// condition type; the actors and the repository are stand-ins.
/// </summary>
public class HomebrewWizardHeldConditionTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();
    private const string Stored = "Fairy curse";

    private readonly IHomebrewRepository _homebrew = Substitute.For<IHomebrewRepository>();
    private readonly IActorRepository _actors = Substitute.For<IActorRepository>();
    private readonly List<ActorDocument> _inPlay = new();
    private readonly CampaignDocument _campaign = new() { Id = "c1", SystemId = "srd5e", Name = "Salt", OwnerId = "dm" };
    private HomebrewEntryDocument? _saved;
    private HomebrewEntryDocument _entry = null!;

    private IRenderedComponent<HomebrewWizard> Open()
    {
        var gm = new CampaignAccess("c1", "dm", CampaignRole.DM);
        _entry = new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = Stored, Description = "Glamour." };
        _homebrew.GetVisibleAsync("doc1", Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<HomebrewEntryDocument?>(_entry));
        _homebrew.GetOfTypeForCampaignAsync("c1", "condition").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(new[] { _entry }));
        _homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>(Array.Empty<HomebrewEntryDocument>()));
        _homebrew.TrySaveAsync(Arg.Do<HomebrewEntryDocument>(e => _saved = e), Arg.Any<CampaignAccess>()).Returns(true);
        _homebrew.TryDeleteAsync("doc1", Arg.Any<CampaignAccess>()).Returns(true);
        _actors.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<ActorDocument>>(_inPlay.ToList()));

        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<ActiveEffectsComponent>();
        var conditions = new CampaignConditionsService(Catalog, _homebrew, NullLogger<CampaignConditionsService>.Instance, _actors,
            (_, _) => Task.FromResult<CampaignAccess?>(gm), components);

        var registry = new ContentRegistry();
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton(_homebrew);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddLogging();
        Services.AddSingleton(new CampaignLibrary(registry, _homebrew, Catalog));
        Services.AddSingleton(conditions);
        Services.AddSingleton(new AiFeatures(null!, registry, Catalog));
        Services.AddSingleton(new ArtService(null!, _homebrew, null!, null!, null!, null!));
        var context = new CampaignContext
        {
            Campaign = _campaign,
            Access = gm,
            UserId = "dm",
            System = Catalog.GetLocalizedDefinition("srd5e", "en"),
            Actors = [],
            AllActors = [],
            ReloadAsync = () => Task.CompletedTask,
            Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<HomebrewWizard>(p => p.AddCascadingValue(context));
        cut.InvokeAsync(() => cut.Instance.OpenAsync(_entry)).GetAwaiter().GetResult();
        return cut;
    }

    private void Hold() => _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { Stored } } });

    private static void Rename(IRenderedComponent<HomebrewWizard> cut) => cut.Find("[data-testid=homebrew-name]").Input("Fey curse");

    private static void Retype(IRenderedComponent<HomebrewWizard> cut) => cut.Find("[data-testid=homebrew-type]").Change("feat");

    private static void Submit(IRenderedComponent<HomebrewWizard> cut) => cut.Find("form.wizard").Submit();

    private static void PressDelete(IRenderedComponent<HomebrewWizard> cut) => cut.FindAll("button").First(b => b.TextContent.Trim() == "Delete").Click();

    private void AssertRefused(IRenderedComponent<HomebrewWizard> cut)
    {
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Held by", cut.Markup);
            Assert.Contains("Ash", cut.Find("[role=alert]").TextContent);
        }, TimeSpan.FromSeconds(10));
        Assert.Null(_saved);
        _homebrew.DidNotReceive().TryDeleteAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>());
    }

    /// <summary>The browser's Back used to drop a half-written entry without a word: only the editor's own Cancel asked.</summary>
    [Fact]
    public void LeavingThePage_WithAnUnsavedChange_AsksFirst()
    {
        var cut = Open();
        var navigation = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        var start = navigation.Uri;
        Rename(cut);

        cut.InvokeAsync(() => navigation.NavigateTo("campaigns/c1/table"));
        cut.WaitForElement("[data-testid=confirm-accept]");
        Assert.Equal(start, navigation.Uri);
    }

    [Fact]
    public void ARename_OfAHeldCondition_IsRefusedWithWhoHoldsIt_AndGoesThroughOnceNobodyDoes()
    {
        var cut = Open();
        Hold();
        Rename(cut);
        Submit(cut);
        AssertRefused(cut);

        _inPlay.Clear();
        Submit(cut);
        cut.WaitForAssertion(() => Assert.Equal("Fey curse", _saved?.Name), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void AChangeOfType_OfAHeldCondition_IsRefused_ByTheTypeItWasStoredWith_AndGoesThroughOnceNobodyHoldsIt()
    {
        var cut = Open();
        Hold();
        Retype(cut);
        Submit(cut);
        AssertRefused(cut);

        _inPlay.Clear();
        Submit(cut);
        cut.WaitForAssertion(() => Assert.Equal("feat", _saved?.Type), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ADelete_OfAHeldCondition_IsRefused_AndGoesThroughOnceNobodyHoldsIt()
    {
        var cut = Open();
        Hold();
        PressDelete(cut);
        AssertRefused(cut);

        _inPlay.Clear();
        PressDelete(cut);
        cut.WaitForElement("[data-testid=confirm-accept]", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForAssertion(() => _homebrew.Received(1).TryDeleteAsync("doc1", Arg.Any<CampaignAccess>()), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void AnEditThatKeepsNameTypeAndId_OfAHeldCondition_IsNotRefused()
    {
        var cut = Open();
        Hold();
        Submit(cut);

        cut.WaitForAssertion(() => Assert.Equal(Stored, _saved?.Name), TimeSpan.FromSeconds(10));
    }
}
