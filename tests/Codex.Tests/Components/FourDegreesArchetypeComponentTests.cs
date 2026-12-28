using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// Archetype dedications on the sheet's real components, over the Four Degrees pack: the class feats picker offers a dedication (and not the character's own class's), and the archetype problems show in the sheet's
/// "worth a look" panel in each language.
/// </summary>
public class FourDegreesArchetypeComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly ContentRegistry registry = new();
    private SystemDefinition system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        system = loader.GetDefinition("four-degrees")!;
        Services.AddSingleton<IContentRegistry>(registry);
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type, Packs);
    }

    private (SheetRuleEngine Engine, Dictionary<string, object> Sheet) Sheet(string cls, long level, string culture = "en")
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return (engine, sheet);
    }

    private IRenderedComponent<EntryListPicker> ClassFeatsPicker(SheetRuleEngine engine, Dictionary<string, object> sheet)
    {
        var evaluation = engine.Recompute(sheet);
        var rule = system.SheetRules!.Lists.First(l => l.Key == "classFeats");
        return Render<EntryListPicker>(p => p.Add(x => x.Rule, rule).Add(x => x.Picks, evaluation.ListPicks["classFeats"]).Add(x => x.Options, evaluation.ListOptions["classFeats"])
            .Add(x => x.Slot, evaluation.Slots.First(s => s.List == "classFeats")).Add(x => x.Type, system.FindType("feat")));
    }

    private static string Offered(IRenderedComponent<EntryListPicker> cut, string name)
    {
        cut.Find(Id("list-classFeats-search")).Input(name);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("list-classFeats-options"))), Wait);
        return cut.Find(Id("list-classFeats-options")).TextContent;
    }

    [Fact]
    public void TheClassFeatPicker_OffersAnotherClassesDedication_ToAWizard_AndNotTheWizardsOwn()
    {
        var (engine, sheet) = Sheet("wizard-class", 2);
        var cut = ClassFeatsPicker(engine, sheet);

        cut.WaitForAssertion(() => Assert.Contains("Fighter Dedication", Offered(cut, "Fighter Dedication")), Wait);
        Assert.DoesNotContain("Wizard Dedication", Offered(cut, "Wizard Dedication"));
        Assert.DoesNotContain("Basic Maneuver", Offered(cut, "Basic Maneuver")); // its dedication is not held yet
    }

    [Fact]
    public void TheClassFeatPicker_OffersTheArchetypesFeats_OnceItsDedicationIsHeld_AndShowsTheSlotUsed()
    {
        var (engine, sheet) = Sheet("wizard-class", 4);
        sheet["classFeats"] = new List<object> { "fighter-dedication" };
        var cut = ClassFeatsPicker(engine, sheet);

        cut.WaitForAssertion(() => Assert.Contains("Basic Maneuver", Offered(cut, "Basic Maneuver")), Wait);
        Assert.Contains("1", cut.Find(Id("list-classFeats-slots")).TextContent);
        Assert.Contains("Fighter Dedication", cut.Find(Id("list-classFeats-pick")).TextContent);
    }

    [Theory]
    [InlineData("en", "Basic Maneuver needs Fighter Dedication.", "not for your own class (Wizard)", "(2 more feats of its archetype) before another dedication")]
    [InlineData("ru", "нужна черта «Fighter Dedication»", "не для вашего класса", "возьмите ещё 2 черты этого архетипа")]
    [InlineData("he", "נדרש כישרון ההקדשה", "לא מיועד למקצוע שלכם", "חסרים עוד 2 כישרונות")]
    public void TheArchetypeProblems_ShowInTheWorthALookPanel_InTheReadersLanguage(string culture, string needs, string ownClass, string finish)
    {
        var (engine, sheet) = Sheet("wizard-class", 12, culture);
        // A fighter feat with no dedication, the wizard's own dedication, and two dedications with nothing taken after them.
        sheet["classFeats"] = new List<object> { "basic-maneuver", "wizard-dedication", "rogue-dedication", "cleric-dedication" };
        // The skills the wizard's and the cleric's dedications train a second time, and the cantrips the two ask for, have warnings of their own.
        var warnings = engine.Recompute(sheet).Warnings.Where(w => w.Key != SheetRuleEngine.SkillTrainedTwiceKey && w.Key != SheetRuleEngine.ChoicePendingKey).ToList();
        var localizer = Localizer.For(culture);

        var cut = Render<RuleWarningsPanel>(p => p.Add(x => x.Warnings, warnings).Add(x => x.Describe, w => localizer[w.Key!, w.Args!.Select(a => a is ContentEntry e ? e.Name : a).ToArray()]));

        cut.WaitForAssertion(() => Assert.Contains(needs, cut.Find(Id("rule-warnings")).TextContent), Wait);
        var text = cut.Find(Id("rule-warnings")).TextContent;
        Assert.Contains(ownClass, text);
        Assert.Contains(finish, text);
        Assert.DoesNotContain("{", text);
        Assert.DoesNotContain("Actor.Rule.Archetype", text);
        // One line each: the missing dedication, the wizard's own, and the three dedications none of which is finished.
        Assert.Equal(5, warnings.Count);
        Assert.Equal(5, cut.FindAll("li").Count);
    }
}
