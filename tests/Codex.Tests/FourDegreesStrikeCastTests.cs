using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The Strike's damage and the Cast actions of the Four Degrees character sheet, on the generated <c>rules-core</c> pack. The expected numbers are worked out here from the rules the pack's entries state
/// (rules <c>damage-rolls</c>, <c>weapon-traits</c> propulsive and thrown, <c>spell-slots</c>, <c>focus-spells</c>; the class rows of weapon specialization), not read back from the system file.
/// </summary>
public class FourDegreesStrikeCastTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesStrikeCastTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new PackResolver(_registry));

    private Dictionary<string, object> Character(string cls, string? subclass, int level, long str, long dex, long cha, params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" })
        {
            sheet[SheetRuleEngine.BasePrefix + key] = key switch { "str" => str, "dex" => dex, "cha" => cha, _ => 0L };
        }

        sheet["inventory"] = inventory.Cast<object>().ToList();
        return sheet;
    }

    private static List<string> Problems(SheetEvaluation evaluation) =>
        evaluation.Violations.Select(v => $"violation {v.Key}: {v.Message}").Concat(evaluation.Warnings.Select(v => $"warning {v.Key}: {v.Message}")).ToList();

    private SheetAction Strike(Dictionary<string, object> sheet, string weapon)
    {
        var evaluation = Engine().Recompute(sheet);
        // A Strength of -2 at 1st level (the weak character above) is outside the book's -1 to +4: the range warning is the only thing that may be said.
        // A fighter of 5th level or more has an open weapon group pick (Fighter Weapon Mastery, Weapon Legend): a notice, and these numbers are the category ranks without it (FourDegreesWeaponGroupTests has the picks).
        var fighterGroupKeys = new[] { "choice__fighter-class__weapon-mastery-group", "choice__fighter-class__weapon-legend-group" };
        Assert.Empty(evaluation.Violations);
        Assert.Empty(evaluation.Warnings.Where(w => w.Key != SheetRuleEngine.AttributeRangeKey
            && !(w.Key == SheetRuleEngine.ChoicePendingKey && fighterGroupKeys.Contains(w.FieldKey))).Select(w => $"warning {w.Key}: {w.Message}"));
        return evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);
    }

    // A focus spell of the pack, picked by id (the druid order's cornucopia; its kind is checked in the test that casts it).
    private string FocusSpell() => "cornucopia";

    // ---- Strike damage ----

    [Fact]
    public void AMeleeStrike_AddsTheStrengthModifierToDamage_EvenForAFinesseWeaponWithABetterDexterity()
    {
        // damage-rolls: melee damage is the die plus the Strength modifier. The longsword is a melee weapon of 1d8; the dagger is a finesse weapon, and its attack takes the better attribute but its damage still takes Strength.
        var sheet = Character("fighter-class", null, 1, str: 3, dex: 4, cha: 0, "longsword|equipped:1", "dagger|equipped:1");

        Assert.Equal("1d8+3", Strike(sheet, "longsword").Damage);
        Assert.Equal("1d4+3", Strike(sheet, "dagger").Damage);
    }

    [Fact]
    public void AMeleeStrike_AddsANegativeStrengthModifierToo()
    {
        var sheet = Character("fighter-class", null, 1, str: -1, dex: 0, cha: 0, "longsword|equipped:1");

        Assert.Equal("1d8-1", Strike(sheet, "longsword").Damage);
    }

    [Fact]
    public void ARangedStrike_FollowsTheRulesOfThrownPropulsiveAndPlainRangedWeapons()
    {
        // damage-rolls and weapon-traits: a plain ranged weapon (longbow) adds no attribute; a thrown ranged weapon (javelin, dart) adds the full Strength modifier;
        // a propulsive weapon (sling) adds half a positive Strength modifier, rounded down (game-conventions), and the full modifier when it is negative.
        var sheet = Character("fighter-class", null, 1, str: 3, dex: 4, cha: 0, "longbow|equipped:1", "javelin|equipped:1", "dart|equipped:1", "sling|equipped:1");

        Assert.Equal("1d8", Strike(sheet, "longbow").Damage);
        Assert.Equal("1d6+3", Strike(sheet, "javelin").Damage);
        Assert.Equal("1d4+3", Strike(sheet, "dart").Damage);
        Assert.Equal("1d6+1", Strike(sheet, "sling").Damage);

        var weak = Character("fighter-class", null, 1, str: -2, dex: 4, cha: 0, "sling|equipped:1", "longbow|equipped:1", "javelin|equipped:1");
        Assert.Equal("1d6-2", Strike(weak, "sling").Damage);
        Assert.Equal("1d8", Strike(weak, "longbow").Damage);
        Assert.Equal("1d6-2", Strike(weak, "javelin").Damage);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    public void APropulsiveWeapon_AddsHalfAPositiveStrengthModifierRoundedDown(int strength, int added)
    {
        var sheet = Character("fighter-class", null, 1, str: strength, dex: 0, cha: 0, "sling|equipped:1");

        var damage = Strike(sheet, "sling").Damage;
        Assert.Equal(added == 0 ? "1d6" : $"1d6+{added}", damage);
    }

    // ---- Weapon specialization ----

    [Fact]
    public void WeaponSpecialization_AddsTwoToExpertRankDamage_AndGreaterSpecializationDoublesIt_AndMasterRankIsWorthMore()
    {
        // The fighter is expert in simple and martial weapons from the first level, trained in advanced weapons. Weapon specialization (fighter level 7) gives 2 for an expert, 3 for a master, 4 for a legendary;
        // the greater one (level 15) makes it 4, 6 and 8. Weapon Legend (level 13) makes the fighter a master in simple and martial weapons and an expert in advanced ones.
        string Damage(int level, string weapon) => Strike(Character("fighter-class", null, level, str: 3, dex: 0, cha: 0, $"{weapon}|equipped:1"), weapon).Damage!;

        Assert.Equal("1d8+3", Damage(6, "longsword"));        // before the feature
        Assert.Equal("1d8+5", Damage(7, "longsword"));        // expert: +3 Strength, +2
        Assert.Equal("1d8+6", Damage(13, "longsword"));       // master (Weapon Legend): +3, +3
        Assert.Equal("1d8+9", Damage(15, "longsword"));       // master, greater specialization: +3, +6
        Assert.Equal("1d8+11", Damage(19, "longsword"));      // legendary (Versatile Legend), greater specialization: +3, +8
        Assert.Equal("1d8+9", Damage(19, "dwarven-waraxe"));  // advanced weapons are master then: +3, +6
        Assert.Equal("1d8+3", Damage(7, "dwarven-waraxe"));   // advanced weapons: trained only, so specialization adds nothing yet
        Assert.Equal("1d8+5", Damage(13, "dwarven-waraxe"));  // expert in advanced weapons after Weapon Legend: +3, +2
    }

    // ---- Cast ----

    private SheetEvaluation BardEvaluation(Dictionary<string, object>? sheet = null)
    {
        sheet ??= Bard();
        var evaluation = Engine().Recompute(sheet);
        Assert.Empty(Problems(evaluation));
        return evaluation;
    }

    private Dictionary<string, object> Bard()
    {
        // A level 3 bard (trained in spell attacks and spell DCs, worth level 3 + 2 = 5) with a Charisma modifier of +3: spell attack +8, spell DC 10 + 8 = 18. At level 3 the bard's table of spells
        // per day is "3/2": three 1st-rank slots and two 2nd-rank slots.
        var sheet = Character("bard-class", "maestro", 3, str: 0, dex: 0, cha: 3);
        sheet["spells"] = new List<object> { "charm", "spiritual-armament" };
        sheet["cantrips"] = new List<object> { "telekinetic-projectile", "guidance" };
        sheet["focusSpells"] = new List<object> { FocusSpell() };
        return sheet;
    }

    private static SheetAction Cast(SheetEvaluation evaluation, string spell) => evaluation.Actions.Single(a => a.Entry.Id == spell);

    [Fact]
    public void ARankedSpell_RollsTheSpellAttackOrShowsTheSpellDc_AndSpendsASlotOfItsRankOrHigher()
    {
        var evaluation = BardEvaluation();

        // A spell whose defense is AC is a spell attack roll, with the spell attack modifier; it has a rank of 2, so it spends a 2nd-rank slot (the bard's table has none higher).
        var attack = Cast(evaluation, "spiritual-armament");
        Assert.Equal("cast", attack.Source.Key);
        Assert.NotNull(attack.Attack);
        Assert.Equal(8, attack.AttackBonus);
        Assert.Null(attack.SaveAttribute);
        Assert.Equal(2, attack.Level);
        var slot = Assert.Single(attack.Costs);
        Assert.Equal(2, slot.Level);
        Assert.NotNull(slot.Slot);

        // A spell whose defense is Will asks for a Will save (Wisdom) against the spell DC. It has a rank of 1: a slot of the first rank or of the second.
        var save = Cast(evaluation, "charm");
        Assert.Null(save.Attack);
        Assert.Equal("wis", save.SaveAttribute);
        Assert.Equal(18, save.SaveDc);
        Assert.Equal(new[] { 1, 2 }, save.Costs.Select(c => c.Level).Order());
    }

    [Fact]
    public void ACantrip_SpendsNothing_AndAFocusSpell_SpendsAFocusPoint()
    {
        var evaluation = BardEvaluation();

        var cantrip = Cast(evaluation, "telekinetic-projectile");
        Assert.Equal("castCantrip", cantrip.Source.Key);
        Assert.Equal(0, cantrip.Level);
        Assert.NotNull(cantrip.Attack);
        Assert.Equal(8, cantrip.AttackBonus);
        Assert.Empty(cantrip.Costs);
        Assert.False(cantrip.Spends);

        Assert.Equal("focus", _registry.GetEntries(SystemId, "spell", Packs).Single(s => s.Id == FocusSpell()).Properties["kind"]);
        var focus = Cast(evaluation, FocusSpell());
        Assert.Equal("castFocus", focus.Source.Key);
        var cost = Assert.Single(focus.Costs);
        Assert.Equal("focusPoints", cost.Key);
        Assert.Equal("focusPoints_Max", cost.MaxKey);
        Assert.Equal(1, cost.Amount);
        Assert.Null(cost.Slot);
        Assert.True(focus.Spends);
    }

    [Fact]
    public void ACantripGrantedByAFeature_IsCastLikeACantrip_NotLikeARankedSpell()
    {
        // The list of granted spells holds all three kinds; each is cast the way its own kind is, so a granted cantrip spends no slot.
        var sheet = Bard();
        sheet["grantedSpells"] = new List<object> { "guidance" };
        sheet["cantrips"] = new List<object> { "telekinetic-projectile" };
        var evaluation = BardEvaluation(sheet);

        var granted = Cast(evaluation, "guidance");
        Assert.Equal("castCantrip", granted.Source.Key);
        Assert.Empty(granted.Costs);
        Assert.DoesNotContain(evaluation.Actions, a => a.Source.Key == "cast" && a.Entry.Id == "guidance");
    }

    [Fact]
    public void ASpellsRank_IsItsLevel_ForTheSlotItNeeds()
    {
        // The maestro's granted soothe is a 1st-rank spell: a level 3 bard (spontaneous) has 1st and 2nd-rank slots, so it may spend either.
        var sheet = Bard();
        sheet["spells"] = new List<object> { "charm" };
        var evaluation = BardEvaluation(sheet);

        var spell = Cast(evaluation, "soothe");
        Assert.Equal(1, spell.Level);
        Assert.True(spell.Spends);
        Assert.Equal(new[] { 1, 2 }, spell.Costs.Select(c => c.Level).Order());
    }

    [Fact]
    public void APreparedCaster_SpendsOnlyASlotOfTheSpellsOwnRank_ASpontaneousOneMaySpendAHigherSlot()
    {
        // heightened-spells: a prepared caster heightens by preparing the spell in a higher slot (FourDegreesPreparedSlotsTests), a spontaneous one by casting it from a higher slot.
        // With the spell prepared in one slot of the 1st rank (one of the 3) the caster has that slot and no other.
        var wizard = Character("wizard-class", null, 3, str: 0, dex: 0, cha: 0);
        wizard["spells"] = new List<object> { "charm" };
        wizard["slots_1_s2_Spell"] = "charm";
        var evaluation = Engine().Recompute(wizard);

        Assert.Equal("prepared", _registry.GetEntries(SystemId, "class", Packs).Single(c => c.Id == "wizard-class").Properties["casting"]);
        Assert.Equal(new[] { 1 }, Cast(evaluation, "charm").Costs.Select(c => c.Level).Order());
        Assert.Equal("slots_1_s2", Assert.Single(Cast(evaluation, "charm").Costs).Key);
        Assert.Equal(new[] { 1, 2 }, Cast(BardEvaluation(), "charm").Costs.Select(c => c.Level).Order());
    }

    private SheetAction CastBy(string cls, int level, string list, string spell)
    {
        var sheet = Character(cls, null, level, str: 0, dex: 0, cha: 3);
        sheet[list] = new List<object> { spell };
        return Cast(Engine().Recompute(sheet), spell);
    }

    [Fact]
    public void ASpellsDamage_GrowsWithTheRankOfTheSlot()
    {
        // fireball: 6d6 fire, "Heightened (+1) The damage increases by 2d6". A bard of 9th level has slots to the 5th rank.
        var fireball = CastBy("bard-class", 9, "spells", "fireball");

        Assert.Equal("fire", fireball.DamageType);
        Assert.Equal(new[] { "6d6", "8d6", "10d6" }, fireball.Costs.OrderBy(c => c.Level).Select(c => c.Damage));
        Assert.False(fireball.PicksDice);
    }

    [Fact]
    public void ASpellWithAChoiceOfActions_HasTheDiceOfEachChoice_AtEachRank()
    {
        // force-barrage: one missile of 1d4+1 for each action, "Heightened (+2) You fire one additional missile with each action you spend".
        var barrage = CastBy("bard-class", 5, "spells", "force-barrage");

        Assert.True(barrage.PicksDice);
        Assert.Equal(new[] { "1d4+1", "1d4+1", "2d4+2" }, barrage.Costs.OrderBy(c => c.Level).Select(c => c.Damage));
        Assert.Equal(new[] { "2d4+2", "2d4+2", "4d4+4" }, barrage.Costs.OrderBy(c => c.Level).Select(c => c.Alternatives!["2 actions"]));
        Assert.Equal("6d4+6", barrage.Costs.Single(c => c.Level == 3).Alternatives!["3 actions"]);

        // heal: 1d8, 1d8+8 with two actions; "Heightened (+1) The amount of healing or damage increases by 1d8, and the extra healing for the 2-action version increases by 8."
        var heal = CastBy("bard-class", 3, "spells", "heal");
        Assert.True(heal.Heals);
        Assert.Equal(new[] { "1d8", "2d8" }, heal.Costs.OrderBy(c => c.Level).Select(c => c.Damage));
        Assert.Equal(new[] { "1d8+8", "2d8+16" }, heal.Costs.OrderBy(c => c.Level).Select(c => c.Alternatives!["2 actions"]));
    }

    [Fact]
    public void ASpellOfTwoTypes_GrowsInBoth_AndOneWithExtraForSomeTargets_HasDiceForThem()
    {
        var thunderstrike = CastBy("bard-class", 5, "spells", "thunderstrike");
        Assert.Equal(new[] { "1d12[electricity]+1d4[sonic]", "2d12[electricity]+2d4[sonic]", "3d12[electricity]+3d4[sonic]" }, thunderstrike.Costs.OrderBy(c => c.Level).Select(c => c.Damage));
        Assert.False(thunderstrike.PicksDice);

        var light = CastBy("bard-class", 7, "spells", "holy-light");
        Assert.Equal(new[] { "5d6", "7d6" }, light.Costs.OrderBy(c => c.Level).Select(c => c.Damage));
        Assert.Equal("7d6[fire]+7d6[spirit]", light.Costs.Single(c => c.Level == 4).Alternatives!["Unholy target"]);
    }

    [Fact]
    public void ASpellWhoseDiceAreForLater_RollsNothingByTheCasting_AndHasAButtonForThem()
    {
        // wall-of-fire: 4d6 to whoever crosses it, "Heightened (+1) The fire damage increases by 1d6."
        var wall = CastBy("bard-class", 9, "spells", "wall-of-fire");
        Assert.True(wall.PicksDice);
        Assert.All(wall.Costs, c => Assert.Null(c.Damage));
        Assert.Equal(new[] { "4d6", "5d6" }, wall.Costs.OrderBy(c => c.Level).Select(c => c.Alternatives!["In the wall"]));

        // tree-of-seasons names its save in its text only.
        Assert.Equal(("dex", "half"), CastBy("bard-class", 11, "spells", "tree-of-seasons") is var tree ? (tree.SaveAttribute, tree.OnSave) : default);
    }

    [Fact]
    public void ASpellThatGrowsAtNamedRanks_RollsWhatTheHighestOneReachedSays()
    {
        // field-of-life: 1d8 at the 6th rank, 1d10 from the 8th, 1d12 from the 9th; the undead take as much vitality damage.
        var field = CastBy("bard-class", 17, "spells", "field-of-life").Costs.OrderBy(c => c.Level).ToList();
        Assert.Equal(new[] { (6, "1d8"), (7, "1d8"), (8, "1d10"), (9, "1d12") }, field.Select(c => (c.Level, c.Damage!)));
        Assert.Equal(new[] { "1d8[vitality]", "1d8[vitality]", "1d10[vitality]", "1d12[vitality]" }, field.Select(c => c.Alternatives!["Undead target"]));

        // weapon-surge, a focus spell: 1d6, 2d6 from the 5th rank, 3d6 from the 9th.
        Assert.Equal(new[] { "1d6", "2d6", "3d6" }, new[] { 8, 9, 17 }.Select(level => CastBy("cleric-class", level, "focusSpells", "weapon-surge").Alternatives["On a Strike"]));
    }

    [Fact]
    public void ASpellThatGrowsByANumber_AddsItToTheNumberItHas()
    {
        // nature-s-bounty: 3d10+12 at the 4th rank, "Heightened (+1) The Hit Points restored increase by 6."
        Assert.Equal("3d10+24", CastBy("druid-class", 11, "focusSpells", "nature-s-bounty").Damage);
        // personal-blizzard: 1d6 cold and 1d6 persistent cold at the 3rd rank, each 1 more for each rank above.
        var blizzard = CastBy("witch-class", 9, "focusSpells", "personal-blizzard");
        Assert.Equal(("1d6+2", "1d6+2"), (blizzard.Damage, blizzard.Lasting!.Dice));
    }

    [Theory]
    [InlineData(1, "2d4")]
    [InlineData(2, "2d4")]
    [InlineData(3, "3d4")]
    [InlineData(5, "4d4")]
    [InlineData(20, "11d4")]
    public void ACantrip_IsHeightenedToHalfTheLevelRoundedUp(int level, string dice)
    {
        // electric-arc: 2d4 electricity, "Heightened (+1) The damage increases by 1d4".
        var arc = CastBy("wizard-class", level, "cantrips", "electric-arc");
        Assert.Equal(dice, arc.Damage);
        Assert.False(arc.Spends);
    }

    [Theory]
    [InlineData(1, "1d4+1")]
    [InlineData(4, "1d4+1")]
    [InlineData(5, "2d4+2")]
    public void AFocusSpell_IsHeightenedTheSameWay_EveryTwoRanksWhereItSaysSo(int level, string dice)
    {
        // force-bolt: 1d4+1 force, "Heightened (+2) The damage increases by 1d4+1".
        Assert.Equal(dice, Assert.Single(CastBy("wizard-class", level, "focusSpells", "force-bolt").Costs).Damage);
    }

    [Fact]
    public void EveryDiceASpellRolls_IsSomethingTheDiceRollerTakes()
    {
        var sheet = Character("bard-class", null, 20, str: 0, dex: 0, cha: 3);
        foreach (var (kind, list) in new[] { ("spell", "spells"), ("cantrip", "cantrips"), ("focus", "focusSpells") })
        {
            sheet[list] = _registry.GetEntries(SystemId, "spell", Packs).Where(s => (string)s.Properties["kind"] == kind).Select(s => (object)s.Id).ToList();
        }

        var dice = Engine().Evaluate(sheet).Actions.SelectMany(a => a.Costs.Select(c => c.Damage).Append(a.Damage).Concat(a.Alternatives.Values).Concat(a.Costs.SelectMany(c => c.Alternatives?.Values ?? Array.Empty<string>())))
            .Where(SheetAction.HasDice).Distinct().ToList();
        Assert.True(dice.Count > 60);
        foreach (var expression in dice) Codex.Plugin.Abstractions.Dice.DiceExpressionParser.Parse(expression!);
    }

    [Fact]
    public void ACastLine_NamesTheSystemsWordForTheLevel()
    {
        Assert.Equal("Rank", Cast(BardEvaluation(), "charm").Source.LevelLabel);
    }
}
