using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// The weapon-group pick of a fighter (the rows "Fighter Weapon Mastery" and "Weapon Legend") as the sheet's choice picker draws it, in each language the app is written in: the groups are shown by
/// the system's words and stored by the pack's own, one is picked as a radio button, and the Actions panel says where a raised rank came from.
/// </summary>
public class FourDegreesWeaponGroupComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string MasteryKey = "choice__fighter-class__weapon-mastery-group";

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

    private (SheetRuleEngine Engine, Dictionary<string, object> Sheet) Fighter(string culture)
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "fighter-class";
        sheet["level"] = 5L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = new List<object> { "longsword|equipped:1" };
        return (engine, sheet);
    }

    private IRenderedComponent<ChoicePicker> Draw(string culture, PendingChoice choice, Action<IReadOnlyList<string>>? picked = null)
    {
        Services.AddSingleton(Localizer.For(culture));
        var shown = system.Localize(culture);
        return Render<ChoicePicker>(p => p.Add(x => x.Choice, choice).Add(x => x.Names, RollBonusNames.For(registry, system, culture))
            .Add(x => x.Entries, new EntryChoiceContext { DisplayValue = shown.DisplayValue })
            .Add(x => x.OnPicks, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<IReadOnlyList<string>>(this, picks => picked?.Invoke(picks))));
    }

    private PendingChoice Open(string culture)
    {
        var (engine, sheet) = Fighter(culture);
        return engine.Recompute(sheet).PendingChoices.Single(c => c.Key == MasteryKey);
    }

    [Theory]
    [InlineData("en", "sword")]
    [InlineData("ru", "меч")]
    [InlineData("he", "חרב")]
    public void TheGroupsAreRadioButtonsNamedInTheReadersLanguage_AndThePickIsTheStoredWord(string culture, string swordShown)
    {
        IReadOnlyList<string>? picks = null;
        var cut = Draw(culture, Open(culture), p => picks = p);

        Assert.Equal(15, cut.FindAll("input[type=radio]").Count);
        Assert.Contains(swordShown, cut.FindAll("label").Select(l => l.TextContent));
        Assert.All(cut.FindAll("label"), l => Assert.Equal(culture == "en", l.TextContent.All(c => c < 0x590) && l.TextContent.All(c => c is < 'а' or > 'я')));

        cut.Find(Id("choice-pick-sword")).Change(true);
        cut.WaitForAssertion(() => Assert.Equal(new[] { "sword" }, picks), Wait);
    }

    [Theory]
    [InlineData("en", "choose 1 weapon group")]
    [InlineData("ru", "выберите 1: оружейная группа")]
    [InlineData("he", "בחרו 1: קבוצת נשק")]
    public void TheLegendNamesTheFeatureWithItsLevel_AndSaysHowManyToChoose(string culture, string choose)
    {
        // The feature's name is the pack's own (no Russian or Hebrew translation of the Four Degrees rows exists); the sentence around it is the app's.
        var legend = Draw(culture, Open(culture)).Find("legend").TextContent;
        Assert.Contains("Fighter Weapon Mastery", legend);
        Assert.Contains(choose, legend);
    }

    [Fact]
    public void TheActionsPanelSaysWhereARaisedRankCameFrom()
    {
        var (engine, sheet) = Fighter("en");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        var evaluation = engine.Recompute(sheet);
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system).Add(x => x.Value, _ => (int?)null));

        cut.WaitForAssertion(() => Assert.Contains("Master rank (group: sword)", cut.Markup), Wait);
    }
}
