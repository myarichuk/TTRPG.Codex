using System.Text.RegularExpressions;
using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>The Library's cards in Russian and Hebrew: the school, the damage, the properties and the rarity read in the reader's language, as the text below them does.</summary>
public class TranslatedCardTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();

    [Theory]
    [InlineData("ru", "spell", "fireball", "[data-testid=spell-card]")]
    [InlineData("he", "spell", "fireball", "[data-testid=spell-card]")]
    [InlineData("ru", "equipment", "longsword", "[data-testid=item-card]")]
    [InlineData("he", "equipment", "longsword", "[data-testid=item-card]")]
    [InlineData("ru", "equipment", "breastplate", "[data-testid=item-card]")]
    [InlineData("he", "equipment", "breastplate", "[data-testid=item-card]")]
    [InlineData("ru", "magic-item", "horn-of-valhalla", "[data-testid=item-card]")]
    [InlineData("he", "magic-item", "horn-of-valhalla", "[data-testid=item-card]")]
    [InlineData("ru", "monster", "rakshasa", ".prop-list")]
    [InlineData("he", "monster", "rakshasa", ".prop-list")]
    [InlineData("ru", "hazard", "rolling-stone", ".feature-list")]
    [InlineData("he", "hazard", "rolling-stone", ".feature-list")]
    public async Task ACard_ShowsNoEnglishWord(string culture, string type, string id, string card)
    {
        var registry = new ContentRegistry();
        await new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry)).LoadAndInitializeAsync(TestPaths.ContentRoot);
        Services.AddSingleton(Localizer.For(culture));
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddSingleton(new CampaignLibrary(registry, null!, Catalog));
        var system = Catalog.GetLocalizedDefinition("srd5e", culture)!;

        var cut = Render<EntryDetail>(p => p
            .Add(x => x.Item, new LibraryItem(registry.Localize(registry.GetEntry("srd5e", type, id)!, culture), null, null))
            .Add(x => x.Type, system.FindType(type)));

        var text = string.Join("\n", cut.FindAll(card).Select(e => e.TextContent));
        Assert.NotEmpty(text);
        Assert.Empty(Regex.Matches(text, @"\b[A-Za-z]+\b").Select(m => m.Value));
    }

    [Fact]
    public async Task RowsWithNothingToRead_AreNotListed()
    {
        var registry = new ContentRegistry();
        await new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry)).LoadAndInitializeAsync(TestPaths.ContentRoot);
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddSingleton(new CampaignLibrary(registry, null!, Catalog));

        var cut = Render<EntryDetail>(p => p
            .Add(x => x.Item, new LibraryItem(registry.GetEntry("srd5e", "invocation", "agonizing-blast")!, null, null))
            .Add(x => x.Type, Catalog.GetDefinition("srd5e")!.FindType("invocation")));

        Assert.Empty(cut.FindAll(".feature-list"));
    }
}
