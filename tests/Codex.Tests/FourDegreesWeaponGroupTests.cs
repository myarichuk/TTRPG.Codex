using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Weapon-group picks and the deity's favored weapon raising the Strike's rank, on the generated <c>rules-core</c> pack. The numbers are worked out from the rows the pack states:
/// the class rows "Fighter Weapon Mastery" (5th level: master with the simple, martial and unarmed weapons of one chosen group, expert with its advanced weapons) and "Weapon Legend"
/// (13th: master with those categories, expert with advanced ones, and the choice of one group at legendary and master); "Weapon Specialization" (2, 3 or 4 damage by rank); the cleric rows
/// "Deity" (trained with the favored weapon) and the doctrines (expert, then master). A rank is the level plus 2, 4, 6 or 8 for trained, expert, master and legendary (the skills' ranks).
/// </summary>
public class FourDegreesWeaponGroupTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesWeaponGroupTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The pack's entries, and a faith of the test's own (the pack has no faith entries) whose favored weapon is the dwarven waraxe, an advanced weapon: the category ranks say nothing of it.</summary>
    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly ContentEntry Faith = new()
        {
            Id = "test-faith", Type = "faith", Name = "Test Faith", SystemId = SystemId,
            Properties = { ["favoredWeapon"] = "dwarven-waraxe" }
        };

        public ContentEntry? Resolve(string type, string id) =>
            type == "faith" ? (id == Faith.Id ? Faith : null) : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => type == "faith" ? new[] { Faith } : registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new Resolver(_registry));

    private Dictionary<string, object> Character(string cls, string? subclass, int level, params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        // Strength +3, nothing else: the attack of a weapon that uses Strength is 3 + the rank's worth.
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = inventory.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        return sheet;
    }

    private const string MasteryKey = "choice__fighter-class__weapon-mastery-group";
    private const string LegendKey = "choice__fighter-class__weapon-legend-group";

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    // ---- Fighter Weapon Mastery (5th level) ----

    [Fact]
    public void AFifthLevelFighterWhoPicksSword_IsAMasterWithASwordOfTheGroup_AndAnExpertWithAnAxe()
    {
        // Expert is level + 4 = 9, master level + 6 = 11; the Strength modifier is 3. The longsword is a martial weapon of the sword group, the battle axe a martial weapon of the axe group.
        var sheet = Character("fighter-class", null, 5, "longsword", "battle-axe");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(14, Strike(evaluation, "longsword").AttackBonus);
        Assert.Equal(12, Strike(evaluation, "battle-axe").AttackBonus);

        var from = Strike(evaluation, "longsword").RankFrom;
        Assert.Equal("Fighter Weapon Mastery", from?.Feature);
        Assert.Equal("sword", from?.Group);
        Assert.Equal("master", from?.RankKey);
        Assert.Null(Strike(evaluation, "battle-axe").RankFrom); // its own category's rank stands: nothing to say
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);
        Assert.Equal(new[] { "sword" }, evaluation.MadeChoices.Single(c => c.Key == MasteryKey).Made);
    }

    [Fact]
    public void AnAdvancedWeaponOfThePickedGroup_IsRaisedToExpert_NotMaster()
    {
        // Fighters are trained in advanced weapons (level + 2 = 7): the sawtooth saber is advanced and of the sword group, so expert (9) with the pick: 3 + 9 = 12; trained it is 3 + 7 = 10.
        var sheet = Character("fighter-class", null, 5, "sawtooth-saber");
        Assert.Equal(10, Strike(Engine().Recompute(sheet), "sawtooth-saber").AttackBonus);

        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        Assert.Equal(12, Strike(Engine().Recompute(sheet), "sawtooth-saber").AttackBonus);
    }

    [Fact]
    public void AFourthLevelFightersPick_DoesNothing_BecauseTheFeatureIsNotReached()
    {
        var sheet = Character("fighter-class", null, 4, "longsword");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(11, Strike(evaluation, "longsword").AttackBonus); // expert: 3 + 4 + 4
        Assert.Null(Strike(evaluation, "longsword").RankFrom);
        Assert.DoesNotContain(evaluation.PendingChoices.Concat(evaluation.MadeChoices), c => c.Key == MasteryKey);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);
    }

    [Fact]
    public void WithoutAPickAtFifthLevel_TheSheetWarns_AndTheCategoryRankStands()
    {
        var sheet = Character("fighter-class", null, 5, "longsword");
        var evaluation = Engine().Recompute(sheet);

        var open = Assert.Single(evaluation.PendingChoices, c => c.Key == MasteryKey);
        Assert.Equal("Fighter Weapon Mastery", open.Label);
        Assert.Equal(SheetRuleEngine.ValueTarget, open.Target);
        Assert.Contains("sword", open.Options.Select(o => o.Key));
        Assert.Contains("brawling", open.Options.Select(o => o.Key));
        Assert.Equal(15, open.Options.Count); // the fifteen groups of the pack's weapons, each once

        var warning = Assert.Single(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);
        Assert.Equal("weapon group", warning.Args![3]);
        Assert.True(SheetRuleEngine.IsChoiceNotice(warning)); // a notice: it never blocks a save
        Assert.Equal(12, Strike(evaluation, "longsword").AttackBonus); // expert: 3 + 9
    }

    [Fact]
    public void ChangingThePick_MovesTheRank()
    {
        var sheet = Character("fighter-class", null, 5, "longsword", "battle-axe");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        var before = Engine().Recompute(sheet);
        Assert.Equal(14, Strike(before, "longsword").AttackBonus);

        var after = Engine().ChangeChoice(sheet, MasteryKey, new[] { "axe" });
        Assert.Equal(12, Strike(after, "longsword").AttackBonus);
        Assert.Equal(14, Strike(after, "battle-axe").AttackBonus);
        Assert.Empty(after.Violations);
    }

    [Fact]
    public void APickForAGroupNoWeaponHas_IsStale_AndWarnsAgain()
    {
        var sheet = Character("fighter-class", null, 5, "longsword");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "lance" });
        var evaluation = Engine().Recompute(sheet);

        Assert.Contains(evaluation.Violations, v => v.FieldKey == MasteryKey && v.Key == SheetRuleEngine.ChoiceStaleKey && v.Message.Contains("lance", StringComparison.Ordinal));
        Assert.Contains(evaluation.PendingChoices, c => c.Key == MasteryKey);
        Assert.Equal(12, Strike(evaluation, "longsword").AttackBonus);
    }

    [Fact]
    public void AnUnarmedAttackOfThePickedGroup_IsRaisedToMaster()
    {
        // The fist is an unarmed attack of the brawling group; the pick makes the fighter a master with it (5 + 6 = 11), plus 3 for Strength.
        var sheet = Character("fighter-class", null, 5, "fist");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "brawling" });
        var evaluation = Engine().Recompute(sheet);
        Assert.Equal("master", Strike(evaluation, "fist").RankFrom?.RankKey);
        Assert.Equal(14, Strike(evaluation, "fist").AttackBonus);
    }

    // ---- Weapon Legend (13th level) ----

    [Fact]
    public void AtThirteenthLevel_TheLegendPickMakesTheGroupLegendary_AndSpecializationDamageFollows()
    {
        // Weapon Legend's own adds make every martial weapon a master (13 + 6 = 19) and every advanced one an expert (13 + 4 = 17); the group pick of that row makes the sword group legendary (13 + 8 = 21)
        // and its advanced weapons masters (19). Weapon Specialization (level 7) adds the rank's number: 4 for a legendary weapon, 3 for a master.
        var sheet = Character("fighter-class", null, 13, "longsword", "battle-axe", "sawtooth-saber");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "axe" });
        SheetRuleEngine.SetChoice(sheet, LegendKey, new[] { "sword" });
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(24, Strike(evaluation, "longsword").AttackBonus);
        Assert.Equal("1d8+7", Strike(evaluation, "longsword").Damage); // 3 Strength + 4 for a legendary weapon
        Assert.Equal("Weapon Legend", Strike(evaluation, "longsword").RankFrom?.Feature);

        // The battle axe is a master by Weapon Legend's own adds, once: the axe pick of the first row gives master too, and the higher of the two counts, it is not added.
        Assert.Equal(22, Strike(evaluation, "battle-axe").AttackBonus);
        Assert.Equal("1d8+6", Strike(evaluation, "battle-axe").Damage);

        // The advanced sword is a master through the Legend pick (19 + 3 = 22), not an expert as its category would have it (20).
        Assert.Equal(22, Strike(evaluation, "sawtooth-saber").AttackBonus);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);
    }

    [Fact]
    public void AGroupRankLowerThanTheCategorys_NeverLowersIt()
    {
        // At 19th level the martial weapons are legendary on their own (Versatile Legend, the existing specialization test): the first row's master for the sword group is below that and changes nothing.
        var sheet = Character("fighter-class", null, 19, "longsword");
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        var strike = Strike(Engine().Recompute(sheet), "longsword");

        Assert.Equal(30, strike.AttackBonus); // 3 + 19 + 8
        Assert.Null(strike.RankFrom);
    }

    [Fact]
    public void AtThirteenthLevel_EachRowHasItsOwnPick_AndTheSameGroupMayBeChosenTwice()
    {
        var sheet = Character("fighter-class", null, 13, "longsword");
        var open = Engine().Recompute(sheet);
        Assert.Equal(new[] { MasteryKey, LegendKey }.Order(), open.PendingChoices.Select(c => c.Key).Order());
        Assert.Equal(2, open.Warnings.Count(w => w.Key == SheetRuleEngine.ChoicePendingKey));
        Assert.Equal(22, Strike(open, "longsword").AttackBonus); // master by Weapon Legend's adds: 3 + 19

        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        SheetRuleEngine.SetChoice(sheet, LegendKey, new[] { "sword" });
        var made = Engine().Recompute(sheet);
        Assert.Empty(made.PendingChoices);
        Assert.Equal(24, Strike(made, "longsword").AttackBonus);
    }

    // ---- A cleric's favored weapon ----

    private SheetEvaluation Cleric(string? subclass, int level, string weapon = "dwarven-waraxe")
    {
        var sheet = Character("cleric-class", subclass, level, weapon);
        sheet["faith"] = "test-faith";
        return Engine().Recompute(sheet);
    }

    [Fact]
    public void ADeitysFavoredWeapon_IsTrainedFromTheFirstLevel_EvenWhenItsCategoryIsNot()
    {
        // Clerics are not trained in advanced weapons; the "Deity" row makes the favored weapon trained: level 1 + 2 = 3, and 3 for Strength.
        var strike = Strike(Cleric(null, 1), "dwarven-waraxe");
        Assert.Equal(6, strike.AttackBonus);
        Assert.Equal("trained", strike.RankFrom?.RankKey);
        Assert.Null(strike.RankFrom?.Group);

        // Another advanced weapon is not the favored one: untrained, so just the Strength modifier.
        var other = Cleric(null, 1, "orc-necksplitter");
        Assert.Equal(3, Strike(other, "orc-necksplitter").AttackBonus);
    }

    [Fact]
    public void AWarpriestsFavoredWeapon_IsExpertAtSeventh_AndMasterAtNineteenth()
    {
        Assert.Equal(14, Strike(Cleric("warpriest", 7), "dwarven-waraxe").AttackBonus); // expert at the Third Doctrine: 7 + 4 = 11, plus 3
        Assert.Equal(28, Strike(Cleric("warpriest", 19), "dwarven-waraxe").AttackBonus); // master at the Final Doctrine: 19 + 6 = 25, plus 3
    }

    [Fact]
    public void ACloisteredClericsFavoredWeapon_IsExpertAtEleventh_AndTheDoctrineNamesOfTheOtherSubclassDoNotCount()
    {
        // The cloistered cleric's "Third Doctrine" (7th) is about spells and the warpriest's is the weapon one: the names repeat, so each grant names its subclass.
        Assert.Equal(12, Strike(Cleric("cloistered-cleric", 7), "dwarven-waraxe").AttackBonus); // trained only: 7 + 2 + 3
        Assert.Equal(18, Strike(Cleric("cloistered-cleric", 11), "dwarven-waraxe").AttackBonus); // expert: 11 + 4 + 3
    }

    // ---- The loader ----

    private const string Header = """
        id: groups
        name: Groups
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
          - { key: god, label: God, type: EntityReference, targetEntityType: god }
        entityTypes:
          - { type: weapon, label: Weapon }
          - { type: god, label: God }
        sheetRules:
          skills:
            list:
              - { key: climb, label: Climb, attribute: str }
            ranks:
              - { key: trained, label: Trained, sheetKey: skillTrained, value: "level + 2" }
              - { key: master, label: Master, sheetKey: skillMaster, value: "level + 6" }
            saves:
              ranks:
                - { key: trained, label: Trained, sheetKey: saveTrained, value: "level + 2" }
          ranked:
            - { key: weapons, label: Weapons, ranksOf: skills, list: [{ key: simple, label: Simple }, { key: martial, label: Martial }] }
        """;

    private static string Errors(string actions)
    {
        try
        {
            SystemDefinitionLoader.Parse(Header + "\n  actions:\n    - { key: hit, label: Hit, inventory: equipped, attackBonus: \"rankValue\", " + actions + " }\n");
            return string.Empty;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    private const string Good = "{ feature: Mastery, choice: mastery, ranks: { simple: master } }";

    [Fact]
    public void TheLoaderAcceptsAGroupRankAndANamedEntryRank()
    {
        Assert.Equal(string.Empty, Errors("rank: { list: weapons, property: category, byGroup: { property: group, type: weapon, from: [" + Good + "] }, byEntry: { field: god, property: favored, from: [{ feature: Deity, rank: trained }] } }"));
    }

    [Theory]
    [InlineData("byGroup: { property: group, type: weapon, from: [] }", "byGroup.from needs at least one feature.")]
    [InlineData("byGroup: { property: '', type: weapon, from: [{ feature: M, choice: m, ranks: { simple: master } }] }", "byGroup.property is required.")]
    [InlineData("byGroup: { property: group, type: nothing, from: [{ feature: M, choice: m, ranks: { simple: master } }] }", "byGroup.type 'nothing' is not one of the system's entity types.")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, choice: m, ranks: { rare: master } }] }", "ranks key 'rare' is not a key of weapons.")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, choice: m, ranks: { simple: epic } }] }", "ranks 'simple: epic' is not a rank of weapons.")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, ranks: { simple: master } }] }", "'M' needs a choice id.")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, choice: a__b, ranks: { simple: master } }] }", "cannot contain '__'")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, choice: m, ranks: { simple: master } }, { feature: N, choice: m, ranks: { simple: master } }] }", "is used by another group pick")]
    [InlineData("byGroup: { property: group, type: weapon, from: [{ feature: M, choice: m }] }", "'M' needs ranks.")]
    [InlineData("byEntry: { field: level, property: favored, from: [{ feature: Deity, rank: trained }] }", "byEntry.field 'level' is not an EntityReference actor field.")]
    [InlineData("byEntry: { field: god, property: favored, from: [{ feature: Deity, rank: epic }] }", "byEntry.from 'Deity' rank 'epic' is not a rank of the list.")]
    public void TheLoaderRefusesAMistakeInAGroupOrEntryRank(string setting, string message)
    {
        Assert.Contains(message, Errors("rank: { list: weapons, property: category, " + setting + " }"));
    }

    [Fact]
    public void TheLoaderRefusesAGroupRankOnArmorClass()
    {
        var yaml = Header + "\n  armorClass: { unarmored: '10', dexAttribute: str, rank: { list: weapons, property: category, byGroup: { property: group, type: weapon, from: [" + Good + "] } } }\n";
        var error = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        Assert.Contains("sheetRules.armorClass.rank.byGroup, byEntry and asCategory are read by an action's rank only.", error.Message);
    }
}
