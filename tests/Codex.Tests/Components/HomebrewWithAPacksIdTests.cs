using Bunit;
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
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// An entry's id is made from its name, so a GM's own "Goblin Boss" has the id of the pack's. Whatever names an entry then has to say which of
/// the two it means, or the pack's is found first: the Bestiary put the pack's creature in the cast, and the Library opened the pack's page after a save.
/// </summary>
public class HomebrewWithAPacksIdTests : ComponentTestBase
{
    private static readonly SystemDefinition Demo = SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: monster
            label: Creature
            folder: monsters
            actorBlueprint: true
        """);

    private static readonly CampaignAccess Gm = new("c1", "gm", CampaignRole.DM);

    private readonly List<ActorDocument> _created = new();

    public HomebrewWithAPacksIdTests()
    {
        var registry = new ContentRegistry();
        registry.RegisterEntry(new ContentEntry { Id = "goblin-boss", Type = "monster", SystemId = "demo", PackId = "base", Name = "Goblin Boss", Description = "The book's." }, 0);
        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => new[]
        {
            new HomebrewEntryDocument { Id = "h1", CampaignId = "c1", SystemId = "demo", Type = "monster", EntryId = "goblin-boss", Name = "Goblin Boss of ours", Description = "The GM's." }
        }.AsEnumerable());
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Demo);
        catalog.GetLocalizedDefinition(Arg.Any<string>()).Returns(Demo);
        var actors = Substitute.For<IActorRepository>();
        actors.TrySaveAsync(Arg.Any<ActorDocument>(), Arg.Any<CampaignAccess>()).Returns(call =>
        {
            _created.Add(call.Arg<ActorDocument>());
            return Task.FromResult(true);
        });
        var components = new ComponentRegistry();
        var runtimes = new CampaignRuntimeManager(actors, Substitute.For<ISessionRepository>(), Substitute.For<ICampaignRepository>(), Substitute.For<IEncounterRepository>(), components,
            new PluginLoader(NullLogger<PluginLoader>.Instance, components, Substitute.For<IContentPackLoader>()), NullLoggerFactory.Instance);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(catalog);
        Services.AddSingleton(new CampaignLibrary(registry, homebrew, catalog));
        Services.AddSingleton(new CastService(runtimes, registry, components, catalog, actors, Substitute.For<IWikiRepository>()));
        Services.AddSingleton(Substitute.For<ICampaignRepository>());
    }

    private static CampaignDocument Campaign => new()
    {
        Id = "c1", SystemId = "demo", OwnerId = "gm",
        Bestiary = { new BestiaryEntry { EntryType = "monster", EntryId = "goblin-boss", IsHomebrew = true, Name = "Goblin Boss of ours" } }
    };

    [Fact]
    public void TheBestiaryAddsTheGmsOwnCreature_AndLinksToIt()
    {
        var ctx = new CampaignContext
        {
            Campaign = Campaign, Access = Gm, UserId = "gm", System = Demo, Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<BestiarySection>());
        Assert.Equal(LibraryLinks.To("/campaigns/c1/library", "monster", "goblin-boss", isHomebrew: true), cut.Find($"{Id("bestiary-row")} a").GetAttribute("href"));

        cut.FindAll($"{Id("bestiary-row")} button").Single(b => b.TextContent.Contains("cast", StringComparison.OrdinalIgnoreCase)).Click();

        cut.WaitForAssertion(() => Assert.Equal("Goblin Boss of ours", Assert.Single(_created).Name), TimeSpan.FromSeconds(10));
    }

    private IRenderedComponent<LibraryBrowser> Browse(bool homebrew) => Render<LibraryBrowser>(p => p
        .Add(x => x.Campaign, Campaign).Add(x => x.Access, Gm).Add(x => x.BasePath, "/campaigns/c1/library")
        .Add(x => x.RouteType, "monster").Add(x => x.RouteId, "goblin-boss").Add(x => x.RouteHomebrew, homebrew)
        .Add(x => x.DetailActions, item => $"<b data-testid=\"opened\">{(item.IsHomebrew ? "ours" : "the pack's")}</b>"));

    [Fact]
    public void TheLibraryOpensTheOneItsAddressNames()
    {
        var cut = Browse(homebrew: true);
        cut.WaitForAssertion(() => Assert.Equal("ours", cut.Find(Id("opened")).TextContent), TimeSpan.FromSeconds(10));

        // From one to the other: only the flag in the address changes.
        cut.Render(p => p.Add(x => x.RouteHomebrew, false));
        cut.WaitForAssertion(() => Assert.Equal("the pack's", cut.Find(Id("opened")).TextContent), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void TheLibrarysListLinksEachOfTheTwoToItself()
    {
        var cut = Browse(homebrew: false);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(Id("library-item")).Count), TimeSpan.FromSeconds(10));
        string? Href(string name) => cut.FindAll(Id("library-item")).Single(a => a.TextContent == name).GetAttribute("href");

        Assert.Equal("/campaigns/c1/library/monster/goblin-boss", Href("Goblin Boss"));
        Assert.Equal("/campaigns/c1/library/monster/goblin-boss?homebrew=1", Href("Goblin Boss of ours"));
    }

    [Fact]
    public void TypingASearchKeepsTheOpenEntrysOwnFlag()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/campaigns/c1/library/monster/goblin-boss?homebrew=1");
        var cut = Browse(homebrew: true);

        cut.Find(Id("library-search")).Input("goblin");

        cut.WaitForAssertion(() => Assert.EndsWith("/library/monster/goblin-boss?homebrew=1&q=goblin", nav.Uri), TimeSpan.FromSeconds(10));
    }
}
