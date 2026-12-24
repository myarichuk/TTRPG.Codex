using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The ranger's Flurry hunter's edge as a tick box that replaces the multiple attack penalty, on the generated <c>rules-core</c> pack. The rules are the pack's class rows of the ranger: "Hunter's Edge" (Flurry: -3, or -2 with an
/// agile attack, on the second attack of the turn instead of -5, and -6, or -4, on the third and later instead of -10) and "Masterful Hunter" (level 17: with master proficiency in the weapon, -2 or -1, then -4 or -2).
/// </summary>
public class FourDegreesFlurryTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private const string EdgeKey = "choice__ranger-class__hunters-edge";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesFlurryTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new Resolver(_registry));

    private SheetEvaluation Evaluate(string cls, int level, string? edge, params string[] weapons)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = weapons.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        if (edge != null) SheetRuleEngine.SetChoice(sheet, EdgeKey, new[] { edge });
        return Engine().Recompute(sheet);
    }

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    private static int[] Offered(SheetEvaluation evaluation, string weapon) => Assert.Single(Strike(evaluation, weapon).AttackPenalties).Penalties.ToArray();

    // ---- Hunter's Edge: Flurry ----

    [Fact]
    public void AFlurryRanger_IsOfferedTheSmallerPenalties_AsOneBoxNamedForTheHuntedPrey()
    {
        var evaluation = Evaluate("ranger-class", 1, "Flurry", "longsword");

        var offer = Assert.Single(Strike(evaluation, "longsword").AttackPenalties);
        Assert.Equal("Against your hunted prey", offer.Label);
        // The second attack of the turn is -3 and the third and later -6, against the table's -5 and -10.
        Assert.Equal(new[] { 0, -3, -6 }, offer.Penalties);
        Assert.Equal(-5, MultipleAttack.Penalty(_system.SheetRules!.MultipleAttack, 2, name => Strike(evaluation, "longsword").Entry.Properties.GetValueOrDefault(name)));
        Assert.Equal(-10, MultipleAttack.Penalty(_system.SheetRules!.MultipleAttack, 3, name => Strike(evaluation, "longsword").Entry.Properties.GetValueOrDefault(name)));
    }

    [Fact]
    public void AnAgileWeapon_GetsTheAgileNumbers()
    {
        // A dagger is agile: -2 and -4 (the always-on agile penalty is -4 and -8).
        var evaluation = Evaluate("ranger-class", 1, "Flurry", "dagger", "longsword");

        Assert.Equal(new[] { 0, -2, -4 }, Offered(evaluation, "dagger"));
        Assert.Equal(new[] { 0, -3, -6 }, Offered(evaluation, "longsword"));
    }

    [Theory]
    [InlineData("Precision")]
    [InlineData("Outwit")]
    [InlineData(null)]
    public void AnotherEdgeOrNone_GetsNoBox_AtAnyLevel(string? edge)
    {
        foreach (var level in new[] { 1, 17, 19 })
        {
            Assert.Empty(Strike(Evaluate("ranger-class", level, edge, "longsword", "dagger"), "longsword").AttackPenalties);
            Assert.Empty(Strike(Evaluate("ranger-class", level, edge, "longsword", "dagger"), "dagger").AttackPenalties);
        }
    }

    [Fact]
    public void ANonRanger_GetsNoBox_EvenWithTheKeyOnTheSheet()
    {
        Assert.All(Evaluate("fighter-class", 19, "Flurry", "longsword", "dagger").Actions, a => Assert.Empty(a.AttackPenalties));
        Assert.All(Evaluate("rogue-class", 5, null, "longsword", "dagger").Actions, a => Assert.Empty(a.AttackPenalties));
    }

    // ---- Masterful Hunter ----

    [Fact]
    public void MasterfulHunterWithMasterRankInTheWeapon_GivesTheEvenSmallerPenalties_AndTheMostFavourableWins()
    {
        // At 13th level a ranger is a master with simple and martial weapons (Martial Weapon Mastery).
        var evaluation = Evaluate("ranger-class", 17, "Flurry", "longsword", "dagger");

        Assert.Equal(new[] { 0, -2, -4 }, Offered(evaluation, "longsword"));
        Assert.Equal(new[] { 0, -1, -2 }, Offered(evaluation, "dagger"));
    }

    [Fact]
    public void MasterfulHunterWithLessThanMasterRankInTheWeapon_GivesNothingMore()
    {
        // The sawtooth saber is an advanced (and agile) weapon: the ranger is below master with it at 17th level, so only the Hunter's Edge agile numbers apply, not Masterful Hunter's -1 and -2.
        var evaluation = Evaluate("ranger-class", 17, "Flurry", "sawtooth-saber");

        Assert.Equal(new[] { 0, -2, -4 }, Offered(evaluation, "sawtooth-saber"));
    }

    [Fact]
    public void MasterfulHunterBelowSeventeenthLevel_IsNotThere_SoAMasterWeaponHasTheEdgeNumbersOnly()
    {
        // Level 16: a master with martial weapons already (13th level), but the row that rewards it comes at 17th.
        Assert.Equal(new[] { 0, -3, -6 }, Offered(Evaluate("ranger-class", 16, "Flurry", "longsword"), "longsword"));
    }

    [Fact]
    public void ARankRaisedByAGroupPick_CountsAsTheStrikesOwnRank()
    {
        // The sawtooth saber is an advanced sword. A fighter's group pick is not a ranger's, but the same rank the Strike works out is what minRank reads; a ranger with Advanced Weapon Training for
        // the sword group counts the saber as martial, and master with martial weapons from 13th level.
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = "ranger-class";
        sheet["level"] = 17L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        sheet["inventory"] = new List<object> { "sawtooth-saber|equipped:1" };
        sheet["classFeats"] = new List<object> { "advanced-weapon-training" };
        SheetRuleEngine.SetChoice(sheet, EdgeKey, new[] { "Flurry" });
        SheetRuleEngine.SetChoice(sheet, "choice__advanced-weapon-training__advanced-weapon-group", new[] { "sword" });

        // Master with it now, and it is agile: Masterful Hunter's -1 and -2 (without the feat it is -2 and -4, as the test above says).
        Assert.Equal(new[] { 0, -1, -2 }, Offered(Engine().Recompute(sheet), "sawtooth-saber"));
    }

    // ---- The always-on penalty is unchanged ----

    [Fact]
    public void TheTablesOwnPenalty_NeverReadsAnOptInVariant()
    {
        var rules = _system.SheetRules!.MultipleAttack!;
        Assert.Equal(new[] { 0, -5, -10 }, rules.Penalties);
        var agile = (Func<string, object?>)(name => name == "traits" ? new List<object> { "agile" } : null);
        Assert.Equal(new[] { 0, -4, -8 }, new[] { 1, 2, 3 }.Select(n => MultipleAttack.Penalty(rules, n, agile)));
        Assert.Equal(new[] { 0, -5, -10 }, new[] { 1, 2, 3 }.Select(n => MultipleAttack.Penalty(rules, n, name => null)));
    }

    [Fact]
    public void AnotherSystem_DeclaresNoOptInVariant_SoItsStrikesOfferNone()
    {
        Assert.Equal(4, _system.SheetRules!.MultipleAttack!.Variants.Count(v => v.OptIn != null));
        Assert.DoesNotContain(_loader.GetDefinition("srd5e")!.SheetRules?.MultipleAttack?.Variants ?? new List<MultipleAttackVariant>(), v => v.OptIn != null);
    }

    // ---- The loader ----

    private const string Header = """
        id: flurry
        name: Flurry
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
        entityTypes:
          - { type: weapon, label: Weapon }
        """;

    private const string Choice = "  featureChoices:\n    - { feature: Hunter's Edge, source: ranger-class, choice: edge, options: [Flurry, Precision] }\n";

    private static string Errors(string variant, string extra = "")
    {
        try
        {
            // The loader's own checks, then the ones the plugin loader adds for the rolls (the table's numbers).
            var definition = SystemDefinitionLoader.Parse(Header + "\nsheetRules:\n" + Choice + extra + "  multipleAttack:\n    penalties: [0, -5, -10]\n    variants:\n      - " + variant + "\n");
            return string.Join("\n", SheetRolls.Problems(definition));
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    [Fact]
    public void AWellFormedOptInVariantLoads()
    {
        Assert.Equal(string.Empty, Errors("{ feature: Hunter's Edge, source: ranger-class, whenChoice: { choice: edge, is: Flurry }, optIn: { label: Prey }, penalties: [0, -3, -6] }"));
        Assert.Equal(string.Empty, Errors("{ optIn: { label: Stance }, property: traits, has: agile, penalties: [0, -1, -2] }"));
    }

    [Theory]
    [InlineData("{ optIn: { label: Prey }, penalties: [] }", "needs penalties")]
    [InlineData("{ optIn: { label: Prey }, penalties: [0, 2] }", "numbers to add, zero or less")]
    [InlineData("{ optIn: { label: Prey }, property: traits, penalties: [0, -1] }", "both a property and a trait (has), or neither")]
    [InlineData("{ optIn: { label: Prey, spends: { key: uses_x } }, penalties: [0, -1] }", "optIn.spends is not read here")]
    [InlineData("{ optIn: { label: Prey, ends: true }, penalties: [0, -1] }", "optIn.ends only works on a condition's effect")]
    [InlineData("{ feature: Hunter's Edge, whenChoice: { choice: edge }, optIn: { label: Prey }, penalties: [0, -1] }", "whenChoice: is is required")]
    [InlineData("{ feature: Hunter's Edge, whenChoice: { choice: edge, is: Mastery }, optIn: { label: Prey }, penalties: [0, -1] }", "is 'Mastery' is not one of the options")]
    [InlineData("{ whenChoice: { choice: edge, is: Flurry }, optIn: { label: Prey }, penalties: [0, -1] }", "name the feature that carries the choice")]
    [InlineData("{ feature: Hunter's Edge, whenChoice: { choice: nothing, is: Flurry }, optIn: { label: Prey }, penalties: [0, -1] }", "no item of sheetRules.featureChoices asks for choice 'nothing'")]
    [InlineData("{ minRank: master, optIn: { label: Prey }, penalties: [0, -1] }", "minRank needs an action with a rank")]
    [InlineData("{ feature: Hunter's Edge, property: traits, has: agile, penalties: [0, -1] }", "which only a variant with an optIn reads")]
    [InlineData("{ minRank: master, property: traits, has: agile, penalties: [0, -1] }", "which only a variant with an optIn reads")]
    public void TheLoaderRefusesAMistakeInAnOptInVariant(string variant, string message)
    {
        Assert.Contains(message, Errors(variant));
    }

    [Fact]
    public void AMisspeltKeyInAnOptInVariantIsReportedAsUnknown_NotQuietlyIgnored()
    {
        var keys = new List<string>();
        SystemDefinitionLoader.Parse(Header + "\nsheetRules:\n  multipleAttack:\n    penalties: [0, -5]\n    variants:\n      - { optIn: { label: P }, penalties: [0, -1], minRnak: master }\n", null, keys);
        Assert.Contains(keys, k => k.EndsWith("minRnak", StringComparison.Ordinal));
    }

    [Fact]
    public void AFeatureChoiceWhoseIdIsAGroupPicksId_OfTheSameEntry_IsRefused()
    {
        var yaml = Header + """

            sheetRules:
              featureChoices:
                - { feature: Hunter's Edge, source: fighter-class, choice: weapon-mastery-group, options: [A, B] }
              actions:
                - key: strike
                  label: Strike
                  inventory: equipped
                  tag: weapons
                  rank:
                    list: weapons
                    property: weaponCategory
                    byGroup:
                      property: group
                      type: weapon
                      from:
                        - { feature: Fighter Weapon Mastery, source: fighter-class, choice: weapon-mastery-group, ranks: { simple: master } }
              ranked:
                - key: weapons
                  label: Weapons
                  ranks: []
            """;
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        Assert.Contains("also the id of a group pick of the same entry", ex.Message);
    }
}
