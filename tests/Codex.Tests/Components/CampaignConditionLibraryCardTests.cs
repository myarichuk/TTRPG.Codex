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

namespace Codex.Tests.Components;

/// <summary>
/// CC7 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (7.2), the Library card of a campaign's own condition: the effect lines and the ending in words, for everyone; the entry's description with
/// the GM's secret blocks, and why the table's rules left it out, for the GM only; and nothing of it for a book condition's text (a pack entry of the same type).
/// </summary>
public class CampaignConditionLibraryCardTests : ComponentTestBase
{
    private static readonly SystemDefinition Canonical = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
    private static readonly BookTestCatalog Catalog = new();

    public CampaignConditionLibraryCardTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddSingleton(new CampaignLibrary(registry, null!, Catalog));
    }

    private static ContentEntry Chill(string id = "chill", object? target = null) => new()
    {
        Id = id, Name = "Otherworldly chill", Type = "condition", PackId = "homebrew:c1", SystemId = "srd5e",
        Description = "Cold, from nowhere.\n\n:::secret\nThe fey did it.\n:::\n",
        Properties = new()
        {
            ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = target ?? ConditionVocabulary.For(Canonical).Targets.First().Key, ["amount"] = -2L } },
            ["ends"] = new Dictionary<string, object> { ["rounds"] = 3L, ["turn"] = "end" }
        }
    };

    private static ContentTypeDefinition ConditionType => Canonical.EntityTypes.First(t => t.CampaignConditions);

    private static HomebrewEntryDocument Document(ContentEntry entry) => new() { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = entry.Type, EntryId = entry.Id, Name = entry.Name };

    private IRenderedComponent<EntryDetail> Card(LibraryItem item, bool forDm, IReadOnlyList<CampaignConditionProblem>? leftOut = null, SystemDefinition? system = null) =>
        Render<EntryDetail>(p => p
            .Add(x => x.Item, item)
            .Add(x => x.Type, ConditionType)
            .Add(x => x.ForDm, forDm)
            .Add(x => x.ConditionSystem, system ?? Canonical)
            .Add(x => x.LeftOut, leftOut));

    [Fact]
    public void ACampaignCondition_ShowsItsEffectLinesAndItsEnding_ToTheGMAndToPlayers()
    {
        var entry = Chill();
        var expected = ConditionWords.Preview(Localizer.For("en"), Canonical, entry);
        Assert.NotEmpty(expected.Effects);

        foreach (var dm in new[] { true, false })
        {
            var cut = Card(new LibraryItem(entry, null, Document(entry)), dm);

            Assert.Equal(expected.Effects, cut.FindAll("[data-testid=condition-effects-words] li").Select(li => li.TextContent.Trim()));
            Assert.Equal(expected.Ending, cut.Find("[data-testid=condition-ending-words]").TextContent.Trim());
            // The condition's own keys are said in words, not as raw rows.
            Assert.DoesNotContain("modifiers", cut.Markup, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheGMSeesTheSecretBlocksOfTheDescription_AndPlayersDoNot()
    {
        var entry = Chill();
        var item = new LibraryItem(entry, null, Document(entry));

        Assert.Contains("The fey did it.", Card(item, forDm: true).Markup);
        Assert.DoesNotContain("The fey did it.", Card(item, forDm: false).Markup);
        Assert.Contains("Cold, from nowhere.", Card(item, forDm: false).Markup);
    }

    [Fact]
    public void WhyTheRulesLeftItOut_IsShownToTheGM_AndOnlyToTheGM()
    {
        var broken = Chill("broken", target: "notATarget");
        var (_, leftOut) = CampaignConditions.Merge(Canonical, new[] { broken });
        var reasons = leftOut.Where(p => CampaignConditions.SameId(p.EntryId, "broken")).ToList();
        Assert.NotEmpty(reasons);
        var item = new LibraryItem(broken, null, Document(broken));

        var gm = Card(item, forDm: true, reasons);
        Assert.Contains("notATarget", gm.Find("[data-testid=condition-left-out]").TextContent);
        Assert.Contains("is not a number this system's sheet has", gm.Find("[data-testid=condition-left-out]").TextContent);

        var player = Card(item, forDm: false, reasons);
        Assert.Empty(player.FindAll("[data-testid=condition-left-out]"));
        Assert.DoesNotContain("is not a number this system's sheet has", player.Markup);
        // A condition the rules hold has nothing to explain, whoever looks.
        Assert.Empty(Card(new LibraryItem(Chill(), null, Document(Chill())), forDm: true, Array.Empty<CampaignConditionProblem>()).FindAll("[data-testid=condition-left-out]"));
    }

    [Fact]
    public void ABookConditionsText_APackEntryOfTheSameType_GetsNoCampaignConditionLines()
    {
        var entry = Chill();
        entry.PackId = "srd-pack";
        var cut = Card(new LibraryItem(entry, null, null), forDm: true, ConditionLeftOut());

        Assert.Empty(cut.FindAll("[data-testid=condition-card]"));
        Assert.Empty(cut.FindAll("[data-testid=condition-left-out]"));
    }

    private static IReadOnlyList<CampaignConditionProblem> ConditionLeftOut() =>
        CampaignConditions.Merge(Canonical, new[] { Chill("broken", "notATarget") }).LeftOut.ToList();
}
