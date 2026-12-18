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
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// CC9 (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 6.1): the place form of the World section and the encounter editor carry the list they open with through a save. The list is edited in place
/// (a book condition added, one removed), a stale item is kept until the game master removes it, and a save that touches only the name leaves the list as it was. What is stored is read back
/// from the store the pages saved to.
/// </summary>
public class ConditionListEditorTests : ComponentTestBase
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly SystemDefinition Srd5e = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private readonly EncounterWorld _w = new(system: Srd5e);

    // The campaign's stored condition entries: one that exists but that the rules leave out (an effect on a number the sheet does not have). "homebrew:long-gone" names no entry at all.
    private static HomebrewEntryDocument Broken() => new()
    {
        Id = "doc-broken", CampaignId = EncounterWorld.CampaignId, SystemId = "demo", Type = "condition", EntryId = "broken", Name = "Broken chill",
        Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "notATarget", ["amount"] = -2L } } }
    };

    private readonly CampaignLibrary _library;

    public ConditionListEditorTests()
    {
        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetOfTypeForCampaignAsync(Arg.Any<string>(), "condition").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(new[] { Broken() }));
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Srd5e);
        _library = new CampaignLibrary(new ContentRegistry(), homebrew, catalog, new CampaignConditionsService(catalog, homebrew, NullLogger<CampaignConditionsService>.Instance));
        Services.AddSingleton(_library);
        Services.AddSingleton(_w.Service);
        Services.AddSingleton<ILogger<EncounterList>>(NullLogger<EncounterList>.Instance);
        Services.AddSingleton<ILogger<EncounterEditor>>(NullLogger<EncounterEditor>.Instance);
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        var components = new ComponentRegistry();
        Services.AddSingleton(new CampaignRuntimeManager(_w.ActorRepo, Substitute.For<ISessionRepository>(), Substitute.For<ICampaignRepository>(),
            Substitute.For<IEncounterRepository>(), components, new PluginLoader(NullLogger<PluginLoader>.Instance, components, Substitute.For<IContentPackLoader>()), NullLoggerFactory.Instance));
    }

    private CampaignContext Context() => new()
    {
        Campaign = _w.Campaign, Access = _w.Gm, UserId = _w.Gm.UserId, System = Srd5e, Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
        ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
    };

    private static IReadOnlyList<string> Shown(IRenderedComponent<CascadingValue<CampaignContext>> cut, string testId) =>
        cut.FindAll(Id(testId + "-item")).Select(i => i.TextContent.Trim()).ToList();

    // ---- The encounter editor ----

    private IRenderedComponent<CascadingValue<CampaignContext>> OpenEncounter(PreparedEncounterDocument plan)
    {
        var route = PreparedEncounterService.RouteOf(plan.Id);
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, Context()).AddChildContent<EncountersSection>(c => c.Add(x => x.Route, route)));
        cut.WaitForState(() => cut.FindAll(Id("encounter-conditions")).Count > 0, Patience);
        return cut;
    }

    private async Task<PreparedEncounterDocument> StoredPlanAsync(params string[] listed)
    {
        var plan = _w.Plan("Ambush", "cellar", EncounterWorld.Bandits(2));
        plan.Conditions = listed.ToList();
        Assert.True((await _w.Service.SaveAsync(_w.Campaign, _w.Gm, plan)).Saved);
        return plan;
    }

    [Fact]
    public async Task TheEncounterEditor_AddsAndRemovesConditions_AndASaveDropsAStaleCampaignRef_Async()
    {
        var plan = await StoredPlanAsync("Blinded", "homebrew:long-gone");
        var cut = OpenEncounter(plan);
        Assert.Equal(2, Shown(cut, "encounter-conditions").Count);
        Assert.Contains("no longer in the rules", cut.Find(Id("encounter-conditions-gone")).TextContent);

        cut.FindAll(Id("encounter-conditions-remove")).Single(b => b.GetAttribute("aria-label")!.Contains("Blinded")).Click();
        cut.Find(Id("encounter-conditions-pick")).Change("Prone");
        cut.Find(Id("encounter-conditions-add")).Click();
        cut.Find(Id("encounter-editor")).Submit();

        // The ref that names nothing now is not written back: a form opened before its condition went cannot bring it back.
        Assert.Equal(new[] { "Prone" }, _w.Plans.Held[plan.Id].Conditions);
    }

    [Fact]
    public async Task ASaveThatOnlyRenamesTheEncounter_KeepsItsBookConditions_AndDropsOnlyTheDeadRef()
    {
        var plan = await StoredPlanAsync("Blinded", "homebrew:long-gone");
        var cut = OpenEncounter(plan);

        cut.Find(Id("encounter-name")).Input("Cellar ambush");
        cut.Find(Id("encounter-editor")).Submit();

        Assert.Equal("Cellar ambush", _w.Plans.Held[plan.Id].Name);
        Assert.Equal(new[] { "Blinded" }, _w.Plans.Held[plan.Id].Conditions);
    }

    [Fact]
    public async Task AddingAConditionInTheEncounterEditor_MarksItUnsaved_AsTheNameDoes()
    {
        var plan = await StoredPlanAsync("Blinded");
        var cut = OpenEncounter(plan);
        Assert.Empty(cut.FindAll(Id("encounter-save-bar-dirty")));

        cut.Find(Id("encounter-conditions-pick")).Change("Prone");
        cut.Find(Id("encounter-conditions-add")).Click();

        // The save bar says there is something unsaved: the page drew again after the list changed.
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(Id("encounter-save-bar-dirty"))), Patience);
    }

    // ---- The list field itself ----

    private IRenderedComponent<ConditionListField> ListField(List<string> items) =>
        Render<ConditionListField>(p => p.Add(x => x.Definition, Srd5e).Add(x => x.Items, items).Add(x => x.Label, "Conditions").Add(x => x.TestId, "cl"));

    [Fact]
    public void AListAtTheCap_TurnsThePickerOff_AndSaysWhy_AndRemovingOneTurnsItBackOn()
    {
        var items = Enumerable.Range(1, ConditionLists.MaxItems).Select(i => $"Condition {i}").ToList();
        var cut = ListField(items);

        Assert.True(cut.Find(Id("cl-pick")).HasAttribute("disabled"));
        Assert.True(cut.Find(Id("cl-add")).HasAttribute("disabled"));
        var why = cut.Find(Id("cl-full"));
        Assert.False(why.HasAttribute("hidden"));
        Assert.Contains($"at most {ConditionLists.MaxItems}", why.TextContent);
        Assert.Contains(why.Id, cut.Find(Id("cl-pick")).GetAttribute("aria-describedby")!.Split(' '));

        cut.FindAll(Id("cl-remove"))[0].Click();

        Assert.False(cut.Find(Id("cl-pick")).HasAttribute("disabled"));
        Assert.True(cut.Find(Id("cl-full")).HasAttribute("hidden"));
    }

    [Fact]
    public void TheFullNote_IsAStatus_SoTheReasonIsAnnouncedWhenTheListFills()
    {
        var cut = ListField(new List<string>());

        Assert.Equal("status", cut.Find(Id("cl-full")).GetAttribute("role"));
    }

    [Fact]
    public void AnAddThatFillsTheList_MovesFocusToTheLastRemoveButton()
    {
        var items = Enumerable.Range(1, ConditionLists.MaxItems - 1).Select(i => $"Condition {i}").ToList();
        var cut = ListField(items);

        cut.Find(Id("cl-pick")).Change("Prone");
        cut.Find(Id("cl-add")).Click();

        Assert.True(cut.Find(Id("cl-pick")).HasAttribute("disabled"));
        cut.WaitForAssertion(() => Assert.Equal($"cl-remove-{ConditionLists.MaxItems - 1}", JSInterop.Invocations.Last(i => i.Identifier == "codex.focusById").Arguments[0]), Patience);
    }

    [Fact]
    public void TwoRefsThatAreOneIdOnceSlugged_AreOneItem_WhenTheListIsTidied()
    {
        var tidy = ConditionLists.Tidy(new[] { "homebrew:my-hex", "Prone", "homebrew:My_Hex", "prone", " Blinded " });

        Assert.Equal(new[] { "homebrew:my-hex", "Prone", "Blinded" }, tidy);
        Assert.True(ConditionLists.ItemComparer.Equals("homebrew:my-hex", "homebrew:MY_HEX"));
        Assert.Equal(ConditionLists.ItemComparer.GetHashCode("homebrew:my-hex"), ConditionLists.ItemComparer.GetHashCode("homebrew:MY_HEX"));
        Assert.False(ConditionLists.ItemComparer.Equals("homebrew:my-hex", "my-hex"));
    }

    [Fact]
    public void AfterARemove_FocusGoesToTheButtonThatTookItsPlace_ElseThePicker()
    {
        var cut = ListField(new List<string> { "Blinded", "Prone", "Deafened" });

        cut.FindAll(Id("cl-remove"))[1].Click();
        cut.WaitForAssertion(() => Assert.Equal("cl-remove-1", JSInterop.Invocations.Last(i => i.Identifier == "codex.focusById").Arguments[0]), Patience);

        // The last one removed: nothing follows it, so the picker is next.
        cut.FindAll(Id("cl-remove"))[1].Click();
        cut.WaitForAssertion(() => Assert.Equal("cl-pick-select", JSInterop.Invocations.Last(i => i.Identifier == "codex.focusById").Arguments[0]), Patience);
    }

    // ---- The place form ----

    private (IRenderedComponent<CascadingValue<CampaignContext>> Cut, List<LocationDocument> Saved) OpenPlaceForm(params string[] listed)
    {
        var saved = new List<LocationDocument>();
        var region = new RegionDocument { Id = "r1", CampaignId = _w.Campaign.Id, Name = "Greywater" };
        region.Locations.Add(new LocationDocument { Id = "cellar", Name = "Cellar", Visibility = ActorVisibility.Known, Conditions = listed.Length > 0 ? listed.ToList() : new List<string> { "Blinded", "homebrew:long-gone" } });
        var regions = Substitute.For<IRegionRepository>();
        regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => new[] { region }.AsEnumerable());
        regions.GetAsync("r1", Arg.Any<CampaignAccess>()).Returns(_ => region);
        regions.UpsertLocationAsync("r1", Arg.Any<LocationDocument>(), Arg.Any<CampaignAccess>()).Returns(ci =>
        {
            var place = ci.ArgAt<LocationDocument>(1);
            saved.Add(place);
            var at = region.Locations.FindIndex(l => l.Id == place.Id);
            region.Locations[at] = place;
            return true;
        });
        var library = _library;
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var art = new ArtService(null!, null!, null!, regions, null!, wiki);
        Services.AddSingleton(regions);
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        Services.AddSingleton(new AiFeatures(null!, new ContentRegistry(), null!));
        Services.AddSingleton(art);
        Services.AddSingleton(new MentionSources(regions, library, Substitute.For<ISessionRepository>(), Substitute.For<INoteRepository>(), Substitute.For<IJournalRepository>(), wiki, Localizer.For("en")));
        Services.AddSingleton(wiki);
        Services.AddSingleton(new PlaceWikiSync(regions, wiki, art));
        Services.AddSingleton(Substitute.For<ITemplateRepository>());
        Services.AddSingleton(Substitute.For<IMapRepository>());

        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, Context()).AddChildContent<WorldSection>());
        cut.WaitForState(() => cut.FindAll(Id("edit-location")).Count > 0, Patience);
        cut.Find(Id("edit-location")).Click();
        cut.WaitForState(() => cut.FindAll(Id("location-conditions")).Count > 0, Patience);
        return (cut, saved);
    }

    [Fact]
    public void ThePlaceForm_AddsAndRemovesConditions_AndASaveDropsAStaleCampaignRef()
    {
        var (cut, saved) = OpenPlaceForm();
        Assert.Equal(2, Shown(cut, "location-conditions").Count);
        Assert.Contains("no longer in the rules", cut.Find(Id("location-conditions-gone")).TextContent);

        cut.FindAll(Id("location-conditions-remove")).Single(b => b.GetAttribute("aria-label")!.Contains("Blinded")).Click();
        cut.Find(Id("location-conditions-pick")).Change("Prone");
        cut.Find(Id("location-conditions-add")).Click();
        cut.Find(Id("location-name")).Closest("form")!.Submit();

        Assert.Equal(new[] { "Prone" }, Assert.Single(saved).Conditions);
    }

    [Fact]
    public void ASaveOfAPlace_KeepsARefToAnEntryThatExistsButIsLeftOutOfTheRules_AndDropsOneWhoseEntryIsGone()
    {
        var (cut, saved) = OpenPlaceForm("Blinded", "homebrew:broken", "homebrew:long-gone");
        Assert.Equal(3, Shown(cut, "location-conditions").Count);

        cut.Find(Id("location-name")).Input("Wine cellar");
        cut.Find(Id("location-name")).Closest("form")!.Submit();

        // The left-out entry is still in the store, so an unrelated save does not lose it; the deleted one is not written back.
        Assert.Equal(new[] { "Blinded", "homebrew:broken" }, Assert.Single(saved).Conditions);
    }

    [Fact]
    public async Task ASaveOfAnEncounter_KeepsARefToAnEntryThatExistsButIsLeftOutOfTheRules_AndDropsOneWhoseEntryIsGone_Async()
    {
        var plan = await StoredPlanAsync("Blinded", "homebrew:broken", "homebrew:long-gone");
        var cut = OpenEncounter(plan);

        cut.Find(Id("encounter-name")).Input("Cellar ambush");
        cut.Find(Id("encounter-editor")).Submit();

        Assert.Equal(new[] { "Blinded", "homebrew:broken" }, _w.Plans.Held[plan.Id].Conditions);
    }

    [Fact]
    public void ASaveThatOnlyRenamesThePlace_KeepsItsBookConditions_AndDropsOnlyTheDeadRef()
    {
        var (cut, saved) = OpenPlaceForm();

        cut.Find(Id("location-name")).Input("Wine cellar");
        cut.Find(Id("location-name")).Closest("form")!.Submit();

        var place = Assert.Single(saved);
        Assert.Equal("Wine cellar", place.Name);
        Assert.Equal(new[] { "Blinded" }, place.Conditions);
    }
}
