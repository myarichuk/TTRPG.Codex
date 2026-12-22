using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The Library's filter belongs to its list, not to the entry that is open.</summary>
public class LibraryBrowserFilterTests : ComponentTestBase
{
    private const string Base = "/library/demo";

    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: spell
            label: Spell
            folder: spells
          - type: monster
            label: Creature
            folder: monsters
        """);

    private IRenderedComponent<LibraryBrowser> Browse(string? type = null, string? id = null)
    {
        var registry = new ContentRegistry();
        registry.RegisterEntry(new ContentEntry { Id = "bolt", Type = "spell", SystemId = "demo", PackId = "base", Name = "Bolt" }, 0);
        registry.RegisterEntry(new ContentEntry { Id = "dragon", Type = "monster", SystemId = "demo", PackId = "base", Name = "Dragon" }, 0);
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Demo);
        catalog.GetLocalizedDefinition("demo").Returns(Demo);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(catalog);
        Services.AddSingleton(new CampaignLibrary(registry, Substitute.For<Codex.Persistence.IHomebrewRepository>(), catalog));
        return Render<LibraryBrowser>(p => p.Add(x => x.SystemId, "demo").Add(x => x.BasePath, Base).Add(x => x.RouteType, type).Add(x => x.RouteId, id));
    }

    private void Go(IRenderedComponent<LibraryBrowser> cut, string? type, string? id = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(Base + (type == null ? "" : "/" + type) + (id == null ? "" : "/" + id));
        cut.Render(p => p.Add(x => x.RouteType, type).Add(x => x.RouteId, id));
    }

    private static string Pressed(IRenderedComponent<LibraryBrowser> cut) => cut.Find(".chips [aria-pressed=true]").TextContent.Trim();

    private static string[] Rows(IRenderedComponent<LibraryBrowser> cut) => cut.FindAll(Id("library-item")).Select(a => a.TextContent).Order().ToArray();

    [Fact]
    public void AnEntryOpenedFromAll_LeavesTheListOnAll_AndClosesBackToIt()
    {
        var cut = Browse();
        Go(cut, "monster", "dragon");

        Assert.NotEmpty(cut.FindAll(Id("library-detail")));
        Assert.Equal("All", Pressed(cut));
        Assert.Equal(["Bolt", "Dragon"], Rows(cut));
        Assert.Equal(Base, cut.Find(Id("library-detail") + " a.cx-btn").GetAttribute("href"));
    }

    [Fact]
    public void AnEntryOpenedUnderAFilter_KeepsIt_AndGoingBackToTheWholeLibraryClearsIt()
    {
        var cut = Browse();
        Go(cut, "spell");
        Assert.Equal(["Bolt"], Rows(cut));

        // A link inside the open entry to one of another kind leaves the list alone too.
        Go(cut, "spell", "bolt");
        Go(cut, "monster", "dragon");
        Assert.Equal(["Bolt"], Rows(cut));
        Assert.Equal(Base + "/spell", cut.Find(Id("library-detail") + " a.cx-btn").GetAttribute("href"));

        Go(cut, null);
        Assert.Equal("All", Pressed(cut));
        Assert.Equal(["Bolt", "Dragon"], Rows(cut));
    }

    [Fact]
    public void AnAddressOfAnEntry_ShowsTheEntrysOwnKind()
    {
        var cut = Browse("monster", "dragon");
        Assert.Equal(["Dragon"], Rows(cut));
    }
}
