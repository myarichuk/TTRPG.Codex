using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>The real four-degrees system and its rules pack, for the tests of the critical specialization line on the Strike's card and in a critical roll's result.</summary>
[CollectionDefinition(nameof(CriticalEffectContent))]
public sealed class CriticalEffectCollection : ICollectionFixture<CriticalEffectContent>;

public sealed class CriticalEffectContent : IAsyncLifetime
{
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    public SystemDefinition System { get; private set; } = null!;
    public ContentRegistry Registry { get; private set; } = null!;
    public IEntryResolver Resolver { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var registry = Registry = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        System = loader.GetDefinition("four-degrees")!;
        Resolver = new PackResolver(registry);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>A rogue of the given level with a rapier (agile weapons give it the sword effect against an off-guard target from 5th), a longsword and a club.</summary>
    public SheetEvaluation Rogue(int level)
    {
        var sheet = new Dictionary<string, object>();
        var engine = new SheetRuleEngine(System, Resolver);
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "rogue-class";
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = new[] { "rapier", "longsword" }.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        return engine.Recompute(sheet);
    }

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type, Packs);
    }
}

[Collection(nameof(CriticalEffectContent))]
public class CriticalEffectComponentTests : ComponentTestBase
{
    private readonly CriticalEffectContent content;

    public CriticalEffectComponentTests(CriticalEffectContent content) => this.content = content;

    private IRenderedComponent<ActionsPanel> Draw(string culture, int level, List<ActionRoll>? rolled = null, Func<ContentEntry, ContentEntry>? localized = null)
    {
        Services.AddSingleton(Localizer.For(culture));
        var evaluation = content.Rogue(level);
        var system = culture == "en" ? content.System : content.System.Localize(culture);
        return Render<ActionsPanel>(p => p
            .Add(x => x.Evaluation, evaluation)
            .Add(x => x.Value, _ => (int?)null)
            .Add(x => x.Definition, system)
            .Add(x => x.Localized, localized)
            .Add(x => x.OnRoll, EventCallback.Factory.Create<ActionRoll>(this, r => rolled?.Add(r))));
    }

    // ---- The Strike's card ----

    [Fact]
    public void TheStrikeCardSaysTheWeaponsEffect_WithItsCondition_AndTheTextFoldsOut()
    {
        var cut = Draw("en", 5);

        var line = cut.Find(Id("action-effect-weapon-rapier"));
        Assert.Equal("details", line.TagName.ToLowerInvariant());
        // The entry's own label ("Sword"), not the lower-case key.
        Assert.Contains("Critical specialization (Sword)", line.QuerySelector("summary")!.TextContent);
        Assert.Contains("Only when: Target is off-guard", cut.Find(Id("action-effect-when-weapon-rapier")).TextContent);
        // The text is the pack's line for the sword group, in the folded part.
        Assert.Contains("off-guard until the start of your next turn", cut.Find(Id("action-effect-text-weapon-rapier")).TextContent);
        Assert.Null(line.QuerySelector("summary")!.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void AWeaponWithNoEffect_ShowsNoLine()
    {
        var cut = Draw("en", 5);
        Assert.NotEmpty(cut.FindAll(Id("action-weapon-longsword")));
        Assert.Empty(cut.FindAll(Id("action-effect-weapon-longsword")));
    }

    [Fact]
    public void BeforeTheFeature_NoWeaponShowsALine()
    {
        var cut = Draw("en", 4);
        Assert.NotEmpty(cut.FindAll(Id("action-weapon-rapier")));
        Assert.Empty(cut.FindAll("[data-testid^='action-effect']"));
    }

    [Theory]
    [InlineData("ru", "Критическая специализация (меч)", "Только если: Цель застигнута врасплох")]
    [InlineData("he", "התמחות קריטית (חרב)", "רק אם: היעד לא ערני")]
    public void TheLineIsInTheReadersLanguage_AndTheGroupAndConditionAreTheSystemsWords(string culture, string heading, string when)
    {
        var cut = Draw(culture, 5);

        Assert.Contains(heading, cut.Find(Id("action-effect-weapon-rapier")).QuerySelector("summary")!.TextContent);
        Assert.Contains(when, cut.Find(Id("action-effect-when-weapon-rapier")).TextContent);
        Assert.DoesNotContain("Critical", cut.Find(Id("action-effect-weapon-rapier")).TextContent);
    }

    [Fact]
    public void ATranslatedRulesEntry_GivesTheText_ByTheCulturesWordForTheGroup()
    {
        var rule = content.Registry.GetEntries("four-degrees", "rule").Single(e => e.Id == "critical-specialization");
        var lines = CriticalEffects.Lines(rule.Description);
        var translated = new ContentEntry
        {
            Id = rule.Id, Type = rule.Type, Name = rule.Name, SystemId = rule.SystemId, PackId = rule.PackId,
            Description = string.Join("\n", lines.Select(l => l.Label == "Sword" ? "Меч: Цель теряет бдительность." : $"{l.Label}-ru: Текст."))
        };

        var cut = Draw("ru", 5, localized: e => e.Id == "critical-specialization" ? translated : e);

        Assert.Equal("Цель теряет бдительность.", cut.Find(Id("action-effect-text-weapon-rapier")).TextContent);
    }

    [Fact]
    public void TheCardsLineIsAlsoThereOnAReadOnlySheet_ButWithoutRollButtons()
    {
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, content.Rogue(5)).Add(x => x.Value, _ => (int?)null).Add(x => x.Definition, content.System).Add(x => x.ReadOnly, true));
        Assert.NotEmpty(cut.FindAll(Id("action-effect-weapon-rapier")));
        Assert.Empty(cut.FindAll(Id("action-use-weapon-rapier")));
    }

    // ---- The roll ----

    [Fact]
    public void AGradedAttackCarriesTheEffect_AsCanonicalData_AndAnUngradedOneDoesNot()
    {
        var rolled = new List<ActionRoll>();
        var cut = Draw("ru", 5, rolled);

        cut.Find(Id("action-use-weapon-rapier")).Click();
        Assert.Null(Assert.Single(rolled).CriticalEffect);

        cut.Find(Id("attack-against")).Change("18");
        cut.Find(Id("action-use-weapon-rapier")).Click();
        var effect = rolled[1].CriticalEffect!;
        // The roller's language does not reach the log: the group, the entry that says it and the system's own condition word.
        Assert.Equal(("sword", "rule", "critical-specialization"), (effect.Group, effect.RuleType, effect.RuleId));
        Assert.Equal(new[] { "Target is off-guard" }, effect.Conditions);
    }

    [Fact]
    public void AnAttackWithAWeaponThatHasNoEffect_CarriesNone()
    {
        var rolled = new List<ActionRoll>();
        var cut = Draw("en", 5, rolled);
        cut.Find(Id("attack-against")).Change("18");
        cut.Find(Id("action-use-weapon-longsword")).Click();
        Assert.Null(Assert.Single(rolled).CriticalEffect);
    }

    // ---- The result ----

    private static RollLogEffect Canonical(string group = "sword", params string[] conditions) =>
        new() { Group = group, RuleType = "rule", RuleId = "critical-specialization", Conditions = conditions.ToList() };

    private Func<RollLogEffect, ShownEffect> Reader(string culture) => e => CriticalEffectWords.Show(e, content.System, content.Registry, culture);

    private IRenderedComponent<DiceResult> Result(string culture, RollLogEffect? effect, bool compact = false, bool read = true)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<DiceResult>(p => p.Add(x => x.Total, 31).Add(x => x.Outcome, "Critical success").Add(x => x.Mark, "critical").Add(x => x.Dc, 18)
            .Add(x => x.Kept, new List<int> { 20 }).Add(x => x.CriticalEffect, effect).Add(x => x.Compact, compact)
            .Add(x => x.ShowEffect, read ? Reader(culture) : null));
    }

    [Fact]
    public void ACriticalResultSaysTheEffect_WithGroupTextAndCondition()
    {
        var cut = Result("en", Canonical("sword", "Target is off-guard"));

        var line = cut.Find(Id("dice-critical-effect"));
        Assert.Contains("Critical specialization (Sword)", line.TextContent);
        Assert.Contains("off-guard until the start of your next turn", line.TextContent);
        Assert.Contains("Only when: Target is off-guard", cut.Find(Id("dice-critical-effect-when")).TextContent);
    }

    [Fact]
    public void TheLogsRow_ShowsTheHeadingAndConditionOnly_NotTheText()
    {
        var cut = Result("en", Canonical("sword", "Target is off-guard"), compact: true);

        var line = cut.Find(Id("dice-critical-effect"));
        Assert.Contains("Critical specialization (Sword)", line.TextContent);
        Assert.DoesNotContain("off-guard until the start", line.TextContent);
        Assert.Contains("Only when: Target is off-guard", cut.Find(Id("dice-critical-effect-when")).TextContent);
    }

    [Fact]
    public void WithNoReader_TheCanonicalWordsAreShown_AndNoText()
    {
        var cut = Result("en", Canonical("sword", "Target is off-guard"), read: false);

        var line = cut.Find(Id("dice-critical-effect"));
        Assert.Contains("Critical specialization (sword)", line.TextContent);
        Assert.DoesNotContain("off-guard until the start", line.TextContent);
    }

    [Fact]
    public void AnEffectWhoseEntryCannotBeFound_ShowsTheHeadingWithNoText()
    {
        var gone = Canonical("sword");
        gone.RuleId = "no-such-entry";
        var cut = Result("en", gone);
        Assert.Equal("Critical specialization (sword)", cut.Find("[data-testid='dice-critical-effect'] strong").TextContent);
    }

    [Fact]
    public void AnEffectStoredBeforeTheLogKeptCanonicalData_StillLoads()
    {
        // The earlier shape: the roller's own words and the text, no entry reference.
        var old = Newtonsoft.Json.JsonConvert.DeserializeObject<RollLogEffect>("{\"Group\":\"меч\",\"Text\":\"Цель.\",\"Conditions\":[\"Цель застигнута врасплох\"]}")!;
        Assert.Equal(("меч", null, null), (old.Group, old.RuleType, old.RuleId));
        Assert.Equal(new[] { "Цель застигнута врасплох" }, old.Conditions);

        var cut = Result("ru", old);
        Assert.Contains("Критическая специализация (меч)", cut.Find(Id("dice-critical-effect")).TextContent);
    }

    [Theory]
    [InlineData("en", "Critical specialization (Sword)", "Only when: Target is off-guard")]
    [InlineData("ru", "Критическая специализация (меч)", "Только если: Цель застигнута врасплох")]
    [InlineData("he", "התמחות קריטית (חרב)", "רק אם: היעד לא ערני")]
    public void TheSameLoggedEffect_IsReadInEachReadersLanguage(string culture, string heading, string when)
    {
        var cut = Result(culture, Canonical("sword", "Target is off-guard"));
        Assert.Contains(heading, cut.Find(Id("dice-critical-effect")).TextContent);
        Assert.Contains(when, cut.Find(Id("dice-critical-effect-when")).TextContent);
    }

    [Fact]
    public void AResultWithNoEffect_SaysNothingOfOne()
    {
        var cut = Result("en", null);
        Assert.NotEmpty(cut.FindAll(Id("dice-outcome")));
        Assert.Empty(cut.FindAll(Id("dice-critical-effect")));
    }

    [Fact]
    public void AnUnconditionalEffect_NamesNoCondition()
    {
        var cut = Result("en", Canonical("bow"));
        Assert.NotEmpty(cut.FindAll(Id("dice-critical-effect")));
        Assert.Empty(cut.FindAll(Id("dice-critical-effect-when")));
    }

    [Theory]
    [InlineData("ru", "Критическая специализация (меч)", "Только если: Против добычи, на которую вы охотитесь или Пока действует одна из ваших композиций")]
    [InlineData("he", "התמחות קריטית (חרב)", "רק אם: נגד הטרף הנצוד או כל עוד יצירה שלך פעילה")]
    public void TheResultIsInTheReadersLanguage_AndSeveralConditionsAreAlternatives(string culture, string heading, string when)
    {
        var cut = Result(culture, Canonical("sword", "Against your hunted prey", "While a composition is active"));

        Assert.Contains(heading, cut.Find(Id("dice-critical-effect")).TextContent);
        Assert.Contains(when, cut.Find(Id("dice-critical-effect-when")).TextContent);
    }
}

/// <summary>What the roll log keeps: only a graded critical success carries the effect (the system's own mark decides, not the dice).</summary>
[Collection(nameof(CriticalEffectContent))]
public class CriticalEffectGradingTests(CriticalEffectContent content)
{
    private static readonly RollLogEffect Effect = new() { Group = "sword", RuleType = "rule", RuleId = "critical-specialization", Conditions = { "Target is off-guard" } };

    private RollLogEntry Graded(int total, int natural, int? dc)
    {
        var entry = new RollLogEntry { Total = total, Kept = new List<int> { natural }, CheckDieIndex = 0 };
        CheckGrading.Apply(entry, content.System, content.Resolver, null, dc);
        CheckGrading.AttachEffect(entry, Effect);
        return entry;
    }

    [Fact]
    public void ACriticalSuccess_CarriesTheEffect()
    {
        var entry = Graded(30, 18, 18);
        Assert.Equal(("criticalSuccess", "critical"), (entry.Outcome, entry.Mark));
        Assert.Same(Effect, entry.CriticalEffect);
        // A natural 20 that lifts a success to a critical counts too.
        Assert.Same(Effect, Graded(20, 20, 18).CriticalEffect);
    }

    [Theory]
    [InlineData(22, 12, 18)]  // success
    [InlineData(15, 10, 18)]  // failure
    [InlineData(5, 3, 30)]    // critical failure
    public void AnyOtherDegree_CarriesNone(int total, int natural, int dc)
    {
        Assert.Null(Graded(total, natural, dc).CriticalEffect);
    }

    [Fact]
    public void ARollWithNoNumberItWasAgainst_CarriesNone_EvenOnANaturalTwenty()
    {
        var entry = Graded(27, 20, null);
        Assert.Null(entry.Outcome);
        Assert.Null(entry.CriticalEffect);
    }

    [Fact]
    public void AnEntryThatHasNoEffectToCarry_StaysAsItWas()
    {
        var entry = new RollLogEntry { Total = 30, Kept = new List<int> { 18 }, CheckDieIndex = 0 };
        CheckGrading.Apply(entry, content.System, content.Resolver, null, 18);
        CheckGrading.AttachEffect(entry, null);
        Assert.Null(entry.CriticalEffect);
    }
}

/// <summary>The table's roll log hands a logged effect (canonical) to each row's result and reads it in the viewer's language.</summary>
[Collection(nameof(CriticalEffectContent))]
public class CriticalEffectTableLogTests(CriticalEffectContent content) : ComponentTestBase
{
    private IRenderedComponent<TableDicePanel> Log(string culture, RollLogEffect? effect, bool read = true)
    {
        Services.AddSingleton(Localizer.For(culture));
        var entry = new RollLogEntry { Total = 31, Kept = new List<int> { 20 }, CheckDieIndex = 0, Outcome = "criticalSuccess", Mark = "critical", Dc = 18, CriticalEffect = effect };
        return Render<TableDicePanel>(p => p
            .Add(x => x.Rolls, new[] { entry })
            .Add(x => x.RollerName, _ => "Brin")
            .Add(x => x.ActorHref, _ => null)
            .Add(x => x.ShowEffect, read ? e => CriticalEffectWords.Show(e, content.System, content.Registry, culture) : null));
    }

    private static RollLogEffect Logged() => new() { Group = "sword", RuleType = "rule", RuleId = "critical-specialization", Conditions = { "Target is off-guard" } };

    [Fact]
    public void ACriticalRowInTheLog_SaysTheEffectInTheViewersLanguage()
    {
        var en = Log("en", Logged());
        Assert.Contains("Critical specialization (Sword)", en.Find(Id("dice-critical-effect")).TextContent);
        Assert.Contains("Only when: Target is off-guard", en.Find(Id("dice-critical-effect-when")).TextContent);
        // The log's row is the small one: the condition, not the text.
        Assert.DoesNotContain("off-guard until the start", en.Find(Id("dice-critical-effect")).TextContent);
    }

    [Fact]
    public void ARowForAnotherViewer_ReadsTheSameEntryInTheirLanguage()
    {
        var ru = Log("ru", Logged());
        Assert.Contains("Критическая специализация (меч)", ru.Find(Id("dice-critical-effect")).TextContent);
    }

    [Fact]
    public void ARowWithNoEffect_SaysNothingOfOne() => Assert.Empty(Log("en", null).FindAll(Id("dice-critical-effect")));

    [Fact]
    public void WithNoReaderGiven_TheRowStillShowsTheCanonicalHeading() =>
        Assert.Contains("Critical specialization (sword)", Log("en", Logged(), read: false).Find(Id("dice-critical-effect")).TextContent);
}
