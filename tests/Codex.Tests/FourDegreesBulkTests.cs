using Codex.Core;
using Codex.Core.Rules;
using Codex.Core.Systems;
using Codex.Plugin.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Bulk on a Four Degrees sheet (rules-core entries <c>bulk-values</c>, <c>bulk-limit</c> and <c>bulk-limits</c>): the sheet adds up the Bulk the items print as text (a number, <c>L</c> for light, a dash for negligible),
/// ten light items count as 1 and fractions round down; more than 5 plus the Strength modifier makes the character encumbered (clumsy 1, -10 feet of Speed) by itself, and more than 10 plus the Strength modifier cannot be carried.
/// The expected numbers come from the rules' text (the pack's values are read from the entries), never from memory of the book.
/// </summary>
public class FourDegreesBulkTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesBulkTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));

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

    /// <summary>Gear made up for the sum, so each shape of Bulk is held on its own: the properties are exactly what the loader gives a Text field (a string) or a stored number.</summary>
    private sealed class StubGear(Dictionary<string, Dictionary<string, object>> items) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) =>
            type == "gear" && items.TryGetValue(id, out var properties) ? new ContentEntry { Id = id, Type = "gear", Name = "Item " + id, SystemId = SystemId, Properties = properties } : null;
        public IEnumerable<ContentEntry> Candidates(string type) => Enumerable.Empty<ContentEntry>();
    }

    private static readonly Dictionary<string, Dictionary<string, object>> Made = new()
    {
        ["one"] = new() { ["bulk"] = "1" },
        ["two"] = new() { ["bulk"] = "2" },
        ["number"] = new() { ["bulk"] = 3L },
        ["light"] = new() { ["bulk"] = "L" },
        ["light-too"] = new() { ["bulk"] = "l" },
        ["dash"] = new() { ["bulk"] = "—" },
        ["hyphen"] = new() { ["bulk"] = "-" },
        ["empty"] = new() { ["bulk"] = "" },
        ["none"] = new() { ["name"] = "no bulk written" },
        ["odd"] = new() { ["bulk"] = "heavy" },
        ["fraction"] = new() { ["bulk"] = "1/2" },
    };

    private SheetRuleEngine Engine() => new(_system, new PackResolver(_registry));

    private SheetRuleEngine MadeEngine() => new(_system, new StubGear(Made));

    private Dictionary<string, object> Warden(long str, params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? str : 2L;
        sheet["inventory"] = inventory.Cast<object>().ToList();
        return sheet;
    }

    private static int Skill(SheetEvaluation evaluation, string key) => evaluation.Skills.Single(s => s.Key == key).Bonus;

    private static int Save(SheetEvaluation evaluation, string key) => evaluation.SavingThrows.Single(s => s.Key == key).Bonus;

    private static double Speed(SheetEvaluation evaluation) => Convert.ToDouble(evaluation.Model!.Values["speed"], System.Globalization.CultureInfo.InvariantCulture);

    private IReadOnlyList<HeldCondition> Held(Dictionary<string, object> sheet) => SheetConditions.Holding(_system, sheet);

    /// <summary>Gear of the pack with a known Bulk (read in the test, so a changed pack breaks here and not silently): a chest 2, a chain 1, a climbing kit 1, a bedroll light.</summary>
    private void PinTheGear()
    {
        var gear = _registry.GetEntries(SystemId, "gear", Packs).ToDictionary(e => e.Id);
        Assert.Equal(new[] { "2", "1", "1", "L" }, new[] { "chest", "chain-10-feet", "climbing-kit", "bedroll" }.Select(id => Assert.IsType<string>(gear[id].Properties["bulk"])));
    }

    // ---- What the sheet adds up ----

    [Theory]
    [InlineData(3.0, new[] { "one", "two" })]                          // numbers: 1 + 2
    [InlineData(6.0, new[] { "two|qty:3" })]                           // a quantity multiplies the Bulk of one
    [InlineData(3.0, new[] { "number" })]                              // a stored number counts the same as the printed one
    [InlineData(0.0, new[] { "light|qty:9" })]                         // 9 light items are 0 Bulk
    [InlineData(1.0, new[] { "light|qty:10" })]                        // 10 are 1
    [InlineData(1.0, new[] { "light|qty:11" })]                        // 11 are 1: fractions round down
    [InlineData(1.0, new[] { "light|qty:5", "light-too|qty:5" })]      // the light items of the whole load are counted, then divided: two items of 5 are 10, and a lower-case l is the same word
    [InlineData(0.0, new[] { "light", "light", "light" })]             // three light items
    [InlineData(3.0, new[] { "two", "light|qty:10" })]                 // 2 + (10 light = 1)
    [InlineData(0.0, new[] { "dash", "hyphen|qty:50" })]               // negligible, either dash
    [InlineData(0.0, new[] { "empty", "none|qty:4" })]                 // an empty value and a missing one
    [InlineData(2.0, new[] { "two", "dash", "empty", "none" })]        // the others add nothing to a number
    public void TheSheetAddsUpTheBulkTheItemsPrint(double expected, string[] picks)
    {
        var result = MadeEngine().Evaluate(Warden(2, picks));

        Assert.Equal(expected, result.CarriedWeight);
        Assert.DoesNotContain(result.Warnings, w => w.Key == "Actor.Rule.UnreadableWeight");
    }

    [Theory]
    [InlineData("odd", "heavy")]
    [InlineData("fraction", "1/2")]
    public void AnUnreadableBulk_IsAWarningNamingTheItem_AndCountsAsNothing(string id, string printed)
    {
        var result = MadeEngine().Evaluate(Warden(2, "one", $"{id}|qty:2"));

        Assert.Equal(1, result.CarriedWeight); // the readable one only
        var warning = Assert.Single(result.Warnings, w => w.Key == "Actor.Rule.UnreadableWeight");
        Assert.Contains($"Item {id}", warning.Message);
        Assert.Contains(printed, warning.Message);
        Assert.Contains(result.Inventory.Single(i => i.Entry.Id == id).Entry, warning.Args!.OfType<ContentEntry>());
    }

    [Fact]
    public void ANegativeBulk_IsUnreadable_AndAnItemOnTwoRowsIsWarnedOnceOnly()
    {
        Made["minus"] = new() { ["bulk"] = "-2" };

        var result = MadeEngine().Evaluate(Warden(2, "minus", "one", "odd", "odd|qty:2"));

        Assert.Equal(1, result.CarriedWeight); // the negative one counts as nothing, not as -2
        Assert.Single(result.Warnings, w => w.Key == "Actor.Rule.UnreadableWeight" && w.Message.Contains("Item minus"));
        Assert.Single(result.Warnings, w => w.Key == "Actor.Rule.UnreadableWeight" && w.Message.Contains("Item odd"));
    }

    [Fact]
    public void TheRealGear_IsAddedUpFromItsPrintedBulk()
    {
        PinTheGear();

        var result = Engine().Evaluate(Warden(2, "chest|qty:3", "chain-10-feet", "bedroll|qty:10"));

        Assert.Equal(3 * 2 + 1 + 1, result.CarriedWeight); // 6 + 1 + (10 light = 1)
        Assert.Empty(result.Warnings.Where(w => w.Key == "Actor.Rule.UnreadableWeight"));
    }

    // ---- The limits and Encumbered ----

    /// <summary>A Strength modifier of +2: the limit is 5 + 2 = 7 and the most is 10 + 2 = 12.</summary>
    [Fact]
    public void TheLimitsAreFivePlusAndTenPlusTheStrengthModifier()
    {
        var result = Engine().Recompute(Warden(2));

        Assert.Equal(7, result.EncumberedAbove);
        Assert.Equal(12, result.CarryingCapacity);
    }

    [Fact]
    public void TheLimitsReadTheStrengthTotal_BoostsAndBonusesIncluded_EvenOnASheetThatWasNotRecomputed()
    {
        var plain = Warden(2);
        plain["str"] = 0L; // the stored score is not the total (nothing has recomputed it since the base was set)
        Assert.Equal(7, Engine().Evaluate(plain).EncumberedAbove);

        var bonus = Warden(2);
        bonus["str"] = 0L;
        bonus[SheetRuleEngine.BonusPrefix + "str"] = 1L;
        var evaluated = Engine().Evaluate(bonus);
        Assert.Equal(8, evaluated.EncumberedAbove);
        Assert.Equal(13, evaluated.CarryingCapacity);
        Assert.Equal(8, Engine().Recompute(bonus).EncumberedAbove);
    }

    [Fact]
    public void AtExactlyTheLimitTheCharacterIsNotEncumbered_OneOverItIs()
    {
        PinTheGear();
        var engine = Engine();
        var bare = engine.Recompute(Warden(2));

        var at = Warden(2, "chest|qty:3", "chain-10-feet"); // 6 + 1 = 7
        var atLimit = engine.Recompute(at);
        Assert.Equal(7, atLimit.CarriedWeight);
        Assert.False(atLimit.IsEncumbered);
        Assert.DoesNotContain(Held(at), h => h.Name == "Encumbered");
        Assert.Equal(bare.ArmorClass!.Total, atLimit.ArmorClass!.Total);
        Assert.Equal(Speed(bare), Speed(atLimit));

        var over = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit"); // 8
        var encumbered = engine.Recompute(over);
        Assert.Equal(8, encumbered.CarriedWeight);
        Assert.True(encumbered.IsEncumbered);
        var held = Held(over);
        Assert.Contains(held, h => h is { Name: "Encumbered", Listed: false, Derived: true });
        Assert.Contains(held, h => h is { Name: "Clumsy", Value: 1, Listed: false, Derived: false } && h.From.Contains("Encumbered"));
        // Clumsy 1 lowers armor class, the Dexterity save and Dexterity checks by 1; Encumbered takes 10 feet of Speed.
        Assert.Equal(bare.ArmorClass!.Total - 1, encumbered.ArmorClass!.Total);
        Assert.Equal(Save(bare, "dex") - 1, Save(encumbered, "dex"));
        Assert.Equal(Skill(bare, "acrobatics") - 1, Skill(encumbered, "acrobatics"));
        Assert.Equal(Skill(bare, "arcana"), Skill(encumbered, "arcana")); // not a Dexterity skill
        Assert.Equal(Speed(bare) - 10, Speed(encumbered));
        Assert.Equal(Save(bare, "con"), Save(encumbered, "con"));
    }

    [Fact]
    public void OneRecomputeIsEnough_ToGainTheConditionAndToLoseIt_WithNothingLeftOnTheSheet()
    {
        PinTheGear();
        var engine = Engine();
        var sheet = Warden(2, "chest|qty:3", "chain-10-feet");
        var ac = engine.Recompute(sheet).ArmorClass!.Total;
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));

        sheet["inventory"] = new List<object> { "chest|qty:3", "chain-10-feet", "climbing-kit" };
        Assert.Equal(ac - 1, engine.Recompute(sheet).ArmorClass!.Total); // the one recompute that adds the item already shows Clumsy
        Assert.Contains(Held(sheet), h => h.Name == "Encumbered");

        sheet["inventory"] = new List<object> { "chest|qty:3", "chain-10-feet" };
        Assert.Equal(ac, engine.Recompute(sheet).ArmorClass!.Total);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
        Assert.DoesNotContain(Held(sheet), h => h.Name is "Encumbered" or "Clumsy");
        // It never goes into the conditions the GM keeps.
        Assert.DoesNotContain(SheetRuleEngine.RawList(sheet, SheetModel.ConditionsKey), c => c == "Encumbered");
    }

    /// <summary>The derived condition is the same condition as one listed by hand: a sheet that is encumbered by its load and one that is lightly loaded with the condition listed agree on every number,
    /// and a sheet that has both applies it once.</summary>
    [Fact]
    public void TheDerivedCondition_DoesWhatTheListedOneDoes_AndHandAddedAsWellIsAppliedOnce()
    {
        PinTheGear();
        var engine = Engine();
        var heavy = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit");
        var light = Warden(2, "bedroll");
        light[SheetModel.ConditionsKey] = new List<object> { "Encumbered" };
        var both = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit");
        both[SheetModel.ConditionsKey] = new List<object> { "Encumbered" };

        var a = engine.Recompute(heavy);
        var b = engine.Recompute(light);
        var c = engine.Recompute(both);

        foreach (var other in new[] { b, c })
        {
            Assert.Equal(a.ArmorClass!.Total, other.ArmorClass!.Total);
            Assert.Equal(a.SavingThrows.Select(s => (s.Key, s.Bonus)), other.SavingThrows.Select(s => (s.Key, s.Bonus)));
            Assert.Equal(a.Skills.Select(s => (s.Key, s.Bonus)), other.Skills.Select(s => (s.Key, s.Bonus)));
            Assert.Equal(Speed(a), Speed(other));
        }

        var bare = engine.Recompute(Warden(2, "bedroll"));
        Assert.Equal(Speed(bare) - 10, Speed(c)); // once, not twice
        Assert.Equal(bare.ArmorClass!.Total - 1, c.ArmorClass!.Total);

        var held = Held(both);
        Assert.Single(held, h => h.Name == "Encumbered");
        Assert.Contains(held, h => h is { Name: "Encumbered", Listed: true, Derived: false }); // the GM's own stays removable
        Assert.Single(Held(heavy), h => h.Name == "Encumbered" && h.Derived);
    }

    [Fact]
    public void MoreThanTheMostCannotBeCarried_AndTheSheetSaysSo()
    {
        PinTheGear();
        var engine = Engine();

        var atMost = engine.Recompute(Warden(2, "chest|qty:6")); // 12
        Assert.Equal(12, atMost.CarriedWeight);
        Assert.DoesNotContain(atMost.Warnings, w => w.Key == "Actor.Rule.OverCapacity");
        Assert.True(atMost.IsEncumbered);

        var over = engine.Recompute(Warden(2, "chest|qty:6", "chain-10-feet")); // 13
        Assert.Contains(over.Warnings, w => w.Key == "Actor.Rule.OverCapacity");
    }

    [Fact]
    public void ALoadWithOnlyLightItems_NeverEncumbersUntilTenOfThemMakeABulkOverTheLimit()
    {
        PinTheGear();
        var engine = Engine();

        // 70 light items are 7 Bulk, at the limit; 80 are 8.
        var at = Warden(2, "bedroll|qty:70");
        Assert.False(engine.Recompute(at).IsEncumbered);
        Assert.DoesNotContain(Held(at), h => h.Name == "Encumbered");
        var over = Warden(2, "bedroll|qty:80");
        Assert.True(engine.Recompute(over).IsEncumbered);
        Assert.Contains(Held(over), h => h.Name == "Encumbered");
    }

    // ---- A load that changed outside the sheet page, and one that is older than the stored key ----

    [Fact]
    public void WhenAnItemIsHandedOver_TheGiverLosesTheConditionAndTheReceiverGainsIt()
    {
        PinTheGear();
        var engine = Engine();
        var giver = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit"); // 8: encumbered
        var taker = Warden(2, "chest|qty:3", "chain-10-feet");                 // 7: not
        engine.Recompute(giver);
        engine.Recompute(taker);
        Assert.Contains(Held(giver), h => h.Name == "Encumbered");
        Assert.DoesNotContain(Held(taker), h => h.Name == "Encumbered");

        // What the repository's move does to the two inventories, then what the caller's settle does to each sheet before the one save.
        giver["inventory"] = new List<object> { "chest|qty:3", "chain-10-feet" };
        taker["inventory"] = new List<object> { "chest|qty:3", "chain-10-feet", "climbing-kit" };
        SheetRuleEngine.SettleCarried(_system, new PackResolver(_registry), giver);
        SheetRuleEngine.SettleCarried(_system, new PackResolver(_registry), taker);

        Assert.DoesNotContain(Held(giver), h => h.Name is "Encumbered" or "Clumsy");
        Assert.False(giver.ContainsKey(SheetModel.DerivedConditionsKey));
        Assert.Contains(Held(taker), h => h.Name == "Encumbered");
        Assert.Contains(Held(taker), h => h is { Name: "Clumsy", Value: 1 });
    }

    [Fact]
    public void WithoutALibrary_SettlingLeavesTheSheetAsItIs()
    {
        var sheet = Warden(2, "chest|qty:9");
        sheet[SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" };

        SheetRuleEngine.SettleCarried(_system, NullEntryResolver.Instance, sheet);

        Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(sheet, SheetModel.DerivedConditionsKey));
    }

    [Fact]
    public void ALiveEvaluation_WeighsTheGearItself_NotTheStoredKey()
    {
        PinTheGear();
        var engine = Engine();
        var light = Warden(2, "chest|qty:3", "chain-10-feet"); // 7
        var bare = engine.Recompute(light);
        var heavy = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit"); // 8
        var encumbered = engine.Recompute(heavy);

        // Stored keys older than the items: a key where there is no load, and none where there is.
        var staleOn = new Dictionary<string, object>(light) { [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" } };
        var staleOff = new Dictionary<string, object>(heavy);
        staleOff.Remove(SheetModel.DerivedConditionsKey);

        Assert.Equal(bare.ArmorClass!.Total, engine.EvaluateLive(staleOn).ArmorClass!.Total);
        Assert.Equal(encumbered.ArmorClass!.Total, engine.EvaluateLive(staleOff).ArmorClass!.Total);
        Assert.DoesNotContain(Held(staleOn), h => h.Name == "Encumbered");
        Assert.Contains(Held(staleOff), h => h.Name == "Encumbered");
        Assert.Equal(Speed(encumbered), Speed(engine.EvaluateLive(new Dictionary<string, object>(staleOff))));
    }

    [Fact]
    public void ALiveEvaluationWithNoLibrary_KeepsTheStoredKey()
    {
        var sheet = Warden(2, "chest|qty:9");
        sheet[SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" };

        new SheetRuleEngine(_system, NullEntryResolver.Instance).EvaluateLive(sheet);

        Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(sheet, SheetModel.DerivedConditionsKey));
    }

    // ---- A familiar does not take its master's load ----

    private sealed class Actors(Dictionary<string, object> master) : ILinkedSheets
    {
        public IReadOnlyDictionary<string, object>? Sheet(string actorId) => actorId == "master" ? master : null;
    }

    [Fact]
    public void AnEncumberedMaster_LeavesTheFamiliarsArmorClassAndReflexAlone()
    {
        PinTheGear();
        var engine = Engine();
        var light = Warden(2, "bedroll");
        var heavy = Warden(2, "chest|qty:3", "chain-10-feet", "climbing-kit");
        var lightMaster = engine.Recompute(light);
        var heavyMaster = engine.Recompute(heavy);
        Assert.Equal(lightMaster.ArmorClass!.Total - 1, heavyMaster.ArmorClass!.Total); // the master itself is clumsy

        var familiarOf = (Dictionary<string, object> master) =>
            engine.Recompute(new Dictionary<string, object> { ["kind"] = "familiar", ["link__master"] = "master" }, new Actors(master));
        var withLight = familiarOf(light);
        var withHeavy = familiarOf(heavy);

        foreach (var key in new[] { "ac", "reflex", "fortitude", "will" })
        {
            Assert.Equal(Convert.ToDouble(withLight.Model!.Values[key]), Convert.ToDouble(withHeavy.Model!.Values[key]));
        }
    }

    // ---- Other systems ----

    [Fact]
    public async Task ASystemThatNamesNoLimit_IsUntouched_NothingIsDerivedAndNoKeyIsWritten()
    {
        var srd = _loader.GetDefinition("srd5e")!;
        Assert.Null(srd.SheetRules!.Inventory!.Encumbered);
        Assert.Null(srd.SheetRules.Inventory.Weight);
        var engine = new SheetRuleEngine(srd, new PackResolver(_registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);

        var result = engine.Recompute(sheet);

        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
        Assert.Null(result.EncumberedAbove);
        Assert.False(result.IsEncumbered);
        // The numeric weight path and its capacity are as they were (str * 15).
        Assert.Equal((long?)(YamlValues.GetInt(sheet, "str")!.Value * 15), result.CarryingCapacity);
        await Task.CompletedTask;
    }

    [Fact]
    public void AKeyLeftOverFromRulesThatChanged_BringsNothing()
    {
        var srd = _loader.GetDefinition("srd5e")!;
        var sheet = new Dictionary<string, object> { [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" } };

        Assert.Empty(SheetConditions.Holding(srd, sheet));
        new SheetRuleEngine(srd, new PackResolver(_registry)).Recompute(sheet);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
    }
}

/// <summary>The loader says what is wrong with the Bulk and Encumbered settings of <c>sheetRules.inventory</c>, takes them when they are right, and has them off by default.</summary>
public class InventoryBulkSettingsLoaderTests
{
    private static string Yaml(string inventory) =>
        "id: ok\nname: X\nattributes:\n  - key: a\nactorFields:\n  - { key: lvl, label: L, type: Number }\n"
        + "entityTypes:\n  - type: c\nconditions: [Heavy]\nconditionEffects:\n  Strained: { implies: [ { condition: Heavy } ] }\n"
        + "sheetRules:\n  inventory: { types: [c], " + inventory + " }\n  derived: [ { key: b, label: B, formula: \"2\" } ]\n";

    [Theory]
    [InlineData("weight: { property: '' }", "weight.property is required")]
    [InlineData("weight: { property: bulk, light: { value: '' } }", "weight.light.value is required")]
    [InlineData("weight: { property: bulk, light: { value: L, per: 0 } }", "weight.light.per must be 1 or more")]
    [InlineData("weight: { property: bulk, light: { value: L }, negligible: [l] }", "negligible lists 'L', which is also the light word")]
    [InlineData("encumbered: { above: '', condition: Heavy }", "encumbered.above is required")]
    [InlineData("encumbered: { above: '5', condition: '' }", "encumbered.condition is required")]
    [InlineData("encumbered: { above: '5', condition: Nope }", "encumbered.condition 'Nope' is not one of the system's conditions")]
    public void ABadSetting_IsRefusedWithAReadableMessage(string inventory, string fragment)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(Yaml(inventory)));
        Assert.Contains(fragment, ex.Message);
    }

    [Fact]
    public void TheReservedKey_IsRefusedAsAnActorField_EvenOnASystemWithNoSheetRules()
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(
            "id: ok\nname: X\nactorFields:\n  - { key: derived_conditions, label: D, type: Text }\n"));
        Assert.Contains("derived_conditions", ex.Message);
        Assert.Contains("reserved", ex.Message);
    }

    [Fact]
    public void RightSettings_AreTaken_AndTheirDefaultsAreOff()
    {
        var rules = SystemDefinitionLoader.Parse(Yaml("weight: { property: bulk, light: { value: L }, negligible: ['—'] }, encumbered: { above: '5 + mod(a)', condition: Heavy }")).SheetRules!.Inventory!;
        Assert.Equal("bulk", rules.Weight!.Property);
        Assert.Equal(("L", 10), (rules.Weight.Light!.Value, rules.Weight.Light.Per));
        Assert.Equal(new[] { "—" }, rules.Weight.Negligible);
        Assert.Equal(("5 + mod(a)", "Heavy"), (rules.Encumbered!.Above, rules.Encumbered.Condition));

        // A condition that only has effects is a condition too.
        Assert.NotNull(SystemDefinitionLoader.Parse(Yaml("encumbered: { above: '5', condition: Strained }")).SheetRules!.Inventory!.Encumbered);

        var plain = SystemDefinitionLoader.Parse(Yaml("weightProperty: weight")).SheetRules!.Inventory!;
        Assert.Null(plain.Weight);
        Assert.Null(plain.Encumbered);
        Assert.Equal("weight", plain.WeightProperty);
    }
}
