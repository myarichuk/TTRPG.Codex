using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What the BFRD importer wrote, on the real pack: a character of each class at levels 1 and 8 builds without a warning, and the spells and
/// creatures have what the sheet and the table read.</summary>
public class BfrdPackTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public BfrdPackTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private ContentEntry Entry(string type, string id) => _registry.GetEntries("bfrd", type).Single(e => e.Id == id);

    private static List<object> Of(params string[] values) => values.Cast<object>().ToList();

    private (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) Build(int level, Action<Dictionary<string, object>> choices)
    {
        var engine = new SheetRuleEngine(_loader.GetDefinition("bfrd")!, new Resolver(_registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["level"] = (long)level;
        choices(sheet);
        engine.Recompute(sheet);
        return (sheet, engine.Recompute(sheet));
    }

    private static void Fighter(Dictionary<string, object> sheet)
    {
        (sheet["class"], sheet["lineage"], sheet["heritage"], sheet["background"], sheet["backgroundTalent"]) = ("fighter", "human", "cottage", "soldier", "field-medic");
        (sheet["base_str"], sheet["base_dex"], sheet["base_con"], sheet["base_int"], sheet["base_wis"], sheet["base_cha"]) = (16L, 14L, 14L, 10L, 13L, 8L);
        sheet["attrMethod"] = "standard-array";
        sheet["choice__fighter__class-skills"] = Of("athletics", "perception");
        sheet["choice__soldier__background-skills"] = Of("medicine", "survival");
        sheet["choice__cottage__homesteader"] = Of("nature");
        sheet["choice__human__ambitious-skill"] = Of("stealth");
        sheet["choice__human__ambitious-talent"] = Of("combat-conditioning");
    }

    private static void Wizard(Dictionary<string, object> sheet)
    {
        (sheet["class"], sheet["lineage"], sheet["heritage"], sheet["background"], sheet["backgroundTalent"]) = ("wizard", "dwarf", "cosmopolitan", "scholar", "polyglot");
        (sheet["base_str"], sheet["base_dex"], sheet["base_con"], sheet["base_int"], sheet["base_wis"], sheet["base_cha"]) = (8L, 14L, 14L, 16L, 13L, 10L);
        sheet["attrMethod"] = "standard-array";
        sheet["choice__wizard__class-skills"] = Of("arcana", "investigation");
        sheet["choice__scholar__background-skills"] = Of("nature", "religion");
        sheet["cantrips"] = Of("fire-bolt", "light", "mage-hand");
        sheet["spells"] = Of("magic-missile", "shield", "sleep", "burning-hands");
        sheet["rituals"] = Of("alarm");
    }

    private static void AssertClean(SheetEvaluation evaluation)
    {
        Assert.Equal("", string.Join("; ", evaluation.Violations.Select(v => $"{v.FieldKey}: {v.Message}")));
        Assert.Equal("", string.Join("; ", evaluation.Warnings.Select(v => $"{v.FieldKey}: {v.Message}")));
        Assert.Empty(evaluation.PendingChoices.Select(c => c.Key));
    }

    [Fact]
    public void AFighter_OfLevel1()
    {
        var (sheet, evaluation) = Build(1, Fighter);

        AssertClean(evaluation);
        Assert.Equal(14, YamlValues.GetInt(sheet, "HP_Max")); // 10, Constitution 2, the talent's 2
        Assert.Equal(new[] { "athletics", "medicine", "nature", "perception", "stealth", "survival" }, evaluation.Skills.Where(s => s.Proficient).Select(s => s.Key).Order());
        Assert.Superset(new HashSet<string> { "Ambitious", "Combat Conditioning", "Field Medic", "Homesteader", "Last Stand", "Martial Action" }, Features(evaluation).ToHashSet());
        Assert.DoesNotContain("Action Surge", Features(evaluation));
    }

    [Fact]
    public void AFighter_OfLevel8()
    {
        var (sheet, evaluation) = Build(8, s =>
        {
            Fighter(s);
            s["subclass"] = "weapon-master";
            s["improvements"] = Of("ability-improvement|str:2", "ability-and-talent|con:1", "ability-and-talent|con:1");
            s["choice__ability-and-talent__improvement-talent"] = Of("athletic");
            s["choice__ability-and-talent#2__improvement-talent"] = Of("vanguard");
        });

        AssertClean(evaluation);
        Assert.Equal(2, Convert.ToInt32(evaluation.Derived["attacks"]));
        Assert.Equal(YamlValues.GetInt(sheet, "HP_Max"), 10 + (7 * 6) + (8 * 3) + (8 * 2)); // Constitution 16 by now
        Assert.True(evaluation.Skills.Single(s => s.Key == "athletics").Expert);
        Assert.Superset(new HashSet<string> { "Action Surge", "Mastery", "Stunts", "Deadly Flourish", "Multiattack (2/Attack Action)" }, Features(evaluation).ToHashSet());
        Assert.DoesNotContain("Multiattack (3/Attack Action)", Features(evaluation));
        Assert.Equal(4, Uses(evaluation, "stunts"));
        Assert.Equal(1, Uses(evaluation, "action-surge"));
    }

    [Fact]
    public void AWizard_OfLevel1()
    {
        var (sheet, evaluation) = Build(1, Wizard);

        AssertClean(evaluation);
        Assert.Equal(9, YamlValues.GetInt(sheet, "HP_Max")); // 6, Constitution 2, the dwarf's 1
        Assert.Equal(2, YamlValues.GetInt(sheet, "slots_1_Max"));
        Assert.Contains(evaluation.Skills, s => s is { Key: "history", Proficient: true });
    }

    [Fact]
    public void AWizard_OfLevel8_WhoseTalentGivesACantripMoreThanTheClass()
    {
        var (sheet, evaluation) = Build(8, s =>
        {
            Wizard(s);
            s["subclass"] = "battle-mage";
            s["improvements"] = Of("ability-improvement|int:2", "ability-and-talent|int:1");
            s["choice__ability-and-talent__improvement-talent"] = Of("arcanist");
            s["choice__arcanist__arcanist-cantrip"] = Of("ray-of-frost");
            s["cantrips"] = Of("fire-bolt", "light", "mage-hand", "message");
            s["spells"] = Of("magic-missile", "shield", "misty-step", "fireball", "greater-invisibility");
            s["rituals"] = Of("alarm", "magic-mouth", "tiny-hut", "identify");
        });

        AssertClean(evaluation);
        Assert.Equal(new int?[] { 4, 3, 3, 2 }, Enumerable.Range(1, 4).Select(n => YamlValues.GetInt(sheet, $"slots_{n}_Max")));
        Assert.True(evaluation.Skills.Single(s => s.Key == "arcana").Expert);
        Assert.Equal(3, Uses(evaluation, "spell-ward"));
        Assert.Equal(4, Uses(evaluation, "magic-sense"));
        Assert.Contains("ray-of-frost", ((IEnumerable<object>)sheet["grantedSpells"]).Select(x => x.ToString()));
    }

    // ---- Every class ----

    /// <summary>A character of the class whose abilities allow any class. Its subclass comes at level 3.</summary>
    private (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) Of(string id, int level, Action<Dictionary<string, object>>? choices = null) => Build(level, s =>
    {
        (s["class"], s["lineage"], s["heritage"], s["attrMethod"]) = (id, "elf", "stone", "manual");
        foreach (var ability in new[] { "str", "dex", "con", "int", "wis", "cha" }) s[$"base_{ability}"] = 16L;
        if (level >= 3) s["subclass"] = _registry.GetEntries("bfrd", "subclass").First(e => id.Equals(e.Properties["class"])).Id;
        choices?.Invoke(s);
    });

    [Fact]
    public void EveryClassAndSubclass_BuildsWithoutAProblem_AndHasAFeatureAtEachOfItsLevels()
    {
        var classes = _registry.GetEntries("bfrd", "class").Select(e => e.Id).Order().ToList();
        Assert.Equal(["barbarian", "bard", "cleric", "druid", "fighter", "mechanist", "monk", "paladin", "ranger", "rogue", "sorcerer", "theurge", "vanguard", "warlock", "witch", "wizard"], classes);
        Assert.Equal(17, _registry.GetEntries("bfrd", "subclass").Count());

        foreach (var (id, level) in classes.SelectMany(c => new[] { 1, 8, 20 }.Select(l => (c, l))))
        {
            var (_, evaluation) = Of(id, level);
            // The choices it still has to make are said too, and are not what is asked here.
            Assert.Equal("", string.Join("; ", evaluation.Violations.Concat(evaluation.Warnings).Where(v => !v.FieldKey.StartsWith("choice__", StringComparison.Ordinal)).Select(v => $"{id} {level}, {v.FieldKey}: {v.Message}")));
        }

        foreach (var entry in _registry.GetEntries("bfrd", "class").Concat(_registry.GetEntries("bfrd", "subclass")))
        {
            var levels = Rows(entry.Properties["features"]).Select(f => Convert.ToInt32(f["level"])).ToHashSet();
            Assert.Superset(entry.Type == "class" ? new HashSet<int> { 1, 2, 3, 4, 5, 9, 10, 13, 17, 18, 20 } : [3, 7, 11, 15], levels);
            Assert.All(Rows(entry.Properties["features"]), f => Assert.NotEqual("", f["description"]));
        }
    }

    [Fact]
    public void ASpellThatAFeatureGives_IsInTheDocument()
    {
        var spells = _registry.GetEntries("bfrd", "spell").Select(e => e.Id).ToHashSet();
        foreach (var entry in new[] { "class", "subclass", "class-option", "lineage", "heritage", "talent" }.SelectMany(t => _registry.GetEntries("bfrd", t)))
        {
            foreach (var row in Rows(entry.Properties.GetValueOrDefault("features") ?? entry.Properties.GetValueOrDefault("traits")).Append(entry.Properties))
            {
                foreach (var add in Rows(row.GetValueOrDefault("options")).Append(row).SelectMany(r => Rows(r.GetValueOrDefault("adds"))).Where(a => "grantedSpells".Equals(a.GetValueOrDefault("to")) && a.ContainsKey("entries")))
                {
                    Assert.All((IEnumerable<object>)add["entries"], id => Assert.True(spells.Contains((string)id), $"{entry.Id}: {id}"));
                }
            }
        }
    }

    [Fact]
    public void ASubclassesSpells_ComeWithTheLevelsOfTheClass()
    {
        List<string> Granted(int level) => ((IEnumerable<object>)Of("cleric", level, s => s["subclass"] = "life-domain").Sheet["grantedSpells"]).Select(x => x.ToString()!).ToList();
        Assert.Equal(["bless", "cure-wounds", "gentle-repose", "restoration"], Granted(3).Order());
        Assert.Contains("revivify", Granted(5));
        Assert.DoesNotContain("death-ward", Granted(5));

        // One of the draconic spells of each level is that of the dragon.
        var (sheet, evaluation) = Of("sorcerer", 5, s => s["choice__draconic__dragon-ancestor"] = Of("Brass, Gold, or Red"));
        Assert.Equal(["burning-hands", "elemental-blade", "fear", "heat-metal"], ((IEnumerable<object>)sheet["grantedSpells"]).Select(x => x.ToString()).Order());
        Assert.Equal(6, Uses(evaluation, "sorcery-points"));
        Assert.Equal(16, YamlValues.GetInt(sheet, "armorClass")); // 13 and Dexterity 3, without armor
    }

    [Fact]
    public void ClassOptions_AreCounted_AndNeedTheirLevel()
    {
        Assert.Equal(new Dictionary<string, int> { ["Augment Effect"] = 13, ["Eldritch Invocation"] = 31, ["Metamagic"] = 14, ["Stratagem"] = 14, ["Witch Implement"] = 7 },
            _registry.GetEntries("bfrd", "class-option").GroupBy(e => (string)e.Properties["kind"]).ToDictionary(g => g.Key, g => g.Count()));

        var (_, evaluation) = Of("warlock", 5, s => s["classOptions"] = Of("eldritch-sight", "mire-the-mind", "armor-of-shadows"));
        Assert.Empty(evaluation.Violations);
        Assert.Contains(evaluation.FreeCastings, f => f is { SpellId: "detect-magic", Counter: null }); // as often as you wish
        Assert.Contains(evaluation.FreeCastings, f => f is { SpellId: "slow", Counter.Max: 1 });

        Assert.Contains(Of("warlock", 5, s => s["classOptions"] = Of("lifedrinker")).Evaluation.Violations, v => v.FieldKey == "classOptions"); // 11th level
        Assert.Contains(Of("warlock", 5, s => s["classOptions"] = Of("careful-spell")).Evaluation.Violations, v => v.FieldKey == "classOptions"); // a sorcerer's
        Assert.Contains(Of("sorcerer", 2, s => s["classOptions"] = Of("careful-spell", "distant-spell", "subtle-spell")).Evaluation.Violations, v => v.FieldKey == "classOptions"); // two at this level
        Assert.Equal(new Dictionary<int, int?> { [1] = 0, [2] = 2, [6] = 3, [13] = 4 }, new[] { 1, 2, 6, 13 }.ToDictionary(l => l, l => Of("witch", l).Evaluation.ListLimits["classOptions"]));
    }

    [Fact]
    public void WhereAClassesMagicComesFrom()
    {
        // A theurge has two sources, and a bard may take some spells and any ritual from the others.
        Assert.Empty(Of("theurge", 1, s => (s["cantrips"], s["spells"]) = (Of("fire-bolt", "sacred-flame"), Of("magic-missile", "bless"))).Evaluation.Violations);
        Assert.Contains(Of("theurge", 1, s => s["cantrips"] = Of("eldritch-blast", "druidcraft")).Evaluation.Violations, v => v.FieldKey == "cantrips");
        Assert.Empty(Of("bard", 1, s => s["spells"] = Of("magic-missile", "bless")).Evaluation.Violations);
        Assert.Contains(Of("sorcerer", 1, s => s["spells"] = Of("bless")).Evaluation.Violations, v => v.FieldKey == "spells");
    }

    [Theory]
    [InlineData("barbarian", 1, "rage", 2)]
    [InlineData("barbarian", 12, "rage", 5)]
    [InlineData("bard", 1, "bardic-inspiration", 3)]
    [InlineData("cleric", 13, "cleric-channel-divinity", 3)]
    [InlineData("druid", 6, "wild-shape", 2)]
    [InlineData("monk", 2, "technique-points", 3)]
    [InlineData("monk", 3, "technique-points", 5)]
    [InlineData("monk", 8, "technique-points", 9)]
    [InlineData("monk", 9, "technique-points", 9)]
    [InlineData("paladin", 5, "lay-on-hands", 25)]
    [InlineData("paladin", 18, "paladin-channel-divinity", 3)]
    [InlineData("theurge", 13, "spell-synthesis", 2)]
    [InlineData("vanguard", 5, "war-banner", 3)]
    [InlineData("warlock", 3, "pact-magic", 2)]
    [InlineData("warlock", 17, "pact-magic", 4)]
    public void AFeatureHasTheUsesOfItsTable(string id, int level, string key, int uses) => Assert.Equal(uses, Uses(Of(id, level).Evaluation, key));

    [Fact]
    public void UnarmoredDefense_AndTheProficienciesOfAFeature_Count()
    {
        Assert.Equal(16, YamlValues.GetInt(Of("barbarian", 1).Sheet, "armorClass")); // 13 and Constitution; Dexterity doesn't count
        Assert.Equal(16, YamlValues.GetInt(Of("monk", 1).Sheet, "armorClass"));

        // "If you are already proficient, double your PB instead."
        SkillScore Intimidation(params string[] picked) => Of("barbarian", 3, s => s["choice__barbarian__class-skills"] = Of(picked)).Evaluation.Skills.Single(s => s.Key == "intimidation");
        Assert.True(Intimidation("athletics", "nature") is { Proficient: true, Expert: false });
        Assert.True(Intimidation("intimidation", "nature").Expert);
        Assert.DoesNotContain(Of("barbarian", 20).Evaluation.Counters, c => c.Feature.Uses!.Key == "rage"); // unlimited
    }

    private static IEnumerable<IReadOnlyDictionary<string, object>> Rows(object? rows) => ((rows as IEnumerable<object>) ?? []).OfType<IReadOnlyDictionary<string, object>>();

    // ---- Equipment ----

    [Fact]
    public void Equipment_CountsMatchTheTables()
    {
        var things = _registry.GetEntries("bfrd", "equipment").ToList();
        Assert.Equal(37 + 5, things.Count(e => e.Tags.Contains("weapons")));
        Assert.Equal(5, things.Count(e => e.Tags.Contains("firearms")));
        Assert.Equal(14, things.Count(e => e.Tags.Contains("armor")));
        Assert.Equal(7, things.Count(e => e.Tags.Contains("equipment packs")));
        Assert.Equal(201, things.Count);
        Assert.All(things, e => Assert.NotEqual("", e.Properties["cost"]));

        // What these say was cut in the wrong place once: by a table beside it, a bullet without an indent, and a page.
        Assert.EndsWith("sealing wax, and soap.", Entry("equipment", "diplomats-pack").Description);
        Assert.Contains("spills out of the cauldron in a 10-foot-radius", Entry("equipment", "hanging-cauldron").Description);
        Assert.Contains("\n\n**Hurl.**", Entry("equipment", "trebuchet").Description);
        Assert.Contains("**Capacity:** 1 cubic foot, or 30 lb.", Entry("equipment", "backpack").Description);
        Assert.Equal(1.5, Convert.ToDouble(Entry("equipment", "crossbow-bolts").Properties["weight"]));
    }

    [Fact]
    public void WeaponsAndArmor_CountOnTheSheet()
    {
        SheetEvaluation Carrying(string cls, params string[] items) => Of(cls, 1, s => s["inventory"] = items.Select(object (i) => $"{i}|equipped:1").ToList()).Evaluation;
        SheetAction Attack(string cls, string weapon) => Carrying(cls, weapon).Actions.Single(a => a.Entry.Id == weapon);

        // Strength and Dexterity are +3, and the proficiency bonus +2.
        Assert.Equal(5, Attack("fighter", "longsword").AttackBonus);
        Assert.Equal(3, Attack("wizard", "longsword").AttackBonus);
        Assert.Equal(5, Attack("rogue", "rapier").AttackBonus); // "Martial weapons with the Finesse property"
        Assert.Equal(3, Attack("rogue", "greatsword").AttackBonus);
        Assert.Equal(5, Attack("monk", "shortsword").AttackBonus);
        Assert.Equal(5, Attack("fighter", "musket").AttackBonus);

        int ArmorClass(string cls, params string[] items) => Carrying(cls, items).ArmorClass!.Total;
        Assert.Equal(18, ArmorClass("fighter", "chain-mail", "shield"));
        Assert.Equal(16, ArmorClass("fighter", "scale-mail")); // no more than 2 of Dexterity
        Assert.Equal(15, ArmorClass("fighter", "studded-leather-armor"));
        Assert.Equal(18, ArmorClass("barbarian", "shield")); // and without armor, a shield still helps
        Assert.Equal(15, ArmorClass("monk", "shield"));      // but not a monk's defense
    }

    [Fact]
    public void MagicItems_HaveTheirFacts_AndTheirOwnTables()
    {
        var items = _registry.GetEntries("bfrd", "magic-item").ToList();
        Assert.Equal(208, items.Count);
        Assert.Equal(["Armor", "Potion", "Ring", "Rod", "Scroll", "Staff", "Wand", "Weapon", "Wondrous Item"], items.Select(i => (string)i.Properties["category"]).Distinct().Order());

        var sword = Entry("magic-item", "sword-of-sharpness").Properties;
        Assert.Equal(("Any Sword That Deals Slashing Damage", "Very Rare", "60,000 gp", true), (sword["appliesTo"], sword["rarity"], sword["cost"], sword["attunement"]));
        Assert.Equal("5,000 gp + armor base cost", Entry("magic-item", "armor-of-resistance").Properties["cost"]);
        Assert.StartsWith("*Requires Attunement by a Dwarf*", Entry("magic-item", "dwarven-thrower").Description);

        // These tables stand on a page with other items.
        Assert.Contains("| 10 | The rear hatch unseals and opens. | The rear hatch closes and seals. |", Entry("magic-item", "apparatus-of-the-crab").Description);
        Assert.Contains("| 97–00 | Portable ram |", Entry("magic-item", "robe-of-useful-items").Description);
        Assert.Contains("| 01–05 | You cast slow. |", Entry("magic-item", "wand-of-wonder").Description);
        Assert.DoesNotContain(items, i => i.Id is "wind-fan" or "ammunition-1-2-or-3" && i.Description.Contains("Lever", StringComparison.Ordinal));

        Assert.Equal(18, Of("monk", 1, s => s["inventory"] = Of("cloak-of-protection|equipped:1", "ring-of-protection|equipped:1")).Evaluation.ArmorClass!.Total);
    }

    [Fact]
    public void Rules_AreCutWhereSomebodyWouldLookThemUp()
    {
        var rules = _registry.GetEntries("bfrd", "rule").ToList();
        Assert.All(rules, r => Assert.False(string.IsNullOrWhiteSpace(r.Description), r.Id));
        Assert.Equal(18, rules.Count(r => "Skills".Equals(r.Properties["category"])));

        // A part of a spell, of a stat block and of an adventure can have one name.
        Assert.Contains("Darkvision", Entry("rule", "senses-stat-block").Description);
        Assert.NotEqual(Entry("rule", "senses").Description, Entry("rule", "senses-stat-block").Description);
        Assert.Contains("5 feet of a hostile creature", Entry("rule", "description-spell").Description);

        // A box goes on in the next column, and tables stand beside, above or below their text.
        Assert.EndsWith("but not both", Entry("rule", "advantage-and-disadvantage").Description);
        Assert.Contains("| Plate | 1,500 gp | 18 | 65 lb. |", Entry("rule", "armor-types-proficiencies").Description);
        Assert.Contains("| 30 | 155,000 |", Entry("rule", "challenge-rating-stat-block").Description);
        Assert.Contains("| 20 | The NPC does as asked, accepting major risk or sacrifice. |", Entry("rule", "make-the-check").Description);
        Assert.Contains("| 96–100 | I’ve discovered", Entry("rule", "dread-effects").Description);
        Assert.Contains("| Thor, god of thunder, strength, and war | Tempest, War | Hammer |", Entry("lore", "norse-pantheon").Description);
        Assert.Contains(_registry.GetEntries("bfrd", "language"), l => l.Name == "Common");
    }

    [Fact]
    public void Hazards_SayWhatSetsThemOff_AndRollTheirSaves()
    {
        var hazards = _registry.GetEntries("bfrd", "hazard").ToList();
        Assert.Equal(18, hazards.Count);
        Assert.All(hazards, h => Assert.All(["trigger", "effect", "resolution"], part => Assert.DoesNotMatch(@"[a-z]\n\n", (string)h.Properties[part])));

        var system = _loader.GetDefinition("bfrd")!;
        var type = system.EntityTypes.Single(t => t.Type == "hazard");
        var roof = HazardNumbers.For(Entry("hazard", "collapsing-roof"), type, null);
        Assert.Equal(("4d10", "bludgeoning"), HazardNumbers.Damage(roof, type.Hazard!).Select(d => (d.Dice, d.Type)).Single());
        Assert.Equal("15", Convert.ToString(roof["saveDc"]));
        Assert.Equal("18", Convert.ToString(HazardNumbers.GuideRow("12", system, "Deadly")!["saveDc"]));
    }

    // ---- What the table reads ----

    [Fact]
    public void Spells_CarryWhatTheyRoll()
    {
        Assert.Equal(new Dictionary<string, object> { ["save"] = "dex", ["damage"] = "8d6", ["damageType"] = "Fire", ["onSave"] = "half", ["perSlot"] = "1d6" }, Entry("spell", "fireball").Properties["use"]);
        var bolt = (IReadOnlyDictionary<string, object>)Entry("spell", "fire-bolt").Properties["use"];
        Assert.Equal("ranged", bolt["attack"]);
        Assert.Equal("4d10", ((IReadOnlyDictionary<string, object>)bolt["atLevels"])["17"]);
    }

    [Fact]
    public void ACreature_HasTheNumbersAndTheSectionsOfItsStatBlock()
    {
        var goblin = Entry("monster", "goblin").Properties;
        Assert.Equal((15L, 12L, 4L, -1L, 9L, 14L), (goblin["armorClass"], goblin["hitPoints"], goblin["dexterity"], goblin["wisdom"], goblin["perception"], goblin["stealth"]));
        Assert.False(goblin.ContainsKey("skills")); // 9 and 14 are its Wisdom and Dexterity, no more

        var aboleth = Entry("monster", "aboleth").Properties;
        Assert.Equal("Perception +10", aboleth["skills"]);
        Assert.Equal(5900L, aboleth["xp"]);
        Assert.Equal(new[] { "Detect", "Swim", "Slime Drain (Costs 2 Actions)" }, ((IEnumerable<object>)aboleth["legendaryActions"]).Select(a => ((IReadOnlyDictionary<string, object>)a)["name"]));
    }

    [Fact]
    public void EveryLineageAndHeritage_BuildsACharacter_WithTheSkillsItGives()
    {
        Assert.Equal(["beastkin", "dwarf", "elf", "human", "orc", "smallfolk"], _registry.GetEntries("bfrd", "lineage").Select(e => e.Id).Order());
        Assert.Equal(["cosmopolitan", "cottage", "diaspora", "grove", "nomadic", "slayer", "stone", "supplicant", "wildlands"], _registry.GetEntries("bfrd", "heritage").Select(e => e.Id).Order());

        var given = new Dictionary<string, string?>
        {
            ["cosmopolitan"] = "history", ["cottage"] = "nature", ["diaspora"] = "history", ["grove"] = null, ["nomadic"] = "survival", ["slayer"] = "intimidation", ["stone"] = null, ["supplicant"] = "insight", ["wildlands"] = "animal-handling"
        };
        foreach (var (heritage, skill) in given)
        {
            var (_, evaluation) = Build(1, s =>
            {
                Fighter(s);
                (s["lineage"], s["heritage"]) = ("elf", heritage);
                foreach (var key in s.Keys.Where(k => k.StartsWith("choice__human", StringComparison.Ordinal) || k.StartsWith("choice__cottage", StringComparison.Ordinal)).ToList()) s.Remove(key);
                s["choice__soldier__background-skills"] = Of("medicine", heritage == "nomadic" ? "athletics" : "survival");
                s["choice__fighter__class-skills"] = Of("acrobatics", "perception");
                if (heritage == "cottage") s["choice__cottage__homesteader"] = Of("nature");
                if (heritage == "supplicant") s["choice__supplicant__supplicant"] = Of("insight");
            });

            AssertClean(evaluation);
            if (skill != null) Assert.True(evaluation.Skills.Single(s => s.Key == skill).Proficient, heritage);
        }
    }

    [Fact]
    public void ANaturalAdaptation_IsChosen_AndCounts()
    {
        (Dictionary<string, object> Sheet, SheetEvaluation Evaluation) With(string lineage, string adaptation) => Build(1, s =>
        {
            Fighter(s);
            s["lineage"] = lineage;
            foreach (var key in s.Keys.Where(k => k.StartsWith("choice__human", StringComparison.Ordinal)).ToList()) s.Remove(key);
            s["choice__beastkin__animal-instinct"] = Of("survival");
            s["choice__soldier__background-skills"] = Of("medicine", "athletics");
            s["choice__fighter__class-skills"] = Of("acrobatics", "perception");
            s[$"choice__{lineage}__natural-adaptation"] = Of(adaptation);
        });

        var gnome = With("smallfolk", "Gnomish");
        Assert.Contains("minor-illusion", ((IEnumerable<object>)gnome.Sheet["grantedSpells"]).Select(x => x.ToString()));
        Assert.Equal(60, Convert.ToInt32(gnome.Evaluation.Derived.GetValueOrDefault("darkvision") ?? gnome.Sheet["darkvision"]));
        Assert.Equal("Small", gnome.Sheet["size"]);
        Assert.Equal(1, Uses(gnome.Evaluation, "grounded"));

        Assert.Contains(With("beastkin", "Sturdy").Evaluation.Features, f => f.Name == "Natural Adaptation: Sturdy");
    }

    [Fact]
    public void EverySpellAndCreatureOfTheDocument_IsThere()
    {
        Assert.Equal(316, _registry.GetEntries("bfrd", "spell").Count());
        Assert.Equal(360, _registry.GetEntries("bfrd", "monster").Count());

        // The first spell stands higher on its page than the title, and was once read as the end of Acid Splash.
        Assert.Equal("Abjuration", Entry("spell", "aid").Properties["school"]);
        Assert.DoesNotContain("Casting Time", Entry("spell", "acid-splash").Description);
    }

    [Fact]
    public void ACreature_HasTheNameItIsCalledBy_NotTheOneItIsSortedUnder()
    {
        var names = _registry.GetEntries("bfrd", "monster").Select(e => e.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "Dire Wolf", "Giant Centipede", "Giant Wolf Spider", "Swarm of Bats", "War Horse" }, names);
        Assert.DoesNotContain(names, n => n.Contains(','));
    }

    [Fact]
    public void ACreature_HasTheProficiencyBonusOfItsChallengeRating()
    {
        Assert.Equal((2L, 4L, 9L), (Entry("monster", "goblin").Properties["proficiencyBonus"], Entry("monster", "aboleth").Properties["proficiencyBonus"], Entry("monster", "tarrasque").Properties["proficiencyBonus"]));
    }

    [Fact]
    public void AResistanceToNonmagicalAttacks_IsNotOneToEveryAttack()
    {
        var ghost = ((IEnumerable<object>)Entry("monster", "ghost").Properties["resistances"]).Select(r => r.ToString()).ToList();
        Assert.Contains("bludgeoning, piercing, and slashing from nonmagical attacks", ghost);
        Assert.Contains("fire", ghost);
        Assert.DoesNotContain("bludgeoning", ghost);
    }

    private static int Uses(SheetEvaluation evaluation, string key) => evaluation.Counters.Single(c => c.Feature.Uses!.Key == key).Max;

    private static List<string> Features(SheetEvaluation evaluation) => evaluation.Features.Select(f => f.Name).ToList();

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("bfrd", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("bfrd", type);
    }
}
