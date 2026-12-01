using Codex.Core;
using Codex.Core.Rules;
using Codex.Core.Systems;
using Codex.Plugin.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The Four Degrees system, its generated <c>rules-core</c> pack and a few entries made here for the traits the pack's armor does not combine: the loaded system, an
/// entry resolver that knows the extras, and a level 3 warden's sheet. Shared by the shield and armor tests.
/// </summary>
public sealed class FourDegreesShieldContent : IAsyncLifetime
{
    public const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly Dictionary<string, ContentEntry> _extra = new(StringComparer.Ordinal);

    public SystemDefinition System { get; private set; } = null!;
    public IEntryResolver Resolver { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        System = loader.GetDefinition(SystemId)!;
        Resolver = new Pack(_registry, _extra);

        // A suit that is flexible and not noisy, and one that is noisy and not flexible: the pack's chain mail and chain shirt are both, so the traits are taken apart here
        // on a copy of the chain mail's own numbers. A charm that is no shield but prints an armor class bonus.
        var chain = Item("chain-mail");
        _extra["flexible-mail"] = Copy(chain, "flexible-mail", "Flexible Mail", "armor", p => p["traits"] = new List<object> { "flexible" });
        _extra["noisy-mail"] = Copy(chain, "noisy-mail", "Noisy Mail", "armor", p => p["traits"] = new List<object> { "noisy" });
        _extra["lucky-charm"] = new ContentEntry { Id = "lucky-charm", Type = "gear", Name = "Lucky Charm", SystemId = SystemId, Properties = { ["armorClassBonus"] = 1L } };
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static ContentEntry Copy(ContentEntry from, string id, string name, string type, Action<Dictionary<string, object>> change)
    {
        var properties = new Dictionary<string, object>(from.Properties);
        change(properties);
        return new ContentEntry { Id = id, Type = type, Name = name, SystemId = SystemId, Properties = properties };
    }

    private sealed class Pack(ContentRegistry registry, Dictionary<string, ContentEntry> extra) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) =>
            extra.TryGetValue(id, out var made) && made.Type == type ? made : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs).Concat(extra.Values.Where(e => e.Type == type));
    }

    public SheetRuleEngine Engine() => new(System, Resolver);

    public ContentEntry Item(string id) => _registry.GetEntries(SystemId, "armor", Packs).Single(e => e.Id == id);

    /// <summary>A level 3 warden with the given Strength and Dexterity modifiers (the others +2), carrying what <paramref name="inventory"/> lists, holding <paramref name="conditions"/>.</summary>
    public Dictionary<string, object> Character(long str, long dex, string[] inventory, params string[] conditions)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? str : key == "dex" ? dex : 2L;
        sheet["inventory"] = inventory.Cast<object>().ToList();
        if (conditions.Length > 0) sheet[SheetModel.ConditionsKey] = conditions.Cast<object>().ToList();
        return sheet;
    }

    public SheetEvaluation Evaluate(Dictionary<string, object> sheet) => Engine().Recompute(sheet);
}

/// <summary>
/// A shield's bonus counts only while it is raised, and as a circumstance bonus (rules entries <c>shield-statistics</c> and <c>raise-a-shield</c>). The numbers are the pack entries' own, read
/// from the loaded entries; a shield that is carried is told apart from one that is raised by the effect the table puts on the creature.
/// </summary>
public class FourDegreesShieldTests(FourDegreesShieldContent content) : IClassFixture<FourDegreesShieldContent>
{
    private const string Raised = "Shield raised";

    private int Total(params string[] conditions) => TotalWith(new[] { "wooden-shield|equipped:1" }, conditions);

    private int TotalWith(string[] inventory, params string[] conditions) => content.Evaluate(content.Character(2, 2, inventory, conditions)).ArmorClass!.Total;

    private int Bonus(string id) => Convert.ToInt32(content.Item(id).Properties["armorClassBonus"], System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void AShieldThatIsNotRaised_AddsNothing_AndTheBreakdownSaysWhatRaisingItWouldGive()
    {
        var none = TotalWith(Array.Empty<string>());
        var carried = content.Evaluate(content.Character(2, 2, new[] { "wooden-shield|equipped:1" }));

        Assert.Equal(none, carried.ArmorClass!.Total);
        Assert.DoesNotContain(carried.ArmorClass.Parts, p => p.Kind == "bonus");
        Assert.False(carried.ArmorClass.ShieldRaised);
        var line = Assert.IsType<ArmorClassLine>(carried.ArmorClass.ShieldWhenRaised);
        Assert.Equal(Bonus("wooden-shield"), line.Value);
        Assert.Equal("wooden-shield", line.Entry!.Id);
        Assert.Equal(SheetRuleEngine.ShieldWhenRaisedKind, line.Kind);
        // The line is not a part of the working, so nothing that adds the parts up counts it.
        Assert.Equal(carried.ArmorClass.Total, carried.ArmorClass.Parts.Sum(p => p.Value));
        Assert.Empty(carried.Violations);
        Assert.Empty(carried.Warnings);

        // No shield equipped: no line, nothing to raise.
        var bare = content.Evaluate(content.Character(2, 2, new[] { "wooden-shield" }));
        Assert.Null(bare.ArmorClass!.ShieldWhenRaised);
        Assert.False(bare.ArmorClass.ShieldRaisable);
    }

    [Fact]
    public void ARaisedShield_AddsItsBonus_AndTheLineMovesFromTheBreakdownNoteToTheParts()
    {
        var none = TotalWith(Array.Empty<string>());
        var raised = content.Evaluate(content.Character(2, 2, new[] { "wooden-shield|equipped:1" }, Raised));

        Assert.Equal(none + Bonus("wooden-shield"), raised.ArmorClass!.Total);
        Assert.True(raised.ArmorClass.ShieldRaised);
        Assert.Null(raised.ArmorClass.ShieldWhenRaised);
        Assert.Contains(raised.ArmorClass.Parts, p => p.Kind == "bonus" && p.Entry?.Id == "wooden-shield" && p.Value == Bonus("wooden-shield"));
    }

    [Fact]
    public void ARaisedShieldAndCover_BothCircumstanceBonuses_KeepTheHigherAndDoNotAdd()
    {
        var none = TotalWith(Array.Empty<string>());
        var shield = Bonus("wooden-shield");
        // Standard cover (condition effects: +2 circumstance): the same as the wooden shield's, so one of them counts.
        Assert.Equal(none + 2, Total(Raised, "Standard cover"));
        Assert.Equal(none + shield, Total(Raised, "Standard cover"));
        // Greater cover (+4) beats the shield; a shield and a Lesser cover (+1) keep the shield.
        Assert.Equal(none + 4, Total(Raised, "Greater cover"));
        Assert.Equal(none + shield, Total(Raised, "Lesser cover"));
        // A buckler's smaller bonus loses to standard cover, though it is raised.
        var buckler = TotalWith(new[] { "buckler|equipped:1" }, Raised, "Standard cover");
        Assert.Equal(none + 2, buckler);
        Assert.True(content.Evaluate(content.Character(2, 2, new[] { "buckler|equipped:1" }, Raised, "Standard cover")).ArmorClass!.ShieldRaised);
    }

    [Fact]
    public void ARaisedShieldAndStatusPenalty_StillAdd_BecauseTheyAreOfDifferentTypes()
    {
        var none = TotalWith(Array.Empty<string>());
        // The shield is a circumstance bonus; Clumsy 1 is a status penalty on armor class (its condition effect), which stacks beside it.
        var sheet = content.Character(2, 2, new[] { "wooden-shield|equipped:1" }, Raised);
        sheet["condition_clumsy"] = 1L;
        Assert.Equal(none + Bonus("wooden-shield") - 1, content.Evaluate(sheet).ArmorClass!.Total);
    }

    [Fact]
    public void AnEvaluationThatSkipsRecompute_ReadsTheStoredDexterity_NotTheTotal_WithOrWithoutAKind()
    {
        // Armor class adds the stored Dexterity (a total only once Recompute has written it), so a bare Evaluate of a sheet made from base scores is the Dexterity modifier short: that is the
        // 15 against 17 of the numbers in this class, and it has nothing to do with `kind` or with shields (which this change did not touch).
        foreach (var kind in new[] { false, true })
        {
            var evaluated = content.Character(2, 2, Array.Empty<string>());
            var recomputed = content.Character(2, 2, Array.Empty<string>());
            if (kind) evaluated["kind"] = recomputed["kind"] = "character";
            var withoutRecompute = content.Engine().Evaluate(evaluated).ArmorClass!.Total;
            var withRecompute = content.Evaluate(recomputed).ArmorClass!.Total;
            Assert.Equal(2, withRecompute - withoutRecompute);
        }
    }

    [Fact]
    public void AnItemThatIsNoShield_KeepsItsBonusWhateverIsHeld()
    {
        var none = TotalWith(Array.Empty<string>());
        Assert.Equal(none + 1, TotalWith(new[] { "lucky-charm|equipped:1" }));
        Assert.Equal(none + 1, TotalWith(new[] { "lucky-charm|equipped:1" }, Raised));
        // Beside a carried shield: the charm counts, the shield does not.
        var both = content.Evaluate(content.Character(2, 2, new[] { "lucky-charm|equipped:1", "wooden-shield|equipped:1" }));
        Assert.Equal(none + 1, both.ArmorClass!.Total);
        Assert.Equal("wooden-shield", both.ArmorClass.ShieldWhenRaised!.Entry!.Id);
    }

    [Fact]
    public void TheArmorClassOfAFamiliar_IgnoresItsMastersRaisedShield()
    {
        // The plain numbers a familiar reads (link('master', 'plain.armorClass')) are the master's with no condition held: no shield counts, raised or not.
        var master = content.Character(2, 2, new[] { "wooden-shield|equipped:1" }, Raised);
        var carried = content.Character(2, 2, new[] { "wooden-shield|equipped:1" });
        master["kind"] = carried["kind"] = "character"; // a familiar's link reads only a sheet of the kind it names
        var evaluated = content.Evaluate(master);
        var calm = content.Evaluate(carried).ArmorClass!.Total;
        Assert.Equal(calm + Bonus("wooden-shield"), evaluated.ArmorClass!.Total);

        var familiar = new Dictionary<string, object> { ["kind"] = "familiar", ["link__master"] = "master" };
        var raisedFamiliar = content.Engine().Evaluate(familiar, new Actors(("master", master)));
        var carriedFamiliar = content.Engine().Evaluate(familiar, new Actors(("master", carried)));
        Assert.Equal(Convert.ToDouble(carriedFamiliar.Model!.Values["ac"]), Convert.ToDouble(raisedFamiliar.Model!.Values["ac"]));
        Assert.Equal(calm, (int)Convert.ToDouble(raisedFamiliar.Model.Values["ac"]));
    }

    private sealed class Actors(params (string Id, Dictionary<string, object> Sheet)[] sheets) : ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => sheets.FirstOrDefault(s => s.Id == actorId).Sheet;
    }
}

/// <summary>
/// What worn armor and shields take away (rules entries <c>armor-statistics</c> and <c>shield-statistics</c>): the check penalty on Strength- and Dexterity-based skills, the speed penalty, how the
/// wearer's Strength removes or eases them, and the flexible and noisy traits. The numbers are the pack entries' own, read from the loaded entries.
/// </summary>
public class FourDegreesArmorPenaltyTests(FourDegreesShieldContent content) : IClassFixture<FourDegreesShieldContent>
{
    private static readonly string[] Checked = { "acrobatics", "athletics", "stealth", "thievery" };

    private static int Number(ContentEntry entry, string key) => Convert.ToInt32(entry.Properties[key], System.Globalization.CultureInfo.InvariantCulture);

    private static int Skill(SheetEvaluation evaluation, string key) => evaluation.Skills.Single(s => s.Key == key).Bonus;

    private static double Speed(SheetEvaluation evaluation) => Convert.ToDouble(evaluation.Model!.Values["speed"], System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What wearing <paramref name="inventory"/> changes, against the same character with nothing: the four checked skills (Strength and Dexterity based) and Arcana (not), and Speed.</summary>
    private (Dictionary<string, int> Skills, double Speed) Changes(long str, params string[] inventory)
    {
        var bare = content.Evaluate(content.Character(str, 2, Array.Empty<string>()));
        var worn = content.Evaluate(content.Character(str, 2, inventory));
        Assert.Empty(worn.Violations.Where(v => v.Key != "Actor.Rule.OneArmor"));
        return (Checked.Append("arcana").ToDictionary(k => k, k => Skill(worn, k) - Skill(bare, k)), Speed(worn) - Speed(bare));
    }

    private static void AssertChecks(Dictionary<string, int> changes, int acrobatics, int athletics, int stealth, int thievery)
    {
        Assert.Equal(new[] { acrobatics, athletics, stealth, thievery, 0 }, new[] { changes["acrobatics"], changes["athletics"], changes["stealth"], changes["thievery"], changes["arcana"] });
    }

    [Fact]
    public void FullPlate_TakesItsCheckPenaltyAndSpeedPenalty_UntilTheStrengthValueIsMet()
    {
        var plate = content.Item("full-plate");
        var (check, speed, strength) = (Number(plate, "checkPenalty"), Number(plate, "speedPenalty"), Number(plate, "strength"));

        // One short of the Strength value: the check penalty on every Strength and Dexterity skill (the plate has no flexible or noisy trait), the whole speed penalty.
        var short_ = Changes(strength - 1, "full-plate|equipped:1");
        AssertChecks(short_.Skills, check, check, check, check);
        Assert.Equal(speed, short_.Speed);

        // At the Strength value: no check penalty, and the speed penalty reduced by 5 feet.
        var met = Changes(strength, "full-plate|equipped:1");
        AssertChecks(met.Skills, 0, 0, 0, 0);
        Assert.Equal(speed + 5, met.Speed);
    }

    [Fact]
    public void AnArmorWithASpeedPenaltyOfFive_LosesItWhenTheStrengthValueIsMet()
    {
        var mail = content.Item("chain-mail");
        var (speed, strength) = (Number(mail, "speedPenalty"), Number(mail, "strength"));
        Assert.Equal(-5, speed);

        Assert.Equal(speed, Changes(strength - 1, "chain-mail|equipped:1").Speed);
        Assert.Equal(0, Changes(strength, "chain-mail|equipped:1").Speed);
        Assert.Equal(0, Changes(strength + 3, "chain-mail|equipped:1").Speed);
    }

    [Fact]
    public void TheTowerShield_SlowsItsBearer_WhateverTheirStrength_AndTakesNothingFromChecks()
    {
        var tower = content.Item("tower-shield");
        var speed = Number(tower, "speedPenalty");
        Assert.False(tower.Properties.ContainsKey("strength"));
        Assert.False(tower.Properties.ContainsKey("checkPenalty"));

        foreach (var str in new long[] { -1, 2, 6 })
        {
            var (skills, change) = Changes(str, "tower-shield|equipped:1");
            Assert.Equal(speed, change);
            AssertChecks(skills, 0, 0, 0, 0);
        }

        // Another shield has no speed penalty at all.
        Assert.Equal(0, Changes(2, "wooden-shield|equipped:1").Speed);
    }

    [Fact]
    public void Flexible_LeavesAcrobaticsAndAthleticsOutOfTheCheckPenalty()
    {
        var penalty = Number(content.Item("chain-mail"), "checkPenalty");
        var strength = Number(content.Item("chain-mail"), "strength");

        // Strength not met: Stealth and Thievery take it, Acrobatics and Athletics do not.
        AssertChecks(Changes(strength - 1, "flexible-mail|equipped:1").Skills, 0, 0, penalty, penalty);
        // Strength met: none does.
        AssertChecks(Changes(strength, "flexible-mail|equipped:1").Skills, 0, 0, 0, 0);
    }

    [Fact]
    public void Noisy_KeepsTheCheckPenaltyOnStealth_EvenWhenTheStrengthValueIsMet()
    {
        var penalty = Number(content.Item("chain-mail"), "checkPenalty");
        var strength = Number(content.Item("chain-mail"), "strength");

        // Strength not met: every checked skill takes it.
        AssertChecks(Changes(strength - 1, "noisy-mail|equipped:1").Skills, penalty, penalty, penalty, penalty);
        // Strength met: only Stealth keeps it.
        AssertChecks(Changes(strength, "noisy-mail|equipped:1").Skills, 0, 0, penalty, 0);
    }

    [Fact]
    public void ArmorThatIsBothFlexibleAndNoisy_IsBothAtOnce()
    {
        var mail = content.Item("chain-mail");
        var penalty = Number(mail, "checkPenalty");
        var strength = Number(mail, "strength");
        Assert.Equal(new[] { "flexible", "noisy" }, ((IEnumerable<object>)mail.Properties["traits"]).Select(t => t.ToString()!).Order());

        AssertChecks(Changes(strength - 1, "chain-mail|equipped:1").Skills, 0, 0, penalty, penalty);
        AssertChecks(Changes(strength, "chain-mail|equipped:1").Skills, 0, 0, penalty, 0);
    }

    [Fact]
    public void ArmorThatIsCarriedButNotWorn_TakesNothing()
    {
        // The three weigh 4 + 2 + 4 = 10 Bulk, over the limit at a Strength modifier of 0, which would make the character encumbered. This test pins what the armor itself does (nothing, unworn),
        // so the encumbrance limit is switched off while it runs (the fixture's system object is restored; the tests of a class run one at a time).
        var inventory = content.System.SheetRules!.Inventory!;
        var limit = inventory.Encumbered;
        inventory.Encumbered = null;
        try
        {
            var (skills, speed) = Changes(0, "full-plate", "chain-mail", "tower-shield");
            AssertChecks(skills, 0, 0, 0, 0);
            Assert.Equal(0, speed);
        }
        finally
        {
            inventory.Encumbered = limit;
        }
    }

    [Fact]
    public void ArmorThatIsCarriedButNotWorn_StillWeighsWhatItWeighs_SoTooMuchOfItEncumbers()
    {
        // The same 10 Bulk at a Strength modifier of 0 is over the limit of 5: encumbered (clumsy 1 on Dexterity checks, -10 feet of Speed), though none of it is worn.
        var (skills, speed) = Changes(0, "full-plate", "chain-mail", "tower-shield");
        Assert.Equal(-1, skills["acrobatics"]);
        Assert.Equal(0, skills["arcana"]);
        Assert.Equal(-10, speed);
    }

    [Fact]
    public void ThePenaltiesAreNamedForTheItem_InTheBreakdownOfWhatTheyReach()
    {
        var plate = content.Item("full-plate");
        var worn = content.Evaluate(content.Character(0, 2, new[] { "full-plate|equipped:1" }));

        var stealth = worn.Skills.Single(s => s.Key == "stealth");
        Assert.Contains(stealth.Bonuses, b => b.Source == plate.Name && (int)b.Amount == Number(plate, "checkPenalty"));
        Assert.DoesNotContain(worn.Skills.Single(s => s.Key == "arcana").Bonuses, b => b.Source == plate.Name);

        var applied = worn.Model!.Modifiers["speed"];
        Assert.Contains(applied, m => m.Source == plate.Name && m.Counted && (int)m.Amount == Number(plate, "speedPenalty"));
    }

    [Fact]
    public void TheSpeedPenaltyAddsToOtherSpeedChanges()
    {
        // Encumbered takes 10 feet of Speed (condition effects): it adds to the armor's, since both are untyped penalties.
        var plate = content.Item("full-plate");
        var strength = Number(plate, "strength");
        var bare = Speed(content.Evaluate(content.Character(strength - 1, 2, Array.Empty<string>())));
        var both = Speed(content.Evaluate(content.Character(strength - 1, 2, new[] { "full-plate|equipped:1" }, "Encumbered")));
        Assert.Equal(bare + Number(plate, "speedPenalty") - 10, both);
    }

    [Fact]
    public void AnAttributeCheckAndASave_AreNotTouched_ButASkillOfTheSameAttributeIs()
    {
        // The check penalty is on skills only (rules entry armor-statistics: Strength- and Dexterity-based skill checks), so the roll sites of a Dexterity check and of a Reflex save read nothing from it.
        var plate = content.Item("full-plate");
        var strength = Number(plate, "strength");
        var engine = content.Engine();
        var bare = content.Character(strength - 1, 2, Array.Empty<string>());
        var worn = content.Character(strength - 1, 2, new[] { "full-plate|equipped:1" });
        content.Evaluate(bare);
        content.Evaluate(worn);

        Assert.Equal(0, engine.Bonuses(bare, engine.CheckSite("dex")).Number);
        Assert.Equal(0, engine.Bonuses(worn, engine.CheckSite("dex")).Number);
        Assert.Equal(0, engine.Bonuses(worn, engine.SaveSite("dex")).Number);
        Assert.Equal(0, engine.Bonuses(worn, engine.SaveSite("str")).Number);
        // The same sheet's Stealth does read it: the roll site and the score agree.
        Assert.Equal(Number(plate, "checkPenalty"), engine.Bonuses(worn, engine.SkillSite("stealth")).Number);
        Assert.Equal(0, engine.Bonuses(bare, engine.SkillSite("stealth")).Number);
    }

    [Fact]
    public void TheStrengthTheWearerMeets_IsTheAttributeRulesTotal_NotTheScoreStoredOnTheSheet()
    {
        // A sheet that has not been through Recompute keeps its base scores and no total under `str`: the penalties still read the total the attribute rules work out.
        var plate = content.Item("full-plate");
        var (check, speed, strength) = (Number(plate, "checkPenalty"), Number(plate, "speedPenalty"), Number(plate, "strength"));
        var engine = content.Engine();
        var bare = content.Character(strength, 2, Array.Empty<string>());
        var worn = content.Character(strength, 2, new[] { "full-plate|equipped:1" });
        Assert.NotEqual(strength, YamlValues.GetInt(worn, "str") ?? 0); // the stored score is not the total: only the base score is the Strength asked for

        // Speed (the sheet kind's value, read from the stored sheet) and the roll sites (Bonuses) are both eased and cleared at the Strength value.
        Assert.Equal(speed + 5, Speed(engine.Evaluate(worn)) - Speed(engine.Evaluate(bare)));
        Assert.Equal(0, engine.Bonuses(worn, engine.SkillSite("stealth")).Number);
        // One short of it, the same unrecomputed sheet takes the whole of both.
        var short_ = content.Character(strength - 1, 2, new[] { "full-plate|equipped:1" });
        Assert.Equal(check, engine.Bonuses(short_, engine.SkillSite("stealth")).Number);
        Assert.Equal(speed, Speed(engine.Evaluate(short_)) - Speed(engine.Evaluate(content.Character(strength - 1, 2, Array.Empty<string>()))));
    }
}

/// <summary>The loader says what is wrong with the shield and armor settings of <c>sheetRules.armorClass</c>, and takes them when they are right.</summary>
public class ArmorClassSettingsLoaderTests
{
    private static string Yaml(string armorClass) =>
        "id: ok\nname: X\nattributes:\n  - key: a\nactorFields:\n  - { key: lvl, label: L, type: Number }\n  - { key: cls, label: C, type: EntityReference, targetEntityType: c }\n"
        + "entityTypes:\n  - type: c\neffects: [Up]\nmodifierTypes: { types: { circumstance: highest } }\n"
        + "sheetKinds:\n  - kind: k\n    label: K\n    role: player\n    values:\n      - { key: speed, label: Speed, formula: \"25\", modifiers: speed }\nsheetRules:\n  inventory: { types: [c] }\n  derived: [ { key: b, label: B, formula: \"2\" } ]\n  skills: { bonusKey: b, list: [ { key: climb, label: Climb, attribute: a } ] }\n  armorClass: { unarmored: \"10\", dexAttribute: a, " + armorClass + " }\n";

    [Theory]
    [InlineData("shieldRaisedEffect: Down", "shieldRaisedEffect 'Down' is not one of the system's effects or conditions")]
    [InlineData("raise: { label: Up }", "raise needs sheetRules.armorClass.shieldRaisedEffect")]
    [InlineData("shieldRaisedEffect: Up, raise: { label: '' }", "raise.label is required")]
    [InlineData("shieldRaisedEffect: Up, raise: { label: Up, rounds: 0 }", "raise.rounds must be 1 or more")]
    [InlineData("shieldRaisedEffect: Up, raise: { label: Up, expiry: never }", "raise.expiry 'never' is not startOfTurn or endOfTurn")]
    [InlineData("penalties: { strengthAttribute: nope }", "penalties.strengthAttribute")]
    [InlineData("penalties: { strengthAttribute: a, checkTargets: [check.nope] }", "checkTargets 'check.nope' is not a roll target")]
    [InlineData("penalties: { strengthAttribute: a, skipTraits: { x: [check.skill.nope] } }", "'check.skill.nope', which is not a roll target")]
    [InlineData("penalties: { strengthAttribute: a, speedEase: -5 }", "speedEase must not be negative")]
    [InlineData("shieldRaisedEffect: Up, shieldBonusType: nope", "shieldBonusType 'nope' is not a type in modifierTypes")]
    [InlineData("penalties: { strengthAttribute: a, speedTarget: nowhere }", "speedTarget 'nowhere' is not a modifier target that any value of a sheet kind reads")]
    public void ABadSetting_IsRefusedWithAReadableMessage(string armorClass, string fragment)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(Yaml(armorClass)));
        Assert.Contains(fragment, ex.Message);
    }

    [Fact]
    public void RightSettings_AreTaken_AndTheirDefaultsAreOff()
    {
        var definition = SystemDefinitionLoader.Parse(Yaml("shieldRaisedEffect: Up, shieldBonusType: circumstance, raise: { label: Raise }, penalties: { strengthAttribute: a, checkTargets: [check.a, check.skill.climb], speedTarget: speed, speedEase: 5 }"));
        var rules = definition.SheetRules!.ArmorClass!;
        Assert.Equal("Up", rules.ShieldRaisedEffect);
        Assert.Equal("circumstance", rules.ShieldBonusType);
        Assert.Equal((1, "startOfTurn"), (rules.Raise!.Rounds, rules.Raise.Expiry));
        Assert.Equal(new[] { "check.a", "check.skill.climb" }, rules.Penalties!.CheckTargets);
        Assert.Equal(5, rules.Penalties.SpeedEase);

        var plain = SystemDefinitionLoader.Parse(Yaml("")).SheetRules!.ArmorClass!;
        Assert.Null(plain.ShieldRaisedEffect);
        Assert.Null(plain.ShieldBonusType);
        Assert.Null(plain.Raise);
        Assert.Null(plain.Penalties);
    }
}
