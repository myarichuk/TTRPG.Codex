using Codex.Persistence;
using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The script box of the homebrew form, and the buttons an ability with a script gets on the sheet (<see cref="AbilityScripts"/>).</summary>
public class AbilityScriptUiTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private IRenderedComponent<FeatureGrantEditor> Editor(string culture, string? script, Action<FeatureGrantData>? changed = null, bool readOnly = false)
    {
        Services.AddSingleton(Localizer.For(culture));
        var feature = new Dictionary<string, object> { ["name"] = "Ward" };
        if (script != null) feature["script"] = script;
        return Render<FeatureGrantEditor>(p => p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(Srd)!).Add(x => x.Feature, feature).Add(x => x.ReadOnly, readOnly)
            .Add(x => x.Changed, EventCallback.Factory.Create<FeatureGrantData>(this, d => changed?.Invoke(d))));
    }

    [Fact]
    public void AddingAScript_StartsFromOneThatWorks()
    {
        FeatureGrantData? said = null;
        Editor("en", null, d => said = d).Find(Id("grant-script-add")).Click();
        Assert.Null(AbilityScripts.Check(said!.Script).Problem);

        var feature = new Dictionary<string, object>();
        said.Apply(feature);
        Assert.Equal(said.Script, feature["script"]);

    }

    [Fact]
    public void AnEarlierVersion_IsComparedWithTheScriptNow_AndPutBackWhenAccepted()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string>("codexTimeZone").SetResult("UTC");
        Services.AddSingleton<Codex.Web.Services.ViewerClock>();
        Services.AddSingleton(Localizer.For("en"));
        FeatureGrantData? said = null;
        var feature = new Dictionary<string, object> { ["name"] = "Ward", ["script"] = "export const onUsed = () => [];" };
        IReadOnlyList<ScriptCopy> earlier = new[] { new ScriptCopy("Ward", AbilityScriptBox.Starter, new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc)) };
        var cut = Render<FeatureGrantEditor>(p => p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(Srd)!).Add(x => x.Feature, feature)
            .Add(x => x.Changed, EventCallback.Factory.Create<FeatureGrantData>(this, d => said = d)).AddCascadingValue(earlier));

        cut.Find(Id("grant-script-compare")).Click();
        cut.WaitForElement(Id("script-compare-text"));
        Assert.Equal("export const onUsed = () => [];", cut.Find(Id("script-before")).TextContent);

        cut.Find(Id("script-compare-text")).Change("export const onLunch = 1;");
        Assert.True(cut.Find(Id("script-compare-accept")).HasAttribute("disabled"));
        cut.Find(Id("script-compare-text")).Change(AbilityScriptBox.Starter);
        cut.Find(Id("script-compare-accept")).Click();
        cut.WaitForAssertion(() => Assert.Equal(AbilityScriptBox.Starter, said?.Script));
    }

    [Fact]
    public void RemovingTheScript_TakesItsKeyOut()
    {
        FeatureGrantData? said = null;
        Editor("en", AbilityScriptBox.Starter, d => said = d).Find(Id("grant-script-remove")).Click();
        var feature = new Dictionary<string, object> { ["script"] = AbilityScriptBox.Starter };
        said!.Apply(feature);
        Assert.False(feature.ContainsKey("script"));
    }

    [Theory]
    [InlineData("en", "Listens to: damage taken, its Use button.")]
    [InlineData("he", "נזק שהתקבל")]
    [InlineData("ru", "полученный урон")]
    public void TheBox_SaysWhatTheScriptListensTo_InTheReadersLanguage_AndStaysLeftToRight(string culture, string listens)
    {
        var cut = Editor(culture, "export function onUsed() {}\nexport function onDamaged() {}");
        Assert.Contains(listens, cut.Find(Id("grant-script-listens")).TextContent);
        var box = cut.Find(Id("grant-script-text"));
        Assert.Equal("ltr", box.GetAttribute("dir"));
        Assert.Null(box.GetAttribute("aria-invalid"));
        Assert.Contains(cut.Find(Id("grant-script-listens")).Id!, box.GetAttribute("aria-describedby"));
    }

    [Theory]
    [InlineData("export function onDamage() {}", "onDamage")]
    [InlineData("export function onUsed( {}", "can't be read")]
    [InlineData("import x from 'y'; export function onUsed() {}", "can't import")]
    [InlineData("const a = 1;", "Nothing would call")]
    public void AMistake_IsSaidUnderTheBox_AndNamedByIt(string script, string says)
    {
        var cut = Editor("en", script);
        var error = cut.Find(Id("grant-script-error"));
        Assert.Contains(says, error.TextContent);
        Assert.Equal("true", cut.Find(Id("grant-script-text")).GetAttribute("aria-invalid"));
        Assert.Contains(error.Id!, cut.Find(Id("grant-script-text")).GetAttribute("aria-describedby"));
        Assert.Empty(cut.FindAll(Id("grant-script-listens")));
    }

    [Fact]
    public void ReadOnly_ShowsTheScript_WithoutButtons()
    {
        var cut = Editor("en", "export function onUsed() {}", readOnly: true);
        Assert.True(cut.Find(Id("grant-script-text")).HasAttribute("readonly"));
        Assert.Empty(cut.FindAll(Id("grant-script-remove")));
    }

    private static SheetEvaluation Evaluate(Dictionary<string, object> sheet, params ContentEntry[] entries) =>
        new SheetRuleEngine(Srd, new Entries(entries)).Evaluate(sheet);

    private sealed class Entries(ContentEntry[] entries) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => entries.FirstOrDefault(e => e.Type == type && e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => entries.Where(e => e.Type == type);
    }

    [Fact]
    public void AnAbilityWithAScript_TellsItsHostOfAUse_WithItsCostOrWithout_AndOffersTheRests()
    {
        Services.AddSingleton(Localizer.For("en"));
        var ward = AbilityScriptsTests.Ability("srd5e", "ward", "export function onUsed() {}", uses: 2);
        var omen = AbilityScriptsTests.Ability("srd5e", "omen", "export function onUsed() {}\nexport function onMoment() {}");
        var sheet = new Dictionary<string, object> { ["level"] = 5L, ["feats"] = new List<object> { "ward", "omen" } };
        var uses = new List<AbilityUse>();
        var adjusted = 0;
        var cut = Render<FeaturesPanel>(p => p.Add(x => x.Evaluation, Evaluate(sheet, ward, omen)).Add(x => x.Sheet, sheet).Add(x => x.Rules, Srd.SheetRules).Add(x => x.Definition, Srd)
            .Add(x => x.Use, use => { uses.Add(use); return Task.FromResult(true); })
            .Add(x => x.OnAdjust, EventCallback.Factory.Create<(string, int, string)>(this, _ => adjusted++)));

        cut.Find(Id("feature-use-uses_ward")).Click();
        cut.Find(Id("feature-spender-use-0")).Click();

        Assert.Equal(new[] { new AbilityUse(new AbilityRef("ward", "Ward"), ("uses_ward", -1, "Ward")), new AbilityUse(new AbilityRef("omen", "Omen"), null) }, uses);
        Assert.Equal(0, adjusted);
        Assert.NotNull(cut.Find(Id("feature-rest-long-rest")));
    }
}
