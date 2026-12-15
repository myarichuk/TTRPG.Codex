using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>A companion's attack rows in the Actions panel: a row each, with a button for the attack and one for the damage, the row's printed extra text, and the multiple attack penalty with the row's agile trait.</summary>
public class FourDegreesCompanionAttackComponentTests : ComponentTestBase, IAsyncLifetime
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

    private sealed class Owner(Dictionary<string, object> sheet) : ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => sheet;
    }

    private SheetEvaluation Evaluate(string culture, string type)
    {
        var localized = system.Localize(culture);
        var engine = new SheetRuleEngine(localized, new Resolver(registry));
        var owner = new Dictionary<string, object>();
        engine.InitializeSheet(owner);
        owner["kind"] = "character";
        owner["ancestry"] = "dwarf-ancestry";
        owner["background"] = "acolyte";
        owner["class"] = "fighter-class";
        owner["level"] = 1L;
        owner[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) owner[SheetRuleEngine.BasePrefix + key] = 12L;
        engine.Recompute(owner);
        var companion = new Dictionary<string, object> { ["kind"] = "companion", ["link__owner"] = "owner", ["type"] = new List<object> { type }, ["stage"] = "young", ["specialization"] = "none" };
        return engine.Evaluate(companion, new Owner(owner));
    }

    private IRenderedComponent<ActionsPanel> Draw(string culture, SheetEvaluation evaluation, List<ActionRoll> rolled)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, _ => (int?)null)
            .Add(x => x.OnRoll, EventCallback.Factory.Create<ActionRoll>(this, r => rolled.Add(r))));
    }

    [Fact]
    public void EachAttackRowIsAStrike_WithAnAttackButtonAndADamageButton()
    {
        var evaluation = Evaluate("en", "scorpion");
        var rolled = new List<ActionRoll>();
        var cut = Draw("en", evaluation, rolled);
        var stinger = evaluation.Actions.Single(a => a.Entry.Name == "stinger");

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".action-row").Count), Wait);
        cut.Find(Id("action-use-companion-scorpion-0")).Click();
        cut.Find(Id("action-damage-companion-scorpion-0")).Click();

        Assert.Equal(stinger.AttackBonus, rolled[0].CheckBonus);
        Assert.Equal(stinger.Damage, rolled[1].Expression);
    }

    [Fact]
    public void TheRowsPrintedExtraText_IsShownBesideItsNumbers()
    {
        var evaluation = Evaluate("en", "scorpion");
        var cut = Draw("en", evaluation, new List<ActionRoll>());

        var meta = cut.Find(Id("action-meta-companion-scorpion-0")).TextContent;
        Assert.Contains(evaluation.Actions.Single(a => a.Entry.Name == "stinger").Note!, meta);
        Assert.DoesNotContain(evaluation.Actions.Single(a => a.Entry.Name == "stinger").Note!, cut.Find(Id("action-meta-companion-scorpion-1")).TextContent);
    }

    [Fact]
    public void TheMultipleAttackPenalty_IsTheSystems_AndAnAgileRowTakesTheSmallerOne()
    {
        var evaluation = Evaluate("en", "scorpion");
        var rolled = new List<ActionRoll>();
        var cut = Draw("en", evaluation, rolled);
        var stinger = evaluation.Actions.Single(a => a.Entry.Name == "stinger").AttackBonus!.Value;
        var pincer = evaluation.Actions.Single(a => a.Entry.Name == "pincer").AttackBonus!.Value;

        cut.Find(Id("attack-number")).Change("2");
        cut.Find(Id("action-use-companion-scorpion-0")).Click();
        cut.Find(Id("action-use-companion-scorpion-1")).Click();
        cut.Find(Id("attack-number")).Change("3");
        cut.Find(Id("action-use-companion-scorpion-0")).Click();
        cut.Find(Id("action-use-companion-scorpion-1")).Click();

        Assert.Equal(new int?[] { stinger - 5, pincer - 4, stinger - 10, pincer - 8 }, rolled.Select(r => r.CheckBonus));
    }

    [Theory]
    [InlineData("en", "Strike")]
    [InlineData("ru", "Удар")]
    [InlineData("he", "מכה")]
    public void TheAttackButton_SaysStrikeInTheReadersLanguage(string culture, string verb)
    {
        var cut = Draw(culture, Evaluate(culture, "ape"), new List<ActionRoll>());

        Assert.Equal(verb, cut.Find(Id("action-use-companion-ape-0")).TextContent.Trim());
    }
}
