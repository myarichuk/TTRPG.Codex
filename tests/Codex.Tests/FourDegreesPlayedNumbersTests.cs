using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Numbers simulated players of Four Degrees found wrong or missing at the table, on the generated <c>rules-core</c> pack. Each expected number is worked out here from the sentence of the pack's
/// own entry, named beside it.
/// </summary>
public class FourDegreesPlayedNumbersTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private SystemDefinition _system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine(string? culture = null) => new(culture == null ? _system : _system.Localize(culture), new PackResolver(_registry));

    private Dictionary<string, object> Character(string cls, int level, params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var (key, value) in new[] { ("str", 4L), ("dex", 1L), ("con", 2L), ("int", 3L), ("wis", 1L), ("cha", 0L) }) sheet[SheetRuleEngine.BasePrefix + key] = value;
        sheet["inventory"] = inventory.Cast<object>().ToList();
        return sheet;
    }

    private static Dictionary<string, object> With(Dictionary<string, object> sheet, string field, params string[] ids)
    {
        sheet[field] = ids.Cast<object>().ToList();
        return sheet;
    }

    private double Derived(Dictionary<string, object> sheet, string key)
    {
        var evaluation = Engine().Recompute(sheet);
        return Convert.ToDouble(evaluation.Derived.TryGetValue(key, out var value) ? value : sheet[key]);
    }

    // ---- Saves ----

    [Theory]
    [InlineData("en", "Fortitude", "Reflex", "Will")]
    [InlineData("ru", null, null, null)]
    [InlineData("he", null, null, null)]
    public void ThereAreThreeSaves_NamedAsTheGameNamesThem(string culture, string? con, string? dex, string? wis)
    {
        var saves = Engine(culture).Recompute(Character("fighter-class", 1)).SavingThrows.ToDictionary(s => s.Key, s => s.Label);

        Assert.Equal(new[] { "con", "dex", "wis" }, saves.Keys.Order());
        if (con != null) Assert.Equal((con, dex, wis), (saves["con"], saves["dex"], saves["wis"]));
        else Assert.All(saves, s => Assert.NotEqual(_system.Attributes.Single(a => a.Key == s.Key).SaveLabel, s.Value));
    }

    // ---- What feats say only in words ----

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void Toughness_AddsTheLevelToHitPoints(int level)
    {
        // toughness: "Increase your maximum Hit Points by your level."
        Assert.Equal(level, Derived(With(Character("fighter-class", level), "feats", "toughness"), "HP_Max") - Derived(Character("fighter-class", level), "HP_Max"));
    }

    [Theory]
    [InlineData("fighter", 2, "fighter-dedication", "fighter-resiliency")]
    [InlineData("fighter", 3, "fighter-dedication", "fighter-resiliency", "basic-maneuver")]
    [InlineData("ranger", 2, "ranger-dedication", "ranger-resiliency", "toughness")] // a feat that is not the archetype's does not count
    public void AnArchetypesResiliency_AddsThreeHitPoints_ForEachOfItsFeats(string archetype, int counted, params string[] feats)
    {
        // "You gain 3 additional Hit Points for each fighter archetype class feat you have", the feat itself and the dedication among them.
        var without = feats.Where(f => f != archetype + "-resiliency").ToArray();
        Assert.Equal(3 * counted, Derived(With(Character("wizard-class", 6), "classFeats", feats), "HP_Max") - Derived(With(Character("wizard-class", 6), "classFeats", without), "HP_Max"));
    }

    [Theory]
    [InlineData("ancestryFeats", "scar-thick-skin", "endBleed")] // "reduced from 15 to 10, or from 10 to 5"
    [InlineData("heritage", "fire-resistant-goblin", "endFire")]
    public void WhatMakesPersistentDamageEasierToEnd_TakesFiveOffItsCheck(string field, string entry, string key)
    {
        var character = Character("fighter-class", 5);
        Assert.Equal(0, Derived(character, key));
        if (field == "heritage") character[field] = entry;
        else character = With(character, field, entry);

        Assert.Equal(-5, Derived(character, key));
    }

    [Fact]
    public void Fleet_AddsFiveFeet()
    {
        // fleet: "Your Speed increases by 5 feet."
        Assert.Equal(5, Derived(With(Character("fighter-class", 3), "feats", "fleet"), "speed") - Derived(Character("fighter-class", 3), "speed"));
    }

    [Fact]
    public void AMulticlassDedication_TrainsTheSpellNumbers_OnTheArchetypesOwnAttribute()
    {
        var plain = Engine().Recompute(Character("fighter-class", 2));
        Assert.False(plain.Shows(_system.SheetRules!.Ranked.Single(l => l.Key == "spellDc"), "spellDc"));

        // wizard-dedication: "You're trained in the spell attack modifier and spell DC statistics. Your key spellcasting attribute for wizard archetype spells is Intelligence". 10 + 2 (level) + 2 (trained) + 3.
        var wizardly = Engine().Recompute(With(Character("fighter-class", 2), "feats", "wizard-dedication"));
        Assert.True(wizardly.Shows(_system.SheetRules!.Ranked.Single(l => l.Key == "spellDc"), "spellDc"));
        Assert.Equal(17, Convert.ToInt32(wizardly.Derived["spellDc"]));
        Assert.Equal(7, Convert.ToInt32(wizardly.Derived["spellAttack"]));
    }

    // ---- Initiative ----

    [Fact]
    public void Initiative_IsPerception_AndWhatRaisesInitiativeAloneIsAddedToTheRollOnly()
    {
        var plain = Character("fighter-class", 1);
        var quick = With(Character("fighter-class", 1), "feats", "incredible-initiative");
        int Bonus(Dictionary<string, object> sheet) => TableInitiative.Bonus(_system, Engine(), () => sheet);

        // A 1st-level fighter is an expert in Perception: 1 (level) + 4 (expert) + 1 (Wisdom).
        Assert.Equal(6, Bonus(plain));
        // incredible-initiative: "+2 circumstance bonus to initiative rolls".
        Assert.Equal(8, Bonus(quick));
        Assert.Equal(Derived(plain, "perception"), Derived(quick, "perception"));
        // battlefield surveyor (fighter, 7th level): the same type of bonus, so the two do not add up. Perception is a master's by then: 7 + 6 + 1.
        Assert.Equal(16, Bonus(Character("fighter-class", 7)));
        Assert.Equal(16, Bonus(With(Character("fighter-class", 7), "feats", "incredible-initiative")));
    }

    // ---- Strikes ----

    /// <summary>A creature has the Strikes its stat block prints, and its saves are named as the block names them.</summary>
    [Fact]
    public void ACreature_HasNoFistOfItsOwn_AndItsSavesHaveNames()
    {
        var sheet = new Dictionary<string, object> { [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod, ["str"] = 3L, ["saveCon"] = 6L };

        Assert.DoesNotContain(Engine().Evaluate(sheet).Actions, a => a.Entry.Id == "fist");
        Assert.Equal("Fortitude", Assert.Single(Engine().Printed(sheet), n => n.Key == "saveCon").Label);
        Assert.Equal("Спасбросок Стойкости", Assert.Single(Engine("ru").Printed(sheet), n => n.Key == "saveCon").Label);
    }

    [Fact]
    public void EmptyHands_StrikeWithTheFist()
    {
        // unarmed-attacks: "You can Strike with your fist or another body part".
        Assert.Equal("1d4+4", Assert.Single(Engine().Recompute(Character("fighter-class", 1)).Actions, a => a.Entry.Id == "fist").Damage);
        Assert.Equal(new[] { "longsword" }, Engine().Recompute(Character("fighter-class", 1, "longsword|equipped:1")).Actions.Select(a => a.Entry.Id));
    }

    private SheetAction[] Strikes(string weapon, int str, int dex, params (string Condition, int Value)[] held)
    {
        var sheet = Character("fighter-class", 1, weapon + "|equipped:1");
        (sheet[SheetRuleEngine.BasePrefix + "str"], sheet[SheetRuleEngine.BasePrefix + "dex"]) = ((long)str, (long)dex);
        foreach (var (condition, value) in held) sheet[SheetConditions.DefaultKey(condition)] = value;
        return Engine().Recompute(sheet).Actions.Where(a => a.Entry.Id == weapon).ToArray();
    }

    [Fact]
    public void AMeleeWeaponThatCanBeThrown_IsASecondRow_MadeWithDexterity_AndStrengthOnTheDamage()
    {
        // hatchet: melee, thrown 10 ft.; an expert fighter at level 1 (+5)
        var strikes = Strikes("hatchet", 4, 1);

        Assert.Equal(new[] { (null, "melee", (int?)9, "1d6+4"), ("thrown", "ranged", (int?)6, "1d6+4") }, strikes.Select(s => (s.Way, s.Attack!, s.AttackBonus, s.Damage!)));
        Assert.Null(Assert.Single(Strikes("longsword", 4, 1)).Way);
        // A javelin is a ranged weapon already.
        Assert.Null(Assert.Single(Strikes("javelin", 4, 1)).Way);
    }

    [Theory]
    [InlineData("longsword", 4, 1, "Enfeebled", 7, "1d8+2")]  // made with Strength: both lose 2
    [InlineData("rapier", 4, 3, "Enfeebled", 8, "1d6+2")]     // finesse goes over to Dexterity, the damage stays Strength's
    [InlineData("rapier", 1, 4, "Clumsy", 7, "1d6+1")]        // made with Dexterity
    [InlineData("longsword", 4, 1, "Clumsy", 9, "1d8+4")]
    [InlineData("longbow", 4, 1, "Enfeebled", 6, "1d8")]
    [InlineData("longbow", 4, 1, "Clumsy", 4, "1d8")]         // one status penalty, not two
    public void EnfeebledAndClumsy_ReachTheAttacksMadeWithTheirAttribute(string weapon, int str, int dex, string condition, int attack, string damage)
    {
        var strike = Strikes(weapon, str, dex, (condition, 2))[0];
        Assert.Equal((attack, damage), (strike.AttackBonus!.Value, strike.Damage));
    }

    [Fact]
    public void EnfeebledBesideFrightened_IsTheWorseStatusPenalty_NotBoth()
    {
        var strike = Strikes("longsword", 4, 1, ("Enfeebled", 2), ("Frightened", 1))[0];
        Assert.Equal((7, "1d8+2"), (strike.AttackBonus!.Value, strike.Damage));
    }

    private SheetAction Strike(string weapon, int level = 1) => Engine().Recompute(Character("fighter-class", level, weapon + "|equipped:1")).Actions.Single(a => a.Entry.Id == weapon);

    [Fact]
    public void ATwoHandWeapon_OffersItsBiggerDie()
    {
        // bastard-sword: "two-hand d12".
        var strike = Strike("bastard-sword");
        Assert.Equal("1d8+4", strike.Damage);
        Assert.Equal(("two-handed", "1d12+4"), Assert.Single(strike.Alternatives.Select(a => (a.Key, a.Value))));
        Assert.Empty(Strike("longsword").Alternatives);
    }

    [Theory]
    [InlineData("longsword", "2*(1d8+4)")]      // critical-hits: double damage
    [InlineData("rapier", "2*(1d6+4)+1d8")]     // deadly d8: "Roll this after doubling the weapon's damage"
    [InlineData("greatpick", "2*(1d12+4)+1d12")] // fatal d12: the die becomes a d12, and one more is added
    public void ACriticalHit_DoublesTheWholeDamage_AndAddsTheWeaponsOwnDice(string weapon, string expected)
    {
        var strike = Strike(weapon);
        Assert.Equal(expected, CriticalDamage.Of(_system, strike.Damage!, strike.CriticalDice));
    }

    [Theory]
    [InlineData(1, "1d10")] // no rune or striking: one die
    [InlineData(2, "1d10")]
    [InlineData(3, "2d10")] // greater striking: "This increases to two dice"
    [InlineData(4, "3d10")] // major striking: "and to three dice"
    public void DeadlyDice_GrowWithTheStrikingRune(int weaponDice, string expected) =>
        Assert.Equal(expected, CriticalDamage.Of(_system, new[] { "deadly-d10" }, null, weaponDice).Extra);

    [Fact]
    public void AStatBlocksDeadlyDice_AreAsPrinted() =>
        Assert.Equal("2d10", CriticalDamage.Of(_system, new[] { "deadly-2d10", "reach-10" }, null).Extra);

    [Fact]
    public void ASystemThatRollsTheDiceTwice_LeavesTheBonusAlone()
    {
        var srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        Assert.Equal("4d6+3+2d8", CriticalDamage.Of(srd, "2d6+3+1d8"));
    }
}
