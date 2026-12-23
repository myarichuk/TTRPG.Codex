using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Advantage and disadvantage as a modifier's amount (docs/ROLL_ADVANTAGE_DESIGN.md), on the shipped srd5e and bfrd: which rolls a condition's word
/// reaches, how several come together, what the roll's dice and label become, and that no number of the sheet is touched.</summary>
public class RollAdvantageTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public RollAdvantageTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Pack(ContentRegistry registry, string system) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(system, type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(system, type);
    }

    private (SheetRuleEngine Engine, SystemDefinition System, Dictionary<string, object> Sheet) Holding(string systemId, params string[] conditions)
    {
        var system = _loader.GetDefinition(systemId)!;
        var engine = new SheetRuleEngine(system, new Pack(_registry, systemId));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var attribute in system.Attributes) sheet[SheetRuleEngine.BasePrefix + attribute.Key] = 14L;
        sheet["class"] = "fighter";
        sheet["level"] = 5L;
        sheet[SheetModel.ConditionsKey] = conditions.Cast<object>().ToList();
        return (engine, system, sheet);
    }

    private static RollEdge? NetOf(SheetRuleEngine engine, Dictionary<string, object> sheet, RollSite site) => RollEdges.Net(engine.Bonuses(sheet, site).Edges.Select(e => e.Edge));

    // ---- The words and the dice ----

    [Theory]
    [InlineData("1d20+5", RollEdge.Advantage, "adv+5")]
    [InlineData("1d20-1+1d4", RollEdge.Disadvantage, "dis-1+1d4")]
    [InlineData("d20", RollEdge.Advantage, "adv")]
    [InlineData("1d12+2", RollEdge.Advantage, "2d12kh1+2")]
    [InlineData("1d12", RollEdge.Disadvantage, "2d12kl1")]
    [InlineData("2d6+3", RollEdge.Advantage, "2d6+3")] // not one die
    [InlineData("1d20+5", null, "1d20+5")]
    public void TheLeadingDie_IsRolledTwice(string expression, RollEdge? edge, string expected) => Assert.Equal(expected, RollEdges.Apply(expression, edge));

    [Fact]
    public void AnyOfEach_Cancel_HoweverManyThereAre()
    {
        Assert.Null(RollEdges.Net([]));
        Assert.Equal(RollEdge.Disadvantage, RollEdges.Net([RollEdge.Disadvantage, RollEdge.Disadvantage]));
        Assert.Null(RollEdges.Net([RollEdge.Disadvantage, RollEdge.Disadvantage, RollEdge.Advantage]));
        Assert.Null(RollEdges.Net(RollMode.Advantage, [RollEdge.Disadvantage]));
        Assert.Equal(RollEdge.Advantage, RollEdges.Net(RollMode.Advantage, []));
        Assert.Null(RollEdges.Net(RollMode.Plain, [RollEdge.Disadvantage]));
    }

    // ---- The shipped conditions ----

    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    public void Poisoned_IsOnAttacksChecksAndInitiative_NotOnSaves_AndMovesNoNumber(string systemId)
    {
        var (engine, _, plain) = Holding(systemId);
        var before = engine.Recompute(plain);
        var (_, _, sheet) = Holding(systemId, "Poisoned");
        var after = engine.Recompute(sheet);

        Assert.Equal(RollEdge.Disadvantage, NetOf(engine, sheet, engine.PrintedAttackSite()));
        Assert.Equal(RollEdge.Disadvantage, NetOf(engine, sheet, engine.SkillSite("stealth")));
        Assert.Null(NetOf(engine, sheet, engine.SaveSite("con")));
        Assert.Equal("Poisoned", Assert.Single(engine.InitiativeEdges(sheet)).Source);

        // The initiative number is what it was, and the word on it is not a formula that failed.
        Assert.Equal(before.Derived["initiative"], after.Derived["initiative"]);
        Assert.DoesNotContain(after.Warnings, w => w.Key is "Actor.Rule.FeatureError" or "Actor.Rule.FormulaError");
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    public void Restrained_ReachesTheDexteritySaveAlone(string systemId)
    {
        var (engine, _, sheet) = Holding(systemId, "Restrained");
        Assert.Equal(RollEdge.Disadvantage, NetOf(engine, sheet, engine.SaveSite("dex")));
        Assert.Null(NetOf(engine, sheet, engine.SaveSite("str")));
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, true)]
    public void BlackFlagExhaustion_GivesItsDisadvantagesByLevel(int level, bool checks, bool attacks)
    {
        var (engine, system, sheet) = Holding("bfrd", "Exhaustion");
        sheet[system.ConditionEffects["Exhaustion"].Value!.Key] = (long)level;
        Assert.Equal(checks, NetOf(engine, sheet, engine.CheckSite("str")) != null);
        Assert.Equal(attacks, NetOf(engine, sheet, engine.PrintedAttackSite()) != null);
        Assert.Equal(attacks, NetOf(engine, sheet, engine.SaveSite("wis")) != null);
    }

    // ---- A roll of the sheet or the table card ----

    [Fact]
    public void ARoll_TakesTheConditions_TheRollersChoice_AndSaysWhy()
    {
        var (engine, _, sheet) = Holding("srd5e", "Poisoned", "Prone", "Bless");
        var tray = new RollBonusTray();
        BuiltRoll Roll(RollMode? mode) => tray.Build(engine, sheet, engine.PrintedAttackSite(), "1d20+5", "Attack", mode: mode);

        Assert.Equal(("dis+5+1d4", "Attack (+1d4 Bless; disadvantage: Poisoned, Prone)"), (Roll(RollMode.Normal).Expression, Roll(RollMode.Normal).Label));
        Assert.Equal(("1d20+5+1d4", "Attack (+1d4 Bless; advantage: chosen; disadvantage: Poisoned, Prone)"), (Roll(RollMode.Advantage).Expression, Roll(RollMode.Advantage).Label));
        Assert.Equal(("1d20+5+1d4", "Attack (+1d4 Bless)"), (Roll(RollMode.Plain).Expression, Roll(RollMode.Plain).Label));
        Assert.Equal("1d20+5+1d4", Roll(null).Expression); // not a roll of the check die
    }

    [Fact]
    public void ARoll_WithNoSheet_StillTakesTheRollersChoice() =>
        Assert.Equal("adv+3", new RollBonusTray().Build(null, null, null, "1d20+3", "Check", mode: RollMode.Advantage).Expression);

    [Fact]
    public void Grappled_AsksWhetherTheTargetIsTheGrappler()
    {
        var (engine, _, sheet) = Holding("srd5e", "Grappled");
        var site = engine.PrintedAttackSite();
        Assert.Empty(engine.Bonuses(sheet, site).Edges);
        var offered = Assert.Single(engine.OptIns(sheet, site));
        Assert.Equal("disadvantage", offered.Amount);

        var tray = new RollBonusTray();
        tray.Set(offered.Id, true);
        var built = tray.Build(engine, sheet, site, "1d20+5", "Attack", mode: RollMode.Normal);
        Assert.Equal(("dis+5", "Attack (disadvantage: Target is not the grappler)"), (built.Expression, built.Label));
        Assert.Single(built.Applied);
    }

    [Fact]
    public void TheLabel_IsInTheRollersLanguage()
    {
        var (engine, system, sheet) = Holding("srd5e", "Poisoned");
        var names = RollBonusNames.For(_registry, system.Localize("ru"), "ru", Localizer.For("ru"));
        var built = new RollBonusTray().Build(engine, sheet, engine.PrintedAttackSite(), "1d20", "Атака", names: names, mode: RollMode.Normal);
        Assert.Equal($"Атака (помеха: {system.DisplayCondition("ru", "Poisoned")})", built.Label);
        Assert.DoesNotContain("Poisoned", built.Label);
    }

    // ---- Initiative ----

    [Fact]
    public void Initiative_ReadsTheSheet_AndNothingWithoutOne()
    {
        var (engine, system, sheet) = Holding("srd5e", "Invisible", "Incapacitated");
        Assert.Equal([RollEdge.Advantage, RollEdge.Disadvantage], TableInitiative.Edges(system, engine, () => sheet).Select(e => e.Edge).Order());
        Assert.Empty(TableInitiative.Edges(system, null, () => sheet));
        Assert.Empty(TableInitiative.Edges(system, engine, () => throw new InvalidOperationException("broken sheet")));
    }

    // ---- What a file may write ----

    [Theory]
    [InlineData("attack", true)]
    [InlineData("check.skill.stealth", true)]
    [InlineData("initiative", true)]
    [InlineData("damage", false)]
    [InlineData("damage.weapon", false)]
    [InlineData("speed", false)]
    [InlineData("armorClass", false)]
    public void TheWords_AreOnlyForRollsOfTheCheckDie(string target, bool fine)
    {
        var system = _loader.GetDefinition("srd5e")!;
        Assert.Equal(fine, !OptInChecks.Problems(system, "here", target, "Disadvantage", null, inCondition: true).Any());
        var pool = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        pool.Dice.Check = "3d6";
        Assert.NotEmpty(OptInChecks.Problems(pool, "here", target, "advantage", null, inCondition: true));
    }
}
