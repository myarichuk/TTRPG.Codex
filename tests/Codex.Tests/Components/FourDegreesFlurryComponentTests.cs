using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>The Flurry edge's tick box on a Strike in the Actions panel, in each language the app is written in: it says "Against your hunted prey", and ticking it puts the smaller penalty in the roll's attack bonus.</summary>
public class FourDegreesFlurryComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string EdgeKey = "choice__ranger-class__hunters-edge";

    private readonly ContentRegistry registry = new();
    private SystemDefinition system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        system = loader.GetDefinition("four-degrees")!;
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type, Packs);
    }

    private SheetEvaluation Evaluate(string culture, string? edge, int level = 1)
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "ranger-class";
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = new List<object> { "dagger|equipped:1", "longsword|equipped:1" };
        if (edge != null) SheetRuleEngine.SetChoice(sheet, EdgeKey, new[] { edge });
        return engine.Recompute(sheet);
    }

    private IRenderedComponent<ActionsPanel> Draw(string culture, SheetEvaluation evaluation, List<ActionRoll> rolled)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, _ => (int?)null)
            .Add(x => x.OnRoll, EventCallback.Factory.Create<ActionRoll>(this, r => rolled.Add(r))));
    }

    [Theory]
    [InlineData("en", "Against your hunted prey")]
    [InlineData("ru", "Против добычи, на которую вы охотитесь")]
    [InlineData("he", "נגד הטרף הנצוד")]
    public void TheFlurryBox_IsAnOrdinaryCheckboxPerStrike_LabelledInTheReadersLanguage(string culture, string label)
    {
        var cut = Draw(culture, Evaluate(culture, "Flurry"), new List<ActionRoll>());

        var boxes = cut.FindAll("input[type=checkbox]");
        Assert.Equal(3, boxes.Count); // the dagger, the dagger thrown and the longsword
        foreach (var box in boxes) Assert.Equal(label, cut.Find($"label[for='{box.Id}']").TextContent.Trim());
    }

    [Theory]
    [InlineData("Precision")]
    [InlineData("Outwit")]
    [InlineData(null)]
    public void WithoutFlurry_ThereIsNoBox(string? edge)
    {
        Assert.Empty(Draw("en", Evaluate("en", edge), new List<ActionRoll>()).FindAll("input[type=checkbox]"));
    }

    [Fact]
    public void TickingTheBox_PutsTheSmallerPenaltyInTheRollsAttackBonus_AndUntickingBringsTheTableBack()
    {
        var evaluation = Evaluate("en", "Flurry");
        var rolled = new List<ActionRoll>();
        var cut = Draw("en", evaluation, rolled);
        var longsword = evaluation.Actions.Single(a => a.Entry.Id == "longsword" && a.Way == null).AttackBonus!.Value;
        var dagger = evaluation.Actions.Single(a => a.Entry.Id == "dagger" && a.Way == null).AttackBonus!.Value;

        cut.Find(Id("attack-number")).Change("2");
        cut.Find(Id("action-use-weapon-longsword")).Click();
        cut.Find(Id("action-use-weapon-dagger")).Click();
        Assert.Equal(new int?[] { longsword - 5, dagger - 4 }, rolled.Select(r => r.CheckBonus));

        cut.Find(Id("attack-variant-box-weapon-longsword-0")).Change(true);
        cut.Find(Id("attack-variant-box-weapon-dagger-0")).Change(true);
        cut.Find(Id("action-use-weapon-longsword")).Click();
        cut.Find(Id("action-use-weapon-dagger")).Click();
        Assert.Equal(new int?[] { longsword - 3, dagger - 2 }, rolled.Skip(2).Select(r => r.CheckBonus));
        // The roll's label says the variant was used, and the attack-number list shows the numbers in use (the first ticked weapon's in the list, the dagger's agile -2 and -4, not the table's -5 and -10).
        Assert.Equal(new[] { "Longsword: attack 2 (against your hunted prey)", "Dagger: attack 2 (against your hunted prey)" }, rolled.Skip(2).Select(r => r.Label));
        Assert.Equal(new[] { "Attack 1 (no penalty)", "Attack 2 (⁦−2⁩)", "Attack 3 or later (⁦−4⁩)", "As a reaction (no penalty)" }, cut.Find(Id("attack-number")).QuerySelectorAll("option").Select(o => o.TextContent));

        cut.Find(Id("attack-number")).Change("3");
        cut.Find(Id("action-use-weapon-longsword")).Click();
        cut.Find(Id("action-use-weapon-dagger")).Click();
        Assert.Equal(new int?[] { longsword - 6, dagger - 4 }, rolled.Skip(4).Select(r => r.CheckBonus));
        Assert.All(rolled.Skip(2), r => Assert.NotNull(r.AttackNumber));

        cut.Find(Id("attack-variant-box-weapon-longsword-0")).Change(false);
        cut.Find(Id("action-use-weapon-longsword")).Click();
        Assert.Equal(longsword - 10, rolled[^1].CheckBonus);
        Assert.Equal("Longsword: attack 3", rolled[^1].Label);
    }

    [Theory]
    [InlineData("ru", "атака 2 (против добычи, на которую вы охотитесь)")]
    [InlineData("he", "התקפה 2 (נגד הטרף הנצוד)")]
    public void TheRollsLabelNamesTheVariantInTheReadersLanguage(string culture, string said)
    {
        var rolled = new List<ActionRoll>();
        var cut = Draw(culture, Evaluate(culture, "Flurry"), rolled);

        cut.Find(Id("attack-number")).Change("2");
        cut.Find(Id("attack-variant-box-weapon-longsword-0")).Change(true);
        cut.Find(Id("action-use-weapon-longsword")).Click();
        Assert.Contains(said, rolled.Single().Label);
    }

    [Fact]
    public void AtSeventeenthLevelWithAMasterWeapon_TheBoxCarriesTheEvenSmallerPenalty()
    {
        var evaluation = Evaluate("en", "Flurry", 17);
        var rolled = new List<ActionRoll>();
        var cut = Draw("en", evaluation, rolled);
        var longsword = evaluation.Actions.Single(a => a.Entry.Id == "longsword" && a.Way == null).AttackBonus!.Value;

        cut.Find(Id("attack-number")).Change("3");
        cut.Find(Id("attack-variant-box-weapon-longsword-0")).Change(true);
        cut.Find(Id("action-use-weapon-longsword")).Click();
        cut.WaitForAssertion(() => Assert.Equal(longsword - 4, rolled.Single().CheckBonus), Wait);
    }
}
