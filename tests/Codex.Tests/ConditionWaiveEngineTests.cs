using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A derived condition the GM waived (docs/CONDITION_WAIVE_DESIGN.md): the sheet still works it out and still lists it, but it brings no modifiers and implies nothing, the waive stays
/// stored while the numbers drop and rise again, and lifting it makes it apply as before. Four Degrees' Encumbered is the real case: Speed -10 and Clumsy 1.
/// </summary>
public class ConditionWaiveEngineTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public ConditionWaiveEngineTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));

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

    // 8 Bulk against 5 + the Strength modifier (2): over the limit. The light load is 4.
    private static readonly string[] Heavy = { "chest|qty:3", "chain-10-feet", "climbing-kit" };
    private static readonly string[] Light = { "chest|qty:3" };

    private Dictionary<string, object> Warden(params string[] inventory)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 2L : 2L;
        sheet["inventory"] = inventory.Cast<object>().ToList();
        return sheet;
    }

    private static double Speed(SheetEvaluation evaluation) => Convert.ToDouble(evaluation.Model!.Values["speed"], System.Globalization.CultureInfo.InvariantCulture);

    private IReadOnlyList<HeldCondition> Held(Dictionary<string, object> sheet, bool includeWaived = false) => SheetConditions.Holding(_system, sheet, includeWaived);

    // ---- What a waive does ----

    [Fact]
    public void AWaivedDerivedCondition_BringsNoModifiers_AndImpliesNothing_ButIsStillListedAsWaived()
    {
        var engine = Engine();
        var bare = engine.Recompute(Warden(Light));
        var sheet = Warden(Heavy);
        var encumbered = engine.Recompute(sheet);
        Assert.Equal(Speed(bare) - 10, Speed(encumbered));
        Assert.Contains(Held(sheet), h => h.Name == "Clumsy");

        Assert.True(SheetConditions.SetWaived(sheet, "Encumbered", "  Carried by the mule  "));
        var waived = engine.Recompute(sheet);

        // No modifiers: the Speed and armor class of a light sheet, and no Clumsy.
        Assert.Equal(Speed(bare), Speed(waived));
        Assert.Equal(bare.ArmorClass!.Total, waived.ArmorClass!.Total);
        Assert.DoesNotContain(Held(sheet), h => h.Name is "Encumbered" or "Clumsy");
        // Still listed, marked: it is set aside, not gone.
        var shown = Held(sheet, includeWaived: true);
        var line = Assert.Single(shown, h => h.Name == "Encumbered");
        Assert.True(line is { Waived: true, Derived: true, Listed: false, WaiveReason: "Carried by the mule" });
        Assert.DoesNotContain(shown, h => h.Name == "Clumsy");
        // The rules still derive it: the waive never touches the derived key.
        Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(sheet, SheetModel.DerivedConditionsKey));
        Assert.True(waived.IsEncumbered);
    }

    [Fact]
    public void ADerivedCondition_ThatIsNotWaived_IsNotMarked()
    {
        var sheet = Warden(Heavy);
        Engine().Recompute(sheet);

        var line = Assert.Single(Held(sheet, includeWaived: true), h => h.Name == "Encumbered");
        Assert.False(line.Waived);
        Assert.Null(line.WaiveReason);
    }

    [Fact]
    public void WhenTheNumbersDropAndRiseAgain_TheWaiveStays_AndTheConditionComesBackWaived()
    {
        var engine = Engine();
        var sheet = Warden(Heavy);
        engine.Recompute(sheet);
        SheetConditions.SetWaived(sheet, "Encumbered", "mule");

        // The load drops: nothing is derived, so there is nothing to show, but the waive is still stored.
        sheet["inventory"] = Light.Cast<object>().ToList();
        engine.Recompute(sheet);
        Assert.DoesNotContain(Held(sheet, includeWaived: true), h => h.Name == "Encumbered");
        Assert.Equal("mule", SheetConditions.Waived(sheet)["Encumbered"]);

        // It rises again while still waived: waived again, with no modifiers.
        var bare = Speed(engine.Recompute(Warden(Light)));
        sheet["inventory"] = Heavy.Cast<object>().ToList();
        var evaluation = engine.Recompute(sheet);
        Assert.Single(Held(sheet, includeWaived: true), h => h is { Name: "Encumbered", Waived: true });
        Assert.Equal(bare, Speed(evaluation));
        Assert.DoesNotContain(Held(sheet), h => h.Name is "Encumbered" or "Clumsy");
    }

    [Fact]
    public void LiftingTheWaive_MakesTheConditionApplyAgain_AndTheWaiveEndsOnlyThere()
    {
        var engine = Engine();
        var sheet = Warden(Heavy);
        engine.Recompute(sheet);
        var encumberedSpeed = Speed(engine.Recompute(sheet));
        SheetConditions.SetWaived(sheet, "Encumbered", null);
        engine.Recompute(sheet);

        Assert.True(SheetConditions.LiftWaived(sheet, "Encumbered"));
        var lifted = engine.Recompute(sheet);

        Assert.Equal(encumberedSpeed, Speed(lifted));
        Assert.Contains(Held(sheet), h => h.Name == "Clumsy");
        Assert.Contains(Held(sheet), h => h is { Name: "Encumbered", Derived: true });
        Assert.False(sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.False(SheetConditions.LiftWaived(sheet, "Encumbered")); // nothing left to lift
    }

    [Fact]
    public void AConditionTheGmAlsoListedByHand_HoldsAsUsual_WhateverTheWaive()
    {
        var sheet = Warden(Heavy);
        Engine().Recompute(sheet);
        sheet[SheetModel.ConditionsKey] = new List<object> { "Encumbered" };
        SheetConditions.SetWaived(sheet, "Encumbered", "mule");

        var held = Held(sheet, includeWaived: true);

        Assert.Single(held, h => h.Name == "Encumbered");
        Assert.Contains(held, h => h is { Name: "Encumbered", Listed: true, Waived: false });
        Assert.Contains(held, h => h.Name == "Clumsy");
    }

    [Fact]
    public void TheWaive_IsNeverWrittenByTheRules_AndSurvivesEveryRecompute()
    {
        var engine = Engine();
        var sheet = Warden(Heavy);
        SheetConditions.SetWaived(sheet, "Encumbered", "mule");

        for (var i = 0; i < 3; i++) engine.Recompute(sheet);
        sheet["inventory"] = new List<object>();
        engine.Recompute(sheet);

        Assert.Equal("mule", SheetConditions.Waived(sheet)["Encumbered"]);
        Assert.False(sheet.ContainsKey(SheetModel.DerivedConditionsKey));
    }

    [Fact]
    public void TheSheetsList_DrawsAWaivedCondition_WithItsReason_AndNoClumsy()
    {
        var sheet = Warden(Heavy);
        Engine().Recompute(sheet);
        SheetConditions.SetWaived(sheet, "Encumbered", "mule");

        var lines = ConditionLines.Holding(_system, sheet);

        var waived = Assert.Single(lines, l => l.Name == "Encumbered");
        Assert.True(waived is { Waived: true, Derived: true, Listed: false, Reason: "mule" });
        Assert.DoesNotContain(lines, l => l.Name == "Clumsy");
    }

    // ---- Reasons through sheet intents (the off-table remove, add and set-to-0) ----

    private SheetIntentResult Intent(Dictionary<string, object> sheet, params (string Key, object Value)[] fields) =>
        SheetIntents.Apply(_system, new PackResolver(_registry), sheet,
            new[] { new SheetIntent(SheetEvents.ConditionKind, null, fields.ToDictionary(f => f.Key, f => (object?)f.Value, StringComparer.Ordinal)) });

    [Fact]
    public void AnIntentThatEndsAValuedCondition_ForgetsItsReason_AndOneThatStartsItAgainHasNone()
    {
        var sheet = new Dictionary<string, object> { ["condition_frightened"] = 1L };
        SheetConditions.SetReason(sheet, "Frightened", "Fairy curse");

        var ended = Intent(sheet, ("remove", "Frightened"));

        Assert.Equal(0L, Convert.ToInt64(sheet["condition_frightened"]));
        Assert.Null(SheetConditions.ReasonOf(sheet, "Frightened"));
        Assert.Contains(SheetModel.ConditionReasonsKey, ended.Changed);

        // A reason left over from some other end path is not inherited by a new start.
        SheetConditions.SetReason(sheet, "Frightened", "stale");
        var started = Intent(sheet, ("add", "Frightened"), ("value", 1L));
        Assert.Equal(1L, Convert.ToInt64(sheet["condition_frightened"]));
        Assert.Null(SheetConditions.ReasonOf(sheet, "Frightened"));
        Assert.Contains(SheetModel.ConditionReasonsKey, started.Changed);

        // Raised while held: the reason it started with stays.
        SheetConditions.SetReason(sheet, "Frightened", "kept");
        Intent(sheet, ("add", "Frightened"), ("by", 1L));
        Assert.Equal("kept", SheetConditions.ReasonOf(sheet, "Frightened"));
    }

    [Fact]
    public void AnIntentThatAddsOrRemovesAListedCondition_LeavesNoOldReason()
    {
        var sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Prone" } };
        SheetConditions.SetReason(sheet, "Prone", "Tripped");

        var removed = Intent(sheet, ("remove", "Prone"));
        Assert.Null(SheetConditions.ReasonOf(sheet, "Prone"));
        Assert.Contains(SheetModel.ConditionReasonsKey, removed.Changed);

        SheetConditions.SetReason(sheet, "Prone", "stale");
        Intent(sheet, ("add", "Prone"));
        Assert.Null(SheetConditions.ReasonOf(sheet, "Prone"));
    }

    // ---- The stored shapes ----

    [Fact]
    public void AWaive_IsAMapOfNameToReason_WrittenAsANewMapEachTime()
    {
        var sheet = new Dictionary<string, object>();
        SheetConditions.SetWaived(sheet, "Encumbered", null);
        var first = sheet[SheetModel.WaivedConditionsKey];
        Assert.Equal("", Assert.IsAssignableFrom<IDictionary<string, object>>(first)["Encumbered"]);

        SheetConditions.SetWaived(sheet, "Encumbered", "mule");

        // An undo point holds a shallow copy of the sheet: a map changed in place would look unchanged to it.
        Assert.NotSame(first, sheet[SheetModel.WaivedConditionsKey]);
        Assert.Equal("", ((IDictionary<string, object>)first)["Encumbered"]);
        Assert.False(SheetConditions.SetWaived(sheet, "encumbered", "mule")); // the same waive again changes nothing, whatever the case
    }

    [Fact]
    public void AReason_IsKeptCleaned_ReplacedOrForgotten_AndTheKeyGoesWhenTheMapIsEmpty()
    {
        var sheet = new Dictionary<string, object>();

        Assert.True(SheetConditions.SetReason(sheet, "Frightened", " Fairy\r\n   curse "));
        Assert.Equal("Fairy curse", SheetConditions.ReasonOf(sheet, "frightened"));

        Assert.True(SheetConditions.SetReason(sheet, "Frightened", null)); // a later add without a reason leaves no old one behind
        Assert.Null(SheetConditions.ReasonOf(sheet, "Frightened"));
        Assert.False(sheet.ContainsKey(SheetModel.ConditionReasonsKey));
        Assert.False(SheetConditions.ClearReason(sheet, "Frightened"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   \r\n ", null)]
    [InlineData("  Fairy curse  ", "Fairy curse")]
    [InlineData("Fairy\ncurse\tfrom   the  wood", "Fairy curse from the wood")]
    public void CleanReason_TrimsAndMakesItOneLine(string? typed, string? expected) => Assert.Equal(expected, SheetConditions.CleanReason(typed));

    [Fact]
    public void CleanReason_CutsAtEightyCharacters()
    {
        var cleaned = SheetConditions.CleanReason(new string('a', 100) + " tail");

        Assert.Equal(80, cleaned!.Length);
        Assert.Equal(new string('a', 80), cleaned);
    }

    [Fact]
    public void TheNewKeys_AreReserved_ForActorFields()
    {
        var yaml = $$"""
            id: reserved
            name: Reserved
            actorFields:
              - { key: {{SheetModel.WaivedConditionsKey}}, label: Waived, type: Text }
              - { key: {{SheetModel.ConditionReasonsKey}}, label: Reasons, type: Text }
            """;

        var thrown = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        var errors = SystemDefinitionLoader.ErrorsOf(thrown);

        Assert.Contains(errors, e => e.Contains(SheetModel.WaivedConditionsKey));
        Assert.Contains(errors, e => e.Contains(SheetModel.ConditionReasonsKey));
    }
}
