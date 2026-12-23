using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>What the tooltip of a number on the sheet says (<see cref="NumberWords"/>), with the shipped SRD 5.2.1 system.</summary>
public class NumberTipTests : ComponentTestBase, IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private PluginLoader _loader = null!;

    async Task IAsyncLifetime.InitializeAsync()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private (NumberWords Words, SystemDefinition System) Fighter(int level, string culture = "en")
    {
        var system = _loader.GetDefinition("srd5e")!;
        var engine = new SheetRuleEngine(system, new Resolver(_registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        (sheet["level"], sheet["class"], sheet["attrMethod"], sheet["base_dex"], sheet["base_con"]) = ((long)level, "fighter", "manual", 14L, 14L);
        engine.Recompute(sheet);
        var read = system.Localize(culture);
        var words = Localizer.For(culture);
        return (new NumberWords(words, read, engine.Recompute(sheet), sheet, _registry, RollBonusNames.For(_registry, read, culture, words)), read);
    }

    /// <summary>The lines without the marks that keep a sum left to right on a Hebrew page.</summary>
    private static string[] Lines(string? text) => (text ?? string.Empty).Replace("\u2066", string.Empty).Replace("\u2069", string.Empty).Replace("\u200E", string.Empty).Split('\n');

    private static DerivedField Number(SystemDefinition system, string key) => system.SheetRules!.Derived.Single(d => d.Key == key);

    [Fact]
    public void ADerivedNumber_SaysWhatItIs_AndTheFormulaWithThisSheetsNumbers()
    {
        var (words, system) = Fighter(5);

        var lines = Lines(words.Derived(Number(system, "proficiencyBonus")));

        Assert.StartsWith("Added to everything you are trained in", lines[0]);
        Assert.Equal("2 + (5 - 1) / 4", lines[1]);
    }

    [Fact]
    public void AFeatureThatChangedTheNumber_IsNamed_AfterWhatItStartedFrom()
    {
        var (words, system) = Fighter(5);

        var lines = Lines(words.Derived(Number(system, "attacks")));

        Assert.Equal(["Starts at 1", "Extra Attack: at least 2"], lines[1..]);
    }

    [Fact]
    public void ANumberNothingChanged_SaysOnlyWhatItIs()
    {
        var (words, system) = Fighter(1);

        Assert.Single(Lines(words.Derived(Number(system, "attacks"))));
        Assert.Null(words.Field("speed"));
    }

    [Theory]
    [InlineData("he")]
    [InlineData("ru")]
    public void TheWords_AreInTheReadersLanguage(string culture)
    {
        var (words, system) = Fighter(5, culture);

        var text = words.Derived(Number(system, "attacks"))!;

        Assert.DoesNotContain("Starts at", text);
        Assert.DoesNotContain("Extra Attack", text);
        Assert.DoesNotContain("attack", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HitPoints_SumTheLevelsOfTheClass()
    {
        var (words, _) = Fighter(3);

        // 10 + 2 at the first level, then 6 + 2 twice.
        Assert.Contains(Lines(words.HitPoints()), line => line.Contains("Fighter") && line.Contains('3') && line.Contains("28"));
    }

    [Fact]
    public void ArmorClass_ListsItsParts()
    {
        var (words, system) = Fighter(1);

        Assert.Contains(Lines(words.ArmorClass(system.SheetRules!.ArmorClass!)), line => line.Contains("Unarmored") && line.Contains("12"));
    }

    [Fact]
    public void ANumberWithNothingToSay_IsNoButton()
    {
        var plain = Render<NumberTip>(p => p.AddChildContent("30"));
        var explained = Render<NumberTip>(p => p.Add(x => x.Why, "Starts at 30").AddChildContent("35"));

        Assert.Empty(plain.FindAll("button"));
        Assert.Equal("Starts at 30", explained.Find("button[data-explains]").GetAttribute("title"));
    }

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("srd5e", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("srd5e", type);
    }
}
