using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>The build half of the Black Flag Reference Document system (docs/BFRD_IMPORT_PLAN.md, "Two things to prove first"), on the real files:
/// an improvement that raises a score and gives a talent, talents that reach the sheet in the same recompute that grants them, talent lists read from
/// the right class, and the document's own numbers (point buy, array, multiclass slots).</summary>
public class BfrdSkeletonTests : IAsyncLifetime
{
    private const string TalentKey = "choice__ability-and-talent__improvement-talent";
    private const string SecondTalentKey = "choice__ability-and-talent#2__improvement-talent";
    private const string HumanTalentKey = "choice__human__ambitious-talent";

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public BfrdSkeletonTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private SystemDefinition Bfrd => _loader.GetDefinition("bfrd")!;

    private static ContentEntry Talent(string id, string category, params (string Key, object Value)[] properties)
    {
        var entry = new ContentEntry { Type = "talent", Id = id, Name = id, SystemId = "bfrd", PackId = "homebrew" };
        entry.Properties["category"] = category;
        foreach (var (key, value) in properties) entry.Properties[key] = value;
        return entry;
    }

    private static List<object> Modifier(string target, object amount) => new() { new Dictionary<string, object> { ["target"] = target, ["amount"] = amount } };

    // The document's own speed talent (Quick) works only out of medium and heavy armor, which no formula can read, so a plain one stands in.
    private static ContentEntry Fleet => Talent("fleet", "martial", ("modifiers", Modifier("speed", 10L)));

    private SheetRuleEngine Engine(params ContentEntry[] homebrew) => new(Bfrd, new WithHomebrew(_registry, homebrew));

    private static Dictionary<string, object> Sheet(SheetRuleEngine engine, string cls, int level, string lineage, params string[] improvements)
    {
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = cls;
        sheet["level"] = (long)level;
        sheet["lineage"] = lineage;
        sheet["improvements"] = improvements.Cast<object>().ToList();
        return sheet;
    }

    private static List<string> Texts(Dictionary<string, object> sheet, string key) =>
        sheet.TryGetValue(key, out var value) && value is IEnumerable<object> list ? list.Select(o => o.ToString()!).ToList() : new List<string>();

    private static IEnumerable<string> Offered(SheetEvaluation evaluation, string key) =>
        evaluation.PendingChoices.Concat(evaluation.MadeChoices).Single(c => c.Key == key).Options.Select(o => o.Key);

    // ---- The first proof: +1 and a talent ----

    [Fact]
    public void AnImprovement_RaisesAScore_AndOffersATalentOfTheClassList_OutsideTheImprovementLimit()
    {
        var engine = Engine();
        var sheet = Sheet(engine, "fighter", 4, "dwarf", "ability-and-talent|str:1");
        var before = engine.Recompute(sheet);

        Assert.Contains("combat-conditioning", Offered(before, TalentKey));
        Assert.DoesNotContain("quick", Offered(before, TalentKey));
        Assert.DoesNotContain("ritualist", Offered(before, TalentKey));
        Assert.Equal(1, before.Attributes!.Increases["str"]);
        var hitPoints = YamlValues.GetInt(sheet, "HP_Max");

        sheet[TalentKey] = new List<object> { "combat-conditioning" };
        var after = engine.Recompute(sheet);

        Assert.Equal(new[] { "combat-conditioning" }, Texts(sheet, "grantedTalents"));
        Assert.Equal(hitPoints + 8, YamlValues.GetInt(sheet, "HP_Max")); // 2 for each of 4 levels
        Assert.Equal(1, after.ListLimits["improvements"]);
        Assert.DoesNotContain(after.Violations, v => v.Key is "Actor.Rule.Limit" or "Actor.Rule.Pick");
    }

    [Fact]
    public void AGrantedTalentsSpeed_IsOnTheSheetInTheSameRecompute_AndLeavesInOne()
    {
        var engine = Engine(Fleet, Talent("steady", "martial"));
        var sheet = Sheet(engine, "fighter", 4, "dwarf", "ability-and-talent|str:1");
        engine.Recompute(sheet);
        Assert.Equal(30, YamlValues.GetInt(sheet, "speed"));

        sheet[TalentKey] = new List<object> { "fleet" };
        engine.Recompute(sheet);
        Assert.Equal(40, YamlValues.GetInt(sheet, "speed"));
        engine.Recompute(sheet);
        Assert.Equal(40, YamlValues.GetInt(sheet, "speed"));

        sheet[TalentKey] = new List<object> { "steady" };
        engine.Recompute(sheet);
        Assert.Equal(30, YamlValues.GetInt(sheet, "speed"));
        Assert.Equal(new[] { "steady" }, Texts(sheet, "grantedTalents"));

        sheet[TalentKey] = new List<object> { "fleet" };
        engine.Recompute(sheet);
        sheet["improvements"] = new List<object>();
        engine.Recompute(sheet);
        Assert.Equal(30, YamlValues.GetInt(sheet, "speed"));
        Assert.Empty(Texts(sheet, "grantedTalents"));
    }

    [Fact]
    public void ATalentThatGrantsATalent_ArrivesInOneRecompute_AndACircleEnds()
    {
        static List<object> Gives(string id) => new() { new Dictionary<string, object> { ["to"] = "grantedTalents", ["entries"] = new List<object> { id } } };
        var engine = Engine(Fleet, Talent("mentor", "martial", ("adds", Gives("fleet"))), Talent("ring-a", "martial", ("adds", Gives("ring-b"))), Talent("ring-b", "martial", ("adds", Gives("ring-a"))));
        var sheet = Sheet(engine, "fighter", 4, "dwarf", "ability-and-talent|str:1");

        sheet[TalentKey] = new List<object> { "mentor" };
        engine.Recompute(sheet);
        Assert.Equal(new[] { "fleet", "mentor" }, Texts(sheet, "grantedTalents").Order());
        Assert.Equal(40, YamlValues.GetInt(sheet, "speed"));

        sheet[TalentKey] = new List<object> { "ring-a" };
        engine.Recompute(sheet);
        Assert.Equal(new[] { "ring-a", "ring-b" }, Texts(sheet, "grantedTalents").Order());
        Assert.Equal(30, YamlValues.GetInt(sheet, "speed"));
    }

    [Theory]
    [InlineData("fighter", "wizard:4")]
    [InlineData("wizard", "fighter:4")]
    public void WithTwoClasses_AnImprovementOffersTheTalentsOfBoth_WhicheverCameFirst(string first, string other)
    {
        var engine = Engine();
        var sheet = Sheet(engine, first, 8, "dwarf", "ability-and-talent|str:1", "ability-and-talent|int:1");
        sheet["multiclass"] = new List<object> { other };
        sheet[TalentKey] = new List<object> { "combat-conditioning" };
        sheet[SecondTalentKey] = new List<object> { "ritualist" };

        var evaluation = engine.Recompute(sheet);

        Assert.Equal(2, evaluation.ListLimits["improvements"]);
        Assert.DoesNotContain("quick", Offered(evaluation, TalentKey));
        Assert.Equal(new[] { "combat-conditioning", "ritualist" }, Texts(sheet, "grantedTalents").Order());
        Assert.DoesNotContain(evaluation.Violations, v => v.Key == "Actor.Rule.ChoiceStale" || v.FieldKey.StartsWith("choice__", StringComparison.Ordinal));
    }

    [Fact]
    public void ASubclassAddsItsTalentListToTheClasss()
    {
        var engine = Engine();
        var sheet = Sheet(engine, "wizard", 4, "dwarf", "ability-and-talent|int:1");
        Assert.DoesNotContain("combat-conditioning", Offered(engine.Recompute(sheet), TalentKey));

        sheet["subclass"] = "battle-mage";
        var options = Offered(engine.Recompute(sheet), TalentKey).ToList();

        Assert.Contains("combat-conditioning", options);
        Assert.Contains("ritualist", options);
        Assert.DoesNotContain("quick", options);
    }

    [Fact]
    public void AHumanTakesATalentFromAnyList()
    {
        var engine = Engine();
        var sheet = Sheet(engine, "fighter", 1, "human");
        var options = Offered(engine.Recompute(sheet), HumanTalentKey).ToList();

        Assert.Superset(new HashSet<string> { "ritualist", "combat-conditioning", "quick" }, options.ToHashSet());
        sheet[HumanTalentKey] = new List<object> { "quick" };
        engine.Recompute(sheet);
        Assert.Equal(new[] { "quick" }, Texts(sheet, "grantedTalents"));
    }

    // ---- The second proof: what a homebrew entry needs to fit ----

    [Theory]
    [InlineData("fighter", null, "martial")]
    [InlineData("wizard", null, "magic")]
    public void AHomebrewTalent_IsGivenItsListAsOneWord_NotAsAList(string cls, string? subclass, string category)
    {
        var engine = Engine();
        var sheet = Sheet(engine, cls, 4, "dwarf");
        if (subclass != null) sheet["subclass"] = subclass;
        var where = new[] { new RuleCondition { Property = "category", ContainsPropertyOfField = new FieldProperty { Field = "class", Property = "talentLists" } } };

        var required = EntryRequirements.For(where, Bfrd, new WithHomebrew(_registry), engine, sheet, "talent");

        Assert.Equal(category, required!.Properties["category"]);
    }

    [Fact]
    public void AHomebrewSpell_IsStillGivenItsSourceAsAList()
    {
        var engine = Engine();
        var where = Bfrd.SheetRules!.Lists.Single(l => l.Key == "cantrips").Where;

        var required = EntryRequirements.For(where, Bfrd, new WithHomebrew(_registry), engine, Sheet(engine, "wizard", 1, "dwarf"), "spell");

        Assert.Equal(new object[] { "Arcane" }, Assert.IsAssignableFrom<IEnumerable<object>>(required!.Properties["sources"]));
    }

    // ---- The rest of the skeleton ----

    [Fact]
    public void ABackgroundOffersOnlyItsOwnTalents()
    {
        var engine = Engine();
        var sheet = Sheet(engine, "fighter", 1, "dwarf");
        sheet["background"] = "soldier";
        sheet["backgroundTalent"] = "combat-conditioning";
        Assert.DoesNotContain(engine.Recompute(sheet).Violations, v => v.FieldKey == "backgroundTalent");
        var hitPoints = YamlValues.GetInt(sheet, "HP_Max");
        Assert.Equal(12, hitPoints); // d10, Constitution 8 before any points are spent, the dwarf's 1 a level, the talent's 2

        sheet["backgroundTalent"] = "quick";
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "backgroundTalent");
    }

    [Fact]
    public void PointBuyAndTheArrayAreTheDocuments()
    {
        var rules = Bfrd.SheetRules!.Attributes!;
        Assert.Equal(32, rules.PointBuy!.Budget);
        Assert.Equal(16, rules.PointBuy.Costs[18]);
        Assert.Equal(new[] { 16, 14, 14, 13, 10, 8 }, rules.StandardArray);
    }

    [Fact]
    public void AWizardsCantripsSpellsAndRituals_ComeFromTheArcaneSource_AndEachHasItsOwnList()
    {
        var divine = new ContentEntry { Type = "spell", Id = "halo", Name = "Halo", SystemId = "bfrd", PackId = "homebrew", Properties = { ["level"] = 0L, ["sources"] = new List<object> { "Divine" } } };
        var engine = Engine(divine);
        var evaluation = engine.Recompute(Sheet(engine, "wizard", 1, "dwarf"));
        List<string> Options(string list) => evaluation.ListOptions[list].Select(e => e.Id).ToList();

        Assert.Contains("fire-bolt", Options("cantrips"));
        Assert.DoesNotContain("halo", Options("cantrips"));
        Assert.Contains("magic-missile", Options("spells"));
        Assert.DoesNotContain("fireball", Options("spells")); // of the 3rd circle
        Assert.Contains("alarm", Options("rituals"));
        Assert.Equal(new[] { "cantrips", "spells", "rituals" }, new[] { "cantrips", "spells", "rituals" }.Where(l => !Options(l).Intersect(new[] { "cantrips", "spells", "rituals" }.Where(o => o != l).SelectMany(Options)).Any()));
        Assert.Equal(3, evaluation.ListLimits["cantrips"]);
        Assert.Equal(1, evaluation.ListLimits["rituals"]);
        Assert.Null(evaluation.ListLimits["spells"]);
    }

    [Fact]
    public void GrappledAndExhaustionFive_StopACreatureWithNoSpeedBonus_AndSpeedComesBack()
    {
        var engine = Engine();
        var sheet = Sheet(engine, "fighter", 4, "dwarf");
        int? SpeedWith(string? condition, int exhaustion = 0)
        {
            sheet["conditions"] = condition == null ? new List<object>() : new List<object> { condition };
            sheet["Exhaustion"] = (long)exhaustion;
            engine.Recompute(sheet);
            return YamlValues.GetInt(sheet, "speed");
        }

        Assert.Equal(0, SpeedWith("Grappled"));
        Assert.Equal(0, SpeedWith("Restrained"));
        Assert.Equal(30, SpeedWith(null));
        Assert.Equal(30, SpeedWith("Exhaustion", 4));
        Assert.Equal(0, SpeedWith("Exhaustion", 5));
        Assert.Equal(30, SpeedWith(null));
    }

    [Fact]
    public void AHomebrewSpellThatDoesNotSayWhetherItIsARitual_IsAnOrdinarySpell()
    {
        var spell = new ContentEntry { Type = "spell", Id = "spark", Name = "Spark", SystemId = "bfrd", PackId = "homebrew" };
        spell.Properties["level"] = 1L;
        spell.Properties["sources"] = new List<object> { "Arcane" };
        var engine = Engine(spell);
        var evaluation = engine.Recompute(Sheet(engine, "wizard", 1, "dwarf"));

        Assert.Contains(evaluation.ListOptions["spells"], e => e.Id == "spark");
        Assert.DoesNotContain(evaluation.ListOptions["rituals"], e => e.Id == "spark");
    }

    // The document's own example: a 4th-level ranger and 3rd-level wizard cast as a 5th-level character. At ranger 5 the half still rounds down.
    [Theory]
    [InlineData(7, "halfcaster:4")]
    [InlineData(8, "halfcaster:5")]
    public void HalfCasterLevels_AreRoundedDown_InTheMulticlassSlots(int level, string other)
    {
        var half = new ContentEntry { Type = "class", Id = "halfcaster", Name = "Half", SystemId = "bfrd", PackId = "homebrew" };
        half.Properties["hitDie"] = "d10";
        half.Properties["casterType"] = "half";
        half.Properties["spellcasting"] = new List<object> { new Dictionary<string, object> { ["level"] = 1L, ["slots"] = "2" } };
        var engine = Engine(half);
        var sheet = Sheet(engine, "wizard", level, "dwarf");
        sheet["multiclass"] = new List<object> { other };
        engine.Recompute(sheet);

        Assert.Equal(new int?[] { 4, 3, 2, null }, Enumerable.Range(1, 4).Select(n => YamlValues.GetInt(sheet, $"slots_{n}_Max")).Select(n => n == 0 ? null : n));
    }

    private sealed class WithHomebrew(ContentRegistry registry, params ContentEntry[] extra) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => extra.FirstOrDefault(e => e.Type == type && e.Id == id) ?? registry.GetEntries("bfrd", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("bfrd", type).Concat(extra.Where(e => e.Type == type));
    }
}
