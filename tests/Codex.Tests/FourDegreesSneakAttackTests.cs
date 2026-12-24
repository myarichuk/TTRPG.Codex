using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Sneak attack as a tick box on the Strike's damage roll, on the generated <c>rules-core</c> pack. The rules are the pack's: the class row "Sneak Attack" (rogue, level 1: an extra 1d6 precision damage on a
/// Strike with an agile or finesse melee weapon or unarmed attack, or a ranged weapon or unarmed attack; one more die at 5th, 11th and 17th level), the racket row "Ruffian" (any weapon, except a simple one with a
/// die above d8 or a martial or advanced one above d6), the feat "Sneak Attacker" (1d4, 1d6 from 6th level, never more dice) and the rules entry on precision damage (it adds to the Strike's own damage, same type).
/// </summary>
public class FourDegreesSneakAttackTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesSneakAttackTests()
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

    private Dictionary<string, object> Character(string cls, string? subclass, int level, string[] inventory, params string[] feats)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = inventory.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        if (feats.Length > 0) sheet["feats"] = feats.Cast<object>().ToList();
        return sheet;
    }

    private Dictionary<string, object> Rogue(int level, params string[] weapons) => Character("rogue-class", null, level, weapons);

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    private static ActionDiceOffer Offered(SheetEvaluation evaluation, string weapon) => Assert.Single(Strike(evaluation, weapon).DamageDice);

    // ---- The rogue's class feature ----

    [Fact]
    public void ARogueWithADagger_IsOfferedOneDieOnTheDaggersDamage_AsATickBoxNamedForTheOffGuardTarget()
    {
        var evaluation = Engine().Recompute(Rogue(1, "dagger"));

        var offer = Offered(evaluation, "dagger");
        Assert.Equal("+1d6", offer.Amount);
        Assert.Equal("Target is off-guard", offer.Label);
        Assert.Equal("Sneak Attack", offer.Source);
        Assert.Equal("damage.entry.dagger", offer.Target);
        // The dice are beside the roll, never in the always-on damage: 1d4 and the Strength modifier 3.
        Assert.Equal("1d4+3", Strike(evaluation, "dagger").Damage);
    }

    [Theory]
    [InlineData(1, "+1d6")]
    [InlineData(4, "+1d6")]
    [InlineData(5, "+2d6")]
    [InlineData(10, "+2d6")]
    [InlineData(11, "+3d6")]
    [InlineData(16, "+3d6")]
    [InlineData(17, "+4d6")]
    [InlineData(20, "+4d6")]
    public void TheNumberOfDiceGrowsAtFifthEleventhAndSeventeenthLevel(int level, string amount)
    {
        Assert.Equal(amount, Offered(Engine().Recompute(Rogue(level, "dagger")), "dagger").Amount);
    }

    [Fact]
    public void TheBoxIsOnTheDamageRollOfTheWeaponItFits_AndNotOnTheAttackRoll()
    {
        var engine = Engine();
        var sheet = Rogue(5, "dagger", "longsword", "shortbow");
        var evaluation = engine.Recompute(sheet);

        // A longsword is melee and neither agile nor finesse; a shortbow is ranged.
        Assert.Empty(Strike(evaluation, "longsword").DamageDice);
        Assert.Equal("+2d6", Offered(evaluation, "shortbow").Amount);

        var dagger = Strike(evaluation, "dagger");
        var damage = engine.OptIns(sheet, engine.DamageSite(dagger)).Where(o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).ToList();
        var offer = Assert.Single(damage);
        Assert.Equal("dice:strike:dagger#0", offer.Id);
        Assert.Equal("Target is off-guard", offer.Label);
        Assert.Equal("+2d6", offer.Amount);
        Assert.Equal("Sneak Attack", offer.Source);
        Assert.True(offer.CanPay);

        Assert.DoesNotContain(engine.OptIns(sheet, engine.AttackSite(dagger)), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
        Assert.DoesNotContain(engine.OptIns(sheet, engine.DamageSite(Strike(evaluation, "longsword"))), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
        // The shortbow's damage roll offers the shortbow's box, not the dagger's.
        Assert.Equal("dice:strike:shortbow#0", Assert.Single(engine.OptIns(sheet, engine.DamageSite(Strike(evaluation, "shortbow"))), o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).Id);
        Assert.DoesNotContain(engine.OptIns(sheet, engine.SkillSite("stealth")), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
    }

    [Fact]
    public void AFinesseWeaponThatIsNotAgile_FitsToo_AndAnAgileOneThatIsNotFinesse()
    {
        // The rapier is finesse only, the light hammer agile only (a melee weapon; thrown, and so a melee entry).
        var evaluation = Engine().Recompute(Rogue(1, "rapier", "light-hammer"));

        Assert.Equal("+1d6", Offered(evaluation, "rapier").Amount);
        Assert.Equal("+1d6", Offered(evaluation, "light-hammer").Amount);
    }

    [Fact]
    public void TheSheetsWholeTrayHoldsOneBoxPerWeaponItFits_EachSayingWhichDamageItIsFor()
    {
        var engine = Engine();
        var all = engine.AllOptIns(Rogue(1, "dagger", "longsword", "shortbow")).Where(o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).ToList();

        Assert.Equal(new[] { "damage.entry.dagger", "damage.entry.shortbow" }, all.Select(o => o.Target).Order(StringComparer.Ordinal));
        Assert.Equal(2, all.Select(o => o.Id).Distinct().Count());
    }

    [Fact]
    public void AFighterWithoutTheFeature_IsOfferedNothing()
    {
        var engine = Engine();
        var sheet = Character("fighter-class", null, 5, new[] { "dagger", "shortbow" });
        var evaluation = engine.Recompute(sheet);

        Assert.All(evaluation.Actions, a => Assert.Empty(a.DamageDice));
        Assert.DoesNotContain(engine.AllOptIns(sheet), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
    }

    // ---- The Ruffian racket ----

    [Fact]
    public void ARuffian_GetsTheDiceWithAnyWeaponWithinTheDieLimit()
    {
        var sheet = Character("rogue-class", "ruffian", 1, new[] { "club", "longsword", "scimitar", "longspear", "greatclub" });
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal("+1d6", Offered(evaluation, "club").Amount);       // a simple weapon, d6 (not above d8)
        Assert.Equal("+1d6", Offered(evaluation, "longspear").Amount);  // a simple weapon, d8: the limit itself
        Assert.Equal("+1d6", Offered(evaluation, "scimitar").Amount);   // a martial weapon, d6: the limit itself
        Assert.Empty(Strike(evaluation, "longsword").DamageDice);       // a martial weapon, d8: above d6
        Assert.Empty(Strike(evaluation, "greatclub").DamageDice);       // a martial weapon, d10
    }

    [Fact]
    public void ARuffian_KeepsTheDiceOnAWeaponThatAlreadyFits_EvenOverTheDieLimit()
    {
        // The arbalest is ranged (d10, martial) and the elven curve blade finesse (d8, martial): both fit on their own, so the racket's limit never applies to them.
        var evaluation = Engine().Recompute(Character("rogue-class", "ruffian", 1, new[] { "arbalest", "elven-curve-blade", "longsword" }));

        Assert.Equal("+1d6", Offered(evaluation, "arbalest").Amount);
        Assert.Equal("+1d6", Offered(evaluation, "elven-curve-blade").Amount);
        Assert.Empty(Strike(evaluation, "longsword").DamageDice); // reached only through the racket, and over its limit
    }

    /// <summary>The pack's entries and one more weapon: an unarmed attack that is neither agile nor finesse (the pack has none).</summary>
    private sealed class WithKnuckles(ContentRegistry registry) : IEntryResolver
    {
        private static readonly ContentEntry Knuckles = new()
        {
            Id = "test-knuckles", Type = "weapon", Name = "Test knuckles", SystemId = SystemId, Tags = { "weapons" },
            Properties =
            {
                ["traits"] = new List<object> { "unarmed" }, ["weaponCategory"] = "unarmed", ["damage"] = "1d4", ["damageType"] = "bludgeoning",
                ["use"] = new Dictionary<string, object> { ["attack"] = "melee", ["abilities"] = new List<object> { "str" }, ["damage"] = "1d4" }
            }
        };

        public ContentEntry? Resolve(string type, string id) => type == "weapon" && id == Knuckles.Id ? Knuckles : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs).Concat(type == "weapon" ? new[] { Knuckles } : Array.Empty<ContentEntry>());
    }

    [Fact]
    public void AnUnarmedAttackThatIsNeitherAgileNorFinesse_IsNotWidenedByTheRacket()
    {
        var engine = new SheetRuleEngine(_system, new WithKnuckles(_registry));
        var ruffian = engine.Recompute(Character("rogue-class", "ruffian", 1, new[] { "test-knuckles" }));
        Assert.Equal("unarmed", Strike(ruffian, "test-knuckles").Entry.Properties["weaponCategory"]);
        Assert.Empty(Strike(ruffian, "test-knuckles").DamageDice);
    }

    [Theory]
    [InlineData("count", "nope(")]
    [InlineData("count", "0")]
    [InlineData("die", "nope(")]
    [InlineData("die", "0")]
    [InlineData("die", "level - 1")]
    public void AFormulaThatFailsOrComesToLessThanOne_OffersNothing(string which, string formula)
    {
        var rule = _system.SheetRules!.Actions.Single(a => a.Key == "strike").DamageDice.Single(d => d.Feature == "Sneak Attack");
        if (which == "count") rule.Count = formula;
        else rule.Die = formula;

        var evaluation = Engine().Recompute(Rogue(1, "dagger"));
        Assert.Empty(Strike(evaluation, "dagger").DamageDice);
    }

    [Fact]
    public void ASaveOrAnAttackSite_NeverOffersTheDice_AndNeverEvaluatesForThem()
    {
        var engine = Engine();
        var sheet = Rogue(5, "dagger");
        var evaluation = engine.Recompute(sheet);
        var dagger = Strike(evaluation, "dagger");

        foreach (var site in new[] { engine.SaveSite("dex"), engine.CheckSite("dex"), engine.SkillSite("stealth"), engine.AttackSite(dagger), engine.SpellAttackSite() })
        {
            Assert.DoesNotContain(engine.OptIns(sheet, site), o => o.Id.StartsWith("dice:", StringComparison.Ordinal));
        }

        // A damage roll reads it, from the sheet itself or from an evaluation the host already holds.
        Assert.Contains(engine.OptIns(sheet, engine.DamageSite(dagger), null, evaluation), o => o.Id == DiceIdOfDagger);
        Assert.Contains(engine.AllOptIns(sheet, null, evaluation), o => o.Id == DiceIdOfDagger);
    }

    private const string DiceIdOfDagger = "dice:strike:dagger#0";

    [Fact]
    public void WithoutTheRacket_TheSameClubGetsNothing_ButTheDaggerStillDoes()
    {
        var evaluation = Engine().Recompute(Rogue(1, "club", "scimitar", "dagger"));

        Assert.Empty(Strike(evaluation, "club").DamageDice);
        Assert.Empty(Strike(evaluation, "scimitar").DamageDice);
        Assert.Equal("+1d6", Offered(evaluation, "dagger").Amount);
    }

    [Fact]
    public void TheFist_FitsThroughItsOwnTraits_WithOrWithoutTheRacket()
    {
        // The fist is agile and finesse, so it fits without any racket.
        Assert.Equal("+1d6", Offered(Engine().Recompute(Rogue(1, "fist")), "fist").Amount);
        Assert.Equal("+1d6", Offered(Engine().Recompute(Character("rogue-class", "ruffian", 1, new[] { "fist" })), "fist").Amount);
    }

    // ---- The feat ----

    [Theory]
    [InlineData(4, "+1d4")]
    [InlineData(5, "+1d4")]
    [InlineData(6, "+1d6")]
    [InlineData(11, "+1d6")]
    [InlineData(17, "+1d6")]
    public void AFighterWithSneakAttacker_GetsOneDieThatGrowsToD6_AndNeverMoreDice(int level, string amount)
    {
        var evaluation = Engine().Recompute(Character("fighter-class", null, level, new[] { "dagger", "longsword" }, "rogue-dedication", "sneak-attacker"));

        var offer = Offered(evaluation, "dagger");
        Assert.Equal(amount, offer.Amount);
        Assert.Equal("Sneak Attacker", offer.Source);
        Assert.Equal("Target is off-guard", offer.Label);
        Assert.Empty(Strike(evaluation, "longsword").DamageDice);
    }

    // ---- Ticking it ----

    private SheetAction DaggerOf(SheetRuleEngine engine, Dictionary<string, object> sheet) => Strike(engine.Recompute(sheet), "dagger");

    [Fact]
    public void ATickedBox_AddsItsDiceToTheDamageRoll_AndAnUntickedOneAddsNothing()
    {
        var engine = Engine();
        var sheet = Rogue(5, "dagger", "shortbow");
        var dagger = DaggerOf(engine, sheet);
        var id = Assert.Single(engine.OptIns(sheet, engine.DamageSite(dagger)), o => o.Id.StartsWith("dice:", StringComparison.Ordinal)).Id;
        var tray = new RollBonusTray();

        var plain = tray.Build(engine, sheet, engine.DamageSite(dagger), dagger.Damage!, "Strike damage");
        Assert.Equal("1d4+3", plain.Expression);
        Assert.Equal("Strike damage", plain.Label);
        Assert.Empty(plain.Applied);

        tray.Set(id, true);
        var ticked = tray.Build(engine, sheet, engine.DamageSite(dagger), dagger.Damage!, "Strike damage");
        Assert.Equal("1d4+3+2d6", ticked.Expression);
        Assert.Equal("Strike damage (+2d6 Target is off-guard)", ticked.Label);
        Assert.Equal(id, Assert.Single(ticked.Applied).Id);

        // It stays ticked for the next roll it fits: the shortbow's damage roll does not take the dagger's box.
        var bow = Strike(engine.Recompute(sheet), "shortbow");
        var other = tray.Build(engine, sheet, engine.DamageSite(bow), bow.Damage!, "Strike damage");
        Assert.Equal(bow.Damage, other.Expression);
        Assert.Empty(other.Applied);
        Assert.True(tray.IsTicked(id));

        // The attack roll never takes it.
        var attack = tray.Build(engine, sheet, engine.AttackSite(dagger), "1d20+9", "Strike");
        Assert.Equal("1d20+9", attack.Expression);

        tray.Used(ticked.Applied);
        Assert.False(tray.IsTicked(id));
    }

    // ---- The loader ----

    private const string Header = """
        id: sneaky
        name: Sneaky
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
        entityTypes:
          - { type: weapon, label: Weapon }
        """;

    private const string Strikes = "\nsheetRules:\n  actions:\n    - key: strike\n      label: Strike\n      inventory: equipped\n      tag: weapons\n";

    private static string Errors(string damageDice)
    {
        try
        {
            SystemDefinitionLoader.Parse(Header + Strikes + damageDice);
            return string.Empty;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    private static string Dice(string body) => "      damageDice:\n        - " + body + "\n";

    [Fact]
    public void AWellFormedRuleLoads()
    {
        Assert.Equal(string.Empty, Errors(Dice("{ feature: Sneak Attack, count: \"1\", die: \"level >= 6 ? 6 : 4\", optIn: { label: Off-guard }, fits: [{ attack: ranged }, { attack: melee, property: traits, has: agile }], widen: [{ feature: Ruffian, property: weaponCategory, maxDie: { simple: 8 } }] }")));
    }

    [Theory]
    [InlineData("{ feature: '', die: '6', fits: [{ attack: ranged }] }", "feature is required")]
    [InlineData("{ feature: A, die: '', fits: [{ attack: ranged }] }", "die is required")]
    [InlineData("{ feature: A, die: '6 +', fits: [{ attack: ranged }] }", "die '6 +' cannot be read")]
    [InlineData("{ feature: A, count: 'level >', die: '6', fits: [{ attack: ranged }] }", "count 'level >' cannot be read")]
    [InlineData("{ feature: A, die: '6' }", "fits is empty")]
    [InlineData("{ feature: A, die: '6', count: '', fits: [{ attack: ranged }] }", "count is empty")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged, bonus: '2' }] }", "bonus is not read here")]
    [InlineData("{ feature: A, die: '6', fits: [{}] }", "fits[0]: nothing in it")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: sideways }] }", "attack 'sideways' must be 'melee' or 'ranged'")]
    [InlineData("{ feature: A, die: '6', fits: [{ property: traits }] }", "property 'traits' needs the trait it must list")]
    [InlineData("{ feature: A, die: '6', fits: [{ has: agile }] }", "has 'agile' needs the property that lists it")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged }], widen: [{ feature: B, property: weaponCategory }] }", "maxDie is empty")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged }], widen: [{ property: weaponCategory, maxDie: { simple: 8 } }] }", "widen[0]: feature is required")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged }], widen: [{ feature: B, maxDie: { simple: 8 } }] }", "widen[0]: property is required")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged }], widen: [{ feature: B, property: weaponCategory, maxDie: { simple: 0 } }] }", "maxDie 'simple' must be a number of faces of 1 or more")]
    [InlineData("{ feature: A, die: '6', fits: [{ attack: ranged }], optIn: { spends: { key: uses_x } } }", "optIn.spends is not read here")]
    public void TheLoaderRefusesAMistakeInTheDamageDice(string rule, string message)
    {
        Assert.Contains(message, Errors(Dice(rule)));
    }

    [Fact]
    public void AMisspeltKeyIsReportedAsUnknown_NotQuietlyIgnored()
    {
        var keys = new List<string>();
        SystemDefinitionLoader.Parse(Header + Strikes + Dice("{ feature: A, die: '6', fits: [{ attack: ranged }], widden: [] }"), null, keys);
        Assert.Contains(keys, k => k.EndsWith("widden", StringComparison.Ordinal));
    }

    [Fact]
    public void ASourceThatReadsNothing_CannotHaveDamageDice()
    {
        var yaml = Header + "\nsheetRules:\n  actions:\n    - key: odd\n      label: Odd\n" + Dice("{ feature: A, die: '6', fits: [{ attack: ranged }] }");
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml));
        Assert.Contains("reads neither the inventory nor a list", ex.Message);
    }
}
