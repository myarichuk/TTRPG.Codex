using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A weapon that counts as another category for its proficiency (<c>rank.asCategory</c> of the Strike), on the generated <c>rules-core</c> pack: the fighter feat "Advanced Weapon Training" (6th level: "Choose a
/// weapon group. You gain proficiency with all advanced weapons in that group as if they were martial weapons of their weapon group") and the six ancestry weapon familiarity feats ("for the purposes of
/// proficiency, you treat any of these that are martial weapons as simple weapons and any that are advanced weapons as martial weapons"). A rank is the level plus 2, 4, 6 or 8 for trained, expert, master and
/// legendary; the fighter is an expert in simple and martial weapons from 1st level, trained in advanced ones, and a cleric is trained in simple weapons only.
/// </summary>
public class FourDegreesAdvancedWeaponTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesAdvancedWeaponTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The pack's entries, a faith of the test's own (the pack has none) whose favored weapon is the dwarven waraxe, and an advanced weapon with the elf trait (the pack has none).</summary>
    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly ContentEntry Faith = new()
        {
            Id = "test-faith", Type = "faith", Name = "Test Faith", SystemId = SystemId,
            Properties = { ["favoredWeapon"] = "dwarven-waraxe" }
        };

        private static readonly ContentEntry Glaive = new()
        {
            Id = "test-elven-glaive", Type = "weapon", Name = "Test elven glaive", SystemId = SystemId, Tags = { "weapons" },
            Properties =
            {
                ["traits"] = new List<object> { "elf", "uncommon" }, ["weaponCategory"] = "advanced", ["group"] = "polearm", ["damage"] = "1d8", ["damageType"] = "slashing",
                ["use"] = new Dictionary<string, object> { ["attack"] = "melee", ["abilities"] = new List<object> { "str" }, ["damage"] = "1d8" }
            }
        };

        public ContentEntry? Resolve(string type, string id) =>
            type == "faith" ? (id == Faith.Id ? Faith : null)
            : type == "weapon" && id == Glaive.Id ? Glaive
            : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) =>
            type == "faith" ? new[] { Faith }
            : type == "weapon" ? registry.GetEntries(SystemId, type, Packs).Concat(new[] { Glaive })
            : registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new Resolver(_registry));

    private Dictionary<string, object> Character(string cls, int level, string[] weapons, string ancestry = "dwarf-ancestry", string[]? classFeats = null, string[]? ancestryFeats = null)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = ancestry;
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["faith"] = "test-faith";
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        // Strength +3, nothing else: the attack of a weapon that uses Strength is 3 + the rank's worth (a rank nobody trained is worth nothing).
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = weapons.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        if (classFeats != null) sheet["classFeats"] = classFeats.Cast<object>().ToList();
        if (ancestryFeats != null) sheet["ancestryFeats"] = ancestryFeats.Cast<object>().ToList();
        return sheet;
    }

    private const string TrainingKey = "choice__advanced-weapon-training__advanced-weapon-group";
    private const string MasteryKey = "choice__fighter-class__weapon-mastery-group";
    private const string Training = "advanced-weapon-training";

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    private SheetEvaluation Trained(int level, string? group, params string[] weapons)
    {
        var sheet = Character("fighter-class", level, weapons, classFeats: new[] { Training });
        if (group != null) SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { group });
        return Engine().Recompute(sheet);
    }

    // ---- Advanced Weapon Training ----

    [Fact]
    public void AnAdvancedWeaponOfThePickedGroup_CountsAsMartial_SoTheFighterIsAnExpertWithIt()
    {
        // A sixth-level fighter is trained in advanced weapons (6 + 2 = 8) and an expert with martial ones (6 + 4 = 10). The sawtooth saber is an advanced weapon of the sword group.
        var plain = Engine().Recompute(Character("fighter-class", 6, new[] { "sawtooth-saber" }));
        Assert.Equal(11, Strike(plain, "sawtooth-saber").AttackBonus);
        Assert.DoesNotContain(plain.PendingChoices, c => c.Key == TrainingKey);

        var evaluation = Trained(6, "sword", "sawtooth-saber");
        var strike = Strike(evaluation, "sawtooth-saber");
        Assert.Equal(13, strike.AttackBonus);
        Assert.Equal("Advanced Weapon Training", strike.RankFrom?.Feature);
        Assert.Equal("Martial weapons", strike.RankFrom?.AsCategory);
        Assert.Equal("sword", strike.RankFrom?.Group);
        Assert.Equal("expert", strike.RankFrom?.RankKey);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == TrainingKey);
        Assert.Equal(new[] { "sword" }, evaluation.MadeChoices.Single(c => c.Key == TrainingKey).Made);
    }

    [Fact]
    public void AnAdvancedWeaponOfAnotherGroup_AndAMartialWeaponOfTheGroup_AreNotChanged()
    {
        // The pick is the sword group: the dwarven waraxe (axe) stays at the advanced rank, and the longsword, already martial, uses its own rank, which the feat does not mention.
        var evaluation = Trained(6, "sword", "sawtooth-saber", "dwarven-waraxe", "longsword");
        Assert.Equal(11, Strike(evaluation, "dwarven-waraxe").AttackBonus);
        Assert.Null(Strike(evaluation, "dwarven-waraxe").RankFrom);
        Assert.Equal(13, Strike(evaluation, "longsword").AttackBonus);
        Assert.Null(Strike(evaluation, "longsword").RankFrom);

        Assert.Equal(13, Strike(Trained(6, "axe", "dwarven-waraxe"), "dwarven-waraxe").AttackBonus); // the pick moves with the group
    }

    [Fact]
    public void BeforeThePick_TheSheetWarns_AndTheAdvancedRankStands()
    {
        var evaluation = Trained(6, null, "sawtooth-saber");
        var open = Assert.Single(evaluation.PendingChoices, c => c.Key == TrainingKey);
        Assert.Equal("Advanced Weapon Training", open.Label);
        Assert.Equal(SheetRuleEngine.ValueTarget, open.Target);
        Assert.Equal(15, open.Options.Count); // the groups of the pack's weapons, each once; the test's polearm weapon is of a group the pack has
        Assert.Contains("sword", open.Options.Select(o => o.Key));

        var warning = Assert.Single(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == TrainingKey);
        Assert.Equal("weapon group", warning.Args![3]);
        Assert.True(SheetRuleEngine.IsChoiceNotice(warning));
        Assert.Equal(11, Strike(evaluation, "sawtooth-saber").AttackBonus);
    }

    [Fact]
    public void APickForAGroupNoWeaponHas_IsStale_AndWarnsAgain()
    {
        var evaluation = Trained(6, "lance", "sawtooth-saber");
        Assert.Contains(evaluation.Violations, v => v.FieldKey == TrainingKey && v.Key == SheetRuleEngine.ChoiceStaleKey && v.Message.Contains("lance", StringComparison.Ordinal));
        Assert.Contains(evaluation.PendingChoices, c => c.Key == TrainingKey);
        Assert.Equal(11, Strike(evaluation, "sawtooth-saber").AttackBonus);
    }

    [Fact]
    public void WithoutTheFeat_NothingIsAsked_AndAFifthLevelFighterWithItIsToldTheFeatIsTooHigh()
    {
        // The feat is a sixth-level one. The sheet counts it as picked either way (the progression says a feat above the character's level is a warning, which is what tells the player), so the number follows the sheet.
        var without = Engine().Recompute(Character("fighter-class", 5, new[] { "sawtooth-saber" }));
        Assert.DoesNotContain(without.PendingChoices, c => c.Key == TrainingKey);
        Assert.Equal(10, Strike(without, "sawtooth-saber").AttackBonus); // 3 + (5 + 2)

        var tooEarly = Trained(5, "sword", "sawtooth-saber");
        Assert.Contains(tooEarly.Warnings.Concat(tooEarly.Violations), w => w.Message.Contains("Advanced Weapon Training", StringComparison.Ordinal));
    }

    [Fact]
    public void AdvancedWeaponTrainingAndFighterWeaponMasteryForTheSameGroup_MakeTheAdvancedWeaponAMaster()
    {
        // Fighter Weapon Mastery (5th level) makes a fighter a master with the martial weapons of its group (6 + 6 = 12) and an expert with the advanced ones (10). Advanced Weapon Training makes the advanced
        // weapons of the group martial ones "for proficiency", so the master rank of the martial weapons of that group is the one the sawtooth saber has: 3 + 12 = 15, and not 13.
        var sheet = Character("fighter-class", 6, new[] { "sawtooth-saber" }, classFeats: new[] { Training });
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "sword" });
        Assert.Equal(13, Strike(Engine().Recompute(sheet), "sawtooth-saber").AttackBonus); // the mastery alone: expert

        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        var both = Strike(Engine().Recompute(sheet), "sawtooth-saber");
        Assert.Equal(15, both.AttackBonus);
        Assert.Equal("Fighter Weapon Mastery", both.RankFrom?.Feature);
        Assert.Equal("master", both.RankFrom?.RankKey);
        // The group's raise won for a category the saber only counts as: the origin names the mastery and the group, and the feat that made the saber martial.
        Assert.Equal("Martial weapons", both.RankFrom?.AsCategory);
        Assert.Equal("sword", both.RankFrom?.Group);
        Assert.Equal("Advanced Weapon Training", both.RankFrom?.AsFeature);
    }

    [Fact]
    public void AdvancedWeaponTrainingAndWeaponLegendForTheSameGroup_MakeTheAdvancedWeaponLegendary()
    {
        // At 13th level Weapon Legend gives legendary (13 + 8 = 21) with the martial weapons of its group; the saber, martial by the feat, has it: 3 + 21 = 24. Without the feat it is a master (19): 22.
        var sheet = Character("fighter-class", 13, new[] { "sawtooth-saber" }, classFeats: new[] { Training });
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "axe" });
        SheetRuleEngine.SetChoice(sheet, "choice__fighter-class__weapon-legend-group", new[] { "sword" });
        Assert.Equal(22, Strike(Engine().Recompute(sheet), "sawtooth-saber").AttackBonus);

        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        var strike = Strike(Engine().Recompute(sheet), "sawtooth-saber");
        Assert.Equal(24, strike.AttackBonus);
        Assert.Equal("legendary", strike.RankFrom?.RankKey);
        Assert.Equal("Weapon Legend", strike.RankFrom?.Feature);
        Assert.Equal("Advanced Weapon Training", strike.RankFrom?.AsFeature);
    }

    [Fact]
    public void AdvancedWeaponTrainingForOneGroupAndMasteryForAnother_DoNotMeet()
    {
        var sheet = Character("fighter-class", 6, new[] { "sawtooth-saber" }, classFeats: new[] { Training });
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "axe" });
        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        var strike = Strike(Engine().Recompute(sheet), "sawtooth-saber");

        Assert.Equal(13, strike.AttackBonus); // expert as a martial weapon, no master
        Assert.Equal("Advanced Weapon Training", strike.RankFrom?.Feature);
    }

    [Fact]
    public void ACriticalSpecializationAndSpecializationDamage_ReadTheRaisedRank()
    {
        // At 7th level the fighter has Weapon Specialization: 2 damage with a weapon it is an expert with. The saber is only trained as an advanced weapon (no damage added) and an expert as a martial one.
        var sheet = Character("fighter-class", 7, new[] { "sawtooth-saber" }, classFeats: new[] { Training });
        var before = Strike(Engine().Recompute(sheet), "sawtooth-saber").Damage;
        SheetRuleEngine.SetChoice(sheet, TrainingKey, new[] { "sword" });
        var after = Strike(Engine().Recompute(sheet), "sawtooth-saber").Damage;

        Assert.NotEqual(before, after);
        Assert.Equal(AddedDamage(before) + 2, AddedDamage(after));
    }

    private static int AddedDamage(string? damage) => int.Parse(damage!.Split('+', '-')[^1].Trim()) * (damage.Contains('-') ? -1 : 1);

    // ---- The ancestry weapon familiarity feats ----

    private SheetEvaluation Familiar(string cls, int level, string ancestry, string feat, params string[] weapons) =>
        Engine().Recompute(Character(cls, level, weapons, ancestry, ancestryFeats: new[] { feat }));

    [Fact]
    public void AMartialWeaponTheAncestryKnows_UsesTheSimpleRank_WhenThatIsHigher()
    {
        // A first-level cleric is trained in simple weapons (1 + 2 = 3) and not in martial ones, so a battle axe is worth nothing to it: just the Strength modifier. A dwarf with the feat treats it as simple.
        var plain = Engine().Recompute(Character("cleric-class", 1, new[] { "battle-axe" }));
        Assert.Equal(3, Strike(plain, "battle-axe").AttackBonus);
        Assert.Null(Strike(plain, "battle-axe").RankFrom);

        var strike = Strike(Familiar("cleric-class", 1, "dwarf-ancestry", "dwarven-weapon-familiarity", "battle-axe"), "battle-axe");
        Assert.Equal(6, strike.AttackBonus);
        Assert.Equal("Dwarven Weapon Familiarity", strike.RankFrom?.Feature);
        Assert.Equal("Simple weapons", strike.RankFrom?.AsCategory);
        Assert.Equal("trained", strike.RankFrom?.RankKey);
        Assert.Null(strike.RankFrom?.Group);
    }

    [Theory]
    [InlineData("dwarf-ancestry", "dwarven-weapon-familiarity", "battle-axe")]
    [InlineData("dwarf-ancestry", "dwarven-weapon-familiarity", "pick")]
    [InlineData("dwarf-ancestry", "dwarven-weapon-familiarity", "warhammer")]
    public void TheWeaponsADwarfsFeatNames_AreFamiliar(string ancestry, string feat, string weapon)
    {
        Assert.Equal(6, Strike(Familiar("cleric-class", 1, ancestry, feat, weapon), weapon).AttackBonus);
    }

    [Theory]
    [InlineData("elf-ancestry", "elven-weapon-familiarity", "rapier")]
    [InlineData("elf-ancestry", "elven-weapon-familiarity", "elven-curve-blade")] // the elf trait
    [InlineData("gnome-ancestry", "gnome-weapon-familiarity", "kukri")]
    [InlineData("gnome-ancestry", "gnome-weapon-familiarity", "glaive")]
    [InlineData("goblin-ancestry", "goblin-weapon-familiarity", "dogslicer")] // the goblin trait
    [InlineData("halfling-ancestry", "halfling-weapon-familiarity", "shortsword")]
    [InlineData("orc-ancestry", "orc-weapon-familiarity", "falchion")]
    [InlineData("orc-ancestry", "orc-weapon-familiarity", "greataxe")]
    public void TheOtherFeats_MakeTheirOwnMartialWeaponsSimple(string ancestry, string feat, string weapon)
    {
        // Each weapon here is a martial one that uses Strength or Dexterity; with Strength 3 and Dexterity 0 a finesse weapon takes Strength, so every one is worth 3 + 3 once simple.
        Assert.Equal(6, Strike(Familiar("cleric-class", 1, ancestry, feat, weapon), weapon).AttackBonus);
    }

    [Fact]
    public void ARangedFamiliarityWeapon_UsesTheSimpleRank()
    {
        // A longbow is a martial ranged weapon that uses Dexterity (0 here). A first-level elf cleric is untrained with it (0); with the elf feat it is a simple weapon: trained, 1 + 2 = 3.
        var plain = Strike(Engine().Recompute(Character("cleric-class", 1, new[] { "longbow" }, "elf-ancestry")), "longbow");
        Assert.Equal("ranged", plain.Attack);
        Assert.Equal(0, plain.AttackBonus);

        var strike = Strike(Familiar("cleric-class", 1, "elf-ancestry", "elven-weapon-familiarity", "longbow"), "longbow");
        Assert.Equal(3, strike.AttackBonus);
        Assert.Equal("trained", strike.RankFrom?.RankKey);
    }

    [Fact]
    public void AFamiliarityWeaponAtFifthLevel_StillHasItsCriticalEffect_ThroughTheSharedLists()
    {
        // The critical effect's weapons are the anchors the proficiency lists are written with: a longbow (named) and an elf-trait weapon have it, a longsword does not.
        var elf = Familiar("fighter-class", 5, "elf-ancestry", "elven-weapon-familiarity", "longbow", "elven-curve-blade", "longsword");
        Assert.Equal("bow", Strike(elf, "longbow").CriticalEffect?.Group);
        Assert.Equal("sword", Strike(elf, "elven-curve-blade").CriticalEffect?.Group);
        Assert.Null(Strike(elf, "longsword").CriticalEffect);

        var dwarf = Familiar("fighter-class", 5, "dwarf-ancestry", "dwarven-weapon-familiarity", "pick", "dwarven-waraxe");
        Assert.Equal("pick", Strike(dwarf, "pick").CriticalEffect?.Group);
        Assert.Equal("axe", Strike(dwarf, "dwarven-waraxe").CriticalEffect?.Group);
    }

    [Fact]
    public void AWeaponThatIsNotTheAncestrys_AndTheSameWeaponWithoutTheFeat_AreNotChanged()
    {
        // The elf's feat names rapiers and longbows, not the battle axe.
        var elf = Strike(Familiar("cleric-class", 1, "elf-ancestry", "elven-weapon-familiarity", "battle-axe", "rapier"), "battle-axe");
        Assert.Equal(3, elf.AttackBonus);
        Assert.Null(elf.RankFrom);

        // Without the feat an elf's rapier is a martial weapon a cleric is not trained with.
        Assert.Equal(3, Strike(Engine().Recompute(Character("cleric-class", 1, new[] { "rapier" }, "elf-ancestry")), "rapier").AttackBonus);
    }

    [Fact]
    public void AnAdvancedWeaponOfTheAncestry_UsesTheMartialRank_NotTheSimpleOne()
    {
        // A first-level fighter is trained with advanced weapons (3) and an expert with martial ones (5): the dwarven waraxe, with the dwarf trait, goes from 3 + 3 to 3 + 5.
        var plain = Engine().Recompute(Character("fighter-class", 1, new[] { "dwarven-waraxe" }));
        Assert.Equal(6, Strike(plain, "dwarven-waraxe").AttackBonus);

        var strike = Strike(Familiar("fighter-class", 1, "dwarf-ancestry", "dwarven-weapon-familiarity", "dwarven-waraxe"), "dwarven-waraxe");
        Assert.Equal(8, strike.AttackBonus);
        Assert.Equal("Martial weapons", strike.RankFrom?.AsCategory);
        Assert.Equal("expert", strike.RankFrom?.RankKey);

        // The same for an advanced weapon with the elf trait, which the pack has none of: the test's own.
        Assert.Equal(8, Strike(Familiar("fighter-class", 1, "elf-ancestry", "elven-weapon-familiarity", "test-elven-glaive"), "test-elven-glaive").AttackBonus);
    }

    [Fact]
    public void TheMapIsOneStep_AnAdvancedWeaponNeverCountsAsSimple()
    {
        // A cleric is trained in simple weapons and not in martial ones. The advanced flickmace of the gnome counts as martial (nothing), and does not go on to count as simple. (Not the waraxe: the test faith's favored weapon is trained.)
        var strike = Strike(Familiar("cleric-class", 1, "gnome-ancestry", "gnome-weapon-familiarity", "gnome-flickmace"), "gnome-flickmace");
        Assert.Equal(3, strike.AttackBonus);
        Assert.Null(strike.RankFrom);
    }

    [Fact]
    public void AFamiliarityFeat_DoesNothingForAWeaponWhoseOwnRankIsHigher()
    {
        // A fighter's martial rank is expert and its simple rank too: nothing is lowered or changed.
        var strike = Strike(Familiar("fighter-class", 1, "dwarf-ancestry", "dwarven-weapon-familiarity", "battle-axe"), "battle-axe");
        Assert.Equal(8, strike.AttackBonus);
        Assert.Null(strike.RankFrom);
    }

    // ---- Together with the other raises ----

    [Fact]
    public void AGroupPickAndAFamiliarityFeat_TheHighestRankWins()
    {
        // A fifth-level fighter: advanced trained (7), martial expert (9), and master (11) with a martial weapon of the picked group (Fighter Weapon Mastery). The waraxe is an advanced weapon of the axe group: with
        // the pick alone it is an expert (9); with the dwarf's feat it counts as martial, so the group's master rank for martial weapons applies: 3 + 11.
        var sheet = Character("fighter-class", 5, new[] { "dwarven-waraxe" }, ancestryFeats: new[] { "dwarven-weapon-familiarity" });
        SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { "axe" });
        var strike = Strike(Engine().Recompute(sheet), "dwarven-waraxe");
        Assert.Equal(14, strike.AttackBonus);
        Assert.Equal("Fighter Weapon Mastery", strike.RankFrom?.Feature);

        // Without the feat the pick alone: expert, 3 + 9.
        var withoutFeat = Character("fighter-class", 5, new[] { "dwarven-waraxe" });
        SheetRuleEngine.SetChoice(withoutFeat, MasteryKey, new[] { "axe" });
        Assert.Equal(12, Strike(Engine().Recompute(withoutFeat), "dwarven-waraxe").AttackBonus);
    }

    [Fact]
    public void AFavoredWeaponAndAFamiliarityFeat_TheHighestRankWins()
    {
        // The test faith's favored weapon is the dwarven waraxe: a first-level cleric is trained with it (3) through "Deity". The feat counts it as martial, which a cleric is not trained in: it never lowers.
        var strike = Strike(Familiar("cleric-class", 1, "dwarf-ancestry", "dwarven-weapon-familiarity", "dwarven-waraxe"), "dwarven-waraxe");
        Assert.Equal(6, strike.AttackBonus);
        Assert.Equal("Deity", strike.RankFrom?.Feature);
        Assert.Null(strike.RankFrom?.AsCategory);
    }

    // ---- The loader ----

    private const string Header = """
        id: counts
        name: Counts
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
        entityTypes:
          - { type: weapon, label: Weapon }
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

    private static string Errors(string rank)
    {
        try
        {
            SystemDefinitionLoader.Parse(Header + "\n  actions:\n    - { key: hit, label: Hit, inventory: equipped, attackBonus: \"rankValue\", rank: { list: weapons, property: category, " + rank + " } }\n");
            return string.Empty;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    private const string ByGroup = "byGroup: { property: group, type: weapon, from: [{ feature: Mastery, choice: mastery, ranks: { simple: master } }] }";

    [Fact]
    public void TheLoaderAcceptsAnAliasByPickAndByWeapons()
    {
        Assert.Equal(string.Empty, Errors(ByGroup + ", asCategory: [{ feature: Training, source: training, choice: training, map: { martial: simple } }, { feature: Familiar, fits: [{ property: traits, has: elf }], entries: [rapier], map: { martial: simple } }]"));
    }

    [Theory]
    [InlineData("{ feature: '', fits: [{ property: traits, has: elf }], map: { martial: simple } }", "asCategory[0]: feature is required.")]
    [InlineData("{ feature: F, fits: [{ property: traits, has: elf }] }", "'F' needs a map")]
    [InlineData("{ feature: F, fits: [{ property: traits, has: elf }], map: { rare: simple } }", "map key 'rare' is not a key of weapons")]
    [InlineData("{ feature: F, fits: [{ property: traits, has: elf }], map: { martial: rare } }", "map 'martial: rare' is not a key of weapons")]
    [InlineData("{ feature: F, fits: [{ property: traits, has: elf }], map: { martial: martial } }", "changes nothing")]
    [InlineData("{ feature: F, map: { martial: simple } }", "selects no entries; give fits, entries or a choice")]
    [InlineData("{ feature: F, fits: [{ bonus: '1' }], map: { martial: simple } }", "asCategory[0].fits[0]")]
    [InlineData("{ feature: F, entries: [''], map: { martial: simple } }", "entries holds an empty id")]
    [InlineData("{ feature: F, choice: c, fits: [{ property: traits, has: elf }], map: { martial: simple } }", "names a choice and fits or entries")]
    [InlineData("{ feature: F, choice: c, entries: [rapier], map: { martial: simple } }", "names a choice and fits or entries")]
    [InlineData("{ feature: F, choice: a__b, map: { martial: simple } }", "cannot contain '__'")]
    [InlineData("{ feature: F, choice: mastery, map: { martial: simple } }", "is used by another group pick")]
    [InlineData("{ feature: F, choice: '', map: { martial: simple } }", "choice is empty")]
    public void TheLoaderRefusesAMistakeInACategoryAlias(string alias, string message)
    {
        Assert.Contains(message, Errors(ByGroup + ", asCategory: [" + alias + "]"));
    }

    [Fact]
    public void TheLoaderRefusesAPickWithoutTheGroupsToPickFrom()
    {
        Assert.Contains("choice needs the rank's byGroup", Errors("asCategory: [{ feature: F, choice: c, map: { martial: simple } }]"));
    }

    [Fact]
    public void TheLoaderRefusesTwoAliasesWithOnePick()
    {
        Assert.Contains("is used by another group pick", Errors(ByGroup + ", asCategory: [{ feature: F, choice: c, map: { martial: simple } }, { feature: G, choice: c, map: { martial: simple } }]"));
    }

    [Fact]
    public void TheLoaderRefusesACategoryAliasOnArmorClass()
    {
        var yaml = Header + "\n  armorClass: { unarmored: '10', dexAttribute: str, rank: { list: weapons, property: category, asCategory: [{ feature: F, entries: [x], map: { martial: simple } }] } }\n";
        var error = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        Assert.Contains("asCategory are read by an action's rank only.", error.Message);
    }
}
