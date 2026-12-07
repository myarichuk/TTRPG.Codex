using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// The sheet's choices block over a real Four Degrees evaluation: a background that names a choice of two skills (the hermit's Nature or Occultism) asks for the one, in the reader's language, and writes the pick
/// as the skill's key; once it is made, it moves to the made choices. The warnings the build sheet now says (a skill trained twice, a modifier out of the book's range) are worded in each language.
/// </summary>
public class BackgroundSkillChoiceTests : ComponentTestBase, IAsyncLifetime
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

    private string readerCulture = "en";

    private (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) Hermit(params string[] picked)
    {
        // The sheet page works the rules out over the system as the reader reads it, so the options carry the translated skill names.
        var engine = new SheetRuleEngine(system.Localize(readerCulture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "hermit";
        sheet["class"] = "warden";
        sheet["level"] = 1L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        var key = engine.Recompute(sheet).PendingChoices.Single(c => c.Key.Contains(SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal)).Key;
        if (picked.Length > 0)
        {
            SheetRuleEngine.SetChoice(sheet, key, picked);
            // The hermit's Lore is a phrase, so the player names the subject too; with it named, no question is left open.
            var lore = engine.Recompute(sheet).PendingChoices.Single(c => c.Key.Contains(SheetRuleEngine.BackgroundLoreChoiceId, StringComparison.Ordinal)).Key;
            SheetRuleEngine.SetChoice(sheet, lore, new[] { "lore:cave" });
        }
        return (sheet, engine.Recompute(sheet));
    }

    private IRenderedComponent<ChoicesBlock> Block(SheetEvaluation evaluation, string culture, Action<ChoiceEdit>? edited = null)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<ChoicesBlock>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.CanEdit, true).Add(x => x.Describe, v => v.Message)
            .Add(x => x.Names, RollBonusNames.For(registry, system, culture))
            .Add(x => x.OnEdit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<ChoiceEdit>(this, e => edited?.Invoke(e))));
    }

    [Fact]
    public void TheHermitsSkillChoice_IsAskedFor_WithTheTwoSkillsAsOptions_AndWritesTheSkillsKey()
    {
        var (_, evaluation) = Hermit();
        ChoiceEdit? edit = null;

        var cut = Block(evaluation, "en", e => edit = e);

        // The hermit's Lore (a phrase) is asked for in a fieldset of its own, so the skills' one is found by its choice.
        const string skillsFieldset = "fieldset[data-rule-key*='" + SheetRuleEngine.BackgroundSkillsChoiceId + "']";
        cut.WaitForAssertion(() => Assert.Contains("Trained skills", cut.Find(skillsFieldset + " legend").TextContent), Wait);
        Assert.Equal(new[] { "Nature", "Occultism" }, cut.FindAll(skillsFieldset + " label").Select(l => l.TextContent.Trim()).Order());
        cut.Find(Id("choice-pick-occultism")).Change(true);
        cut.WaitForAssertion(() => Assert.NotNull(edit), Wait);
        Assert.Equal(new[] { "occultism" }, edit!.Picks);
    }

    [Fact]
    public void ThePickOfTheHermit_MovesToTheMadeChoices_AndNoQuestionIsLeftOpen()
    {
        var (_, evaluation) = Hermit("nature");

        var cut = Block(evaluation, "en");

        cut.WaitForAssertion(() => Assert.Contains("Nature", cut.Find(Id("choices-made")).TextContent), Wait);
        // Nothing is left to choose: no heading of open choices, no stale pick, and no choice of the evaluation still asks for a pick.
        Assert.DoesNotContain(evaluation.PendingChoices, c => c.Remaining > 0);
        Assert.DoesNotContain(cut.FindAll("h2"), h => h.TextContent.Contains(Localizer.For("en")["Actor.Choice.Heading"], StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(Id("choice-stale")));
    }

    [Theory]
    [InlineData("ru", "Обученные навыки", "Природа", "Оккультизм")]
    [InlineData("he", "מיומנויות מאומנות", null, null)]
    public void TheChoice_IsInTheReadersLanguage(string culture, string legend, string? nature, string? occultism)
    {
        readerCulture = culture;
        var (_, evaluation) = Hermit();
        var localized = system.Localize(culture);
        var skills = localized.SheetRules!.Skills!.List.ToDictionary(s => s.Key, s => s.Label);
        Assert.NotEqual("Nature", skills["nature"]); // the system translates the skill names
        if (nature != null) Assert.Equal(nature, skills["nature"]);

        var cut = Block(evaluation, culture);

        const string skillsFieldset = "fieldset[data-rule-key*='" + SheetRuleEngine.BackgroundSkillsChoiceId + "']";
        cut.WaitForAssertion(() => Assert.Contains(legend, cut.Find(skillsFieldset + " legend").TextContent), Wait);
        Assert.DoesNotContain("Trained skills", cut.Markup);
        Assert.Equal(new[] { skills["nature"], skills["occultism"] }.Order(), cut.FindAll(skillsFieldset + " label").Select(l => l.TextContent.Trim()).Order());
        if (occultism != null) Assert.Contains(occultism, cut.FindAll(skillsFieldset + " label").Select(l => l.TextContent.Trim()));
    }

    [Theory]
    [InlineData("en", "Medium")]
    [InlineData("ru", "Средний")]
    [InlineData("he", "בינוני")]
    public void TheAncestrysSize_IsShownByName_InTheReadersLanguage(string culture, string shown)
    {
        Services.AddSingleton(Localizer.For(culture));
        var localized = system.Localize(culture);
        var schema = new UISchema("actor", PreferredEditor.Form, localized.ActorFields.Where(f => f.Key == "ancestrySize").ToList());

        var cut = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, new Dictionary<string, object> { ["ancestrySize"] = "Medium" }));

        cut.WaitForAssertion(() => Assert.Contains(shown, cut.FindAll("option").Select(o => o.TextContent.Trim())), Wait);
        Assert.Equal("Medium", cut.Find("select").GetAttribute("value"));
    }

    [Fact]
    public void TheRangeWarning_ShowsTheSignedRange_AndHebrewKeepsTheSignsBesideTheirNumbers()
    {
        var args = new object?[] { "Strength", 1, "−1", "+4", "−2" };

        var english = Localizer.For("en")[SheetRuleEngine.AttributeRangeKey, args];
        var hebrew = Localizer.For("he")[SheetRuleEngine.AttributeRangeKey, args];

        Assert.Contains("from −1 to +4", english);
        Assert.Contains("‎−1‎", hebrew);
        Assert.Contains("‎+4‎", hebrew);
    }

    [Fact]
    public void TheEngine_SaysTheRangeSigned_ForAModifierOutsideIt()
    {
        var engine = new SheetRuleEngine(system, new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["level"] = 1L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        sheet[SheetRuleEngine.BasePrefix + "str"] = -2L;

        var warning = Assert.Single(engine.Recompute(sheet).Warnings, w => w.Key == SheetRuleEngine.AttributeRangeKey);

        Assert.Equal(new object?[] { "Strength", 1, "−1", "+4", "−2" }, warning.Args);
    }

    [Theory]
    [InlineData("en", SheetRuleEngine.AttributeRangeKey)]
    [InlineData("ru", SheetRuleEngine.AttributeRangeKey)]
    [InlineData("he", SheetRuleEngine.AttributeRangeKey)]
    [InlineData("ru", SheetRuleEngine.SkillTrainedTwiceKey)]
    [InlineData("he", SheetRuleEngine.SkillTrainedTwiceKey)]
    public void TheNewWarnings_AreWorded_InEachLanguage(string culture, string key)
    {
        var localizer = Localizer.For(culture);
        var args = key == SheetRuleEngine.AttributeRangeKey ? new object?[] { "Strength", 1, -1, 4, 5 } : new object?[] { "Religion", "Acolyte, Cleric" };

        var said = localizer[key, args];

        Assert.DoesNotContain(key, said);
        Assert.DoesNotContain("{0}", said);
        if (culture != "en") Assert.NotEqual(Localizer.For("en")[key, args], said);
    }
}
