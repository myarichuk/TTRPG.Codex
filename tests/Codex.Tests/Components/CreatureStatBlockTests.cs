using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Persistence;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>A creature on the cast carries its own stat block: the numbers it prints win over a character's formulas, and the card is drawn from its sheet.</summary>
public class CreatureStatBlockTests : ComponentTestBase
{
    public CreatureStatBlockTests()
    {
        // The action builder's services; these tests never ask them for anything.
        Services.AddSingleton(Substitute.For<IContentRegistry>());
        Services.AddSingleton(new AiFeatures(null!, Substitute.For<IContentRegistry>(), Substitute.For<ISystemCatalog>()));
        Services.AddSingleton(new CampaignLibrary(Substitute.For<IContentRegistry>(), Substitute.For<IHomebrewRepository>(), Substitute.For<ISystemCatalog>()));
    }

    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static Dictionary<string, object> Dragon() => new()
    {
        [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod,
        ["str"] = 29L, ["dex"] = 10L, ["con"] = 27L, ["int"] = 18L, ["wis"] = 17L, ["cha"] = 25L,
        ["base_str"] = 29L, ["base_dex"] = 10L, ["base_con"] = 27L, ["base_int"] = 18L, ["base_wis"] = 17L, ["base_cha"] = 25L,
        ["strength"] = 29L, ["armorClass"] = 22L, ["hitPoints"] = 444L, ["HP"] = 444L, ["HP_Max"] = 600L, ["proficiencyBonus"] = 7L,
        ["skills"] = "Insight +10, Perception +17, Stealth +7", ["savingThrows"] = "DEX +7, WIS +10",
        ["immunities"] = new List<object> { "lightning" },
        ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Rend", ["description"] = "Claws." } }
    };

    private static SheetEvaluation Evaluate(Dictionary<string, object> sheet, string culture = "en") =>
        new SheetRuleEngine(Srd.Localize(culture), NullEntryResolver.Instance).Recompute(sheet);

    [Theory]
    [InlineData("en")]
    [InlineData("he")]
    [InlineData("ru")]
    public void ACreaturesSheet_UsesThePrintedBonuses_AndTheBareModifierForTheRest(string culture)
    {
        var worked = Evaluate(Dragon(), culture);

        Assert.Equal(7L, Convert.ToInt64(worked.Derived["proficiencyBonus"]));
        Assert.Equal(17, worked.Skills.Single(s => s.Key == "perception").Bonus);
        Assert.Equal(9, worked.Skills.Single(s => s.Key == "athletics").Bonus);
        Assert.Equal(7, worked.SavingThrows.Single(s => s.Key == "dex").Bonus);
        Assert.Equal(9, worked.SavingThrows.Single(s => s.Key == "str").Bonus);
        Assert.Contains(worked.Passives, p => p.Value == 27);
    }

    [Fact]
    public void ACharactersSheet_IsNotACreature_WhateverItCarries()
    {
        var manual = Dragon();
        manual[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        var classed = Dragon();
        classed["class"] = "fighter";

        Assert.Null(CreatureSheets.TypeOf(Srd, manual));
        Assert.Null(CreatureSheets.TypeOf(Srd, classed));
        Assert.Equal(2L, Convert.ToInt64(Evaluate(manual).Derived["proficiencyBonus"]));
        Assert.Equal(3, Evaluate(manual).Skills.Single(s => s.Key == "perception").Bonus);
    }

    [Fact]
    public void ToEntry_ReadsTheSheet_NotTheLibrary()
    {
        var sheet = Dragon();
        sheet["str"] = 30L;
        var entry = CreatureSheets.ToEntry(Srd, CreatureSheets.TypeOf(Srd, sheet)!, "Vyrathis", sheet);

        Assert.Equal("Vyrathis", entry.Name);
        Assert.Equal(30L, entry.Properties["strength"]);
        Assert.Equal(600L, entry.Properties["hitPoints"]);
        Assert.True(MonsterCard.CanShow(entry));
    }

    [Fact]
    public void TheStatBlock_ShowsTheCard_AndAnEditChangesThisCreaturesActions()
    {
        var sheet = Dragon();
        var cut = Render<CreatureStatBlock>(p => p.Add(x => x.Definition, Srd).Add(x => x.Type, CreatureSheets.TypeOf(Srd, sheet)!).Add(x => x.Name, "Vyrathis").Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true));

        Assert.Contains("Rend", cut.Find(Id("monster-card")).TextContent);
        Assert.Contains("lightning", cut.Find(Id("monster-card")).TextContent);

        cut.Find(Id("stat-block-edit")).Click();
        cut.Find("input[value='Rend']").Change("Storm Rend");
        cut.Find(Id("stat-block-edit")).Click();

        Assert.Contains("Storm Rend", cut.Find(Id("monster-card")).TextContent);
        Assert.Contains("Storm Rend", ((Dictionary<string, object>)((List<object>)sheet["actions"])[0])["name"].ToString());
    }

    [Fact]
    public void AnAction_HasAButtonForEachRoll_OnlyWhereARollHasSomewhereToGo()
    {
        var sheet = Dragon();
        sheet["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Acid Breath (Recharge 5–6)", ["description"] = "+7 to hit. *Hit:* 49 (11d8) acid damage." } };
        var entry = CreatureSheets.ToEntry(Srd, CreatureSheets.TypeOf(Srd, sheet)!, "Vyrathis", sheet);

        Assert.Empty(Render<MonsterCard>(p => p.Add(x => x.Entry, entry)).FindAll(Id("ref-rolls")));

        var asked = new List<ActionRoll>();
        var cut = Render<MonsterCard>(p => p.Add(x => x.Entry, entry).Add(x => x.OnRoll, asked.Add));
        foreach (var label in new[] { "Acid Breath: Attack +7", "Acid Breath: 11d8 acid", "Acid Breath: Recharge 5–6" }) cut.Find($"button[aria-label='{label}']").Click();

        Assert.Equal(new int?[] { 7, null, null }, asked.Select(r => r.CheckBonus));
        Assert.Equal(new[] { null, "11d8", "1d6" }, asked.Select(r => r.Expression));
        Assert.Equal("Acid Breath: acid damage", asked[1].Label);
    }

    [Fact]
    public void AFoeOfAGameWithNoDrawnStatBlock_ShowsEveryFieldItFills_ByTheGamesOwnLabels()
    {
        var fitd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "fitd-srd", "system.yaml"));
        // Whole numbers come back from the database as 2.0.
        var sheet = new Dictionary<string, object>
        {
            [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod, ["kind"] = "foe", ["tier"] = 2.0m, ["wants"] = "A quiet shift.",
            ["moves"] = new List<object> { new Dictionary<string, object> { ["name"] = "Blow the whistle", ["description"] = "Tick the alarm clock." } }
        };
        var cut = Render<CreatureStatBlock>(p => p.Add(x => x.Definition, fitd).Add(x => x.Type, CreatureSheets.TypeOf(fitd, sheet)!).Add(x => x.Name, "Constable").Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true));

        var card = cut.Find(Id("facts-card"));
        Assert.Equal(new[] { "Tier", "Wants" }, card.QuerySelectorAll("dt").Select(e => e.TextContent));
        Assert.Equal(new[] { "2", "A quiet shift." }, card.QuerySelectorAll("dd").Select(e => e.TextContent.Trim()));
        Assert.Contains("Blow the whistle", card.TextContent);
        Assert.Contains("Tick the alarm clock.", card.TextContent);

        cut.Find(Id("stat-block-edit")).Click();
        cut.Find("input[value='A quiet shift.']").Change("A bribe.");
        cut.Find(Id("stat-block-edit")).Click();
        Assert.Contains("A bribe.", cut.Find(Id("facts-card")).TextContent);
    }
}
