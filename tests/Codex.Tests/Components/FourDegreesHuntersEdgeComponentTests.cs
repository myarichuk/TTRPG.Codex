using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>The ranger's hunter's edge as the sheet draws it, in each language the app is written in: the pick as radio buttons named in the reader's language, and the Precision edge's tick box for the Strike's
/// damage roll in the "bonuses for the next roll" tray.</summary>
public class FourDegreesHuntersEdgeComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string EdgeKey = "choice__ranger-class__hunters-edge";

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

    private (SheetRuleEngine Engine, Dictionary<string, object> Sheet) Ranger(string culture, string? edge, int level = 1)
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
        sheet["inventory"] = new List<object> { "longsword|equipped:1" };
        if (edge != null) SheetRuleEngine.SetChoice(sheet, EdgeKey, new[] { edge });
        return (engine, sheet);
    }

    private IRenderedComponent<ChoicePicker> DrawPicker(string culture, PendingChoice choice)
    {
        Services.AddSingleton(Localizer.For(culture));
        var shown = system.Localize(culture);
        return Render<ChoicePicker>(p => p.Add(x => x.Choice, choice).Add(x => x.Names, RollBonusNames.For(registry, system, culture))
            .Add(x => x.Entries, new EntryChoiceContext { DisplayValue = shown.DisplayValue }));
    }

    [Theory]
    [InlineData("en", new[] { "Flurry", "Outwit", "Precision" }, "choose 1 hunter's edge")]
    [InlineData("ru", new[] { "Шквал", "Смекалка", "Точность" }, "выберите 1: преимущество охотника")]
    [InlineData("he", new[] { "מטח", "תחכום", "דיוק" }, "בחרו 1: יתרון הצייד")]
    public void TheEdgeIsAskedForAsThreeRadioButtons_NamedInTheReadersLanguage(string culture, string[] names, string choose)
    {
        var (engine, sheet) = Ranger(culture, null);
        var choice = engine.Recompute(sheet).PendingChoices.Single(c => c.Key == EdgeKey);
        var cut = DrawPicker(culture, choice);

        var radios = cut.FindAll("input[type=radio]");
        Assert.Equal(3, radios.Count);
        Assert.Equal(new[] { "choice-pick-Flurry", "choice-pick-Outwit", "choice-pick-Precision" }, radios.Select(r => r.GetAttribute("data-testid")));
        Assert.Equal(names, cut.FindAll("label").Select(l => l.TextContent.Trim()));
        var legend = cut.Find("legend").TextContent;
        // The row's name is the pack's own, capitalised in Russian by an exact entry of its own (the lower-case word names the pick, and must not lower the row's name).
        Assert.StartsWith(culture == "en" ? "Hunter's Edge" : culture == "ru" ? "Преимущество охотника" : "יתרון הצייד", legend);
        Assert.Contains(choose, legend);
    }

    [Fact]
    public void ChoosingAnEdge_RaisesThePickWithTheStoredWord()
    {
        var (engine, sheet) = Ranger("en", null);
        var choice = engine.Recompute(sheet).PendingChoices.Single(c => c.Key == EdgeKey);
        IReadOnlyList<string>? picked = null;
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<ChoicePicker>(p => p.Add(x => x.Choice, choice).Add(x => x.Entries, new EntryChoiceContext { DisplayValue = system.DisplayValue })
            .Add(x => x.OnPicks, (IReadOnlyList<string> picks) => picked = picks));

        cut.Find("[data-testid='choice-pick-Precision']").Change(true);
        cut.WaitForAssertion(() => Assert.Equal(new[] { "Precision" }, picked), Wait);
    }

    [Fact]
    public void AMadeEdge_ShowsItsRadioButtonTicked()
    {
        var (engine, sheet) = Ranger("en", "Outwit");
        var choice = engine.Recompute(sheet).MadeChoices.Single(c => c.Key == EdgeKey);
        var cut = DrawPicker("en", choice);

        Assert.True(cut.Find("[data-testid='choice-pick-Outwit']").HasAttribute("checked"));
        Assert.False(cut.Find("[data-testid='choice-pick-Precision']").HasAttribute("checked"));
    }

    private IRenderedComponent<RollBonusPanel> DrawTray(string culture, string? edge, int level)
    {
        var (engine, sheet) = Ranger(culture, edge, level);
        Services.AddSingleton(Localizer.For(culture));
        return Render<RollBonusPanel>(p => p.Add(x => x.Offers, engine.AllOptIns(sheet)).Add(x => x.Tray, new RollBonusTray()).Add(x => x.Definition, system.Localize(culture))
            .Add(x => x.Names, RollBonusNames.For(registry, system, culture)).Add(x => x.EntryName, id => id == "longsword" ? "Longsword" : id));
    }

    [Theory]
    [InlineData("en", "First hit on your hunted prey this round", "on damage with Longsword")]
    [InlineData("ru", "Первое попадание по вашей добыче в этом раунде", "к урону: Longsword")]
    [InlineData("he", "הפגיעה הראשונה בטרף הנצוד בסבב הזה", "בנזק עם Longsword")]
    public void ThePrecisionBox_IsAnOrdinaryCheckboxOnTheStrikesDamage_LabelledInTheReadersLanguage(string culture, string label, string applies)
    {
        var cut = DrawTray(culture, "Precision", 11);

        var box = Assert.Single(cut.FindAll("input[type=checkbox]"));
        var text = cut.Find($"label[for='{box.Id}']").TextContent;
        Assert.Contains(label, text);
        Assert.Contains("+2d8", text);
        Assert.Contains(applies, text.Replace(' ', ' '));
    }

    [Theory]
    [InlineData("en", "Third hit on your hunted prey this round")]
    [InlineData("ru", "Третье попадание по вашей добыче в этом раунде")]
    [InlineData("he", "הפגיעה השלישית בטרף הנצוד בסבב הזה")]
    public void AtNineteenthLevel_TheTrayHoldsAllThreeBoxes(string culture, string third)
    {
        var cut = DrawTray(culture, "Precision", 19);

        Assert.Equal(3, cut.FindAll("input[type=checkbox]").Count);
        Assert.Contains(third, cut.Markup);
    }

    [Theory]
    [InlineData("Flurry")]
    [InlineData("Outwit")]
    [InlineData(null)]
    public void WithoutPrecision_TheTrayHasNoBox(string? edge)
    {
        Assert.Empty(DrawTray("en", edge, 11).FindAll("input[type=checkbox]"));
    }
}
