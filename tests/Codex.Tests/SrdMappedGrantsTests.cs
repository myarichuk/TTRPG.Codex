using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A sample of what the SRD pack's mapped features do on a sheet (docs/SRD_GRANTS_IMPORT_DESIGN.md, section 13), run against the pack in the
/// repository: counters and their refills, Extra Attack and the critical range, species level gates, shared pools, Expertise.</summary>
public class SrdMappedGrantsTests : IAsyncLifetime
{
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "srd-5.2.1" };

    private readonly Xunit.Abstractions.ITestOutputHelper output;
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public SrdMappedGrantsTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        this.output = output;
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition("srd5e")!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("srd5e", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("srd5e", type, Packs);
    }

    private SheetRuleEngine Engine => new(_system, new PackResolver(_registry));

    /// <summary>A sheet with the first class at <paramref name="level"/>, and what else a test names.</summary>
    private Dictionary<string, object> Sheet(string cls, int level, string? subclass = null, string? species = null, string? lineage = null, params string[] otherClasses)
    {
        var sheet = new Dictionary<string, object>();
        Engine.InitializeSheet(sheet);
        sheet["class"] = cls;
        sheet["level"] = (long)(level + otherClasses.Sum(o => int.Parse(o.Split(':')[1])));
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 14L;
        if (subclass != null) sheet["subclass"] = subclass;
        if (species != null) sheet["species"] = species;
        if (lineage != null && species != null) sheet[$"choice__{species}__lineage"] = new List<object> { lineage };
        if (otherClasses.Length > 0) sheet["multiclass"] = otherClasses.Cast<object>().ToList();
        return sheet;
    }

    private SheetEvaluation Run(Dictionary<string, object> sheet) => Engine.Recompute(sheet);

    private static FeatureCounter Counter(SheetEvaluation evaluation, string key) => evaluation.Counters.Single(c => c.Key == "uses_" + key.Replace('-', '_'));

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 3)]
    [InlineData(6, 4)]
    [InlineData(12, 5)]
    [InlineData(17, 6)]
    public void ABarbariansRageMaximum_FollowsTheClassTable(int level, int rages)
    {
        var sheet = Sheet("barbarian", level);
        Assert.Equal(rages, Counter(Run(sheet), "rage").Max);
        Assert.Equal((long)rages, sheet["uses_rage"]); // a new counter starts full
    }

    [Fact]
    public void RageComesBackOnePerShortRestAndAllOnALongRest()
    {
        var sheet = Sheet("barbarian", 3);
        Run(sheet);
        sheet["uses_rage"] = 0L;

        var shortRest = FeatureRecovery.Apply(FeatureRecovery.For(sheet, "uses_rage", "Short Rest"), 0, 3, _ => 0);
        Assert.Equal(1, shortRest.Value);

        var longRest = FeatureRecovery.Apply(FeatureRecovery.For(sheet, "uses_rage", "Long Rest"), 0, 3, _ => 0);
        Assert.Equal(3, longRest.Value);
    }

    [Fact]
    public void BardicInspiration_ComesBackOnAShortRestOnlyFromFontOfInspiration()
    {
        var four = Sheet("bard", 4);
        Run(four);
        Assert.Empty(FeatureRecovery.For(four, "uses_bardic_inspiration", "Short Rest"));
        Assert.NotEmpty(FeatureRecovery.For(four, "uses_bardic_inspiration", "Long Rest"));

        var five = Sheet("bard", 5);
        Run(five);
        Assert.NotEmpty(FeatureRecovery.For(five, "uses_bardic_inspiration", "Short Rest"));
    }

    [Theory]
    [InlineData(5, 2)]
    [InlineData(11, 3)]
    [InlineData(20, 4)]
    public void ExtraAttack_GivesTheFightersAttacks(int level, int attacks)
    {
        var evaluation = Run(Sheet("fighter", level));
        Assert.Equal((double)attacks, Convert.ToDouble(evaluation.Derived["attacks"]));
    }

    [Fact]
    public void ExtraAttack_DoesNotStackAcrossClasses()
    {
        var evaluation = Run(Sheet("fighter", 5, otherClasses: "barbarian:5"));
        Assert.Equal(2d, Convert.ToDouble(evaluation.Derived["attacks"])); // both rows give 2; the best counts, they never add
    }

    [Theory]
    [InlineData(2, 20)]
    [InlineData(3, 19)]
    [InlineData(14, 19)]
    [InlineData(15, 18)]
    public void AChampionsCriticalRange_WidensWithTheClassFeatures(int level, int critFrom)
    {
        var evaluation = Run(Sheet("fighter", level, "champion"));
        Assert.Equal((double)critFrom, Convert.ToDouble(evaluation.Derived["critFrom"]));
    }

    [Fact]
    public void ACriticalRangeIsStillTwentyWithoutAChampion()
    {
        Assert.Equal(20d, Convert.ToDouble(Run(Sheet("fighter", 15, "battle-master")).Derived["critFrom"]));
    }

    [Fact]
    public void AlertAddsTheProficiencyBonusToInitiative_WhenItIsTheOriginFeat()
    {
        var plain = Sheet("fighter", 5);
        var withAlert = Sheet("fighter", 5);
        withAlert["originFeat"] = "alert";

        var difference = Convert.ToDouble(Run(withAlert).Derived["initiative"]) - Convert.ToDouble(Run(plain).Derived["initiative"]);

        Assert.Equal(3d, difference); // the Proficiency Bonus at level 5
    }

    [Fact]
    public void DraconicResilience_AddsHitPointsPerLevel_AndAnUnarmoredArmorClass()
    {
        var evoker = Run(Sheet("sorcerer", 5, "evoker"));
        var dragon = Run(Sheet("sorcerer", 5, "draconic-sorcery"));

        Assert.Equal(evoker.HitPoints!.Max + 5, dragon.HitPoints!.Max);
        Assert.Equal(10 + 2 + 2, dragon.ArmorClass!.Total); // 10 + Dexterity + Charisma, both 14
    }

    [Fact]
    public void AWoodElfWalksAtThirtyFive_AndADrowSeesAtOneHundredTwenty()
    {
        var wood = Sheet("fighter", 1, species: "elf", lineage: "Elven Lineage: Wood Elf");
        Run(wood);
        Assert.Equal(35L, Convert.ToInt64(wood["speed"]));

        var drow = Sheet("fighter", 1, species: "elf", lineage: "Elven Lineage: Drow");
        Run(drow);
        Assert.Equal(120L, Convert.ToInt64(drow["darkvision"]));
    }

    [Fact]
    public void ASpeciesCounterWaitsForItsLevel_DraconicFlightComesAtFive()
    {
        var four = Run(Sheet("fighter", 4, species: "dragonborn", lineage: "Draconic Ancestor: Black"));
        Assert.DoesNotContain(four.Counters, c => c.Key == "uses_draconic_flight");

        var five = Run(Sheet("fighter", 5, species: "dragonborn", lineage: "Draconic Ancestor: Black"));
        Assert.Contains(five.Counters, c => c.Key == "uses_draconic_flight");
    }

    [Fact]
    public void BreathWeapon_IsOneSharedPool_ChangingAncestryKeepsWhatWasSpentAndMovesTheResistance()
    {
        var sheet = Sheet("fighter", 5, species: "dragonborn", lineage: "Draconic Ancestor: Black");
        var black = Run(sheet);
        var breath = Counter(black, "breath-weapon");
        Assert.Equal("Breath Weapon", breath.Label); // the pool's name, not the row's ("Draconic Ancestor: Black")
        Assert.Equal(3, breath.Max); // the Proficiency Bonus at level 5
        Assert.Equal(new[] { "acid" }, SheetRuleEngine.RawList(sheet, "resistances"));

        sheet["uses_breath_weapon"] = 1L; // two spent
        Engine.ChangeChoice(sheet, "choice__dragonborn__lineage", new[] { "Draconic Ancestor: Red" });

        Assert.Equal(1L, sheet["uses_breath_weapon"]);
        Assert.Equal(new[] { "fire" }, SheetRuleEngine.RawList(sheet, "resistances"));
    }

    [Fact]
    public void ADrowGetsFaerieFireAtThree_AndDarknessAtFive_AndTheCantripAlways()
    {
        var two = Sheet("fighter", 2, species: "elf", lineage: "Elven Lineage: Drow");
        Run(two);
        Assert.Equal(new[] { "dancing-lights" }, SheetRuleEngine.RawList(two, "grantedSpells"));

        var three = Sheet("fighter", 3, species: "elf", lineage: "Elven Lineage: Drow");
        Run(three);
        Assert.Equal(new[] { "dancing-lights", "faerie-fire" }, SheetRuleEngine.RawList(three, "grantedSpells"));

        var five = Sheet("fighter", 5, species: "elf", lineage: "Elven Lineage: Drow");
        Run(five);
        Assert.Contains("darkness", SheetRuleEngine.RawList(five, "grantedSpells"));
    }

    [Fact]
    public void ADruidOfTheLand_GetsTheLandsSpellsByLevel_AndItsResistanceFromTen()
    {
        var sheet = Sheet("druid", 5, "circle-of-the-land");
        sheet["choice__circle-of-the-land__land"] = new List<object> { "Arid" };
        Run(sheet);
        Assert.Equal(new[] { "blur", "burning-hands", "fire-bolt", "fireball" }, SheetRuleEngine.RawList(sheet, "grantedSpells").Except(new[] { "speak-with-animals" }).ToArray());
        Assert.Empty(SheetRuleEngine.RawList(sheet, "resistances"));

        sheet["level"] = 10L;
        Run(sheet);
        Assert.Equal(new[] { "fire" }, SheetRuleEngine.RawList(sheet, "resistances"));
    }

    [Fact]
    public void ADwarfIsResistantToPoison_AndATieflingKnowsItsLineagesCantrip()
    {
        var dwarf = Sheet("fighter", 1, species: "dwarf");
        Run(dwarf);
        Assert.Equal(new[] { "poison" }, SheetRuleEngine.RawList(dwarf, "resistances"));

        var tiefling = Sheet("fighter", 1, species: "tiefling", lineage: "Fiendish Legacy: Infernal");
        Run(tiefling);
        Assert.Equal(new[] { "thaumaturgy", "fire-bolt" }, SheetRuleEngine.RawList(tiefling, "grantedSpells").OrderBy(s => s == "fire-bolt").ToArray());
        Assert.Equal(new[] { "fire" }, SheetRuleEngine.RawList(tiefling, "resistances"));
    }

    [Fact]
    public void ElementalAffinity_AsksForADamageType_AndGivesItsResistance()
    {
        var sheet = Sheet("sorcerer", 6, "draconic-sorcery");
        var pending = Run(sheet);
        Assert.Contains(pending.Warnings, w => w.Key == SheetRuleEngine.ChoiceRowPendingKey);

        sheet["choice__draconic-sorcery__elemental-affinity"] = new List<object> { "Fire" };
        Run(sheet);
        Assert.Equal(new[] { "fire" }, SheetRuleEngine.RawList(sheet, "resistances"));
    }

    [Fact]
    public void FiendishResilience_OffersEveryTypeButForce_AndMayChangeAtAnyRest()
    {
        var sheet = Sheet("warlock", 10, "fiend-patron");
        var evaluation = Run(sheet);
        var choice = evaluation.PendingChoices.Single(c => c.Key == "choice__fiend-patron__fiendish-resilience");
        Assert.Equal(12, choice.Options.Count);
        Assert.DoesNotContain(choice.Options, o => o.Key.Equals("Force", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new[] { "Short Rest", "Long Rest" }, choice.Row!.ChangesOn);
    }

    [Fact]
    public void ARogueWhoTickedExpertiseBeforeTheChoiceExisted_IsOfferedToConfirmIt()
    {
        var sheet = Sheet("rogue", 1);
        sheet["skillProficiencies"] = new List<object> { "stealth", "perception", "acrobatics", "deception" };
        sheet["skillExpertise"] = new List<object> { "stealth", "acrobatics" };

        var evaluation = Run(sheet);

        var expertise = evaluation.PendingChoices.Single(c => c.Key == "choice__rogue__expertise-1");
        Assert.True(expertise.Adopted); // nothing stored yet; the ticks cover the choice
        Assert.Equal(new[] { "stealth", "acrobatics" }.Order(), expertise.Made.Order());
        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoiceConfirmKey);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);

        // Confirming writes the picks; the expertise holds the same, and the notice goes.
        SheetRuleEngine.SetChoice(sheet, expertise.Key, expertise.Made);
        var confirmed = Run(sheet);
        Assert.DoesNotContain(confirmed.PendingChoices, c => c.Key == expertise.Key);
        Assert.True(confirmed.Skills.Single(s => s.Key == "stealth").Expert);
    }

    [Fact]
    public void ARogueWithNoExpertiseTicks_IsAskedToChoose_AndTheSkillIsNotShownAsFromExpertiseUntilThen()
    {
        var sheet = Sheet("rogue", 1);
        sheet["skillProficiencies"] = new List<object> { "stealth", "perception", "acrobatics", "deception" };

        var evaluation = Run(sheet);

        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey);
        var stealth = evaluation.Skills.Single(s => s.Key == "stealth");
        Assert.False(stealth.Expert);
        Assert.DoesNotContain(stealth.Sources!, s => s.Name.Contains("Expertise"));
    }

    [Fact]
    public void ASkillThePlayerTickedThemselves_IsNotShownAsFromExpertiseAfterAnAdoptedChoice()
    {
        var sheet = Sheet("rogue", 1);
        sheet["skillProficiencies"] = new List<object> { "stealth", "perception", "acrobatics", "deception" };
        sheet["skillExpertise"] = new List<object> { "stealth", "acrobatics" };
        SheetRuleEngine.SetChoice(sheet, "choice__rogue__expertise-1", new[] { "stealth", "acrobatics" });

        var evaluation = Run(sheet);

        // The class's own pick holds the proficiency the player ticked (Rogue: Skill Proficiencies); only the second rank comes from Expertise.
        var perception = evaluation.Skills.Single(s => s.Key == "perception");
        Assert.DoesNotContain(perception.Sources!, s => s.Name.Contains("Expertise"));
        var stealth = evaluation.Skills.Single(s => s.Key == "stealth");
        Assert.Equal(new[] { "Rogue: Skill Proficiencies", "Rogue: Expertise" }, stealth.Sources!.OrderBy(s => s.Rank).Select(s => s.Name).ToArray());
    }

    [Fact]
    public void ADisciplinedSurvivorIsProficientInEverySave_AndASlipperyMindInWisdomAndCharisma()
    {
        var monk = Run(Sheet("monk", 14));
        Assert.All(monk.SavingThrows, s => Assert.True(s.Proficient, s.Key));

        var rogue = Run(Sheet("rogue", 15));
        Assert.True(rogue.SavingThrows.Single(s => s.Key == "wis").Proficient);
        Assert.True(rogue.SavingThrows.Single(s => s.Key == "cha").Proficient);
        Assert.True(rogue.SavingThrows.Single(s => s.Key == "dex").Proficient); // the class's own
        Assert.False(rogue.SavingThrows.Single(s => s.Key == "str").Proficient);
    }

    [Fact]
    public void AFirstRankChoice_AdoptsTheTicksBeyondTheClassAllowance_AndOtherwiseStaysOpen()
    {
        // A Fighter picks two skills; an elf's Keen Senses is one more, from Insight, Perception or Survival.
        var spare = Sheet("fighter", 1, species: "elf");
        spare["skillProficiencies"] = new List<object> { "athletics", "intimidation", "survival" };
        var adopted = Run(spare);
        var keen = adopted.PendingChoices.Single(c => c.Key == "choice__elf__keen-senses");
        Assert.True(keen.Adopted);
        Assert.Equal(new[] { "survival" }, keen.Made);
        Assert.Contains(adopted.Warnings, w => w.Key == SheetRuleEngine.ChoiceConfirmKey);

        // Only the two the class gives: nothing is spare, so the choice is a new one to make.
        var none = Sheet("fighter", 1, species: "elf");
        none["skillProficiencies"] = new List<object> { "athletics", "survival" };
        var open = Run(none).PendingChoices.Single(c => c.Key == "choice__elf__keen-senses");
        Assert.False(open.Adopted);
        Assert.Empty(open.Made);

        // Confirmed, the pick holds, and the class count no longer calls the third tick an over-pick.
        SheetRuleEngine.SetChoice(spare, keen.Key, keen.Made);
        var confirmed = Run(spare);
        Assert.DoesNotContain(confirmed.PendingChoices, c => c.Key == keen.Key);
        Assert.DoesNotContain(confirmed.Warnings, w => w.Key == "Actor.Rule.SkillChoices");
    }

    [Fact]
    public void AnExistingRogueWithLegalTicks_IsOfferedToConfirmTheClassSkills_AndKeepsEveryOne()
    {
        var sheet = Sheet("rogue", 5);
        var ticks = new[] { "acrobatics", "stealth", "perception", "deception" };
        sheet["skillProficiencies"] = ticks.Cast<object>().ToList();

        var evaluation = Run(sheet);

        var classSkills = evaluation.PendingChoices.Single(c => c.Key == "choice__rogue__class-skills");
        Assert.True(classSkills.Adopted);
        Assert.Equal(ticks.Order(), classSkills.Made.Order());
        Assert.Equal("Skill Proficiencies", classSkills.Label);
        Assert.All(ticks, t => Assert.True(evaluation.Skills.Single(s => s.Key == t).Proficient, t)); // none lost while unconfirmed
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == "Actor.Rule.SkillChoices");

        SheetRuleEngine.SetChoice(sheet, classSkills.Key, classSkills.Made);
        var confirmed = Run(sheet);
        Assert.DoesNotContain(confirmed.PendingChoices, c => c.Key == classSkills.Key);
        Assert.All(ticks, t => Assert.True(confirmed.Skills.Single(s => s.Key == t).Proficient, t));
    }

    [Fact]
    public void AFreshCharacter_IsAskedForTheClassSkills_AndAPickGivesThem()
    {
        var sheet = Sheet("fighter", 1);
        var open = Run(sheet).PendingChoices.Single(c => c.Key == "choice__fighter__class-skills");
        Assert.False(open.Adopted);
        Assert.Empty(open.Made);
        Assert.Equal(2, open.Count);
        Assert.DoesNotContain(open.Options, o => o.Key == "arcana"); // the fighter's list only

        SheetRuleEngine.SetChoice(sheet, open.Key, new[] { "athletics", "survival" });
        var picked = Run(sheet);
        Assert.True(picked.Skills.Single(s => s.Key == "athletics").Proficient);
        Assert.True(picked.Skills.Single(s => s.Key == "survival").Proficient);
        Assert.DoesNotContain(picked.PendingChoices, c => c.Key == open.Key);
    }

    [Fact]
    public void AFighterAndRogueMulticlass_GetsOnlyTheFirstClassesSkillChoice()
    {
        var evaluation = Run(Sheet("fighter", 1, otherClasses: "rogue:1"));

        Assert.Contains(evaluation.PendingChoices, c => c.Key == "choice__fighter__class-skills");
        Assert.DoesNotContain(evaluation.PendingChoices, c => c.Key == "choice__rogue__class-skills");
    }

    [Fact]
    public void AnElfRangerWithPerceptionTicked_AdoptsTheClassPickAndKeenSensesWithoutCountingATickTwice()
    {
        var sheet = Sheet("ranger", 1, species: "elf");
        sheet["skillProficiencies"] = new List<object> { "perception", "stealth", "nature", "survival" }; // three the Ranger gives, one the elf does

        var evaluation = Run(sheet);

        var classSkills = evaluation.PendingChoices.Single(c => c.Key == "choice__ranger__class-skills");
        var keen = evaluation.PendingChoices.Single(c => c.Key == "choice__elf__keen-senses");
        Assert.True(classSkills.Adopted);
        Assert.True(keen.Adopted);
        Assert.Equal(3, classSkills.Made.Count);
        Assert.Single(keen.Made);
        Assert.Empty(classSkills.Made.Intersect(keen.Made)); // one tick, one pick
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == "Actor.Rule.SkillChoices");
    }

    [Fact]
    public void ARangerWhoTickedOnlyWhatTheClassGives_IsNotOfferedKeenSensesAsConfirmed()
    {
        var sheet = Sheet("ranger", 1, species: "elf");
        sheet["skillProficiencies"] = new List<object> { "perception", "stealth", "nature" };

        var keen = Run(sheet).PendingChoices.Single(c => c.Key == "choice__elf__keen-senses");

        Assert.False(keen.Adopted); // nothing is spare: Keen Senses is a new pick
        Assert.Empty(keen.Made);
    }

    [Fact]
    public void AWarlocksInvocations_AreLibraryEntriesPickedUpToTheClassTable_AndGatedByLevel()
    {
        var sheet = Sheet("warlock", 2);
        sheet["invocations"] = new List<object> { "armor-of-shadows", "devils-sight", "eldritch-mind" };

        var evaluation = Run(sheet);

        Assert.Equal(3, evaluation.ListLimits["invocations"]); // the class table: three at level 2
        Assert.Empty(evaluation.Violations.Where(v => v.FieldKey == "invocations"));
        Assert.Equal(new[] { "armor-of-shadows", "devils-sight", "eldritch-mind" }.Order(), evaluation.ListPicks["invocations"].Select(p => p.Entry.Id).Order());

        sheet["invocations"] = new List<object> { "armor-of-shadows", "ascendant-step" }; // Level 5+
        Assert.Contains(Run(sheet).Violations, v => v.FieldKey == "invocations" && v.Message.Contains("high enough"));

        sheet["invocations"] = new List<object> { "armor-of-shadows", "devils-sight", "eldritch-mind", "fiendish-vigor" };
        Assert.Contains(Run(sheet).Violations, v => v.Key == "Actor.Rule.Limit");
    }

    [Fact]
    public void AnInvocationThatCastsASpell_IsOneMoreWayToPayForIt_AtWill()
    {
        var sheet = Sheet("warlock", 2);
        sheet["invocations"] = new List<object> { "armor-of-shadows" };

        var evaluation = Run(sheet);

        Assert.Contains("mage-armor", SheetRuleEngine.RawList(sheet, "grantedSpells"));
        var cast = evaluation.Actions.Single(a => a.Entry.Id == "mage-armor");
        Assert.Contains(cast.Costs, c => c.Free && c.Label == ActionCost.AtWillLabel);
    }

    [Fact]
    public void ARepeatableInvocation_MayBeTakenTwice_AndAnotherOnlyOnce()
    {
        var sheet = Sheet("warlock", 5);
        sheet["invocations"] = new List<object> { "agonizing-blast", "agonizing-blast", "devils-sight" };
        Assert.DoesNotContain(Run(sheet).Violations, v => v.Key == "Actor.Rule.Once");

        sheet["invocations"] = new List<object> { "devils-sight", "devils-sight" };
        Assert.Contains(Run(sheet).Violations, v => v.Key == "Actor.Rule.Once");
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, 2)]
    [InlineData(11, 3)]
    [InlineData(17, 4)]
    public void EldritchBlast_MakesMoreAttacksAsTheWarlockGrows_EachOfOneDie(int level, int? beams)
    {
        var sheet = Sheet("warlock", level);
        sheet["cantrips"] = new List<object> { "eldritch-blast" };
        var blast = Run(sheet).Actions.Single(a => a.Entry.Id == "eldritch-blast");
        Assert.Equal((beams, "1d10"), (blast.Times, blast.Damage));
    }

    [Theory]
    [InlineData("barbarian", 1, 2)]
    [InlineData("barbarian", 10, 4)]
    [InlineData("fighter", 1, 3)]
    [InlineData("fighter", 16, 6)]
    [InlineData("rogue", 20, 2)]
    [InlineData("wizard", 20, 0)]
    public void WeaponMastery_IsForAsManyKindsAsTheClassGives(string cls, int level, int kinds) => Assert.Equal(kinds, Run(Sheet(cls, level)).ListLimits["masteries"]);

    [Fact]
    public void TwoClassesAddTheirMasteries_AndABarbariansAreMeleeWeapons()
    {
        var sheet = Sheet("barbarian", 1);
        sheet["masteries"] = new List<object> { "longsword", "longbow", "backpack" };
        var alone = Run(sheet).Violations.Where(v => v.FieldKey == "masteries").Select(v => v.Message).ToList();
        Assert.Contains(alone, m => m.Contains("Longbow") && m.Contains("your class can't master"));
        Assert.Contains(alone, m => m.Contains("Backpack") && m.Contains("no mastery property"));
        Assert.DoesNotContain(alone, m => m.Contains("Longsword"));

        sheet["multiclass"] = new List<object> { "fighter:1" };
        sheet["level"] = 2L;
        var both = Run(sheet);
        Assert.Equal(5, both.ListLimits["masteries"]);
        Assert.DoesNotContain(both.Violations, v => v.FieldKey == "masteries" && v.Message.Contains("Longbow"));
    }

    [Fact]
    public void AMasteredWeapon_ShowsItsPropertyWithTheCharactersNumber_AndAnotherWeaponDoesNot()
    {
        var sheet = Sheet("fighter", 5);
        sheet[SheetRuleEngine.BasePrefix + "str"] = 18L;
        sheet["inventory"] = new List<object> { "maul|equipped:1", "greatsword|equipped:1", "longsword|equipped:1", "battleaxe|equipped:1" };
        sheet["masteries"] = new List<object> { "maul", "greatsword", "longsword" };

        var actions = Run(sheet).Actions;
        ActionTechnique? Of(string id) => actions.Single(a => a.Entry.Id == id).Technique;

        Assert.Equal(("Topple", "save DC", 15, "weapon-mastery-topple"), (Of("maul")!.Word, Of("maul")!.NumberLabel, Of("maul")!.Number, Of("maul")!.Rule?.Id));
        Assert.Equal(("Graze", 4), (Of("greatsword")!.Word, Of("greatsword")!.Number));
        Assert.Equal(("Sap", null), (Of("longsword")!.Word, Of("longsword")!.Number));
        Assert.Null(Of("battleaxe"));
    }

    [Fact]
    public void EveryWeaponsMastery_HasTheEntryThatExplainsIt()
    {
        var words = _registry.GetEntries("srd5e", "equipment", Packs).Select(e => e.Properties.GetValueOrDefault("mastery")?.ToString()).OfType<string>().Distinct().ToList();
        Assert.Equal(8, words.Count);
        Assert.All(words, w => Assert.Contains(_registry.GetEntries("srd5e", "rule", Packs), r => r.Id == "weapon-mastery-" + w.ToLowerInvariant()));
    }

    [Fact]
    public void AgonizingBlast_AddsCharismaToTheCantripItIsTakenFor_AndToNoOther()
    {
        var sheet = Sheet("warlock", 5);
        sheet["cantrips"] = new List<object> { "eldritch-blast", "poison-spray", "minor-illusion" };
        sheet["invocations"] = new List<object> { "agonizing-blast", "agonizing-blast" };
        sheet[SheetRuleEngine.BasePrefix + "cha"] = 16L;
        string? Damage(string id) => Run(sheet).Actions.Single(a => a.Entry.Id == id).Damage;

        var open = Pick(Run(sheet), "choice__agonizing-blast__cantrip");
        Assert.Equal(new[] { "eldritch-blast", "poison-spray" }, open.Options.Select(o => o.Key).Order()); // the ones that deal damage
        Assert.Equal("1d10", Damage("eldritch-blast"));

        SheetRuleEngine.SetChoice(sheet, open.Key, new[] { "eldritch-blast" });
        var plain = Run(sheet).Actions.Single(a => a.Entry.Id == "poison-spray").Damage;
        Assert.Equal("1d10+3", Damage("eldritch-blast"));
        Assert.DoesNotContain("+", plain);

        SheetRuleEngine.SetChoice(sheet, "choice__agonizing-blast#2__cantrip", new[] { "poison-spray" });
        Assert.Equal((plain + "+3", "1d10+3"), (Damage("poison-spray"), Damage("eldritch-blast")));
    }

    private ContentEntry PackSpell(string id) => _registry.GetEntries("srd5e", "spell", Packs).Single(s => s.Id == id);

    private static PendingChoice Pick(SheetEvaluation evaluation, string key) =>
        evaluation.PendingChoices.Concat(evaluation.MadeChoices).Single(c => c.Key == key);

    [Fact]
    public void AWarlockAtLevel11_IsOfferedOnlyLevel6WarlockSpells_AndThePickLandsOnGrantedSpellsWithAFreeCounter()
    {
        var sheet = Sheet("warlock", 11);

        var open = Pick(Run(sheet), "choice__warlock__mystic-arcanum-6");

        Assert.Equal("grantedSpells", open.Target);
        Assert.NotEmpty(open.Options);
        Assert.All(open.Options, o =>
        {
            var spell = PackSpell(o.Key);
            Assert.Equal(6, Convert.ToInt32(spell.Properties["level"]));
            Assert.Contains("Warlock", ((IEnumerable<object>)spell.Properties["classes"]).Select(c => c.ToString()));
        });
        Assert.DoesNotContain(Run(sheet).PendingChoices, c => c.Key == "choice__warlock__mystic-arcanum-7"); // the next row comes at 13

        SheetRuleEngine.SetChoice(sheet, open.Key, new[] { "eyebite" });
        var made = Run(sheet);

        Assert.Contains("eyebite", SheetRuleEngine.RawList(sheet, "grantedSpells"));
        Assert.Equal(1, made.Counters.Single(c => c.Key.StartsWith("uses_free_warlock_mystic_arcanum_6")).Max);
    }

    [Fact]
    public void MagicInitiate_OffersNothingForItsSpellsUntilTheListIsPicked_ThenOnlyThatListsSpells()
    {
        var sheet = Sheet("fighter", 1);
        sheet["feats"] = new List<object> { "magic-initiate" };

        var evaluation = Run(sheet);

        Assert.Equal(new[] { "Cleric", "Druid", "Wizard" }, Pick(evaluation, "choice__magic-initiate__spell-list").Options.Select(o => o.Key));
        Assert.Empty(Pick(evaluation, "choice__magic-initiate__cantrips").Options);
        Assert.Empty(Pick(evaluation, "choice__magic-initiate__spell").Options);

        SheetRuleEngine.SetChoice(sheet, "choice__magic-initiate__spell-list", new[] { "Wizard" });
        evaluation = Run(sheet);

        var cantrips = Pick(evaluation, "choice__magic-initiate__cantrips");
        Assert.Equal(2, cantrips.Count);
        Assert.NotEmpty(cantrips.Options);
        Assert.All(cantrips.Options, o => Assert.Equal(0, Convert.ToInt32(PackSpell(o.Key).Properties["level"])));
        Assert.Contains(Pick(evaluation, "choice__magic-initiate__spell").Options, o => o.Key == "shield");
        Assert.DoesNotContain(Pick(evaluation, "choice__magic-initiate__spell").Options, o => o.Key == "cure-wounds"); // a Cleric's
    }

    [Fact]
    public void ABackgroundsMagicInitiate_HasTheListTheBackgroundNames_AndTheOneTakenElsewhereStillAsks()
    {
        var sheet = Sheet("fighter", 1, species: "human");
        sheet["background"] = "acolyte"; // "Magic Initiate (Cleric)"
        sheet["originFeat"] = "magic-initiate";
        sheet["choice__magic-initiate__spell-list"] = new List<object> { "Wizard" }; // picked before the background said it
        sheet["extraOriginFeats"] = new List<object> { "magic-initiate" };

        var evaluation = Run(sheet);

        Assert.DoesNotContain(evaluation.PendingChoices.Concat(evaluation.MadeChoices), c => c.Key == "choice__magic-initiate__spell-list");
        var spells = Pick(evaluation, "choice__magic-initiate__spell").Options.Select(o => o.Key).ToList();
        Assert.Contains("cure-wounds", spells);
        Assert.DoesNotContain("shield", spells);
        Assert.Equal(3, Pick(evaluation, "choice__magic-initiate#2__spell-list").Options.Count);
    }

    [Fact]
    public void ANewBackground_TakesBackTheBonusItDoesNotGive()
    {
        var sheet = Sheet("fighter", 1);
        sheet["background"] = "soldier"; // Strength, Dexterity, Constitution
        sheet[SheetRuleEngine.BonusPrefix + "str"] = 2L;
        sheet[SheetRuleEngine.BonusPrefix + "con"] = 1L;
        Run(sheet);
        Assert.Equal(16L, sheet["str"]);

        sheet["background"] = "sage"; // Constitution, Intelligence, Wisdom
        Run(sheet);

        Assert.Equal(14L, sheet["str"]);
        Assert.False(sheet.ContainsKey(SheetRuleEngine.BonusPrefix + "str"));
        Assert.Equal(15L, sheet["con"]);
    }

    /// <summary>"You gain the Ability Score Improvement feat or another feat of your choice for which you qualify": an origin feat has no prerequisite.</summary>
    [Fact]
    public void ALevel4Feat_MayBeAnOriginFeat_ButNotAFightingStyle()
    {
        var sheet = Sheet("wizard", 4);
        sheet["feats"] = new List<object> { "alert" };
        Assert.DoesNotContain(Run(sheet).Violations, v => v.FieldKey == "feats");

        sheet["feats"] = new List<object> { "archery" };
        Assert.Contains(Run(sheet).Violations, v => v.FieldKey == "feats");
    }

    [Fact]
    public void AFighter_MayTakePersuasion() =>
        Assert.Contains(Run(Sheet("fighter", 1)).PendingChoices.Single(c => c.Key == "choice__fighter__class-skills").Options, o => o.Key == "persuasion");

    /// <summary>SRD 5.2.1, Long Rest: "You regain all lost Hit Points and all spent Hit Point Dice."</summary>
    [Fact]
    public void ALongRest_GivesBackEveryHitDie() => Assert.Equal("all", _system.Vitals!.FindRest("Long Rest")!.HitDiceRegain);

    [Fact]
    public void AWizardAtLevel20_PicksTwoPreparedLevel3Spells_AndUnpreparingOneMakesItsPickStale()
    {
        var sheet = Sheet("wizard", 20);
        sheet["spells"] = new List<object> { "fireball", "fly", "shield" };

        var open = Pick(Run(sheet), "choice__wizard__signature");

        Assert.Equal(2, open.Count);
        Assert.Equal(new[] { "fireball", "fly" }, open.Options.Select(o => o.Key).Order());

        SheetRuleEngine.SetChoice(sheet, open.Key, new[] { "fireball", "fly" });
        Assert.DoesNotContain(Run(sheet).Violations, v => v.Key == SheetRuleEngine.ChoiceStaleKey);

        sheet["spells"] = new List<object> { "fly", "shield" };
        Assert.Contains(Run(sheet).Violations, v => v.Key == SheetRuleEngine.ChoiceStaleKey && v.FieldKey == open.Key);
    }

    [Fact]
    public void WildShape_GivesTemporaryHitPointsEqualToTheDruidLevel()
    {
        var shape = Counter(Run(Sheet("druid", 5, null, null, null, "fighter:3")), "wild-shape");
        Assert.Equal(("5", true), (shape.Heals, shape.HealsTemporary));
        Assert.True(shape.HealsNotNow(atZero: true));
        Assert.False(shape.HealsNotNow(atZero: false));
    }

    [Fact]
    public void RelentlessEndurance_BringsAnOrcBackToOne_OnlyAtZero()
    {
        var evaluation = Run(Sheet("fighter", 3, species: "orc"));
        var endurance = Counter(evaluation, "relentless-endurance");
        Assert.Equal(("1", false), (endurance.Heals, endurance.HealsTemporary));
        Assert.False(endurance.HealsNotNow(atZero: true));
        Assert.True(endurance.HealsNotNow(atZero: false));
        Assert.True(Counter(evaluation, "second-wind").HealsNotNow(atZero: true));

        var rush = Counter(evaluation, "adrenaline-rush");
        Assert.Equal(("2", true), (rush.Heals, rush.HealsTemporary)); // the proficiency bonus
    }

    [Fact]
    public void PowerfulBuild_CarriesAsOneSizeLarger_AndOffersAdvantageToEndAGrapple()
    {
        Assert.Equal(14 * 15, Run(Carrier("orc")).CarryingCapacity);
        Assert.Equal(14 * 30, Run(Carrier("goliath")).CarryingCapacity);

        var goliath = Carrier("goliath");
        Run(goliath);
        foreach (var skill in new[] { "athletics", "acrobatics" })
        {
            Assert.Equal("Ending the Grappled condition", Assert.Single(Engine.OptIns(goliath, Engine.SkillSite(skill))).Label);
        }

        Assert.Empty(Engine.OptIns(goliath, Engine.SkillSite("stealth")));

        Dictionary<string, object> Carrier(string species)
        {
            var sheet = Sheet("fighter", 1, species: species);
            sheet["inventory"] = new List<object> { "longsword" };
            return sheet;
        }
    }

    [Fact]
    public void SecondWind_SaysWhatAUseHeals_AndWholenessOfBodyFollowsTheMartialArtsDie()
    {
        Assert.Equal("1d10+3", Counter(Run(Sheet("fighter", 3)), "second-wind").Heals);
        Assert.Equal("1d8+2", Counter(Run(Sheet("monk", 6, "warrior-of-the-open-hand")), "wholeness-of-body").Heals);
        Assert.Equal("1d12+2", Counter(Run(Sheet("monk", 17, "warrior-of-the-open-hand")), "wholeness-of-body").Heals);
        Assert.Null(Counter(Run(Sheet("barbarian", 1)), "rage").Heals);
    }

    [Fact]
    public void ACantripGrantedAndPicked_IsWorthALook_AndADifferentOneIsNot()
    {
        var sheet = Sheet("wizard", 1);
        sheet["cantrips"] = new List<object> { "light", "fire-bolt" };
        sheet["grantedSpells"] = new List<object> { "light" };

        var warning = Assert.Single(Run(sheet).Warnings, w => w.Key == SheetRuleEngine.PickTwiceKey);
        Assert.StartsWith("Light:", warning.Message);

        sheet["grantedSpells"] = new List<object> { "mending" };
        Assert.DoesNotContain(Run(sheet).Warnings, w => w.Key == SheetRuleEngine.PickTwiceKey);
    }

    [Fact]
    public void ASkillPickedTwice_IsWorthALook_WhicheverCameFirst()
    {
        var sheet = Sheet("wizard", 1, species: "elf");
        string Choice(string skill, string other) => Run(sheet).PendingChoices.Single(c => c.Options.Any(o => o.Key == skill) && c.Options.Any(o => o.Key == other)).Key;
        var senses = Choice("insight", "perception");
        var trained = Choice("insight", "arcana");

        sheet[senses] = new List<object> { "insight" };
        sheet[trained] = new List<object> { "arcana", "insight" };
        Assert.True(SaysTwice(), "the class's pick and the species' pick are one skill");

        // The background was changed after the picks were made, and brings Insight too.
        sheet[trained] = new List<object> { "arcana", "history" };
        Assert.False(SaysTwice());
        sheet["background"] = "acolyte";
        Assert.True(SaysTwice(), "the background gives what was picked");

        sheet[senses] = new List<object> { "perception" };
        Assert.False(SaysTwice());

        bool SaysTwice()
        {
            var result = Run(new Dictionary<string, object>(sheet));
            output.WriteLine(string.Join("\n", result.Warnings.Concat(result.Violations).Select(w => w.Message)) + "\n--");
            return result.Warnings.Any(w => w.Key == SheetRuleEngine.SkillPickedTwiceKey && w.Message.StartsWith("Insight"));
        }
    }

    [Fact]
    public void EveryClassAndBackground_PrintsAKitTheLibraryCanFill()
    {
        var items = _registry.GetEntries("srd5e", "equipment", Packs).ToList();
        foreach (var (type, property) in new[] { ("class", "startingEquipment"), ("background", "equipment") })
        {
            foreach (var entry in _registry.GetEntries("srd5e", type, Packs)) Assert.NotEmpty(StartingKits.Read(entry, property, items));
        }

        IReadOnlyList<StartingKit> Kits(string type, string id, string property) => StartingKits.Read(_registry.GetEntry("srd5e", type, id)!, property, items, new[] { "cp", "sp", "ep", "gp", "pp" });
        static string Says(StartingKit kit) => kit.Letter + ": " + string.Join(", ", kit.Items.Select(i => $"{i.Quantity} {i.Item.Id}").Concat(kit.Coins.Select(c => $"{c.Count} {c.Field}"))) + (kit.HasMore ? " +" : "");

        Assert.Equal(new[]
        {
            "A: 1 chain-mail, 1 greatsword, 1 flail, 8 javelin, 1 dungeoneer-pack, 4 gp",
            "B: 1 studded-leather-armor, 1 scimitar, 1 shortsword, 1 longbow, 20 arrows, 1 quiver, 1 dungeoneer-pack, 11 gp", "C: 155 gp"
        }, Kits("class", "fighter", "startingEquipment").Select(Says));
        Assert.Equal(new[] { "A: 2 dagger, 1 quarterstaff, 1 robe, 1 spellbook, 1 scholars-pack, 5 gp", "B: 55 gp" }, Kits("class", "wizard", "startingEquipment").Select(Says));
        Assert.Equal(new[] { "A: 1 calligraphers-supplies, 1 book, 10 parchment, 1 robe, 8 gp +", "B: 50 gp" }, Kits("background", "acolyte", "equipment").Select(Says));
        Assert.Equal(new[] { "A: 2 dagger, 1 thieves-tools, 1 crowbar, 2 pouch, 1 clothes-travelers, 16 gp", "B: 50 gp" }, Kits("background", "criminal", "equipment").Select(Says));
    }

    /// <summary>Divine Order and Primal Order: one role trains martial weapons and heavier armor, the other gives a cantrip and Wisdom on two skills.</summary>
    [Theory]
    [InlineData("cleric", "divine-order", "Protector", "chain-mail")]
    [InlineData("druid", "primal-order", "Warden", "breastplate")]
    public void TheWarriorsOrder_TrainsMartialWeaponsAndHeavierArmor(string cls, string order, string option, string armor)
    {
        var sheet = Sheet(cls, 1);
        sheet["inventory"] = new List<object> { armor + "|equipped:1", "longsword|equipped:1" };
        IEnumerable<string?> Untrained() => Run(sheet).Warnings.Select(w => w.Key).Where(k => k is "Actor.Rule.WeaponUntrained" or "Actor.Rule.ArmorUntrained");
        Assert.Equal(2, Untrained().Count());
        var before = Longsword();

        var choice = Run(sheet).PendingChoices.Single(c => c.IsRow && c.Key.EndsWith(order, StringComparison.Ordinal));
        Assert.All(choice.Options, o => Assert.False(string.IsNullOrWhiteSpace(o.Description))); // the picker says what each role does
        sheet[choice.Key] = new List<object> { choice.Options.Single(o => o.Label == option).Key };

        Assert.Empty(Untrained());
        Assert.Equal(before + 2, Longsword()); // the proficiency bonus of level 1

        int Longsword() => Run(sheet).Actions.Single(a => a.Entry.Id == "longsword").AttackBonus!.Value;
    }

    [Theory]
    [InlineData("cleric", "Thaumaturge", "religion", "sacred-flame")]
    [InlineData("druid", "Magician", "nature", "druidcraft")]
    public void TheScholarsOrder_GivesACantripAndWisdomOnTwoSkills(string cls, string option, string skill, string cantrip)
    {
        foreach (var (wisdom, bonus) in new[] { (16L, 3), (8L, 1) })
        {
            var sheet = Sheet(cls, 1);
            sheet[SheetRuleEngine.BasePrefix + "wis"] = wisdom;
            var before = Run(sheet);
            var choice = before.PendingChoices.Single(c => c.IsRow && c.Options.Any(o => o.Label == option));
            sheet[choice.Key] = new List<object> { choice.Options.Single(o => o.Label == option).Key };

            var after = Run(sheet);
            foreach (var id in new[] { "arcana", skill })
            {
                Assert.Equal(SkillOf(before, id) + bonus, SkillOf(after, id));
            }

            var pick = after.PendingChoices.Single(c => c.Key.EndsWith("extra-cantrip", StringComparison.Ordinal) || c.Options.Any(o => o.Key == cantrip));
            Assert.Equal(1, pick.Count);
            Assert.DoesNotContain(pick.Options, o => o.Key == "fireball");
            sheet[pick.Key] = new List<object> { cantrip };
            Assert.DoesNotContain(Run(sheet).PendingChoices, c => c.Key == pick.Key);
        }

        static int SkillOf(SheetEvaluation evaluation, string key) => evaluation.Skills.Single(s => s.Key == key).Bonus;
    }

    [Fact]
    public void WizardsMayPickNature_InEveryLanguage()
    {
        var wizard = _registry.GetEntry("srd5e", "class", "wizard")!;
        Assert.Contains("Nature", wizard.Properties["skillChoices"].ToString());
        Assert.Contains("טבע", _registry.Localize(wizard, "he").Properties["skillChoices"].ToString());
        Assert.Contains("Природа", _registry.Localize(wizard, "ru").Properties["skillChoices"].ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
