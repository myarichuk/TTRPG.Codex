using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>A rogue's sneak attack die as the sheet's "bonuses for the next roll" tray shows it, in each language the app is written in: a tick box for the dagger's damage roll,
/// its label said in the reader's language, and ticking it puts it in the owner's tray.</summary>
public class FourDegreesSneakAttackComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string DiceId = "dice:strike:dagger#0";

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

    private IReadOnlyList<RollOptIn> RogueOffers()
    {
        var engine = new SheetRuleEngine(system, new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "rogue-class";
        sheet["level"] = 5L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = new List<object> { "dagger|equipped:1", "longsword|equipped:1" };
        return engine.AllOptIns(sheet);
    }

    private IRenderedComponent<RollBonusPanel> Draw(string culture, RollBonusTray tray)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<RollBonusPanel>(p => p.Add(x => x.Offers, RogueOffers()).Add(x => x.Tray, tray).Add(x => x.Definition, system.Localize(culture))
            .Add(x => x.Names, RollBonusNames.For(registry, system, culture)).Add(x => x.EntryName, id => id == "dagger" ? "Dagger" : id));
    }

    [Theory]
    [InlineData("en", "Target is off-guard", "on damage with Dagger")]
    [InlineData("ru", "Цель застигнута врасплох", "к урону: Dagger")]
    [InlineData("he", "היעד לא ערני", "בנזק עם Dagger")]
    public void TheDaggersBox_IsAnOrdinaryCheckbox_LabelledInTheReadersLanguage(string culture, string label, string applies)
    {
        var cut = Draw(culture, new RollBonusTray());

        // One box: the longsword is not agile or finesse, and no other roll of a rogue has a tick box here.
        var box = Assert.Single(cut.FindAll("input[type=checkbox]"));
        var text = cut.Find($"label[for='{box.Id}']").TextContent;
        Assert.Contains(label, text);
        Assert.Contains("+2d6", text);
        Assert.Contains(applies, text.Replace(' ', ' '));
        Assert.Equal(DiceId, Assert.Single(RogueOffers()).Id);
    }

    [Fact]
    public void TickingTheBox_PutsItsIdInTheTray()
    {
        var tray = new RollBonusTray();
        var cut = Draw("en", tray);

        cut.Find(Id("roll-bonus-dice-strike-dagger-0")).Change(true);
        cut.WaitForAssertion(() => Assert.True(tray.IsTicked(DiceId)), Wait);
    }
}
