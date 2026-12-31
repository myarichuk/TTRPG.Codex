using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>A feature that spends another feature's uses (Tactical Mind spends Second Wind) names both in the reader's language, on screen and in what it logs.</summary>
public class FeatureSpendersNamesTests : ComponentTestBase, IAsyncLifetime
{
    private readonly ContentRegistry registry = new();
    private SystemDefinition system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        system = loader.GetDefinition("srd5e")!;
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "srd-5.2.1" };
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("srd5e", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("srd5e", type, Packs);
    }

    [Theory]
    [InlineData("en", "Second Wind")]
    [InlineData("ru", "Второе дыхание")]
    [InlineData("he", "נשימה שנייה")]
    public void ThePoolAFeatureSpendsFrom_IsNamedInTheReadersLanguage(string culture, string pool)
    {
        Services.AddSingleton(Localizer.For(culture));
        var engine = new SheetRuleEngine(system, new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = "fighter";
        sheet["level"] = 5L;
        var evaluation = engine.Recompute(sheet);
        var logged = string.Empty;
        var cut = Render<FeatureSpenders>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Value, _ => 3).Add(x => x.Definition, system.Localize(culture))
            .Add(x => x.Names, RollBonusNames.For(registry, system, culture))
            .Add(x => x.Spend, spent => { logged = spent.Label; return Task.FromResult(true); }));

        Assert.Contains(pool, cut.Find(Id("feature-spender-left-0")).TextContent);
        cut.Find(Id("feature-spender-use-0")).Click();
        Assert.Contains(pool, logged);
        if (culture != "en") Assert.DoesNotContain("Tactical Mind", logged);
    }

    [Theory]
    [InlineData("en", "Level 1")]
    [InlineData("ru", "Уровень 1")]
    [InlineData("he", "דרגה 1")]
    public void ASpellSlot_IsNamed_NotShownAsItsKey(string culture, string level)
    {
        Services.AddSingleton(Localizer.For(culture));
        var feat = new ContentEntry
        {
            Id = "blinking-ward", Type = "feat", Name = "Blinking Ward", SystemId = "srd5e",
            Properties = { ["spends"] = new Dictionary<string, object> { ["key"] = "slots_1", ["amount"] = 1L }, ["takes"] = new List<object> { "Reaction" } }
        };
        var engine = new SheetRuleEngine(system, new WithFeat(registry, feat));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = "wizard";
        sheet["level"] = 5L;
        sheet["feats"] = new List<object> { feat.Id };
        engine.Recompute(sheet);
        var evaluation = engine.Recompute(sheet);
        var cut = Render<FeatureSpenders>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Value, _ => 3).Add(x => x.Definition, system.Localize(culture))
            .Add(x => x.Names, RollBonusNames.For(registry, system, culture)).Add(x => x.Spend, _ => Task.FromResult(true)));

        var left = cut.Find(Id("feature-spender-left-0")).TextContent;
        Assert.Contains(level, left);
        Assert.DoesNotContain("slots_1", cut.Markup);
        Assert.DoesNotContain("System.Collections", cut.Markup);
    }

    private sealed class WithFeat(ContentRegistry registry, ContentEntry feat) : IEntryResolver
    {
        private readonly Resolver library = new(registry);
        public ContentEntry? Resolve(string type, string id) => type == feat.Type && id == feat.Id ? feat : library.Resolve(type, id);
        public IEnumerable<ContentEntry> Candidates(string type) => type == feat.Type ? library.Candidates(type).Append(feat) : library.Candidates(type);
    }
}
