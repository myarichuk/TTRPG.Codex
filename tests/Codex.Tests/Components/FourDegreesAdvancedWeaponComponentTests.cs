using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// The weapon-group pick of the feat "Advanced Weapon Training" as the sheet's choice picker draws it, and the Actions panel saying that a weapon counts as another category (the feat, or an ancestry's
/// weapon familiarity feat), in each language the app is written in.
/// </summary>
public class FourDegreesAdvancedWeaponComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string TrainingKey = "choice__advanced-weapon-training__advanced-weapon-group";

    private readonly ContentRegistry registry = new();
    private SystemDefinition system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(registry));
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

    private (SheetRuleEngine Engine, Dictionary<string, object> Sheet) Fighter(string culture, string weapon, string? ancestryFeat = null)
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "fighter-class";
        sheet["level"] = 6L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = new List<object> { $"{weapon}|equipped:1" };
        sheet["classFeats"] = new List<object> { "advanced-weapon-training" };
        if (ancestryFeat != null) sheet["ancestryFeats"] = new List<object> { ancestryFeat };
        return (engine, sheet);
    }

    private IRenderedComponent<ChoicePicker> Draw(string culture, PendingChoice choice)
    {
        Services.AddSingleton(Localizer.For(culture));
        var shown = system.Localize(culture);
        return Render<ChoicePicker>(p => p.Add(x => x.Choice, choice).Add(x => x.Names, RollBonusNames.For(registry, system, culture))
            .Add(x => x.Entries, new EntryChoiceContext { DisplayValue = shown.DisplayValue }));
    }

    [Theory]
    [InlineData("en", "sword", "choose 1 weapon group")]
    [InlineData("ru", "меч", "выберите 1: оружейная группа")]
    [InlineData("he", "חרב", "בחרו 1: קבוצת נשק")]
    public void TheFeatAsksForAGroup_AsRadioButtonsNamedInTheReadersLanguage(string culture, string swordShown, string choose)
    {
        var (engine, sheet) = Fighter(culture, "sawtooth-saber");
        var choice = engine.Recompute(sheet).PendingChoices.Single(c => c.Key == TrainingKey);
        var cut = Draw(culture, choice);

        Assert.Equal(15, cut.FindAll("input[type=radio]").Count);
        Assert.Contains(swordShown, cut.FindAll("label").Select(l => l.TextContent));
        var legend = cut.Find("legend").TextContent;
        Assert.Contains("Advanced Weapon Training", legend); // the pack's own name for the feat
        Assert.Contains(choose, legend);
    }

    [Theory]
    [InlineData("en", "Expert rank (as martial weapons: Advanced Weapon Training)")]
    [InlineData("ru", "(как воинское оружие: Advanced Weapon Training)")]
    [InlineData("he", "(בתור נשק צבאי: Advanced Weapon Training)")]
    public void TheActionsPanelSaysTheWeaponCountsAsMartial(string culture, string expected)
    {
        var (engine, sheet) = Fighter(culture, "sawtooth-saber");
        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        var evaluation = engine.Recompute(sheet);
        Services.AddSingleton(Localizer.For(culture));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, _ => (int?)null));

        cut.WaitForAssertion(() => Assert.True(cut.Markup.Contains(expected, StringComparison.Ordinal), System.Text.RegularExpressions.Regex.Replace(cut.Markup, "<[^>]+>", " ")), Wait);
    }

    [Theory]
    [InlineData("en", "Master rank (group: Sword; as martial weapons: Advanced Weapon Training)")]
    [InlineData("ru", "(группа: меч; как воинское оружие: Advanced Weapon Training)")]
    [InlineData("he", "(קבוצה: חרב; בתור נשק צבאי: Advanced Weapon Training)")]
    public void WhenTheGroupsRaiseWins_TheLineNamesTheGroupAndTheFeatThatMadeTheWeaponMartial(string culture, string expected)
    {
        var (engine, sheet) = Fighter(culture, "sawtooth-saber");
        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        SheetRuleEngine.SetChoice(sheet, "choice__fighter-class__weapon-mastery-group", new[] { "sword" });
        var evaluation = engine.Recompute(sheet);
        Services.AddSingleton(Localizer.For(culture));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, _ => (int?)null));

        cut.WaitForAssertion(() => Assert.True(cut.Markup.Contains(expected, StringComparison.Ordinal), System.Text.RegularExpressions.Regex.Replace(cut.Markup, "<[^>]+>", " ")), Wait);
    }

    [Fact]
    public void TheActionsPanelNamesTheFamiliarityFeat()
    {
        // A dwarf with the feat and a dwarven waraxe, an advanced weapon: it counts as martial.
        var (engine, sheet) = Fighter("en", "dwarven-waraxe", "dwarven-weapon-familiarity");
        sheet["classFeats"] = new List<object>();
        var evaluation = engine.Recompute(sheet);
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system).Add(x => x.Value, _ => (int?)null));

        cut.WaitForAssertion(() => Assert.Contains("Expert rank (as martial weapons: Dwarven Weapon Familiarity)", cut.Markup), Wait);
    }
}
