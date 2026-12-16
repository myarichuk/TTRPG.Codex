using Bunit;
using Codex.Core;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>
/// What the sheet shows of carried Bulk (docs/DEGREES_IMPORT_DESIGN.md, "Bulk on the sheet"): the line over the inventory with its two limits, and the Encumbered condition the sheet holds by
/// itself, which says where it comes from and has no remove button, while one the GM listed by hand keeps its button. The same chip on the table's initiative row.
/// </summary>
public class CarriedBulkTests : ComponentTestBase
{
    private const int Wait = 10_000;

    private static SystemDefinition System(string culture = "en")
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));
        return culture == "en" ? system : system.Localize(culture);
    }

    public CarriedBulkTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private IRenderedComponent<CarriedSummary> Summary(SheetEvaluation evaluation, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        var system = System(culture);
        return Render<CarriedSummary>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Rules, system.SheetRules!.Inventory!).Add(x => x.Definition, system));
    }

    private static SheetEvaluation Carrying(double weight, long? above = 7, long? most = 12) => new() { CarriedWeight = weight, EncumberedAbove = above, CarryingCapacity = most };

    // ---- The line over the inventory ----

    [Fact]
    public void TheInventoryLine_SaysWhatIsCarried_AndBothLimits()
    {
        var cut = Summary(Carrying(6));

        cut.WaitForAssertion(() => Assert.Equal("Carrying 6 Bulk. Encumbered above 7 Bulk. The most you can carry is 12 Bulk.", cut.Find(Id("inventory-weight")).TextContent.Trim()), TimeSpan.FromSeconds(Wait / 1000));
        Assert.Null(cut.Find(Id("inventory-weight")).GetAttribute("data-encumbered"));
    }

    [Theory]
    [InlineData(7.0, null)]   // at the limit is not over it
    [InlineData(8.0, "true")]
    [InlineData(7.5, "true")]
    public void TheInventoryLine_MarksALoadOverTheLimit_ButNotOneAtIt(double carried, string? marked)
    {
        Assert.Equal(marked, Summary(Carrying(carried)).Find(Id("inventory-weight")).GetAttribute("data-encumbered"));
    }

    [Theory]
    [InlineData(null, 12L, "Carrying 6 Bulk of 12 Bulk")]            // a system with only a maximum: the line it always had
    [InlineData(7L, null, "Carrying 6 Bulk. Encumbered above 7 Bulk.")]
    [InlineData(null, null, "Carrying 6 Bulk")]
    public void TheInventoryLine_SaysOnlyTheLimitsTheSystemNames(long? above, long? most, string expected)
    {
        Assert.Equal(expected, Summary(Carrying(6, above, most)).Find(Id("inventory-weight")).TextContent.Trim());
    }

    [Theory]
    [InlineData("ru", "Ноша: 6 ед. объёма. Перегрузка выше 7 ед. объёма. Предел: 12 ед. объёма.")]
    [InlineData("he", "משא: 6 יח׳ נפח. עומס יתר מעל 7 יח׳ נפח. המשא המרבי הוא 12 יח׳ נפח.")]
    public void TheInventoryLine_IsInTheReadersLanguage_AndTheUnitIsTranslated(string culture, string expected)
    {
        var line = Summary(Carrying(6), culture).Find(Id("inventory-weight")).TextContent.Trim();

        Assert.Equal(expected, line);
        Assert.DoesNotContain("Bulk", line);
    }

    // ---- The conditions list of the sheet page ----

    private static IReadOnlyList<ConditionLine> Lines(SystemDefinition system, bool carried, params string[] listed)
    {
        var sheet = new Dictionary<string, object>();
        if (listed.Length > 0) sheet[SheetModel.ConditionsKey] = listed.Cast<object>().ToList();
        if (carried) sheet[SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" };
        return ConditionLines.Holding(system, sheet);
    }

    private IRenderedComponent<SheetConditionList> List(IReadOnlyList<ConditionLine> lines, bool canSet, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<SheetConditionList>(p => p.Add(x => x.Definition, System(culture)).Add(x => x.Lines, lines).Add(x => x.CanSet, canSet));
    }

    [Fact]
    public void TheDerivedCondition_SaysWhereItComesFrom_AndHasNoRemoveButton_EvenForTheGm()
    {
        var cut = List(Lines(System(), carried: true), canSet: true);

        var chips = cut.FindAll(Id("sheet-condition"));
        Assert.Equal(new[] { "Encumbered", "Clumsy" }, chips.Select(c => c.GetAttribute("data-condition")));
        var encumbered = chips[0];
        Assert.Equal("Encumbered, from what is carried", encumbered.TextContent.Trim());
        Assert.Equal("true", encumbered.QuerySelector("bdi")!.GetAttribute("data-derived"));
        Assert.Empty(encumbered.QuerySelectorAll("button"));
        // What it implies says what brings it, and has no button either.
        Assert.Equal("Clumsy 1, from Encumbered", chips[1].TextContent.Trim());
        Assert.Empty(chips[1].QuerySelectorAll("button"));
        Assert.Empty(cut.FindAll(Id("sheet-condition-remove")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the load is over the limit as well: still one chip, the GM's
    public void AnEncumberedTheGmListedByHand_KeepsItsRemoveButton_AndIsOneChip(bool carried)
    {
        var cut = List(Lines(System(), carried, "Encumbered"), canSet: true);

        var chip = Assert.Single(cut.FindAll(Id("sheet-condition")), c => c.GetAttribute("data-condition") == "Encumbered");
        Assert.Equal("Encumbered", chip.TextContent.Trim());
        Assert.Null(chip.QuerySelector("bdi")!.GetAttribute("data-derived"));
        Assert.Single(chip.QuerySelectorAll("button"));
        Assert.Single(cut.FindAll(Id("sheet-condition-remove"))); // the implied Clumsy has none
    }

    [Fact]
    public void ThePlayerSeesTheDerivedCondition_ReadOnly()
    {
        var cut = List(Lines(System(), carried: true, "Prone"), canSet: false);

        Assert.Equal("Encumbered, from what is carried", cut.FindAll(Id("sheet-condition"))[1].TextContent.Trim());
        Assert.Empty(cut.FindAll("button"));
    }

    [Theory]
    [InlineData("ru", "из-за переносимого груза")]
    [InlineData("he", "בגלל הציוד שנישא")]
    public void TheDerivedChip_IsInTheReadersLanguage(string culture, string said)
    {
        var cut = List(Lines(System(culture), carried: true), canSet: true, culture);

        Assert.Contains(said, cut.FindAll(Id("sheet-condition"))[0].TextContent);
    }

    // ---- The table's initiative row ----

    private IRenderedComponent<InitiativeRow> Row(Dictionary<string, object> sheet, ActorStateSnapshot state, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash")
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet })
            .Add(x => x.State, state)
            .Add(x => x.Definition, System(culture))
            .Add(x => x.IsDm, true));
    }

    private static ActorStateSnapshot Table(params string[] onSheet) =>
        new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>(), SheetConditions: onSheet);

    [Fact]
    public void AtTheTable_TheDerivedCondition_ShowsFromTheCreaturesSheet_WithNoRemoveButton()
    {
        var sheet = new Dictionary<string, object> { [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" } };

        var cut = Row(sheet, Table());

        var derived = Assert.Single(cut.FindAll("[data-derived='true']"));
        Assert.Equal("Encumbered", derived.GetAttribute("data-effect-id"));
        Assert.Equal("Encumbered, from what is carried", derived.GetAttribute("aria-label"));
        // No remove button: the GM can only waive it (the one button there is), see ConditionWaiveComponentTests.
        var buttons = derived.QuerySelectorAll("button");
        Assert.Equal("condition-waive", Assert.Single(buttons).GetAttribute("data-testid"));
        Assert.Equal("Clumsy 1, from Encumbered", cut.Find("[data-effect-id='Clumsy']").GetAttribute("aria-label"));
    }

    [Fact]
    public void AtTheTable_AnEncumberedListedOnTheSheet_IsOneChip_WithItsRemoveButton()
    {
        var sheet = new Dictionary<string, object>
        {
            [SheetModel.ConditionsKey] = new List<object> { "Encumbered" },
            [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" }
        };

        var cut = Row(sheet, Table("Encumbered"));

        var chip = Assert.Single(cut.FindAll("[data-effect-id='Encumbered']"));
        Assert.Null(chip.GetAttribute("data-derived"));
        Assert.Single(chip.QuerySelectorAll("button"));
    }

    [Fact]
    public void OnTheTableCard_TheDerivedCondition_ShowsFromTheCreaturesSheet_WithNoRemoveButton()
    {
        Services.AddSingleton(Localizer.For("en"));
        var sheet = new Dictionary<string, object> { [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" } };

        var cut = Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet })
            .Add(x => x.State, Table())
            .Add(x => x.Definition, System())
            .Add(x => x.Full, true));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[data-derived='true']")), TimeSpan.FromSeconds(10));
        var chip = cut.Find("[data-derived='true']");
        Assert.Equal("Encumbered, from what is carried", chip.GetAttribute("aria-label"));
        Assert.Empty(chip.QuerySelectorAll("button"));
        Assert.Equal("Clumsy 1, from Encumbered", cut.Find("[data-testid='table-card-condition'][data-implied='true']:not([data-derived])").GetAttribute("aria-label"));
    }

    [Fact]
    public void AtTheTable_NothingIsShown_WhenTheSheetCarriesLittle()
    {
        var cut = Row(new Dictionary<string, object>(), Table());

        Assert.Empty(cut.FindAll("[data-effect-id='Encumbered']"));
        Assert.Empty(cut.FindAll("[data-effect-id='Clumsy']"));
    }
}
