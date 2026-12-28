using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The two points of an Ability Score Improvement are chosen one after the other. The second box used to take a pick first: the point moved to the first box, the second
/// went on showing the same ability, and the next pick in the first box threw the point away.</summary>
public class AttributesPanelIncreaseTests : ComponentTestBase
{
    private sealed class OneFeat(ContentEntry feat) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => type == "feat" && id == feat.Id ? feat : null;
        public IEnumerable<ContentEntry> Candidates(string type) => type == "feat" ? [feat] : [];
    }

    /// <summary>A sheet that stores its scores and no base scores (a demo or imported character) showed 10 in every box under the right modifiers, and the first edit counted from it.</summary>
    [Fact]
    public void ASheetWithScoresAlone_ShowsThem()
    {
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems/srd5e/system.yaml"));
        var engine = new SheetRuleEngine(system, NullEntryResolver.Instance);
        var sheet = new Dictionary<string, object> { ["str"] = 16L, [SheetRuleEngine.MethodKey] = "manual" };

        var cut = Render<AttributesPanel>(p => p.Add(x => x.Definition, system).Add(x => x.Evaluation, engine.Evaluate(sheet)).Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true));

        Assert.Equal("16", cut.Find("#attr-input-str").GetAttribute("value"));
        Assert.Equal("10", cut.Find("#attr-input-dex").GetAttribute("value"));
    }

    [Fact]
    public void TheSecondPoint_WaitsForTheFirst()
    {
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems/srd5e/system.yaml"));
        var feat = new ContentEntry
        {
            Id = "ability-score-improvement", Type = "feat", Name = "Ability Score Improvement", SystemId = "srd5e",
            Properties = new() { ["category"] = "general", ["minLevel"] = 4L, ["abilityIncrease"] = 2L, ["abilityIncreaseCap"] = 20L }
        };
        var engine = new SheetRuleEngine(system, new OneFeat(feat));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["feats"] = new List<object> { feat.Id };

        var cut = Render<AttributesPanel>(p => p.Add(x => x.Definition, system).Add(x => x.Evaluation, engine.Recompute(sheet)).Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true));
        Assert.True(cut.Find("[data-testid=inc-0-1]").HasAttribute("disabled"));

        cut.Find("[data-testid=inc-0-0]").Change("str");
        cut.Render(p => p.Add(x => x.Evaluation, engine.Recompute(sheet)));
        cut.Find("[data-testid=inc-0-1]").Change("con");
        engine.Recompute(sheet);

        Assert.Equal((9L, 9L), (sheet["str"], sheet["con"]));
    }
}
