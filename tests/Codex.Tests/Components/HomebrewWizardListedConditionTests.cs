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
/// CC9 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.4, 6.1), in the homebrew form: deleting a campaign condition that places or prepared encounters list asks first, names them, and on
/// confirm takes it off those lists (the one sweep, <see cref="CampaignConditionsService.TakeOffListsAsync"/>). The CC4 "held" refusal still comes first, so a held condition
/// loses nothing. The real srd5e system; the repositories are stand-ins that keep the lists.
/// </summary>
public class HomebrewWizardListedConditionTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private const string Stored = "Fairy curse";

    private readonly IHomebrewRepository _homebrew = Substitute.For<IHomebrewRepository>();
    private readonly IActorRepository _actors = Substitute.For<IActorRepository>();
    private readonly IRegionRepository _regionRepo = Substitute.For<IRegionRepository>();
    private readonly MemoryPlans _plans = new();
    private readonly List<ActorDocument> _inPlay = new();
    private readonly CampaignDocument _campaign = new() { Id = "c1", SystemId = "srd5e", Name = "Salt", OwnerId = "dm" };
    private readonly RegionDocument _region = new() { Id = "r1", CampaignId = "c1", Name = "Vale" };
    private readonly List<Flash> _flashes = new();
    private HomebrewEntryDocument _entry = null!;

    private IRenderedComponent<HomebrewWizard> Open()
    {
        var gm = new CampaignAccess("c1", "dm", CampaignRole.DM);
        _entry = new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = Stored, Description = "Glamour." };
        _region.Locations.Add(new LocationDocument { Id = "cellar", Name = "Cellar", Conditions = { "homebrew:fairy-curse", "Prone" } });
        _region.Locations.Add(new LocationDocument { Id = "attic", Name = "Attic", Conditions = { "Prone" } });
        _plans.Held["plan-1"] = new PreparedEncounterDocument { Id = "plan-1", CampaignId = "c1", Name = "Ambush", Conditions = { "homebrew:fairy-curse" } };
        _homebrew.GetVisibleAsync("doc1", Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<HomebrewEntryDocument?>(_entry));
        _homebrew.GetOfTypeForCampaignAsync("c1", "condition").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(new[] { _entry }));
        _homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>(Array.Empty<HomebrewEntryDocument>()));
        _homebrew.TryDeleteAsync("doc1", Arg.Any<CampaignAccess>()).Returns(true);
        _actors.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<ActorDocument>>(_inPlay.ToList()));
        _regionRepo.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<RegionDocument>>(new[] { _region }));
        _regionRepo.RemoveListedConditionAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(ci =>
            Task.FromResult(_region.Locations.Sum(l => l.Conditions.RemoveAll(c => c == ci.ArgAt<string>(1)) > 0 ? 1 : 0)));

        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<ActiveEffectsComponent>();
        var conditions = new CampaignConditionsService(Catalog, _homebrew, NullLogger<CampaignConditionsService>.Instance, _actors,
            (_, _) => Task.FromResult<CampaignAccess?>(gm), components, null, _regionRepo, _plans);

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
            Notify = flash => { lock (_flashes) _flashes.Add(flash); },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<HomebrewWizard>(p => p.AddCascadingValue(context));
        cut.InvokeAsync(() => cut.Instance.OpenAsync(_entry)).GetAwaiter().GetResult();
        return cut;
    }

    private static void PressDelete(IRenderedComponent<HomebrewWizard> cut) => cut.FindAll("button").First(b => b.TextContent.Trim() == "Delete").Click();

    private IEnumerable<string> Listing() => _region.Locations.SelectMany(l => l.Conditions).Concat(_plans.Held.Values.SelectMany(p => p.Conditions));

    [Fact]
    public void TheDeleteConfirm_NamesThePlacesAndEncountersThatListIt_AndConfirmingTakesItOffTheirLists()
    {
        var cut = Open();

        PressDelete(cut);

        var accept = cut.WaitForElement("[data-testid=confirm-accept]", Patience);
        var body = cut.Find(".dialog-body p").TextContent;
        Assert.Contains("Cellar", body);
        Assert.Contains("Ambush", body);
        Assert.DoesNotContain("Attic", body); // it lists nothing of this
        // Nothing is touched until the GM says yes.
        Assert.Contains("homebrew:fairy-curse", Listing());
        accept.Click();

        cut.WaitForAssertion(() => _homebrew.Received(1).TryDeleteAsync("doc1", Arg.Any<CampaignAccess>()), Patience);
        cut.WaitForAssertion(() => Assert.DoesNotContain("homebrew:fairy-curse", Listing()), Patience);
        // The rest of each list stays.
        Assert.Equal(new[] { "Prone" }, _region.Locations.Single(l => l.Id == "cellar").Conditions);
        Assert.Equal(new[] { "Prone" }, _region.Locations.Single(l => l.Id == "attic").Conditions);
    }

    [Fact]
    public void ASweepThatFails_AfterTheDelete_StillClosesTheForm_AndSaysWhereItIsStillListed()
    {
        var cut = Open();
        _regionRepo.RemoveListedConditionAsync(Arg.Any<string>(), Arg.Any<string>()).Returns<Task<int>>(_ => throw new InvalidOperationException("db down"));

        PressDelete(cut);
        cut.WaitForElement("[data-testid=confirm-accept]", Patience).Click();

        cut.WaitForAssertion(() => _homebrew.Received(1).TryDeleteAsync("doc1", Arg.Any<CampaignAccess>()), Patience);
        // The entry is gone and the form is closed; the GM is told, with the names, that the lists still hold it.
        cut.WaitForAssertion(() =>
        {
            Flash flash;
            lock (_flashes) flash = Assert.Single(_flashes);
            Assert.Equal(FlashTone.Error, flash.Tone);
            Assert.Contains("still listed", flash.Text);
            Assert.Contains("Cellar", flash.Text);
            Assert.Contains("Ambush", flash.Text);
        }, Patience);
        Assert.Empty(cut.FindAll("[data-testid=confirm-accept]"));
        Assert.Contains("homebrew:fairy-curse", Listing());
    }

    [Fact]
    public void ACancelledConfirm_LeavesTheEntryAndEveryList()
    {
        var cut = Open();
        PressDelete(cut);
        cut.WaitForElement("[data-testid=confirm-accept]", Patience);

        cut.FindAll(".dialog-actions button").First(b => b.TextContent.Trim() == "Cancel").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=confirm-accept]")), Patience);
        _homebrew.DidNotReceive().TryDeleteAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>());
        Assert.Contains("homebrew:fairy-curse", Listing());
    }

    [Fact]
    public void AHeldCondition_IsRefusedFirst_WithNoConfirm_AndNothingIsTakenOff()
    {
        var cut = Open();
        _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { Stored } } });

        PressDelete(cut);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Held by", cut.Markup);
            Assert.Contains("Ash", cut.Find("[role=alert]").TextContent);
        }, Patience);
        Assert.Empty(cut.FindAll("[data-testid=confirm-accept]"));
        _homebrew.DidNotReceive().TryDeleteAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>());
        Assert.Contains("homebrew:fairy-curse", Listing());
    }
}
