using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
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

    public ConditionListEditorTests()
    {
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
    public async Task TheEncounterEditor_AddsAndRemovesConditions_AndSavesTheListItOpenedWith_StaleItemIncluded()
    {
        var plan = await StoredPlanAsync("Blinded", "homebrew:long-gone");
        var cut = OpenEncounter(plan);
        Assert.Equal(2, Shown(cut, "encounter-conditions").Count);
        Assert.Contains("no longer in the rules", cut.Find(Id("encounter-conditions-gone")).TextContent);

        cut.FindAll(Id("encounter-conditions-remove")).Single(b => b.GetAttribute("aria-label")!.Contains("Blinded")).Click();
        cut.Find(Id("encounter-conditions-pick")).Change("Prone");
        cut.Find(Id("encounter-conditions-add")).Click();
        cut.Find(Id("encounter-editor")).Submit();

        Assert.Equal(new[] { "homebrew:long-gone", "Prone" }, _w.Plans.Held[plan.Id].Conditions);
    }

    [Fact]
    public async Task ASaveThatOnlyRenamesTheEncounter_KeepsItsList()
    {
        var plan = await StoredPlanAsync("Blinded", "homebrew:long-gone");
        var cut = OpenEncounter(plan);

        cut.Find(Id("encounter-name")).Input("Cellar ambush");
        cut.Find(Id("encounter-editor")).Submit();

        Assert.Equal("Cellar ambush", _w.Plans.Held[plan.Id].Name);
        Assert.Equal(new[] { "Blinded", "homebrew:long-gone" }, _w.Plans.Held[plan.Id].Conditions);
    }

    // ---- The place form ----

    private (IRenderedComponent<CascadingValue<CampaignContext>> Cut, List<LocationDocument> Saved) OpenPlaceForm()
    {
        var saved = new List<LocationDocument>();
        var region = new RegionDocument { Id = "r1", CampaignId = _w.Campaign.Id, Name = "Greywater" };
        region.Locations.Add(new LocationDocument { Id = "cellar", Name = "Cellar", Visibility = ActorVisibility.Known, Conditions = { "Blinded", "homebrew:long-gone" } });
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
        var library = new CampaignLibrary(new ContentRegistry(), Substitute.For<IHomebrewRepository>(), Substitute.For<ISystemCatalog>());
        var wiki = Substitute.For<IWikiRepository>();
        wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Array.Empty<WikiPageDocument>().AsEnumerable());
        var art = new ArtService(null!, null!, null!, regions, null!, wiki);
        Services.AddSingleton(regions);
        Services.AddSingleton(library);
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
    public void ThePlaceForm_AddsAndRemovesConditions_AndSavesTheListItOpenedWith_StaleItemIncluded()
    {
        var (cut, saved) = OpenPlaceForm();
        Assert.Equal(2, Shown(cut, "location-conditions").Count);
        Assert.Contains("no longer in the rules", cut.Find(Id("location-conditions-gone")).TextContent);

        cut.FindAll(Id("location-conditions-remove")).Single(b => b.GetAttribute("aria-label")!.Contains("Blinded")).Click();
        cut.Find(Id("location-conditions-pick")).Change("Prone");
        cut.Find(Id("location-conditions-add")).Click();
        cut.Find(Id("location-name")).Closest("form")!.Submit();

        Assert.Equal(new[] { "homebrew:long-gone", "Prone" }, Assert.Single(saved).Conditions);
    }

    [Fact]
    public void ASaveThatOnlyRenamesThePlace_KeepsItsList()
    {
        var (cut, saved) = OpenPlaceForm();

        cut.Find(Id("location-name")).Input("Wine cellar");
        cut.Find(Id("location-name")).Closest("form")!.Submit();

        var place = Assert.Single(saved);
        Assert.Equal("Wine cellar", place.Name);
        Assert.Equal(new[] { "Blinded", "homebrew:long-gone" }, place.Conditions);
    }
}
