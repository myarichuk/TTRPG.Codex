using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The ranger's Precision hunter's edge as a pick and as tick boxes on the Strike's damage roll, on the generated <c>rules-core</c> pack. The rules are the pack's class rows of the ranger: "Hunter's Edge" (level 1:
/// choose Flurry, Outwit or Precision; Precision is 1d8 precision damage the first time you hit your hunted prey in a round, 2d8 at 11th level, 3d8 at 19th) and "Masterful Hunter" (level 17: a Precision ranger's second hit
/// in a round on the prey deals 1d8 too; at 19th level the second deals 2d8 and the third 1d8), and the rules entry on precision damage (it adds to the Strike's own damage, of its type).
/// </summary>
public class FourDegreesHuntersEdgeTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private const string EdgeKey = "choice__ranger-class__hunters-edge";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesHuntersEdgeTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new Resolver(_registry));

    private Dictionary<string, object> Character(string cls, int level, string? edge, params string[] weapons)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = weapons.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        if (edge != null) SheetRuleEngine.SetChoice(sheet, EdgeKey, new[] { edge });
        return sheet;
    }

    private Dictionary<string, object> Ranger(int level, string? edge, params string[] weapons) => Character("ranger-class", level, edge, weapons.Length == 0 ? new[] { "longsword" } : weapons);

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    private static List<string> Amounts(SheetEvaluation evaluation, string weapon) => Strike(evaluation, weapon).DamageDice.Select(d => d.Amount).ToList();

    // ---- The pick ----

    [Fact]
    public void ARangerWithNoEdge_IsAskedForOne_WithAWarningAndNoBox()
    {
        var evaluation = Engine().Recompute(Ranger(1, null));

        var open = Assert.Single(evaluation.PendingChoices, c => c.Key == EdgeKey);
        Assert.Equal("Hunter's Edge", open.Label);
        Assert.Equal(SheetRuleEngine.ValueTarget, open.Target);
        Assert.Equal(1, open.Count);
        Assert.Equal(new[] { "Flurry", "Outwit", "Precision" }, open.Options.Select(o => o.Key));
        Assert.Equal("hunter's edge", open.Noun);
        Assert.Empty(open.Made);

        var warning = Assert.Single(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == EdgeKey);
        Assert.Equal("hunter's edge", warning.Args![3]);
        Assert.True(SheetRuleEngine.IsChoiceNotice(warning));
        Assert.DoesNotContain(evaluation.MadeChoices, c => c.Key == EdgeKey);
        Assert.Empty(Strike(evaluation, "longsword").DamageDice);
    }

    [Fact]
    public void ThePick_IsStoredUnderTheRowsKey_AndComesBackWhenTheSheetIsReloaded()
    {
        var engine = Engine();
        var sheet = Ranger(1, null);
        engine.ChangeChoice(sheet, EdgeKey, new[] { "Precision" });
        Assert.Equal(new[] { "Precision" }, SheetRuleEngine.RawList(sheet, EdgeKey));

        // A reloaded sheet is a new dictionary holding the same stored values.
        var reloaded = new Dictionary<string, object>(sheet);
        var evaluation = Engine().Recompute(reloaded);
        Assert.Equal(new[] { "Precision" }, Assert.Single(evaluation.MadeChoices, c => c.Key == EdgeKey).Made);
        Assert.DoesNotContain(evaluation.PendingChoices, c => c.Key == EdgeKey);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == EdgeKey);
        Assert.Equal(new[] { "+1d8" }, Amounts(evaluation, "longsword"));
    }

    [Fact]
    public void AStoredWordInAnotherCase_StillCounts_AndIsShownAsTheOptionsOwn()
    {
        var evaluation = Engine().Recompute(Ranger(1, "precision"));

        Assert.Equal(new[] { "Precision" }, Assert.Single(evaluation.MadeChoices, c => c.Key == EdgeKey).Made);
        Assert.Equal(new[] { "+1d8" }, Amounts(evaluation, "longsword"));
    }

    [Fact]
    public void AStoredWordThatIsNoLongerOffered_IsStale_AndTheEdgeIsOpenAgain()
    {
        var evaluation = Engine().Recompute(Ranger(1, "Mastery"));

        Assert.Contains(evaluation.Violations, v => v.FieldKey == EdgeKey && v.Key == SheetRuleEngine.ChoiceStaleKey && v.Message.Contains("Mastery", StringComparison.Ordinal));
        Assert.Contains(evaluation.PendingChoices, c => c.Key == EdgeKey);
        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == EdgeKey);
        Assert.Empty(Strike(evaluation, "longsword").DamageDice);
    }

    [Fact]
    public void ANonRanger_IsAskedNothing_EvenWithTheKeyOnTheSheet()
    {
        var sheet = Character("fighter-class", 19, "Precision", "longsword");
        var evaluation = Engine().Recompute(sheet);

        Assert.DoesNotContain(evaluation.PendingChoices.Concat(evaluation.MadeChoices), c => c.Key == EdgeKey);
        Assert.All(evaluation.Actions, a => Assert.Empty(a.DamageDice));
        Assert.DoesNotContain(Engine().AllOptIns(sheet), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
    }

    // ---- Hunter's Edge: Precision ----

    [Theory]
    [InlineData(1, "+1d8")]
    [InlineData(10, "+1d8")]
    [InlineData(11, "+2d8")]
    [InlineData(16, "+2d8")]
    [InlineData(19, "+3d8")]
    [InlineData(20, "+3d8")]
    public void PrecisionOffersOneBoxOnTheStrikesDamage_WhoseDiceGrowAtEleventhAndNineteenthLevel(int level, string firstHit)
    {
        var evaluation = Engine().Recompute(Ranger(level, "Precision", "longsword", "shortbow", "dagger"));

        foreach (var weapon in new[] { "longsword", "shortbow", "dagger" })
        {
            // Any Strike: the text names no weapon. The first-hit box is always the first of the Strike's boxes.
            Assert.Equal(firstHit, Strike(evaluation, weapon).DamageDice[0].Amount);
        }

        var offer = Strike(evaluation, "longsword").DamageDice[0];
        Assert.Equal("First hit on your hunted prey this round", offer.Label);
        Assert.Equal("Hunter's Edge", offer.Source);
        Assert.Equal("damage.entry.longsword", offer.Target);
        // The dice are beside the roll, never in the always-on damage: the longsword's 1d8 and a number (the Strength modifier, and weapon specialization at higher levels).
        Assert.Matches(@"^1d8\+\d+$", Strike(evaluation, "longsword").Damage!);
    }

    [Theory]
    [InlineData("Flurry")]
    [InlineData("Outwit")]
    public void AnotherEdge_OffersNoBox_AtAnyLevel(string edge)
    {
        foreach (var level in new[] { 1, 11, 17, 19 })
        {
            var evaluation = Engine().Recompute(Ranger(level, edge));
            Assert.Empty(Strike(evaluation, "longsword").DamageDice);
            Assert.Equal(new[] { edge }, Assert.Single(evaluation.MadeChoices, c => c.Key == EdgeKey).Made);
            Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == EdgeKey);
        }
    }

    [Fact]
    public void TheBoxIsOnTheDamageRollOfItsOwnStrike_AndNotOnTheAttackRoll()
    {
        var engine = Engine();
        var sheet = Ranger(1, "Precision", "longsword", "shortbow");
        var evaluation = engine.Recompute(sheet);
        var longsword = Strike(evaluation, "longsword");

        var damage = Assert.Single(engine.OptIns(sheet, engine.DamageSite(longsword)), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
        Assert.Equal("dice:strike:longsword#2", damage.Id);
        Assert.Equal("First hit on your hunted prey this round", damage.Label);
        Assert.Equal("+1d8", damage.Amount);
        Assert.True(damage.CanPay);

        Assert.DoesNotContain(engine.OptIns(sheet, engine.AttackSite(longsword)), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
        Assert.Equal("dice:strike:shortbow#2", Assert.Single(engine.OptIns(sheet, engine.DamageSite(Strike(evaluation, "shortbow"))), o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).Id);
    }

    // ---- Masterful Hunter ----

    [Theory]
    [InlineData(16, new[] { "+2d8" })]
    [InlineData(17, new[] { "+2d8", "+1d8" })]
    [InlineData(18, new[] { "+2d8", "+1d8" })]
    [InlineData(19, new[] { "+3d8", "+2d8", "+1d8" })]
    [InlineData(20, new[] { "+3d8", "+2d8", "+1d8" })]
    public void MasterfulHunter_AddsASecondHitBox_AndFromNineteenthLevelAThirdOne(int level, string[] amounts)
    {
        var evaluation = Engine().Recompute(Ranger(level, "Precision"));

        Assert.Equal(amounts, Amounts(evaluation, "longsword"));
        if (level >= 17)
        {
            var second = Strike(evaluation, "longsword").DamageDice[1];
            Assert.Equal("Second hit on your hunted prey this round", second.Label);
            Assert.Equal("Masterful Hunter", second.Source);
        }

        if (level >= 19)
        {
            var third = Strike(evaluation, "longsword").DamageDice[2];
            Assert.Equal("Third hit on your hunted prey this round", third.Label);
            Assert.Equal("Masterful Hunter", third.Source);
        }
    }

    [Theory]
    [InlineData("Flurry")]
    [InlineData("Outwit")]
    public void MasterfulHunterWithAnotherEdge_OffersNoPrecisionBox(string edge)
    {
        Assert.Empty(Strike(Engine().Recompute(Ranger(19, edge)), "longsword").DamageDice);
    }

    [Fact]
    public void MasterfulHunterBeforeAnEdgeIsPicked_OffersNothing()
    {
        Assert.Empty(Strike(Engine().Recompute(Ranger(19, null)), "longsword").DamageDice);
    }

    [Fact]
    public void TheThreeBoxesAreSeparateTickBoxes_ThePlayerTicksTheOneThatIsTheHit()
    {
        var engine = Engine();
        var sheet = Ranger(19, "Precision");
        var ids = engine.OptIns(sheet, engine.DamageSite(Strike(engine.Recompute(sheet), "longsword"))).Where(o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).Select(o => o.Id).ToList();

        Assert.Equal(new[] { "dice:strike:longsword#2", "dice:strike:longsword#3", "dice:strike:longsword#4" }, ids);
    }

    // ---- Ticking it ----

    [Fact]
    public void ATickedBox_AddsItsDiceToTheDamageRoll_AndAnUntickedOneAddsNothing()
    {
        var engine = Engine();
        var sheet = Ranger(11, "Precision");
        var longsword = Strike(engine.Recompute(sheet), "longsword");
        var tray = new RollBonusTray();

        var plain = tray.Build(engine, sheet, engine.DamageSite(longsword), longsword.Damage!, "Strike damage");
        Assert.Equal(longsword.Damage, plain.Expression);
        Assert.Empty(plain.Applied);

        tray.Set("dice:strike:longsword#2", true);
        var ticked = tray.Build(engine, sheet, engine.DamageSite(longsword), longsword.Damage!, "Strike damage");
        Assert.Equal(longsword.Damage + "+2d8", ticked.Expression);
        Assert.Equal("Strike damage (+2d8 First hit on your hunted prey this round)", ticked.Label);
        Assert.Equal("dice:strike:longsword#2", Assert.Single(ticked.Applied).Id);

        var attack = tray.Build(engine, sheet, engine.AttackSite(longsword), "1d20+9", "Strike");
        Assert.Equal("1d20+9", attack.Expression);
    }

    [Fact]
    public void ATickedSecondHitBox_AddsTheSecondHitDice()
    {
        var engine = Engine();
        var sheet = Ranger(19, "Precision");
        var longsword = Strike(engine.Recompute(sheet), "longsword");
        var tray = new RollBonusTray();
        tray.Set("dice:strike:longsword#3", true);

        var ticked = tray.Build(engine, sheet, engine.DamageSite(longsword), longsword.Damage!, "Strike damage");
        Assert.Equal(longsword.Damage + "+2d8", ticked.Expression);
        Assert.Equal("Strike damage (+2d8 Second hit on your hunted prey this round)", ticked.Label);
    }

    [Fact]
    public void ARogueStillGetsItsSneakAttackBoxes_OnTheSameIds()
    {
        // The ranger's rules come after sneak attack's in the list, so a rogue's ids are the ones they were.
        var engine = Engine();
        var sheet = Character("rogue-class", 5, null, "dagger");
        Assert.Equal("dice:strike:dagger#0", Assert.Single(engine.AllOptIns(sheet), o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).Id);
    }

    // ---- The loader ----

    private const string Header = """
        id: hunter
        name: Hunter
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
        entityTypes:
          - { type: weapon, label: Weapon }
        """;

    private const string Strikes = "\nsheetRules:\n  actions:\n    - key: strike\n      label: Strike\n      inventory: equipped\n      tag: weapons\n      damageDice:\n";

    private const string GoodDice = "        - { feature: Masterful Hunter, source: ranger-class, die: '8', fits: [{ attack: melee }], whenChoice: { feature: Hunter's Edge, choice: edge, is: Precision } }\n";

    private const string GoodChoice = "  featureChoices:\n    - { feature: Hunter's Edge, source: ranger-class, choice: edge, options: [Flurry, Outwit, Precision] }\n";

    private static string Errors(string damageDice, string choices)
    {
        try
        {
            SystemDefinitionLoader.Parse(Header + Strikes + damageDice + choices);
            return string.Empty;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    [Fact]
    public void AWellFormedChoiceAndGateLoad()
    {
        Assert.Equal(string.Empty, Errors(GoodDice, GoodChoice));
    }

    [Theory]
    [InlineData("{ feature: '', choice: edge, options: [A, B] }", "featureChoices[0]: feature is required")]
    [InlineData("{ feature: F, choice: '', options: [A, B] }", "featureChoices[0]: choice is required")]
    [InlineData("{ feature: F, choice: a__b, options: [A, B] }", "cannot contain '__'")]
    [InlineData("{ feature: F, choice: edge, options: [A] }", "options needs at least two words")]
    [InlineData("{ feature: F, choice: edge }", "options needs at least two words")]
    [InlineData("{ feature: F, choice: edge, options: [A, ''] }", "an option is empty")]
    [InlineData("{ feature: F, choice: edge, options: [A, a] }", "option 'A' is listed more than once")]
    [InlineData("{ feature: F, choice: edge, label: '  ', options: [A, B] }", "label is empty")]
    public void TheLoaderRefusesAMistakeInAFeatureChoice(string choice, string message)
    {
        Assert.Contains(message, Errors(GoodDice, "  featureChoices:\n    - " + choice + "\n"));
    }

    [Fact]
    public void TwoChoicesOfOneEntryWithOneId_WouldShareAStoredPick_AndAreRefused()
    {
        var both = "  featureChoices:\n    - { feature: A, source: ranger-class, choice: edge, options: [X, Y] }\n    - { feature: B, source: ranger-class, choice: edge, options: [X, Y] }\n";
        Assert.Contains("already asked by featureChoices[0]", Errors(GoodDice, both));
    }

    [Fact]
    public void TwoChoicesWithOneId_WhereOneLeavesTheSourceOut_MayShareAKey_AndAreRefused()
    {
        var both = "  featureChoices:\n    - { feature: A, source: ranger-class, choice: edge, options: [X, Y] }\n    - { feature: B, choice: edge, options: [X, Y] }\n";
        Assert.Contains("already asked by featureChoices[0]", Errors(GoodDice, both));
        var apart = "  featureChoices:\n    - { feature: A, source: ranger-class, choice: edge, options: [X, Y] }\n    - { feature: B, source: fighter-class, choice: edge, options: [X, Y] }\n";
        Assert.DoesNotContain("already asked by", Errors(GoodDice, apart));
    }

    [Theory]
    [InlineData("whenChoice: { feature: Hunter's Edge, choice: edge }", "whenChoice: is is required")]
    [InlineData("whenChoice: { feature: Hunter's Edge, is: Precision }", "whenChoice: choice is required")]
    [InlineData("whenChoice: { feature: Hunter's Edge, choice: nothing, is: Precision }", "no item of sheetRules.featureChoices asks for choice 'nothing'")]
    [InlineData("whenChoice: { feature: Another, choice: edge, is: Precision }", "on feature 'Another'")]
    [InlineData("whenChoice: { feature: Hunter's Edge, choice: edge, is: Mastery }", "is 'Mastery' is not one of the options of that choice (Flurry, Outwit, Precision)")]
    public void TheLoaderRefusesAGateThatCouldNeverHold(string gate, string message)
    {
        var rule = "        - { feature: Masterful Hunter, source: ranger-class, die: '8', fits: [{ attack: melee }], " + gate + " }\n";
        Assert.Contains(message, Errors(rule, GoodChoice));
    }

    [Fact]
    public void AGateThatNamesNoFeature_ReadsTheChoiceOfTheRulesOwnFeature()
    {
        var rule = "        - { feature: Hunter's Edge, source: ranger-class, die: '8', fits: [{ attack: melee }], whenChoice: { choice: edge, is: precision } }\n";
        Assert.Equal(string.Empty, Errors(rule, GoodChoice));
    }

    [Fact]
    public void AMisspeltKeyInAChoiceOrAGateIsReportedAsUnknown_NotQuietlyIgnored()
    {
        var keys = new List<string>();
        var rule = "        - { feature: A, die: '8', fits: [{ attack: melee }], whenChoice: { choice: edge, is: X, iss: Y } }\n";
        SystemDefinitionLoader.Parse(Header + Strikes + rule + "  featureChoices:\n    - { feature: A, choice: edge, options: [X, Y], optoins: [] }\n", null, keys);
        Assert.Contains(keys, k => k.EndsWith("iss", StringComparison.Ordinal));
        Assert.Contains(keys, k => k.EndsWith("optoins", StringComparison.Ordinal));
    }
}
