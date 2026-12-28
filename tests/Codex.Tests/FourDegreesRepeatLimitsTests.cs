using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The caps on the repeatable feats, over the real pack: the four feats whose text names a cap ("up to five times", "up to three times", a second and third time by level) and the 29 that name none.
/// </summary>
public class FourDegreesRepeatLimitsTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private SystemDefinition _system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine(SystemDefinition? system = null) => new(system ?? _system, new PackResolver(_registry));

    private Dictionary<string, object> Character(string background, string cls, long level, string? subclass = null)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = background;
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return sheet;
    }

    private static void Put(Dictionary<string, object> sheet, string key, string id, int copies)
    {
        sheet[key] = Enumerable.Repeat(id, copies).Cast<object>().ToList();

        // Skill Mastery is an archetype feat of the rogue archetype: the picker offers it only to a character that holds Rogue Dedication (which a rogue cannot take), so the sheets that take it are not a rogue's, and
        // hold the dedication in the plain Feats list.
        if (id != "skill-mastery") return;
        var feats = sheet.TryGetValue("feats", out var held) && held is List<object> list ? list : new List<object>();
        if (!feats.Contains("rogue-dedication")) feats.Insert(0, "rogue-dedication");
        sheet["feats"] = feats;
    }

    private static RuleViolation? Warning(SheetEvaluation evaluation, string key, string? feat = null) =>
        evaluation.Warnings.FirstOrDefault(w => w.Key == key && (feat == null || ((ContentEntry)w.Args![0]!).Id == feat));

    private static bool Offers(SheetEvaluation evaluation, string list, string feat) => evaluation.ListOptions[list].Any(e => e.Id == feat);

    private (bool Capped, bool Warned) Check(string feat, string cls, int level, int copies, string key = "feats")
    {
        var sheet = Character("acolyte", cls, level);
        Put(sheet, key, feat, copies);
        var evaluation = Engine().Recompute(sheet);
        return (!Offers(evaluation, key, feat), Warning(evaluation, SheetRuleEngine.RepeatCapKey, feat) != null || Warning(evaluation, SheetRuleEngine.RepeatLevelKey, feat) != null);
    }

    [Fact]
    public void ExactlyTheFourFeatsThatNameACap_GetOne_FromTheirText_AndTheOther29DoNot()
    {
        var rule = _system.SheetRules!.Lists.First(l => l.Key == "feats").RepeatableWhen!;
        var limits = _registry.GetEntries(SystemId, "feat", Packs).Select(f => (f.Id, Limit: SheetRuleEngine.RepeatLimitOf(rule, f))).Where(x => x.Limit != null).ToDictionary(x => x.Id, x => x.Limit!);

        Assert.Equal(new[] { "major-lesson", "skill-mastery", "specialized-companion", "specialized-companion-ranger" }, limits.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(5, limits["skill-mastery"].Max);
        Assert.Empty(limits["skill-mastery"].Gates);
        Assert.Equal(3, limits["specialized-companion"].Max);
        Assert.Equal(3, limits["specialized-companion-ranger"].Max);
        Assert.Equal(3, limits["major-lesson"].Max);
        Assert.Equal(new[] { (2, 14), (3, 18) }, limits["major-lesson"].Gates.OrderBy(g => g.Copy).Select(g => (g.Copy, g.Level)));
        // 33 repeatable, 29 with no cap.
        var repeatable = _registry.GetEntries(SystemId, "feat", Packs).Count(f => new System.Text.RegularExpressions.Regex(rule.Matches, System.Text.RegularExpressions.RegexOptions.IgnoreCase).IsMatch(f.Properties.GetValueOrDefault("special")?.ToString() ?? ""));
        Assert.Equal(33, repeatable);
    }

    [Fact]
    public void AllFiveFeatLists_ShareOneDefinition_OfTheCaps()
    {
        var lists = _system.SheetRules!.Lists.Where(l => l.TargetEntityType == "feat").ToList();
        Assert.Equal(5, lists.Count);
        Assert.All(lists, l => Assert.Equal(2, l.RepeatableWhen!.Limits.Count));
        Assert.Equal(lists[0].RepeatableWhen!.Numbers.OrderBy(n => n.Key), lists[4].RepeatableWhen!.Numbers.OrderBy(n => n.Key));
    }

    [Fact]
    public void SkillMastery_FiveCopiesAreFine_TheSixthIsNotOffered_AndASixCopySheetWarns()
    {
        var five = Check("skill-mastery", "wizard-class", 8, 5);
        Assert.True(five.Capped); // all five taken: no sixth offered
        Assert.False(five.Warned);

        var four = Check("skill-mastery", "wizard-class", 8, 4);
        Assert.False(four.Capped); // the fifth is still offered
        Assert.False(four.Warned);

        var sheet = Character("acolyte", "wizard-class", 8);
        Put(sheet, "feats", "skill-mastery", 6);
        var warning = Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatCapKey, "skill-mastery")!;
        Assert.Equal(6, warning.Args![1]);
        Assert.Equal(5, warning.Args![2]);
        Assert.Equal(5, Assert.IsType<RuleViolation>(warning).Args![2]);
    }

    [Fact]
    public void ACopyInTheNarrowerListsCountsToo()
    {
        // Three in the feats and two in the skill feats are five, whichever list each was picked in.
        var sheet = Character("acolyte", "wizard-class", 8);
        Put(sheet, "feats", "skill-mastery", 3);
        Put(sheet, "classFeats", "skill-mastery", 2);
        var five = Engine().Recompute(sheet);
        Assert.Null(Warning(five, SheetRuleEngine.RepeatCapKey));
        Assert.False(Offers(five, "feats", "skill-mastery"));
        Assert.False(Offers(five, "classFeats", "skill-mastery"));

        Put(sheet, "classFeats", "skill-mastery", 3);
        Assert.NotNull(Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatCapKey, "skill-mastery"));
    }

    [Fact]
    public void SpecializedCompanion_ThreeAreFine_TheFourthWarns()
    {
        Assert.False(Check("specialized-companion", "druid-class", 14, 3).Warned);
        Assert.True(Check("specialized-companion", "druid-class", 14, 3).Capped);
        Assert.True(Check("specialized-companion", "druid-class", 14, 4).Warned);
        Assert.False(Check("specialized-companion", "druid-class", 14, 2).Capped);
        Assert.False(Check("specialized-companion-ranger", "ranger-class", 14, 3).Warned);
        Assert.True(Check("specialized-companion-ranger", "ranger-class", 14, 4).Warned);
    }

    [Fact]
    public void MajorLesson_TheSecondCopyNeedsLevel14_TheThirdLevel18_AndThereIsNoFourth()
    {
        var sheet = Character("acolyte", "witch-class", 13);
        Put(sheet, "feats", "major-lesson", 2);
        var early = Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey, "major-lesson")!;
        Assert.Equal(2, early.Args![1]);
        Assert.Equal(14, early.Args![2]);

        sheet["level"] = 14L;
        Assert.Null(Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey));
        Assert.Null(Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatCapKey));

        Put(sheet, "feats", "major-lesson", 3);
        var third = Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey, "major-lesson")!;
        Assert.Equal(3, third.Args![1]);
        Assert.Equal(18, third.Args![2]);

        sheet["level"] = 18L;
        var late = Engine().Recompute(sheet);
        Assert.Null(Warning(late, SheetRuleEngine.RepeatLevelKey));
        Assert.Null(Warning(late, SheetRuleEngine.RepeatCapKey));
        Assert.False(Offers(late, "feats", "major-lesson")); // three taken

        Put(sheet, "feats", "major-lesson", 4);
        var fourth = Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatCapKey, "major-lesson")!;
        Assert.Equal(4, fourth.Args![1]);
        Assert.Equal(3, fourth.Args![2]);
    }

    [Fact]
    public void MajorLesson_ThePickerOffersTheSecondCopyAt14_AndNotAt13_AndTheFirstAlways()
    {
        var sheet = Character("acolyte", "witch-class", 13);
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "major-lesson")); // none yet
        Put(sheet, "feats", "major-lesson", 1);
        Assert.False(Offers(Engine().Recompute(sheet), "feats", "major-lesson"));

        sheet["level"] = 14L;
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "major-lesson"));
        Put(sheet, "feats", "major-lesson", 2);
        Assert.False(Offers(Engine().Recompute(sheet), "feats", "major-lesson"));

        sheet["level"] = 18L;
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "major-lesson"));

        // A level-down that leaves too many copies says so.
        Put(sheet, "feats", "major-lesson", 3);
        sheet["level"] = 14L;
        Assert.NotNull(Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey, "major-lesson"));
    }

    [Fact]
    public void AGrantedCopy_CountsTowardTheCap()
    {
        // This test's own system: Assurance is capped at two by its text ("multiple times", read as the number two), and the farmhand's background grants one copy.
        foreach (var list in _system.SheetRules!.Lists.Where(l => l.TargetEntityType == "feat"))
        {
            list.RepeatableWhen = new RepeatableWhen
            {
                Property = "special", Matches = "multiple times", Limits = { new RepeatLimit { Matches = "multiple (?<count>times)" } }, Numbers = { ["times"] = 2 }
            };
        }

        var engine = Engine();
        var sheet = Character("farmhand", "rogue-class", 2);
        engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance" }, SheetRuleEngine.RawList(sheet, "skillFeats"));

        Put(sheet, "skillFeats", "assurance", 2); // the granted copy and the player's own
        var two = engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance", "assurance" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Null(Warning(two, SheetRuleEngine.RepeatCapKey));
        Assert.False(Offers(two, "skillFeats", "assurance")); // two held, the cap

        Put(sheet, "skillFeats", "assurance", 3); // a second own copy: the granted one counts, so three
        var three = engine.Recompute(sheet);
        Assert.Equal(3, Warning(three, SheetRuleEngine.RepeatCapKey, "assurance")!.Args![1]);
    }

    /// <summary>Gives every feat list this test's own rule: Assurance's text ("You can select this feat multiple times. Each time, ...") read as gates, the words standing for numbers.</summary>
    private void GateAssurance(params (string Pattern, string Ordinal, int Copy, string Level, int Needed)[] gates)
    {
        foreach (var list in _system.SheetRules!.Lists.Where(l => l.TargetEntityType == "feat"))
        {
            var rule = new RepeatableWhen { Property = "special", Matches = "multiple times" };
            foreach (var (pattern, ordinal, copy, level, needed) in gates)
            {
                rule.Limits.Add(new RepeatLimit { Matches = pattern });
                rule.Numbers[ordinal] = copy;
                rule.Numbers[level] = needed;
            }

            list.RepeatableWhen = rule;
        }
    }

    [Fact]
    public void AGateOnlyOnTheThirdCopy_LetsTheSecondIn_AtAnyLevel_AndWarnsOnTheThird()
    {
        GateAssurance(("(?<ordinal>multiple) (?<level>times)", "multiple", 3, "times", 18));
        var sheet = Character("acolyte", "rogue-class", 10);

        Put(sheet, "feats", "assurance", 1);
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "assurance")); // the 2nd copy: no gate reaches it
        Put(sheet, "feats", "assurance", 2);
        var two = Engine().Recompute(sheet);
        Assert.Null(Warning(two, SheetRuleEngine.RepeatLevelKey));
        Assert.False(Offers(two, "feats", "assurance")); // the 3rd needs level 18

        Put(sheet, "feats", "assurance", 3);
        var three = Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey, "assurance")!;
        Assert.Equal(3, three.Args![1]);
        Assert.Equal(18, three.Args![2]);

        sheet["level"] = 18L;
        Put(sheet, "feats", "assurance", 2);
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "assurance"));
    }

    [Fact]
    public void TwoGatesOnOneCopy_TheHigherLevelWins_InThePickerAndTheWarning()
    {
        GateAssurance(("(?<ordinal>multiple) (?<level>times)", "multiple", 3, "times", 18), ("(?<ordinal>each) (?<level>time)", "each", 3, "time", 20));
        var sheet = Character("acolyte", "rogue-class", 19);

        Put(sheet, "feats", "assurance", 2);
        Assert.False(Offers(Engine().Recompute(sheet), "feats", "assurance")); // level 19 has not reached 20
        Put(sheet, "feats", "assurance", 3);
        Assert.Equal(20, Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey, "assurance")!.Args![2]);

        sheet["level"] = 20L;
        Assert.Null(Warning(Engine().Recompute(sheet), SheetRuleEngine.RepeatLevelKey));
        Put(sheet, "feats", "assurance", 2);
        Assert.True(Offers(Engine().Recompute(sheet), "feats", "assurance"));
    }

    [Fact]
    public void AnUncappedRepeatableFeat_IsUnchanged()
    {
        var sheet = Character("acolyte", "rogue-class", 8);
        Put(sheet, "feats", "general-training", 5);
        var evaluation = Engine().Recompute(sheet);

        Assert.Null(Warning(evaluation, SheetRuleEngine.RepeatCapKey));
        Assert.Null(Warning(evaluation, SheetRuleEngine.RepeatLevelKey));
        Assert.DoesNotContain(evaluation.Violations, v => v.Key == "Actor.Rule.Once");
        Assert.True(Offers(evaluation, "feats", "general-training"));
    }

    [Theory]
    [InlineData("ru", "Вы можете выбрать эту черту до пяти раз.")]
    [InlineData("he", "ניתן לבחור בכישרון זה עד חמש פעמים.")]
    public void OnATranslatedSheet_TheCapStillHolds_BecauseTheEngineReadsTheLibrarysOwnText(string culture, string translated)
    {
        // A translation pack may replace `special` for display, but the rules read the entries as the Library holds them, so the cap and the repeatability read the same, English, text.
        _registry.RegisterTranslation(SystemId, "feat", "skill-mastery", culture, "p-" + culture, new Dictionary<string, object> { ["special"] = translated });
        var original = new PackResolver(_registry).Resolve("feat", "skill-mastery")!;
        var shown = _registry.Localize(original, culture);
        Assert.Equal(translated, shown.Properties["special"]);
        var rule = _system.SheetRules!.Lists.First(l => l.Key == "feats").RepeatableWhen!;
        Assert.NotNull(SheetRuleEngine.RepeatLimitOf(rule, original));
        Assert.Null(SheetRuleEngine.RepeatLimitOf(rule, shown)); // were the translated text ever read, neither repeatable nor cap would hold

        var localized = _system.Localize(culture);
        var engine = Engine(localized);
        var sheet = Character("acolyte", "wizard-class", 8);
        Put(sheet, "feats", "skill-mastery", 6);
        Assert.NotNull(Warning(engine.Recompute(sheet), SheetRuleEngine.RepeatCapKey, "skill-mastery"));
        Put(sheet, "feats", "skill-mastery", 5);
        var five = engine.Recompute(sheet);
        Assert.Null(Warning(five, SheetRuleEngine.RepeatCapKey));
        Assert.False(Offers(five, "feats", "skill-mastery"));
    }

    [Fact]
    public void TheLoader_ReportsALimitItCannotRead()
    {
        var list = _system.SheetRules!.Lists.First(l => l.Key == "skillFeats");
        var rule = new RepeatableWhen { Property = "special", Matches = "multiple times" };
        list.RepeatableWhen = rule;
        List<string> Problems() => SystemDefinitionLoader.Validate(_system).Where(e => e.Contains("repeatableWhen", StringComparison.Ordinal)).ToList();

        rule.Limits.Add(new RepeatLimit { Matches = "up to (?<count>\\w+) times" });
        rule.Limits.Add(new RepeatLimit { Matches = "a (?<ordinal>\\w+) time if (?<level>\\d+)" });
        Assert.Empty(Problems());

        rule.Limits.Add(new RepeatLimit { Matches = "(" });
        Assert.Contains(Problems(), e => e.Contains("limits[2]") && e.Contains("not a valid regular expression"));
        rule.Limits.RemoveAt(2);

        rule.Limits.Add(new RepeatLimit { Matches = "up to (?<ordinal>\\w+) times" }); // an ordinal with no level
        Assert.Contains(Problems(), e => e.Contains("limits[2]") && e.Contains("neither"));
        rule.Limits.RemoveAt(2);

        rule.Limits.Add(new RepeatLimit());
        Assert.Contains(Problems(), e => e.Contains("limits[2]") && e.Contains("needs a pattern"));
        rule.Limits.RemoveAt(2);

        rule.Numbers["zero"] = 0;
        Assert.Contains(Problems(), e => e.Contains("numbers['zero']"));
    }

    [Fact]
    public void TheLoader_ReportsAnUnknownKeyInALimit()
    {
        var unknown = new List<string>();
        var yaml = File.ReadAllText(Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "system.yaml"));
        var broken = yaml.Replace("- { matches: 'up to (?<count>\\w+) times' }", "- { matches: 'up to (?<count>\\w+) times', atMost: 3 }", StringComparison.Ordinal);
        Assert.NotEqual(yaml, broken);
        SystemDefinitionLoader.Parse(broken, "four-degrees/system.yaml", unknown);

        Assert.Contains(unknown, k => k.Contains("limits") && k.Contains("atMost"));
    }

    [Fact]
    public void ASystemWithNoLimits_IsUntouched()
    {
        foreach (var list in _system.SheetRules!.Lists.Where(l => l.TargetEntityType == "feat")) list.RepeatableWhen!.Limits.Clear();
        var sheet = Character("acolyte", "wizard-class", 8);
        Put(sheet, "feats", "skill-mastery", 7);
        var evaluation = Engine().Recompute(sheet);

        Assert.Null(Warning(evaluation, SheetRuleEngine.RepeatCapKey));
        Assert.True(Offers(evaluation, "feats", "skill-mastery"));
    }
}
