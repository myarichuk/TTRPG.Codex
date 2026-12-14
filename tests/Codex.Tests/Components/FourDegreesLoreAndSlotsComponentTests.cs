using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// The sheet's Lore and slots on the real Four Degrees system: the skills panel's "add a Lore" box and the Lore row it makes, the choices block's box for a Lore the background only describes, and the slot warnings in each
/// language the app is written in.
/// </summary>
public class FourDegreesLoreAndSlotsComponentTests : ComponentTestBase, IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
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

    private (SheetRuleEngine Engine, Dictionary<string, object> Sheet) Sheet(string background, string cls = "fighter-class", long level = 1, string culture = "en")
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = background;
        sheet["class"] = cls;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return (engine, sheet);
    }

    private IRenderedComponent<SkillsPanel> Panel(SheetRuleEngine engine, Dictionary<string, object> sheet, Action? changed = null)
    {
        var evaluation = engine.Recompute(sheet);
        return Render<SkillsPanel>(p => p.Add(x => x.Rules, system.SheetRules!.Skills!).Add(x => x.Evaluation, evaluation).Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true)
            .Add(x => x.Attributes, system.Attributes).Add(x => x.Changed, Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => changed?.Invoke())));
    }

    [Fact]
    public void TheSkillsPanel_ShowsTheBackgroundsLoreAsARow_WithItsBonus_AndARollButton()
    {
        var (engine, sheet) = Sheet("acolyte");
        var evaluation = engine.Recompute(sheet);
        var cut = Render<SkillsPanel>(p => p.Add(x => x.Rules, system.SheetRules!.Skills!).Add(x => x.Evaluation, evaluation).Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true)
            .Add(x => x.Attributes, system.Attributes).Add(x => x.OnRoll, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<RollRequest>(this, _ => { })));

        cut.WaitForAssertion(() => Assert.Contains("Scribing Lore", cut.Find(Id("skills")).TextContent), Wait);
        Assert.Equal("+3", cut.Find(Id("skill-lore:scribing")).TextContent.Trim().Replace("‎", string.Empty));
        Assert.NotNull(cut.Find(Id("roll-skill-lore:scribing")));
    }

    [Fact]
    public void TheAddLoreBox_NamesASubjectAsTrained_AndTheRowFollows()
    {
        var (engine, sheet) = Sheet("acolyte");
        var changed = 0;
        var cut = Panel(engine, sheet, () => changed++);
        Assert.True(cut.Find(Id("add-lore-button")).HasAttribute("disabled")); // nothing typed yet

        cut.Find(Id("add-lore-input")).Input("Desert Lore");
        cut.WaitForAssertion(() => Assert.False(cut.Find(Id("add-lore-button")).HasAttribute("disabled")), Wait);
        cut.Find(Id("add-lore-button")).Click();

        cut.WaitForAssertion(() => Assert.Equal(1, changed), Wait);
        Assert.Equal(new[] { "lore:desert" }, SheetRuleEngine.RawList(sheet, "skillTrained").Where(k => k.StartsWith("lore:", StringComparison.Ordinal)));

        // The page recomputes and the panel gets the new evaluation: the subject is a row, with the usual bonus, and its rank can be picked.
        var again = Panel(engine, sheet);
        Assert.Contains("Desert Lore", again.Find(Id("skills")).TextContent);
        Assert.Equal("+3", again.Find(Id("skill-lore:desert")).TextContent.Trim().Replace("‎", string.Empty));
        Assert.Equal("1", again.Find(Id("skill-rank-lore:desert")).GetAttribute("value"));

        // Picking None on the row takes the subject off the sheet.
        again.Find(Id("skill-rank-lore:desert")).Change("0");
        Assert.DoesNotContain(SheetRuleEngine.RawList(sheet, "skillTrained"), k => k.StartsWith("lore:desert", StringComparison.Ordinal));
        Assert.DoesNotContain(engine.Recompute(sheet).Skills, s => s.Key == "lore:desert");
    }

    [Fact]
    public void AddingASubjectAlreadyHeld_ChangesNothing_AndSaysSo()
    {
        var (engine, sheet) = Sheet("acolyte"); // holds Scribing Lore from its background
        var changed = 0;
        var cut = Panel(engine, sheet, () => changed++);

        cut.Find(Id("add-lore-input")).Input("lore: Scribing Lore");
        cut.WaitForAssertion(() => Assert.False(cut.Find(Id("add-lore-button")).HasAttribute("disabled")), Wait);
        cut.Find(Id("add-lore-button")).Click();

        cut.WaitForAssertion(() => Assert.Contains("Scribing Lore", cut.Find(Id("add-open-notice")).TextContent), Wait);
        Assert.Equal(0, changed);
        Assert.Equal("polite", cut.Find(Id("add-open-notice")).GetAttribute("aria-live"));
        Assert.Empty(SheetRuleEngine.RawList(sheet, "skillTrained").Where(k => k.StartsWith("lore:", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheAddButton_IsOffForAnEmptySubject_AndForOnlyTheFamilysWord()
    {
        var (engine, sheet) = Sheet("acolyte");
        var cut = Panel(engine, sheet);

        cut.Find(Id("add-lore-input")).Input("Lore");

        Assert.True(cut.Find(Id("add-lore-button")).HasAttribute("disabled"));
    }

    [Fact]
    public void TheChoicesBlock_AsksForTheLoreSubjectTheBackgroundDescribes_AndWritesItsKey()
    {
        var (engine, sheet) = Sheet("hermit");
        var evaluation = engine.Recompute(sheet);
        ChoiceEdit? edit = null;
        var cut = Render<ChoicesBlock>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.CanEdit, true).Add(x => x.Describe, v => v.Message)
            .Add(x => x.OnEdit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<ChoiceEdit>(this, e => edit = e)));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("choice-subject-input"))), Wait);
        Assert.True(cut.Find(Id("choice-subject-add")).HasAttribute("disabled"));
        cut.Find(Id("choice-subject-input")).Input("Cave");
        cut.WaitForAssertion(() => Assert.False(cut.Find(Id("choice-subject-add")).HasAttribute("disabled")), Wait);
        cut.Find(Id("choice-subject-add")).Click();

        cut.WaitForAssertion(() => Assert.NotNull(edit), Wait);
        Assert.Equal(new[] { "lore:cave" }, edit!.Picks);
        Assert.EndsWith("__" + SheetRuleEngine.BackgroundLoreChoiceId, edit.Key, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "Skill feats")]
    [InlineData("ru", "Черты навыков")]
    [InlineData("he", "כשרונות מיומנות")]
    public void ASlotWarning_IsWorded_InTheReadersLanguage_WithTheSlotsTranslatedName(string culture, string slotName)
    {
        var (engine, sheet) = Sheet("acolyte", "fighter-class", 1, culture);
        sheet["skillFeats"] = new List<object> { "additional-lore", "assurance" }; // none are earned at 1st level

        var warning = engine.Recompute(sheet).Warnings.Single(w => w.Key == SheetRuleEngine.SlotOverKey && Equals(w.Args![0], slotName));
        var args = warning.Args!.ToArray();
        var said = Localizer.For(culture)[warning.Key!, args];

        Assert.Contains(slotName, said);
        Assert.DoesNotContain("{0}", said);
        Assert.DoesNotContain(SheetRuleEngine.SlotOverKey, said);
        if (culture != "en") Assert.NotEqual(Localizer.For("en")[warning.Key!, args], said);
    }

    [Theory]
    [InlineData("en", "taken 6 times; at most 5")]
    [InlineData("ru", "взята 6 раз")]
    [InlineData("he", "יש 6 עותקים")]
    public void ACopyPastTheCap_IsShownInTheProblemList_InTheReadersLanguage(string culture, string expected)
    {
        var (engine, sheet) = Sheet("acolyte", "rogue-class", 8, culture);
        sheet["feats"] = Enumerable.Repeat("skill-mastery", 6).Cast<object>().ToList();
        // The sheet page gives the evaluation's warnings (not its violations) to the "worth a look" panel, which is this component.
        var warnings = engine.Recompute(sheet).Warnings;
        Assert.Contains(warnings, w => w.Key == SheetRuleEngine.RepeatCapKey);
        var localizer = Localizer.For(culture);

        var cut = Render<RuleWarningsPanel>(p => p.Add(x => x.Warnings, warnings).Add(x => x.Describe, w => localizer[w.Key!, w.Args!.Select(a => a is ContentEntry e ? e.Name : a).ToArray()]));

        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Find("[data-testid='rule-warnings']").TextContent), Wait);
        Assert.Contains("Skill Mastery", cut.Markup);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("he")]
    public void TheNewWarnings_AndBoxes_AreWorded_InEachLanguage(string culture)
    {
        var localizer = Localizer.For(culture);
        var entry = new ContentEntry { Id = "x", Name = "Test feat" };
        var keys = new (string Key, object?[] Args)[]
        {
            (SheetRuleEngine.SlotOverKey, new object?[] { "Class feats", 2, 1, 3 }),
            (SheetRuleEngine.FeatLevelKey, new object?[] { entry, 4, 3 }),
            (SheetRuleEngine.FeatPrerequisiteKey, new object?[] { entry, "trained", "Athletics" }),
            (SheetRuleEngine.SkillRankLevelKey, new object?[] { "Athletics", "master", 7 }),
            (SheetRuleEngine.BackgroundFeatPendingKey, new object?[] { entry }),
            (SheetRuleEngine.FeatPrerequisiteAnyKey, new object?[] { entry, "trained", "Athletics, Arcana" }),
            (SheetRuleEngine.SkillTrainedBeyondKey, new object?[] { "Skills", 5, 4, entry }),
            (SheetRuleEngine.FeatTwiceKey, new object?[] { entry, "Skill feats, General feats" }),
            (SheetRuleEngine.RepeatCapKey, new object?[] { entry, 6, 5 }),
            (SheetRuleEngine.RepeatLevelKey, new object?[] { entry, 2, 14 }),
            (SheetRuleEngine.ArchetypeNeedsDedicationKey, new object?[] { entry, entry }),
            (SheetRuleEngine.ArchetypeOwnClassKey, new object?[] { entry, entry }),
            (SheetRuleEngine.ArchetypeFinishKey, new object?[] { entry, 1 }),
            (SheetRuleEngine.ArchetypeFinishKey, new object?[] { entry, 2 }),
            ("Actor.Progress.SlotUse", new object?[] { 1, 2 }),
            ("Actor.Skills.AddOpenHeld", new object?[] { "Desert Lore" }),
            ("Actor.Skills.AddOpen", new object?[] { "Lore" }),
            ("Actor.Skills.AddOpenButton", Array.Empty<object?>()),
            ("Actor.Skills.AddOpenHint", new object?[] { "Lore" }),
            ("Actor.Choice.SubjectLabel", new object?[] { "Lore" }),
            ("Actor.Choice.SubjectAdd", Array.Empty<object?>()),
            ("Actor.Choice.SubjectHint", new object?[] { "Lore" })
        };

        foreach (var (key, args) in keys)
        {
            var said = localizer[key, args];
            Assert.DoesNotContain(key, said);
            Assert.DoesNotContain("{", said);
            if (culture != "en") Assert.NotEqual(Localizer.For("en")[key, args], said);
        }
    }

    [Fact]
    public void TheHebrewWording_GluesNoPrefixLetterToAPlaceholder()
    {
        // A one-letter prefix (ב, מ, ל, ה, ו, ש) on a placeholder reads wrong whatever it holds: the new strings keep their placeholders as words of their own.
        var resx = System.Xml.Linq.XDocument.Load(Path.Combine(TestPaths.RepoRoot, "src", "Codex.Localization", "Resources", "Strings.Actor.he.resx"));
        var ours = new[] { "Actor.Rule.SlotOver", "Actor.Rule.FeatLevel", "Actor.Rule.FeatPrerequisite", "Actor.Rule.SkillRankLevel", "Actor.Rule.BackgroundFeatPending", "Actor.Skills.AddOpen",
            "Actor.Skills.AddOpenButton", "Actor.Skills.AddOpenHint", "Actor.Choice.SubjectLabel", "Actor.Choice.SubjectAdd", "Actor.Choice.SubjectHint",
            "Actor.Rule.FeatPrerequisiteAny", "Actor.Rule.SkillTrainedBeyond", "Actor.Rule.FeatTwice", "Actor.Progress.SlotUse", "Actor.Skills.AddOpenHeld",
            "Actor.Rule.RepeatCap", "Actor.Rule.RepeatLevel", "Actor.Rule.ArchetypeNeedsDedication", "Actor.Rule.ArchetypeOwnClass", "Actor.Rule.ArchetypeFinish" };
        foreach (var name in ours)
        {
            var value = resx.Descendants("data").Single(d => (string?)d.Attribute("name") == name).Element("value")!.Value;
            Assert.DoesNotMatch(@"[א-ת]\{\d\}", value);
        }
    }
}
