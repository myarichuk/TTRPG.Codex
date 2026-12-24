using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The attack rows of a companion's type as Strikes on its sheet (docs/COMPANIONS_DESIGN.md, "Attack rows as actions"): the shipped four-degrees system and its rules-core pack. The expected numbers are
/// worked out here from the book's rules (the type's numbers read from the pack, the stage's and specialization's increases, a rank worth level + 2 a rank), not by reading the system's formulas.
/// </summary>
public class FourDegreesCompanionAttackTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesCompanionAttackTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The pack, plus one invented companion type (no shipped type has a ranged row, nor a die written without a count).</summary>
    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static Dictionary<string, object> Row(string kind, string name, string damage) =>
            new() { ["kind"] = kind, ["name"] = name, ["traits"] = new List<object>(), ["damage"] = damage, ["damageType"] = "acid" };

        private static readonly ContentEntry Spitter = new()
        {
            Type = "companion", Id = "test-spitter", Name = "Test spitter",
            Properties =
            {
                ["str"] = 2L, ["dex"] = 3L, ["con"] = 1L, ["int"] = -4L, ["wis"] = 1L, ["cha"] = 0L, ["hp"] = 8L, ["skill"] = "stealth",
                ["attacks"] = new List<object> { Row("ranged", "spit", "1d6"), Row("melee", "bite", "d8"), Row("melee", "gnaw", "1D4") }
            }
        };

        public ContentEntry? Resolve(string type, string id) =>
            type == "companion" && id == Spitter.Id ? Spitter : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private sealed class Actors(params (string Id, Dictionary<string, object> Sheet)[] sheets) : ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => sheets.FirstOrDefault(s => s.Id == actorId).Sheet;
    }

    private SheetRuleEngine Engine() => new(_system, new Resolver(_registry));

    private Dictionary<string, object> Owner(int level)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["kind"] = "character";
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "fighter-class";
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 12L;
        Engine().Recompute(sheet);
        return sheet;
    }

    private static Dictionary<string, object> Companion(string? type, string stage = "young", string specialization = "none", params (string Key, object Value)[] more)
    {
        var sheet = new Dictionary<string, object> { ["kind"] = "companion", ["link__owner"] = "owner", ["stage"] = stage, ["specialization"] = specialization };
        if (type != null) sheet["type"] = new List<object> { type };
        foreach (var (key, value) in more) sheet[key] = value;
        return sheet;
    }

    private SheetEvaluation Evaluate(Dictionary<string, object> companion, int ownerLevel) => Engine().Evaluate(companion, new Actors(("owner", Owner(ownerLevel))));

    private static SheetAction Row(SheetEvaluation evaluation, string name) => evaluation.Actions.Single(a => a.Entry.Name == name);

    private IReadOnlyList<Dictionary<string, object>> RowsOf(string type) =>
        ((List<object>)YamlValues.Normalize(_registry.GetEntries(SystemId, "companion", Packs).Single(e => e.Id == type).Properties["attacks"])!).Cast<Dictionary<string, object>>().ToList();

    [Fact]
    public void AYoungApe_HasOneStrike_WithItsStrengthAndTheTypesDie()
    {
        // Ape (pack): Strength +3, one melee fist 1d8 bludgeoning. Young, level 1: an expert-less rank 1 is worth 1 + 2 = 3, so the attack is 3 + 3 and each hit adds the Strength modifier.
        var evaluation = Evaluate(Companion("ape"), 1);

        var fist = Assert.Single(evaluation.Actions);
        Assert.Equal("fist", fist.Entry.Name);
        Assert.Equal("ape-0", fist.Entry.Id);
        Assert.Equal("melee", fist.Attack);
        Assert.Equal(6, fist.AttackBonus);
        Assert.Equal("1d8+3", fist.Damage);
        Assert.Equal("bludgeoning", fist.DamageType);
        Assert.Null(fist.Note);
        Assert.Equal(Convert.ToInt32(evaluation.Model!.Values["attack"]), fist.AttackBonus); // the same number the values show
    }

    [Fact]
    public void FinesseRows_TakeTheBetterOfStrengthAndDexterity_AndTheOthersStrength()
    {
        // Bat (pack): Strength +2, Dexterity +3; jaws (finesse, 1d6) and wing (agile, finesse, 1d4). Young, level 1: rank bonus 3.
        var evaluation = Evaluate(Companion("bat"), 1);

        Assert.Equal(new[] { "jaws", "wing" }, evaluation.Actions.Select(a => a.Entry.Name).Order().ToArray());
        Assert.Equal(3 + 3, Row(evaluation, "jaws").AttackBonus);
        Assert.Equal(3 + 3, Row(evaluation, "wing").AttackBonus);
        Assert.Equal("1d6+2", Row(evaluation, "jaws").Damage);
        Assert.Equal("1d4+2", Row(evaluation, "wing").Damage);

        // A row without finesse (the scorpion's pincer) keeps the Strength attack bonus, the value's own.
        var scorpion = Evaluate(Companion("scorpion"), 1);
        Assert.Equal(Convert.ToInt32(scorpion.Model!.Values["attack"]), Row(scorpion, "pincer").AttackBonus);
    }

    [Fact]
    public void ANimbleSpecializedCompanion_RollsMoreDice_AndAddsItsExtraDamage()
    {
        // Bat, nimble, ambusher, level 5. Strength +2 +1 (grown) +1 (nimble) = 4; Dexterity +3 +1 +2 (nimble) +1 (specialized) +1 (ambusher) = 8. The attack rank is 1 + specialized = 2, worth 5 + 4 = 9.
        // Dice: 1 + grown + specialized = 3. Extra damage: (2 for nimble) x (1 + specialized) = 4, so a hit adds the Strength modifier 4 and 4 more.
        var evaluation = Evaluate(Companion("bat", "nimble", "ambusher"), 5);

        Assert.Equal(Math.Max(4, 8) + 9, Row(evaluation, "jaws").AttackBonus);
        Assert.Equal("3d6+8", Row(evaluation, "jaws").Damage);
        Assert.Equal("3d4+8", Row(evaluation, "wing").Damage);
    }

    [Fact]
    public void ARowsExtraText_IsShownAsTheBookPrintsIt_AndNothingIsAdded()
    {
        var printed = RowsOf("scorpion").Single(r => r["name"].ToString() == "stinger")["extra"].ToString();
        var evaluation = Evaluate(Companion("scorpion"), 1);

        Assert.False(string.IsNullOrWhiteSpace(printed));
        Assert.Equal(printed, Row(evaluation, "stinger").Note);
        Assert.Equal("1d6+3", Row(evaluation, "stinger").Damage);
        Assert.Null(Row(evaluation, "pincer").Note);
    }

    [Fact]
    public void TheAgileTraitOfARow_LowersTheMultipleAttackPenalty_AsItDoesForAWeapon()
    {
        var evaluation = Evaluate(Companion("scorpion"), 1);
        var rules = _system.SheetRules!.MultipleAttack;

        int Penalty(SheetAction action, int number) => MultipleAttack.Penalty(rules, number, name => action.Entry.Properties.GetValueOrDefault(name));
        Assert.Equal(new[] { 0, -4, -8 }, new[] { 1, 2, 3 }.Select(n => Penalty(Row(evaluation, "pincer"), n)));
        Assert.Equal(new[] { 0, -5, -10 }, new[] { 1, 2, 3 }.Select(n => Penalty(Row(evaluation, "stinger"), n)));
    }

    [Fact]
    public void ACondition_IsCountedOnceInTheAttackBonus_AndNotAgainByTheRollSite()
    {
        var owner = new Actors(("owner", Owner(5)));
        var calm = Engine().Evaluate(Companion("wolf", "mature"), owner);
        var frightened = Companion("wolf", "mature", "none", ("condition_frightened", 2L));
        var scared = Engine().Evaluate(frightened, owner);

        Assert.Equal(Row(calm, "jaws").AttackBonus - 2, Row(scared, "jaws").AttackBonus);
        // What a roll adds on top of the number (the roll site's always-on bonus) is nothing: the value already holds the condition.
        var site = Engine().AttackSite(Row(scared, "jaws"));
        Assert.Equal(0, Engine().Bonuses(frightened, site, owner).Number);
        Assert.Equal(Row(calm, "jaws").Damage, Row(scared, "jaws").Damage);
    }

    [Fact]
    public void ARowSite_IsAWeaponOne_AndAConditionOnRangedAttacksReachesOnlyTheRangedRow()
    {
        // Spitter (invented): Strength +2, Dexterity +3, young at level 1 (rank bonus 3): the Strength attack is 5, the finesse one 6; none of its rows is finesse.
        var owner = new Actors(("owner", Owner(1)));
        var calm = Engine().Evaluate(Companion("test-spitter"), owner);
        var clumsySheet = Companion("test-spitter", "young", "none", ("condition_clumsy", 2L));
        var clumsy = Engine().Evaluate(clumsySheet, owner);

        var site = Engine().AttackSite(Row(clumsy, "spit"));
        Assert.Equal(RollKind.WeaponAttack, site.Kind);
        Assert.Contains("attack.weapon.ranged", site.Targets);
        Assert.DoesNotContain("attack.spell", site.Targets);
        Assert.Contains("damage.weapon", Engine().DamageSite(Row(clumsy, "spit")).Targets);

        Assert.Equal(Row(calm, "spit").AttackBonus - 2, Row(clumsy, "spit").AttackBonus); // clumsy: a status penalty of its value on ranged attacks
        Assert.Equal(Row(calm, "bite").AttackBonus, Row(clumsy, "bite").AttackBonus);     // a melee row is not touched
        Assert.Equal(Row(calm, "spit").Damage, Row(clumsy, "spit").Damage);
        Assert.Equal(0, Engine().Bonuses(clumsySheet, site, owner).Number);               // and a roll adds nothing on top
    }

    [Fact]
    public void ADieWrittenWithoutACountOrWithACapitalD_StillTakesTheStagesDiceCount()
    {
        // Mature at level 1: 2 dice.
        var evaluation = Evaluate(Companion("test-spitter", "mature"), 1);

        Assert.Equal("2d8+3", Row(evaluation, "bite").Damage);  // str 2 + grown 1
        Assert.Equal("2d4+3", Row(evaluation, "gnaw").Damage);
        Assert.Equal("2d6+3", Row(evaluation, "spit").Damage);
    }

    [Fact]
    public void WithSeveralTypesPicked_TheStrikesAreTheFirstOnesLikeTheNumbersBesideThem()
    {
        var sheet = Companion("ape");
        sheet["type"] = new List<object> { "ape", "bat" };

        Assert.Equal(new[] { "fist" }, Evaluate(sheet, 1).Actions.Select(a => a.Entry.Name).ToArray());
    }

    [Fact]
    public void ACompanionWithNoType_HasNoStrikes_AndAnUnknownTypeNoneEither()
    {
        Assert.Empty(Evaluate(Companion(null), 1).Actions);
        Assert.Empty(Evaluate(Companion("not-a-type"), 1).Actions);
    }

    [Fact]
    public void ACharacter_KeepsItsOwnStrikes_AndTheCompanionKindsActionsDoNotReachIt()
    {
        var sheet = Owner(1);
        sheet["inventory"] = new List<object> { "dagger|equipped:1" };
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(new[] { ("dagger", null), ("dagger", "thrown") }, evaluation.Actions.Select(a => (a.Entry.Id, a.Way)).ToArray());
    }

    [Fact]
    public void TheShippedSystem_HasNoLayoutOrActionProblems()
    {
        Assert.DoesNotContain(SheetLayout.Problems(_system), p => p.Contains("actions", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(SystemDefinitionLoader.Validate(_system), p => p.Contains(".actions"));
    }

    [Fact]
    public void TheLoader_RefusesKindActionsThatCannotWork()
    {
        var kind = _system.SheetKinds.Single(k => k.Kind == "companion");
        var source = kind.Actions.Single();
        source.Lists.Add("nothing");
        source.Rank = new RankLookup { List = "weapons", Property = "weaponCategory" };
        source.AttackVariants.Add(new DamageVariant { Property = "traits", Has = "finesse", Bonus = "attack +" });
        _system.SheetRules!.Kinds.Add("companion");

        var problems = SystemDefinitionLoader.Validate(_system).Where(p => p.Contains("sheetKinds.companion.actions")).ToList();

        Assert.Contains(problems, p => p.Contains("sheetRules apply to this kind"));
        _system.SheetRules.Kinds.Remove("companion");
        problems = SystemDefinitionLoader.Validate(_system).Where(p => p.Contains("sheetKinds.companion.actions")).ToList();
        Assert.Contains(problems, p => p.Contains("'nothing' is not one of the kind's lists"));
        Assert.Contains(problems, p => p.Contains("read the character build"));
        Assert.Contains(problems, p => p.Contains("attackVariants[1].bonus"));
    }

    [Fact]
    public void ALayoutWithTheActionsWidget_IsRefusedForAKindWithNone()
    {
        var familiar = _system.SheetKinds.Single(k => k.Kind == "familiar");
        familiar.Layout[0].Widgets.Add(new LayoutWidget { Widget = "actions" });

        Assert.Contains(SheetLayout.Problems(_system), p => p.Contains("familiar") && p.Contains("has none"));
    }
}
