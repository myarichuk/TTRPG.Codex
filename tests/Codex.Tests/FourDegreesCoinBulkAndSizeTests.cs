using Codex.Core;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Plugin.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The Bulk of coins and the Bulk conversions of other sizes on a Four Degrees sheet (rules-core entries <c>bulk-of-coins</c> and <c>bulk-conversions-for-different-sizes</c>): every 1000
/// coins weigh 1 Bulk, rounded down, and never join the light items; a Large, Huge or Gargantuan character counts lighter items as nothing or as light and carries more, a Tiny one carries less.
/// </summary>
public class FourDegreesCoinBulkAndSizeTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";

    private readonly PluginLoader _loader = new(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(new ContentRegistry()));
    private SystemDefinition _system = null!;

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Gear made up for the sums, so each printed Bulk is held on its own.</summary>
    private sealed class StubGear(params string[] off) : IEntryResolver
    {
        public IReadOnlySet<string> RulesOff { get; } = off.ToHashSet();

        public ContentEntry? Resolve(string type, string id) => type == "gear" && Bulks.TryGetValue(id, out var bulk)
            ? new ContentEntry { Id = id, Type = "gear", Name = "Item " + id, SystemId = SystemId, Properties = bulk is null ? new() : new() { ["bulk"] = bulk } }
            : null;
        public IEnumerable<ContentEntry> Candidates(string type) => Enumerable.Empty<ContentEntry>();

        private static readonly Dictionary<string, object?> Bulks = new()
        {
            ["light"] = "L", ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["dash"] = "—", ["empty"] = "", ["none"] = null
        };
    }

    private SheetRuleEngine Engine(params string[] off) => new(_system, new StubGear(off));

    private Dictionary<string, object> Warden(long str, string? size, params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? str : 2L;
        if (size != null) sheet["ancestrySize"] = size;
        sheet["inventory"] = inventory.Cast<object>().ToList();
        return sheet;
    }

    private Dictionary<string, object> WithCoins(Dictionary<string, object> sheet, long cp = 0, long sp = 0, long gp = 0, long pp = 0)
    {
        sheet["cp"] = cp;
        sheet["sp"] = sp;
        sheet["gp"] = gp;
        sheet["pp"] = pp;
        return sheet;
    }

    private double Carried(Dictionary<string, object> sheet) => Engine().Evaluate(sheet).CarriedWeight;

    // ---- Coins ----

    [Theory]
    [InlineData(999L, 0L, 0L, 0L, 0.0)]
    [InlineData(0L, 0L, 0L, 1000L, 1.0)]
    [InlineData(400L, 300L, 200L, 99L, 0.0)]       // 999 of mixed denominations
    [InlineData(400L, 300L, 200L, 100L, 1.0)]      // 1000 of mixed denominations
    [InlineData(1000L, 500L, 400L, 99L, 1.0)]      // 1999
    [InlineData(1000L, 1000L, 0L, 0L, 2.0)]        // 2000
    public void ACoinTotalOfAThousandIsOneBulk_AnyDenomination_RoundedDown(long cp, long sp, long gp, long pp, double expected)
    {
        Assert.Equal(expected, Carried(WithCoins(Warden(2, null), cp, sp, gp, pp)));
    }

    [Fact]
    public void CoinsAddToTheItems_AndNeverJoinTheLightItems()
    {
        Assert.Equal(0, Carried(WithCoins(Warden(2, null, "light|qty:9"), gp: 999)));  // 9 light items + 999 coins: nothing
        Assert.Equal(1, Carried(WithCoins(Warden(2, null, "light|qty:9"), gp: 1000))); // the coins are 1, the light items still 0
        Assert.Equal(4, Carried(WithCoins(Warden(2, null, "two", "light|qty:10"), cp: 1000))); // 2 + (10 light = 1) + 1000 coins = 1
    }

    [Fact]
    public void SizeDoesNotConvertCoins()
    {
        Assert.Equal(1, Carried(WithCoins(Warden(2, "Large"), gp: 1000)));
        Assert.Equal(1, Carried(WithCoins(Warden(2, "Huge"), gp: 1999)));
        Assert.Equal(1, Carried(WithCoins(Warden(2, "Tiny"), sp: 1000)));
    }

    [Fact]
    public void CoinsCountForTheLimitsAndTheCondition()
    {
        var sheet = WithCoins(Warden(2, null), gp: 8000); // 8 Bulk over the limit of 7, under the most of 12
        var result = Engine().Recompute(sheet);

        Assert.Equal(8, result.CarriedWeight);
        Assert.True(result.IsEncumbered);
        Assert.Contains(SheetConditions.Holding(_system, sheet), h => h.Name == "Encumbered");
    }

    [Fact]
    public void TheCoinFieldsAreNumbersThatStartAtNothing()
    {
        foreach (var key in new[] { "cp", "sp", "gp", "pp" })
        {
            var field = _system.ActorFields.Single(f => f.Key == key);
            Assert.Equal(FieldType.Number, field.Type);
            Assert.Equal(0, field.Min);
            Assert.NotNull(field.DefaultValue);
            Assert.Equal(0L, Convert.ToInt64(field.DefaultValue));
        }
    }

    [Fact]
    public void SpendingCoinsBackUnderTheLimit_ClearsEncumbered()
    {
        var sheet = WithCoins(Warden(2, null), gp: 8000); // 8 over the limit of 7
        Assert.True(Engine().Recompute(sheet).IsEncumbered);
        Assert.Contains(SheetConditions.Holding(_system, sheet), h => h.Name == "Encumbered");

        sheet["gp"] = 7000L; // exactly the limit
        var result = Engine().Recompute(sheet);

        Assert.Equal(7, result.CarriedWeight);
        Assert.False(result.IsEncumbered);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
        Assert.DoesNotContain(SheetConditions.Holding(_system, sheet), h => h.Name is "Encumbered" or "Clumsy");
    }

    // ---- The table's switches (CampaignDocument.RulesOff, carried to the engine by the resolver) ----

    [Fact]
    public void WithCoinBulkSwitchedOff_CoinsWeighNothing_ButItemsAndTheLimitsStayAsTheyWere()
    {
        var sheet = WithCoins(Warden(2, "Large", "three"), gp: 5000);

        var on = Engine().Evaluate(sheet);
        var off = Engine(HouseRules.CoinBulk).Evaluate(sheet);

        Assert.Equal(8, on.CarriedWeight);   // 3 + 5000 coins
        Assert.Equal(3, off.CarriedWeight);  // the item still counts
        Assert.Equal(on.EncumberedAbove, off.EncumberedAbove);
        Assert.Equal(on.CarryingCapacity, off.CarryingCapacity);
        Assert.Equal(1, Engine(HouseRules.CoinBulk).Evaluate(WithCoins(Warden(2, null, "one"), gp: 1000)).CarriedWeight);
        Assert.Equal(1, Engine().Evaluate(WithCoins(Warden(2, null), gp: 1000)).CarriedWeight); // a default campaign counts coins
    }

    [Fact]
    public void WithAllCarriedWeightSwitchedOff_NothingIsWorkedOut_AndAStoredEncumberedIsCleared()
    {
        var sheet = WithCoins(Warden(2, null, "five|qty:20"), gp: 50000);
        Engine().Recompute(sheet);
        Assert.Contains(SheetConditions.Holding(_system, sheet), h => h.Name == "Encumbered");

        var off = Engine(HouseRules.CarriedWeight);
        var result = off.Recompute(sheet);

        Assert.False(result.TracksCarried);
        Assert.Equal(0, result.CarriedWeight);
        Assert.Null(result.EncumberedAbove);
        Assert.Null(result.CarryingCapacity);
        Assert.False(result.IsEncumbered);
        Assert.DoesNotContain(result.Warnings, w => w.Key == "Actor.Rule.OverCapacity");
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
        Assert.DoesNotContain(SheetConditions.Holding(_system, sheet), h => h.Name is "Encumbered" or "Clumsy");

        // The table's live read, and a settle after a handover, clear it as well.
        sheet[SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" };
        off.EvaluateLive(sheet);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
        sheet[SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" };
        SheetRuleEngine.SettleCarried(_system, new StubGear(HouseRules.CarriedWeight), sheet);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));

        // On again, the same sheet is encumbered.
        Assert.True(Engine().Recompute(sheet).IsEncumbered);
    }

    [Fact]
    public void AResolverWrapper_ForwardsTheSwitchedOffRules()
    {
        var inner = new StubGear(HouseRules.CarriedWeight, HouseRules.CoinBulk);

        var wrapped = new WithProposed(inner);

        Assert.Contains(HouseRules.CarriedWeight, wrapped.RulesOff);
        Assert.Contains(HouseRules.CoinBulk, wrapped.RulesOff);
        Assert.Empty(new WithProposed(new StubGear()).RulesOff);
        Assert.Empty(((IEntryResolver)NullEntryResolver.Instance).RulesOff); // a resolver that says nothing has every rule on
    }

    [Fact]
    public void ALiveEvaluation_WeighsTheCoinsItIsGiven_NotTheStoredKey()
    {
        var sheet = WithCoins(Warden(2, null), gp: 8000);
        Engine().Recompute(sheet);
        Assert.Contains(SheetConditions.Holding(_system, sheet), h => h.Name == "Encumbered");

        sheet["gp"] = 1000L;
        var live = Engine().EvaluateLive(sheet);

        Assert.Equal(1, live.CarriedWeight);
        Assert.DoesNotContain(SheetConditions.Holding(_system, sheet), h => h.Name == "Encumbered");
    }

    [Fact]
    public void SettlingACarriedLoad_ReadsTheSizeOfTheSheet()
    {
        // 3-Bulk items count as printed for a Large character, whose limit is 14 (7 doubled).
        var heavy = Warden(2, "Large", "three|qty:5"); // 15 Bulk, over 14
        SheetRuleEngine.SettleCarried(_system, new StubGear(), heavy);
        Assert.Contains(SheetConditions.Holding(_system, heavy), h => h.Name == "Encumbered");

        var light = Warden(2, "Large", "three|qty:4"); // 12 Bulk, under 14 (a standard size would be encumbered by it)
        SheetRuleEngine.SettleCarried(_system, new StubGear(), light);
        Assert.DoesNotContain(SheetConditions.Holding(_system, light), h => h.Name == "Encumbered");

        var standard = Warden(2, "Medium", "three|qty:4");
        SheetRuleEngine.SettleCarried(_system, new StubGear(), standard);
        Assert.Contains(SheetConditions.Holding(_system, standard), h => h.Name == "Encumbered");
    }

    [Fact]
    public void ALightWordThreshold_IsBelowEveryNumber_AZeroItemIsNotAtOrBelowIt()
    {
        var large = _system.SheetRules!.Inventory!.Sizes!.By["Large"];
        large.Light = "L";
        large.Negligible = null;

        // Light items are converted to light items (they stay light); an item printing 0 is as printed (0), not a light item.
        Assert.Equal(0, Carried(Warden(2, "Large", "zero|qty:20")));
        Assert.Equal(2, Carried(Warden(2, "Large", "light|qty:20")));

        large.Light = null;
        large.Negligible = "L";
        Assert.Equal(0, Carried(Warden(2, "Large", "light|qty:20", "zero|qty:20")));
    }

    // ---- Sizes ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Small")]
    [InlineData("Medium")]
    [InlineData("Gigantic")] // not a size of this system: standard
    public void AStandardOrUnknownSize_ChangesNothing(string? size)
    {
        Assert.Equal(1, Carried(Warden(2, size, "light|qty:10")));
        Assert.Equal(10, Carried(Warden(2, size, "one|qty:10")));
        var result = Engine().Evaluate(Warden(2, size));
        Assert.Equal(7, result.EncumberedAbove);
        Assert.Equal(12, result.CarryingCapacity);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void ALarge_CountsLightAsNothing_AndTenOneBulkItemsAsOne()
    {
        Assert.Equal(0, Carried(Warden(2, "Large", "one|qty:9")));
        Assert.Equal(1, Carried(Warden(2, "Large", "one|qty:10")));
        Assert.Equal(1, Carried(Warden(2, "Large", "one|qty:19")));
        Assert.Equal(0, Carried(Warden(2, "Large", "light|qty:50")));  // L counts nothing
        Assert.Equal(3, Carried(Warden(2, "Large", "three")));         // above the light threshold: as printed
        Assert.Equal(2, Carried(Warden(2, "Large", "two")));
        Assert.Equal(1, Carried(Warden(2, "Large", "one|qty:5", "one|qty:5"))); // the converted items of the whole load are counted, then divided
        Assert.Equal(4, Carried(Warden(2, "Large", "three", "one|qty:10")));
    }

    [Fact]
    public void AHuge_CountsOneBulkAsNothing_AndTwoAsLight()
    {
        Assert.Equal(0, Carried(Warden(2, "Huge", "one|qty:100", "light|qty:100")));
        Assert.Equal(0, Carried(Warden(2, "Huge", "two|qty:9")));
        Assert.Equal(1, Carried(Warden(2, "Huge", "two|qty:10")));
        Assert.Equal(3, Carried(Warden(2, "Huge", "three")));
        Assert.Equal(1, Carried(Warden(2, "Huge", "two|qty:5", "two|qty:5")));
    }

    [Fact]
    public void AGargantuan_CountsUpToTwoAsNothing_AndThreeAndFourAsLight()
    {
        Assert.Equal(0, Carried(Warden(2, "Gargantuan", "light|qty:100", "one|qty:100", "two|qty:100")));
        Assert.Equal(0, Carried(Warden(2, "Gargantuan", "three|qty:9")));
        Assert.Equal(0, Carried(Warden(2, "Gargantuan", "three")));   // a single 3-Bulk item is one light item: 0 Bulk
        Assert.Equal(1, Carried(Warden(2, "Gargantuan", "three|qty:5", "four|qty:5")));
        Assert.Equal(5, Carried(Warden(2, "Gargantuan", "five")));
    }

    [Fact]
    public void ATiny_CountsTheDashAsLight_AndAnEmptyBulkAsNothing()
    {
        Assert.Equal(1, Carried(Warden(2, "Tiny", "dash|qty:10")));
        Assert.Equal(0, Carried(Warden(2, "Tiny", "dash|qty:9")));
        Assert.Equal(1, Carried(Warden(2, "Tiny", "dash|qty:5", "light|qty:5"))); // the dash and L share the pool
        Assert.Equal(0, Carried(Warden(2, "Tiny", "empty|qty:50", "none|qty:50")));
        Assert.Equal(3, Carried(Warden(2, "Tiny", "three")));
        Assert.Equal(0, Carried(Warden(2, null, "dash|qty:50"))); // at the standard size the dash is nothing
    }

    [Theory]
    [InlineData("Tiny", 3, 6)]            // floor((5 + 2) / 2) = 3, floor((10 + 2) / 2) = 6
    [InlineData("Small", 7, 12)]
    [InlineData("Large", 14, 24)]
    [InlineData("Huge", 28, 48)]
    [InlineData("Gargantuan", 56, 96)]
    public void TheLimitsAreScaledBySize_AndRoundedDown(string size, long above, long most)
    {
        var result = Engine().Evaluate(Warden(2, size));

        Assert.Equal(above, result.EncumberedAbove);
        Assert.Equal(most, result.CarryingCapacity);
    }

    [Fact]
    public void ATinyWithAnOddStrength_FloorsTheHalf()
    {
        var result = Engine().Evaluate(Warden(1, "Tiny")); // (5 + 1) / 2 = 3; (10 + 1) / 2 = 5.5 -> 5

        Assert.Equal(3, result.EncumberedAbove);
        Assert.Equal(5, result.CarryingCapacity);
        var odd = Engine().Evaluate(Warden(0, "Tiny")); // 5 / 2 = 2.5 -> 2; 10 / 2 = 5
        Assert.Equal(2, odd.EncumberedAbove);
        Assert.Equal(5, odd.CarryingCapacity);
    }

    [Fact]
    public void TheSummaryTheConditionAndTheWarning_UseTheSameScaledLimits()
    {
        // A Tiny character with Strength +2: encumbered above 3, cannot carry more than 6.
        var atLimit = Warden(2, "Tiny", "three");
        var summary = Engine().Recompute(atLimit);
        Assert.Equal(3, summary.CarriedWeight);
        Assert.Equal(3, summary.EncumberedAbove);
        Assert.False(summary.IsEncumbered);
        Assert.DoesNotContain(SheetConditions.Holding(_system, atLimit), h => h.Name == "Encumbered");
        Assert.DoesNotContain(summary.Warnings, w => w.Key == "Actor.Rule.OverCapacity");

        var encumbered = Warden(2, "Tiny", "four");
        var over = Engine().Recompute(encumbered);
        Assert.Equal(4, over.CarriedWeight);
        Assert.True(over.IsEncumbered);
        Assert.Contains(SheetConditions.Holding(_system, encumbered), h => h.Name == "Encumbered");
        Assert.DoesNotContain(over.Warnings, w => w.Key == "Actor.Rule.OverCapacity");

        var tooMuch = Warden(2, "Tiny", "five", "two");
        var most = Engine().Recompute(tooMuch);
        Assert.Equal(7, most.CarriedWeight);
        Assert.Contains(most.Warnings, w => w.Key == "Actor.Rule.OverCapacity");

        // A Large one carries that same load without a condition, and the condition goes with the size.
        var large = Warden(2, "Large", "five", "four", "three"); // 12 Bulk, under 14
        var big = Engine().Recompute(large);
        Assert.Equal(14, big.EncumberedAbove);
        Assert.False(big.IsEncumbered);
        Assert.DoesNotContain(SheetConditions.Holding(_system, large), h => h.Name == "Encumbered");
        large["ancestrySize"] = "Tiny";
        var shrunk = Engine().Recompute(large);
        Assert.True(shrunk.IsEncumbered);
        Assert.Contains(SheetConditions.Holding(_system, large), h => h.Name == "Encumbered");
    }

    // ---- The loader ----

    private static string Yaml(string inventory) =>
        "id: ok\nname: X\nattributes:\n  - key: a\nactorFields:\n  - { key: lvl, label: L, type: Number }\n  - { key: gold, label: G, type: Number }\n  - { key: note, label: N, type: Text }\n"
        + "  - { key: sz, label: S, type: Dropdown, options: [Tiny, Large] }\nentityTypes:\n  - type: c\n"
        + "sheetRules:\n  inventory: { types: [c], weight: { property: bulk, light: { value: L } }, " + inventory + " }\n  derived: [ { key: b, label: B, formula: \"2\" } ]\n";

    [Theory]
    [InlineData("coins: { fields: [note] }", "coins.fields 'note' is not a Number field")]
    [InlineData("coins: { fields: [missing] }", "coins.fields 'missing' is not an actor field")]
    [InlineData("coins: { fields: [] }", "coins.fields is required")]
    [InlineData("coins: { fields: [gold], per: 0 }", "coins.per must be 1 or more")]
    [InlineData("sizes: { field: nope, by: { Large: { limit: 2 } } }", "sizes.field 'nope' is not an actor field")]
    [InlineData("sizes: { by: { Large: { limit: 2 } } }", "sizes.field is required")]
    [InlineData("sizes: { field: sz }", "sizes.by is required")]
    [InlineData("sizes: { field: sz, by: { Large: { limit: 0 } } }", "sizes.by.Large.limit must be more than 0")]
    [InlineData("sizes: { field: sz, by: { Large: { light: heavy } } }", "light 'heavy' is neither a number nor the light word")]
    [InlineData("sizes: { field: sz, by: { Large: { negligible: '?' } } }", "negligible '?' is neither a number nor the light word")]
    [InlineData("sizes: { field: sz, by: { Large: { light: 1, negligible: 2 } } }", "negligible must be below light")]
    [InlineData("sizes: { field: sz, by: { Large: { light: L, negligible: L } } }", "negligible must be below light")]
    public void ABadCoinOrSizeSetting_IsRefusedWithAReadableMessage(string inventory, string fragment)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(Yaml(inventory)));
        Assert.Contains(fragment, ex.Message);
    }

    [Theory]
    [InlineData("sizes: { field: sz, by: { Giant: { limit: 2 } } }", "sizes.by 'Giant' is not one of the options of the field 'sz'")]
    [InlineData("sizes: { field: sz, by: { Large: { limit: 2 }, large: { limit: 3 } } }", "names 'Large' more than once")]
    public void SizeNamesMustBeTheOptionsOfTheField_AndMustNotClashIgnoringCase(string inventory, string fragment)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(Yaml(inventory)));
        Assert.Contains(fragment, ex.Message);
    }

    [Fact]
    public void ASizeNameIsComparedIgnoringCase()
    {
        Assert.NotNull(SystemDefinitionLoader.Parse(Yaml("sizes: { field: sz, by: { large: { limit: 2 } } }")).SheetRules!.Inventory!.Sizes);
    }

    [Theory]
    [InlineData("sizes: { field: sz, by: { Large: { limit: 2, light: 1 } } }")]
    [InlineData("sizes: { field: sz, by: { Tiny: { limit: 0.5, negligibleAsLight: true } } }")]
    public void LightConversionsWithoutALightItem_AreRefused(string inventory)
    {
        var yaml = Yaml(inventory).Replace(", light: { value: L }", string.Empty);

        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        Assert.Contains("need sheetRules.inventory.weight.light", ex.Message);
    }

    [Fact]
    public void ASizeThatOnlyScalesTheLimits_NeedsNoLightItem()
    {
        var yaml = Yaml("sizes: { field: sz, by: { Large: { limit: 2 } } }").Replace(", light: { value: L }", string.Empty);

        Assert.NotNull(SystemDefinitionLoader.Parse(yaml).SheetRules!.Inventory!.Sizes);
    }

    [Fact]
    public void CoinsAndSizesWithoutATextWeight_AreRefused()
    {
        var withoutWeight = (string inventory) => Yaml(inventory).Replace("weight: { property: bulk, light: { value: L } }, ", string.Empty);

        var coins = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(withoutWeight("coins: { fields: [gold] }")));
        Assert.Contains("coins needs sheetRules.inventory.weight", coins.Message);

        var sizes = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(withoutWeight("sizes: { field: sz, by: { Large: { limit: 2 } } }")));
        Assert.Contains("sizes needs sheetRules.inventory.weight", sizes.Message);
    }

    [Fact]
    public void RightCoinAndSizeSettings_AreTaken_AndTheyAreOffByDefault()
    {
        var rules = SystemDefinitionLoader.Parse(Yaml("coins: { fields: [gold] }, sizes: { field: sz, by: { Tiny: { limit: 0.5, negligibleAsLight: true }, Large: { limit: 2, light: 1, negligible: L } } }")).SheetRules!.Inventory!;

        Assert.Equal(new[] { "gold" }, rules.Coins!.Fields);
        Assert.Equal(1000, rules.Coins.Per);
        Assert.Equal("sz", rules.Sizes!.Field);
        Assert.Equal(0.5, rules.Sizes.By["Tiny"].Limit);
        Assert.True(rules.Sizes.By["Tiny"].NegligibleAsLight);
        Assert.Equal(("1", "L", 2.0), (rules.Sizes.By["Large"].Light, rules.Sizes.By["Large"].Negligible, rules.Sizes.By["Large"].Limit));

        var plain = SystemDefinitionLoader.Parse(Yaml("weightUnit: Bulk")).SheetRules!.Inventory!;
        Assert.Null(plain.Coins);
        Assert.Null(plain.Sizes);
    }
}
