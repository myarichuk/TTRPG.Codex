using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// A campaign section reads the database when it opens and when the page hands it a campaign read again, not on every render of the page around it
/// (a message going away, the notes drawer). The two that show whether a session is live read again when the table starts or stops.
/// </summary>
public class SectionReloadTests : ComponentTestBase
{
    private readonly ICampaignRepository _campaigns = Substitute.For<ICampaignRepository>();
    private readonly IJournalRepository _journal = Substitute.For<IJournalRepository>();
    private readonly IRegionRepository _regions = Substitute.For<IRegionRepository>();
    private readonly IVaultRepository _vault = Substitute.For<IVaultRepository>();
    private readonly ISessionRepository _sessions = Substitute.For<ISessionRepository>();
    private readonly CampaignRuntimeManager _runtimes;

    public SectionReloadTests()
    {
        JSInterop.Setup<string>("codexTimeZone").SetResult("UTC");
        var registry = new ContentRegistry();
        var components = new ComponentRegistry();
        var actors = Substitute.For<IActorRepository>();
        var catalog = Substitute.For<ISystemCatalog>();
        var wiki = Substitute.For<IWikiRepository>();
        var library = new CampaignLibrary(registry, Substitute.For<IHomebrewRepository>(), catalog);
        _runtimes = new CampaignRuntimeManager(actors, _sessions, _campaigns, Substitute.For<IEncounterRepository>(), components,
            new PluginLoader(NullLogger<PluginLoader>.Instance, components, Substitute.For<IContentPackLoader>()), NullLoggerFactory.Instance);
        Services.AddSingleton(_campaigns);
        Services.AddSingleton(_journal);
        Services.AddSingleton(_regions);
        Services.AddSingleton(_vault);
        Services.AddSingleton(_sessions);
        Services.AddSingleton(_runtimes);
        Services.AddSingleton(wiki);
        Services.AddSingleton(library);
        Services.AddSingleton(catalog);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(components);
        Services.AddSingleton(Substitute.For<IUserRepository>());
        Services.AddSingleton(Substitute.For<ITemplateRepository>());
        Services.AddSingleton(Substitute.For<IMapRepository>());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton(new ViewerClock());
        Services.AddSingleton(new AiFeatures(null!, registry, null!));
        Services.AddSingleton(new MentionSources(_regions, library, _sessions, Substitute.For<INoteRepository>(), _journal, wiki, Localizer.For("en")));
        // Only injected: nothing here makes art, writes a place's page or takes a vault character.
        Services.AddSingleton((ArtService)RuntimeHelpers.GetUninitializedObject(typeof(ArtService)));
        Services.AddSingleton((PlaceWikiSync)RuntimeHelpers.GetUninitializedObject(typeof(PlaceWikiSync)));
        Services.AddSingleton((VaultService)RuntimeHelpers.GetUninitializedObject(typeof(VaultService)));
    }

    private static CampaignContext Context() => new()
    {
        Campaign = new CampaignDocument { Id = "c1", Name = "Table", SystemId = "x", OwnerId = "gm" }, Access = new CampaignAccess("c1", "p1", CampaignRole.Player), UserId = "p1",
        Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
        ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
    };

    // One read each section makes once a load.
    private int Loads(Type section) =>
        section == typeof(OverviewSection) ? _campaigns.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICampaignRepository.GetAsync))
        : section == typeof(JournalSection) ? _journal.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IJournalRepository.GetMineAsync))
        : section == typeof(SessionsSection) ? _sessions.ReceivedCalls().Count(c => c.GetMethodInfo().Name.EndsWith("ForCampaignAsync", StringComparison.Ordinal))
        : section == typeof(VaultRequests) ? _vault.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IVaultRepository.GetRequestsAsync))
        : ServiceCalls<IMapRepository>();

    private int ServiceCalls<T>() where T : class => Services.GetRequiredService<T>().ReceivedCalls().Count();

    private Action<CampaignContext> Show(Type section, CampaignContext ctx)
    {
        RenderFragment child = b => { b.OpenComponent(0, section); b.CloseComponent(); };
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).Add(x => x.ChildContent, child));
        return next => cut.Render(p => p.Add(x => x.Value, next).Add(x => x.ChildContent, child));
    }

    [Theory]
    [InlineData(typeof(OverviewSection))]
    [InlineData(typeof(JournalSection))]
    [InlineData(typeof(SessionsSection))]
    [InlineData(typeof(WorldSection))]
    [InlineData(typeof(VaultRequests))]
    public void ASectionReadsTheDatabaseAgainOnlyForACampaignReadAgain(Type section)
    {
        var ctx = Context();
        var again = Show(section, ctx);
        Assert.Equal(1, Loads(section));

        again(ctx);
        again(ctx);
        Assert.Equal(1, Loads(section));

        again(Context());
        Assert.Equal(2, Loads(section));
    }

    [Fact]
    public void AJournalEntryTheStoreRefused_KeepsItsTextAsTyped()
    {
        var aria = new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Aria", Visibility = ActorVisibility.Known };
        var ctx = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", Name = "Table", SystemId = "x", OwnerId = "gm" }, Access = new CampaignAccess("c1", "p1", CampaignRole.Player), UserId = "p1",
            Actors = new[] { aria }, AllActors = new[] { aria }, ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        ComponentFactories.AddStub<Codex.Web.Components.Shared.TidyNotesButton>(); // asks the AI settings, which this test has none of
        string? sent = null;
        _journal.TrySaveAsync(Arg.Do<JournalEntryDocument>(e => sent = e.Body), Arg.Any<CampaignAccess>()).Returns(false);
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<JournalSection>());
        cut.Find(Id("journal-new")).Click();
        cut.Find(Id("journal-title")).Input("Day one");
        cut.Find(Id("journal-body")).Input("We met @Aria.");

        cut.Find(Id("journal-save")).Closest("form")!.Submit();

        cut.WaitForAssertion(() => Assert.NotNull(sent), TimeSpan.FromSeconds(10));
        Assert.Contains("a1", sent); // the store gets the id
        Assert.Empty(JSInterop.Invocations["codex.setValue"]); // the box on the page goes on showing the name
    }

    [Fact]
    public void PlacesFollowTheGmsChanges_ForAPlayerOfThatCampaignAlone()
    {
        Show(typeof(WorldSection), Context());
        Assert.Equal(1, Loads(typeof(WorldSection)));

        _regions.PlacesChanged += Raise.Event<Action<string>>("another campaign");
        Assert.Equal(1, Loads(typeof(WorldSection)));

        _regions.PlacesChanged += Raise.Event<Action<string>>("c1");
        Assert.Equal(2, Loads(typeof(WorldSection)));
    }

    [Theory]
    [InlineData(typeof(OverviewSection))]
    [InlineData(typeof(SessionsSection))]
    public void TheSessionsShownFollowTheTableStartingAndStopping(Type section)
    {
        var ctx = Context();
        var again = Show(section, ctx);
        var running = (ConcurrentDictionary<string, CampaignRuntime>)typeof(CampaignRuntimeManager).GetField("_runtimes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_runtimes)!;

        running["c1"] = (CampaignRuntime)RuntimeHelpers.GetUninitializedObject(typeof(CampaignRuntime));
        again(ctx);
        Assert.Equal(2, Loads(section));

        running.TryRemove("c1", out _);
        again(ctx);
        Assert.Equal(3, Loads(section));
    }

    private IRenderedComponent<CascadingValue<CampaignContext>> Places(int perRegion)
    {
        RegionDocument Region(string id) => new()
        {
            Id = id, CampaignId = "c1", Name = $"Region {id}",
            Locations = Enumerable.Range(1, perRegion).Select(i => new LocationDocument { Id = $"{id}{i}", Name = $"Place {id}{i}" }).ToList()
        };
        _regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns([Region("a"), Region("b")]);
        JSInterop.Setup<bool>("codex.revealPlace", _ => true).SetResult(true);
        return Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, Context())
            .Add(x => x.ChildContent, b => { b.OpenComponent(0, typeof(WorldSection)); b.CloseComponent(); }));
    }

    [Fact]
    public void Places_OfASmallCampaign_AreAllShown_WithNothingToOpen()
    {
        var cut = Places(perRegion: 50);
        Assert.Equal(100, cut.FindAll("[data-testid=location-row]").Count);
        Assert.Empty(cut.FindAll("[data-testid=region-toggle], [data-testid=regions-open-all]"));
    }

    [Fact]
    public void Places_OfABigCampaign_AreDrawnWhenTheirRegionOpens()
    {
        var cut = Places(perRegion: 51);
        Assert.Empty(cut.FindAll("[data-testid=location-row]"));
        Assert.Equal(["51 places", "51 places"], cut.FindAll("[data-testid=region-count]").Select(c => c.TextContent));

        cut.Find("[data-testid=region-toggle]").Click();
        Assert.Equal(["true", "false"], cut.FindAll("[data-testid=region-toggle]").Select(b => b.GetAttribute("aria-expanded")));
        Assert.Equal(51, cut.FindAll("[data-testid=location-row]").Count);

        cut.Find("[data-testid=regions-open-all]").Click();
        Assert.Equal(102, cut.FindAll("[data-testid=location-row]").Count);
        cut.Find("[data-testid=regions-open-all]").Click();
        Assert.Empty(cut.FindAll("[data-testid=location-row]"));
    }

    [Fact]
    public void ALinkToAPlace_OpensItsRegion_AlsoTheSecondTime()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("campaigns/c1/world#place-b7");
        var cut = Places(perRegion: 51);
        cut.WaitForAssertion(() => Assert.Equal("place-b7", Assert.Single(JSInterop.Invocations["codex.revealPlace"]).Arguments[0]));
        Assert.Equal(["false", "true"], cut.FindAll("[data-testid=region-toggle]").Select(b => b.GetAttribute("aria-expanded")));

        cut.FindAll("[data-testid=region-toggle]")[1].Click();
        Assert.Empty(cut.FindAll("[data-testid=location-row]"));
        nav.NavigateTo("campaigns/c1/world#place-b7");
        cut.WaitForAssertion(() => Assert.Equal(51, cut.FindAll("[data-testid=location-row]").Count));
    }
}
