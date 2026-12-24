using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The critical specialization effect on a Strike (<c>criticalEffects</c> of the Strike source), on the generated <c>rules-core</c> pack. The rules are the pack's: the rules entry
/// "Critical Specialization" (one line per weapon group), the class rows "Fighter Weapon Mastery" (master or better), "Ranger Weapon Expertise" (against hunted prey), "Weapon Tricks" (agile or finesse,
/// against an off-guard creature), "Bard Weapon Expertise" (while a composition is active), the doctrines "Third Doctrine" (warpriest) and "Fourth Doctrine" (cloistered) for a deity's favored weapon, the
/// racket "Ruffian" (the weapons its widening of sneak attack reaches, against an off-guard target) and the six ancestry weapon familiarity feats (from 5th level).
/// </summary>
public class FourDegreesCriticalSpecializationTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private const string OffGuard = "Target is off-guard";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesCriticalSpecializationTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The pack's entries, a faith of the test's own (the pack has none) whose favored weapon is the longsword, a weapon of a group the rules entry has no line for, and optionally no rules entry at all.</summary>
    private sealed class Resolver(ContentRegistry registry, bool withoutRules = false) : IEntryResolver
    {
        private static readonly ContentEntry Faith = new()
        {
            Id = "test-faith", Type = "faith", Name = "Test Faith", SystemId = SystemId,
            Properties = { ["favoredWeapon"] = "longsword" }
        };

        private static readonly ContentEntry Whip = new()
        {
            Id = "test-whip", Type = "weapon", Name = "Test whip", SystemId = SystemId, Tags = { "weapons" },
            Properties =
            {
                ["traits"] = new List<object> { "agile", "finesse" }, ["weaponCategory"] = "martial", ["group"] = "whip", ["damage"] = "1d4", ["damageType"] = "slashing",
                ["use"] = new Dictionary<string, object> { ["attack"] = "melee", ["abilities"] = new List<object> { "str" }, ["damage"] = "1d4" }
            }
        };

        public ContentEntry? Resolve(string type, string id) =>
            type == "faith" ? (id == Faith.Id ? Faith : null)
            : type == "weapon" && id == Whip.Id ? Whip
            : type == "rule" && withoutRules ? null
            : registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) =>
            type == "faith" ? new[] { Faith }
            : type == "weapon" ? registry.GetEntries(SystemId, type, Packs).Concat(new[] { Whip })
            : registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine(bool withoutRules = false) => new(_system, new Resolver(_registry, withoutRules));

    private Dictionary<string, object> Character(string cls, string? subclass, int level, string[] inventory, string ancestry = "dwarf-ancestry", string[]? ancestryFeats = null)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = ancestry;
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["faith"] = "test-faith";
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "str" ? 3L : 0L;
        sheet["inventory"] = inventory.Select(i => $"{i}|equipped:1").Cast<object>().ToList();
        if (ancestryFeats != null) sheet["ancestryFeats"] = ancestryFeats.Cast<object>().ToList();
        return sheet;
    }

    private const string MasteryKey = "choice__fighter-class__weapon-mastery-group";
    private const string LegendKey = "choice__fighter-class__weapon-legend-group";

    private static SheetAction Strike(SheetEvaluation evaluation, string weapon) => evaluation.Actions.Single(a => a.Entry.Id == weapon && a.Source.Key == "strike" && a.Way == null);

    private static CriticalEffect? Effect(SheetEvaluation evaluation, string weapon) => Strike(evaluation, weapon).CriticalEffect;

    private SheetEvaluation Fighter(int level, string? mastery, string[] weapons, string? legend = null)
    {
        var sheet = Character("fighter-class", null, level, weapons);
        if (mastery != null) SheetRuleEngine.SetChoice(sheet, MasteryKey, new[] { mastery });
        if (legend != null) SheetRuleEngine.SetChoice(sheet, LegendKey, new[] { legend });
        return Engine().Recompute(sheet);
    }

    private SheetEvaluation Of(string cls, string? subclass, int level, params string[] weapons) => Engine().Recompute(Character(cls, subclass, level, weapons));

    private ContentEntry Rule() => _registry.GetEntries(SystemId, "rule", Packs).Single(e => e.Id == "critical-specialization");

    // ---- The text is the pack's ----

    [Fact]
    public void TheEffectsTextIsTheLineOfTheRulesEntry_ReadAtRunTime()
    {
        var effect = Effect(Fighter(5, "sword", new[] { "longsword" }), "longsword")!;

        Assert.Equal("sword", effect.Group);
        Assert.Equal(CriticalEffects.Line(Rule(), "sword"), effect.Text);
        Assert.Contains("off-guard", effect.Text, StringComparison.Ordinal);
        Assert.Same(Rule(), effect.Rule);
        Assert.Empty(effect.Conditions);
        Assert.True(effect.Unconditional);
    }

    [Fact]
    public void TheRulesEntryHasALineForEverySixteenGroups_AndForEveryGroupOfThePacksWeapons()
    {
        var labels = CriticalEffects.Lines(Rule().Description).Select(l => l.Label).ToList();
        Assert.Equal(16, labels.Count);
        foreach (var group in _registry.GetEntries(SystemId, "weapon", Packs).Select(w => w.Properties.GetValueOrDefault("group")?.ToString()).Where(g => !string.IsNullOrEmpty(g)).Distinct())
        {
            Assert.Contains(labels, l => l.Equals(group, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void EveryFeatureAndSourceTheSystemNamesIsAnEntryOfThePack()
    {
        var rules = _system.SheetRules!.Actions.Single(a => a.Key == "strike").CriticalEffects!;
        Assert.Equal("rule", rules.Text.Type);
        Assert.Contains(_registry.GetEntries(SystemId, "rule", Packs), e => e.Id == rules.Text.Id);

        var carriers = new[] { "class", "subclass", "feat" }.SelectMany(t => _registry.GetEntries(SystemId, t, Packs)).ToList();
        var weapons = _registry.GetEntries(SystemId, "weapon", Packs).Select(w => w.Id).ToHashSet();
        foreach (var grant in rules.From)
        {
            var source = Assert.Single(carriers, e => e.Id == grant.Source);
            // A feat's own name is its feature; a class or a subclass has a row of that name.
            Assert.True(source.Name == grant.Feature || RowNamed(source, grant.Feature),
                $"{grant.Source} has no feature '{grant.Feature}'");
            foreach (var id in grant.Entries) Assert.Contains(id, weapons);
        }
    }

    private static bool RowNamed(ContentEntry entry, string name) =>
        entry.Properties.Values.OfType<IEnumerable<object>>().SelectMany(l => l).OfType<IDictionary<string, object>>().Any(r => r.TryGetValue("name", out var n) && n?.ToString() == name);

    // ---- The fighter ----

    [Fact]
    public void AFourthLevelFighter_HasNoEffect()
    {
        var evaluation = Fighter(4, "sword", new[] { "longsword" });
        Assert.Null(Effect(evaluation, "longsword"));
    }

    [Fact]
    public void AFifthLevelFighterWhoPicksSword_HasTheSwordEffectWithAMasterWeapon_AndNothingForTheRest()
    {
        var evaluation = Fighter(5, "sword", new[] { "longsword", "mace", "battle-axe", "sawtooth-saber" });

        var effect = Effect(evaluation, "longsword");
        Assert.Equal("sword", effect?.Group);
        Assert.Empty(effect!.Conditions);
        Assert.Null(Effect(evaluation, "mace"));           // a simple weapon, expert
        Assert.Null(Effect(evaluation, "battle-axe"));     // martial, expert: the pick was another group
        Assert.Null(Effect(evaluation, "sawtooth-saber")); // advanced weapons of the group are raised to expert only
    }

    [Fact]
    public void WithoutAPick_TheFighterHasNoEffect_UntilTheRankReachesMaster()
    {
        Assert.Null(Effect(Fighter(5, null, new[] { "longsword" }), "longsword"));
        // The martial weapons are masters at 13th level (Weapon Legend's own rows), so every one has its effect then.
        Assert.Equal("sword", Effect(Fighter(13, null, new[] { "longsword" }), "longsword")?.Group);
    }

    [Fact]
    public void AtThirteenthLevel_TheLegendPickGivesAnAdvancedWeaponOfThatGroupItsEffect_AndAnotherGroupsDoesNot()
    {
        var weapons = new[] { "sawtooth-saber", "orc-necksplitter" };
        var evaluation = Fighter(13, "axe", weapons, legend: "sword");

        Assert.Equal("master", Strike(evaluation, "sawtooth-saber").RankFrom?.RankKey);
        Assert.Equal("sword", Effect(evaluation, "sawtooth-saber")?.Group);
        // The advanced axe is only an expert (the Mastery pick, axe, raises advanced weapons to expert), so no effect.
        Assert.Null(Effect(evaluation, "orc-necksplitter"));
    }

    [Fact]
    public void AnyRankAtOrAboveMaster_Counts_NotOnlyTheOneAPickGives()
    {
        // At 19th level the martial weapons are legendary on their own: no pick needed.
        Assert.Equal("sword", Effect(Fighter(19, null, new[] { "longsword" }), "longsword")?.Group);
    }

    [Fact]
    public void AnUnarmedAttackAtMaster_HasItsEffect()
    {
        var evaluation = Fighter(5, "brawling", new[] { "fist" });
        Assert.Equal("brawling", Effect(evaluation, "fist")?.Group);
    }

    // ---- The rogue ----

    [Fact]
    public void ARogueAtFifth_HasTheEffectOfAnAgileOrFinesseWeapon_AgainstAnOffGuardTarget()
    {
        var evaluation = Of("rogue-class", null, 5, "rapier", "longsword", "dagger", "fist");

        var rapier = Effect(evaluation, "rapier")!;
        Assert.Equal("sword", rapier.Group);
        Assert.Equal(new[] { OffGuard }, rapier.Conditions);
        Assert.Equal("knife", Effect(evaluation, "dagger")?.Group);
        Assert.Equal("brawling", Effect(evaluation, "fist")?.Group); // an agile and finesse unarmed attack
        Assert.Null(Effect(evaluation, "longsword"));                // neither agile nor finesse
    }

    [Fact]
    public void ARogueAtFourth_HasNoEffect()
    {
        Assert.Null(Effect(Of("rogue-class", null, 4, "rapier", "dagger"), "rapier"));
    }

    // ---- The ranger and the bard ----

    [Fact]
    public void ARangerAtFifth_HasTheEffectOfSimpleMartialAndUnarmedAttacks_AgainstTheHuntedPrey()
    {
        var evaluation = Of("ranger-class", null, 5, "longbow", "club", "fist", "dwarven-waraxe");

        var bow = Effect(evaluation, "longbow")!;
        Assert.Equal("bow", bow.Group);
        Assert.Equal(new[] { "Against your hunted prey" }, bow.Conditions);
        Assert.Equal("club", Effect(evaluation, "club")?.Group);
        Assert.Equal("brawling", Effect(evaluation, "fist")?.Group);
        Assert.Null(Effect(evaluation, "dwarven-waraxe")); // advanced
        Assert.Null(Effect(Of("ranger-class", null, 4, "longbow"), "longbow"));
    }

    [Fact]
    public void ABardAtEleventh_HasTheEffect_WhileACompositionIsActive()
    {
        var evaluation = Of("bard-class", null, 11, "longsword", "dwarven-waraxe");

        Assert.Equal(new[] { "While a composition is active" }, Effect(evaluation, "longsword")!.Conditions);
        Assert.Null(Effect(evaluation, "dwarven-waraxe"));
        Assert.Null(Effect(Of("bard-class", null, 10, "longsword"), "longsword"));
    }

    // ---- The cleric ----

    [Fact]
    public void AWarpriestAtSeventh_HasTheEffectOfTheDeitysFavoredWeaponOnly_AndNotAtSixth()
    {
        var evaluation = Of("cleric-class", "warpriest", 7, "longsword", "shortbow");

        var favored = Effect(evaluation, "longsword")!;
        Assert.Equal("sword", favored.Group);
        Assert.Empty(favored.Conditions);
        Assert.Null(Effect(evaluation, "shortbow"));
        Assert.Null(Effect(Of("cleric-class", "warpriest", 6, "longsword"), "longsword"));
    }

    [Fact]
    public void ACloisteredClericAtEleventh_HasTheEffectOfTheFavoredWeapon_AndNotBefore()
    {
        Assert.Equal("sword", Effect(Of("cleric-class", "cloistered-cleric", 11, "longsword"), "longsword")?.Group);
        // The cloistered cleric's Third Doctrine (7th) is about spells; the warpriest's weapon one shares its name and does not count.
        Assert.Null(Effect(Of("cleric-class", "cloistered-cleric", 10, "longsword"), "longsword"));
        Assert.Null(Effect(Of("cleric-class", null, 11, "longsword"), "longsword"));
    }

    // ---- The Ruffian racket ----

    [Fact]
    public void ARuffian_HasTheEffectOfAWeaponTheRacketLetsSneakAttackReach_AgainstAnOffGuardTarget()
    {
        var evaluation = Of("rogue-class", "ruffian", 1, "club", "longsword", "arbalest", "fist");

        var club = Effect(evaluation, "club")!;
        Assert.Equal("club", club.Group);
        Assert.Equal(new[] { OffGuard }, club.Conditions);
        Assert.Null(Effect(evaluation, "longsword")); // a martial weapon with a d8: over the racket's limit
        Assert.Null(Effect(evaluation, "arbalest"));  // sneak attack fits it on its own, not through the racket, and it is over the limit
        Assert.Null(Effect(evaluation, "fist"));      // an unarmed attack is not widened
    }

    [Fact]
    public void ARogueWithoutTheRacket_HasNothingForTheSameClub()
    {
        Assert.Null(Effect(Of("rogue-class", null, 1, "club"), "club"));
        Assert.NotNull(Effect(Of("rogue-class", "ruffian", 1, "club"), "club"));
    }

    [Fact]
    public void ARuffianAtFifthWithARapier_HasOneEffectAndOneCondition_WhateverNumberOfSourcesGiveIt()
    {
        var evaluation = Of("rogue-class", "ruffian", 5, "rapier");

        // Weapon Tricks (a finesse weapon) and the racket (a martial weapon with a d6) both give it, with the same condition.
        var effect = Effect(evaluation, "rapier")!;
        Assert.Equal("sword", effect.Group);
        Assert.Equal(new[] { OffGuard }, effect.Conditions);
    }

    [Fact]
    public void ARuffianAtFirstWithARapier_HasTheEffectThroughTheRacketAlone()
    {
        Assert.Equal(new[] { OffGuard }, Effect(Of("rogue-class", "ruffian", 1, "rapier"), "rapier")!.Conditions);
        Assert.Null(Effect(Of("rogue-class", null, 1, "rapier"), "rapier"));
    }

    // ---- The ancestry feats ----

    private SheetEvaluation WithFeat(string cls, int level, string ancestry, string feat, params string[] weapons) =>
        Engine().Recompute(Character(cls, null, level, weapons, ancestry, new[] { feat }));

    [Fact]
    public void AnElfAtFifth_HasTheEffectOfItsFamiliarityWeapons_WithNoCondition()
    {
        var evaluation = WithFeat("fighter-class", 5, "elf-ancestry", "elven-weapon-familiarity", "longbow", "rapier", "elven-curve-blade", "longsword");

        // The feat is a feature of the sheet, so the sheet's rule can find it.
        Assert.Contains(evaluation.Features, f => f.Name == "Elven Weapon Familiarity" && f.Source.Id == "elven-weapon-familiarity");
        var bow = Effect(evaluation, "longbow")!;
        Assert.Equal("bow", bow.Group);
        Assert.Empty(bow.Conditions);
        Assert.Equal("sword", Effect(evaluation, "rapier")?.Group);            // named in the feat
        Assert.Equal("sword", Effect(evaluation, "elven-curve-blade")?.Group); // carries the elf trait
        Assert.Null(Effect(evaluation, "longsword"));
    }

    [Fact]
    public void AnElfAtFourth_HasNone()
    {
        Assert.Null(Effect(WithFeat("fighter-class", 4, "elf-ancestry", "elven-weapon-familiarity", "longbow"), "longbow"));
    }

    [Fact]
    public void ADwarfAtFifth_HasTheEffectOfAWeaponWithTheDwarfTrait_AndOfTheOnesTheFeatNames()
    {
        var evaluation = WithFeat("fighter-class", 5, "dwarf-ancestry", "dwarven-weapon-familiarity", "dwarven-waraxe", "pick", "battle-axe", "warhammer", "longsword");

        Assert.Equal("axe", Effect(evaluation, "dwarven-waraxe")?.Group); // the dwarf trait
        Assert.Equal("pick", Effect(evaluation, "pick")?.Group);
        Assert.Equal("axe", Effect(evaluation, "battle-axe")?.Group);
        Assert.Equal("hammer", Effect(evaluation, "warhammer")?.Group);
        Assert.Null(Effect(evaluation, "longsword"));
    }

    [Theory]
    [InlineData("gnome-ancestry", "gnome-weapon-familiarity", "kukri", "knife")]
    [InlineData("gnome-ancestry", "gnome-weapon-familiarity", "glaive", "polearm")]
    [InlineData("goblin-ancestry", "goblin-weapon-familiarity", "dogslicer", "sword")]
    [InlineData("halfling-ancestry", "halfling-weapon-familiarity", "sling", "sling")]
    [InlineData("halfling-ancestry", "halfling-weapon-familiarity", "shortsword", "sword")]
    [InlineData("orc-ancestry", "orc-weapon-familiarity", "falchion", "sword")]
    [InlineData("orc-ancestry", "orc-weapon-familiarity", "greataxe", "axe")]
    public void TheOtherFamiliarityFeats_GiveTheEffectOfTheirOwnWeaponsAtFifth_AndNotAtFourth(string ancestry, string feat, string weapon, string group)
    {
        Assert.Equal(group, Effect(WithFeat("fighter-class", 5, ancestry, feat, weapon), weapon)?.Group);
        Assert.Null(Effect(WithFeat("fighter-class", 4, ancestry, feat, weapon), weapon));
    }

    [Fact]
    public void AFeatsEffect_IsNotGivenByAnotherAncestrysFeat()
    {
        // The elf's feat names no gnome weapon.
        Assert.Null(Effect(WithFeat("fighter-class", 5, "elf-ancestry", "elven-weapon-familiarity", "kukri"), "kukri"));
    }

    // ---- Several sources ----

    [Fact]
    public void AnUnconditionalSourceWins_OverAConditionalOne()
    {
        // The rogue's Weapon Tricks wants an off-guard target; the elf's feat wants nothing: one effect, no condition.
        var rogue = Engine().Recompute(Character("rogue-class", null, 5, new[] { "rapier" }, "elf-ancestry", new[] { "elven-weapon-familiarity" }));
        Assert.Empty(Effect(rogue, "rapier")!.Conditions);

        // A ranger's hunted prey, and the elf's longbow.
        var ranger = Engine().Recompute(Character("ranger-class", null, 5, new[] { "longbow" }, "elf-ancestry", new[] { "elven-weapon-familiarity" }));
        Assert.Empty(Effect(ranger, "longbow")!.Conditions);
    }

    [Fact]
    public void AFighterAtFifthWhoIsAlsoAnElf_HasOneEffectWithNoCondition()
    {
        var evaluation = Engine().Recompute(Character("fighter-class", null, 5, new[] { "longbow" }, "elf-ancestry", new[] { "elven-weapon-familiarity" }));
        Assert.Empty(Effect(evaluation, "longbow")!.Conditions);
        Assert.Equal("bow", Effect(evaluation, "longbow")!.Group);
    }

    [Fact]
    public void SeveralConditionalSources_MergeTheirConditions_EachOnce()
    {
        var strike = _system.SheetRules!.Actions.Single(a => a.Key == "strike");
        // Two more ways for a rogue's rapier, with another condition and with the same one again.
        strike.CriticalEffects!.From.Add(new CriticalEffectGrant { Feature = "Weapon Tricks", Source = "rogue-class", When = "Against your hunted prey", Fits = { new DamageVariant { Property = "traits", Has = "finesse" } } });
        strike.CriticalEffects.From.Add(new CriticalEffectGrant { Feature = "Weapon Tricks", Source = "rogue-class", When = "target is OFF-GUARD" });

        var effect = Effect(Of("rogue-class", null, 5, "rapier"), "rapier")!;
        Assert.Equal(new[] { OffGuard, "Against your hunted prey" }, effect.Conditions);
    }

    // ---- What the effect is not ----

    [Fact]
    public void ASpell_HasNoEffect_AndAnEntryOfAGroupTheRulesEntryDoesNotListHasNone()
    {
        var evaluation = Engine().Recompute(Character("rogue-class", null, 5, new[] { "test-whip", "rapier" }));
        Assert.Null(Effect(evaluation, "test-whip")); // agile and finesse, so Weapon Tricks would give it, but its group has no line
        Assert.NotNull(Effect(evaluation, "rapier"));
        Assert.All(evaluation.Actions.Where(a => a.Source.Key != "strike"), a => Assert.Null(a.CriticalEffect));
    }

    [Fact]
    public void WithoutTheRulesEntry_TheEffectKeepsItsGroup_HasNoText_AndTheSheetWarnsOnce()
    {
        var evaluation = Engine(withoutRules: true).Recompute(Character("rogue-class", null, 5, new[] { "rapier", "dagger" }));

        var effect = Effect(evaluation, "rapier")!;
        Assert.Equal("sword", effect.Group);
        Assert.Equal(string.Empty, effect.Text);
        Assert.Null(effect.Rule);
        Assert.Single(evaluation.Warnings, w => w.Key == SheetRuleEngine.CriticalEffectMissingKey);
    }

    [Fact]
    public void ASheetThatIsNotGivenAnEffect_NeverWarnsOfTheMissingEntry()
    {
        var evaluation = Engine(withoutRules: true).Recompute(Character("rogue-class", null, 4, new[] { "rapier" }));
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.CriticalEffectMissingKey);
    }

    // ---- A translated entry ----

    private static ContentEntry RuleOf(string description) => new() { Id = "critical-specialization", Type = "rule", Name = "Rule", SystemId = SystemId, Description = description };

    [Fact]
    public void ATranslatedEntry_IsReadByTheCulturesWordForTheGroup()
    {
        var canonical = RuleOf("Intro without a colon\nAxe: Hit another.\nSword: Off-guard.");
        var effect = new CriticalEffect("sword", "Off-guard.", Array.Empty<string>(), canonical);

        var (label, text) = CriticalEffects.Read(effect, RuleOf("Введение\nТопор: Ударить другого.\nМеч: Цель застигнута врасплох."), "Меч");
        Assert.Equal(("Меч", "Цель застигнута врасплох."), (label, text));
        // Untranslated labels, with the lines in another order: found by the label as written; the label is the culture's word.
        Assert.Equal(("Меч", "Цель."), CriticalEffects.Read(effect, RuleOf("Sword: Цель.\nAxe: Ещё.\nBow: Ещё."), "Меч"));
        // No such line: the canonical text, under the culture's word.
        Assert.Equal(("Меч", "Off-guard."), CriticalEffects.Read(effect, RuleOf("Топор: Ещё.\nЛук: Ещё.\nКопьё: Ещё."), "Меч"));
        Assert.Equal("Off-guard.", CriticalEffects.TextIn(effect, null));
        Assert.Equal("Off-guard.", CriticalEffects.TextIn(effect, canonical));
        // The entry's own label ("Sword"), not the lower-case key, when the culture has no word of its own.
        Assert.Equal(("Sword", "Off-guard."), CriticalEffects.Read(effect, canonical, "sword"));
        Assert.Equal(("Sword", "Off-guard."), CriticalEffects.Read(effect, null, null));
    }

    [Fact]
    public void ATranslatedEntryWithTheSameNumberOfLinesInAnotherOrder_IsNotReadByPosition()
    {
        var canonical = RuleOf("Axe: Hit another.\nSword: Off-guard.\nBow: Stuck.");
        var effect = new CriticalEffect("sword", "Off-guard.", Array.Empty<string>(), canonical);

        // Position 1 holds the axe's line here: the label is not the culture's word for the sword, so it is not taken.
        Assert.Equal(("Меч", "Цель застигнута врасплох."), CriticalEffects.Read(effect, RuleOf("Меч: Цель застигнута врасплох.\nТопор: Ударить другого.\nЛук: Застрял."), "Меч"));
        Assert.Equal(("Меч", "Off-guard."), CriticalEffects.Read(effect, RuleOf("Топор: Ударить другого.\nКопьё: Не то.\nЛук: Застрял."), "Меч"));
    }

    [Fact]
    public void TheLinesOfAnEntry_AreThoseThatReadLabelColonText()
    {
        var lines = CriticalEffects.Lines("Intro: x\nAxe: Hit: another\n  Bow:   Stuck.  \nNo colon here\n: nothing\nLabel:\n");
        Assert.Equal(new[] { ("Intro", "x"), ("Axe", "Hit: another"), ("Bow", "Stuck.") }, lines.ToArray());
    }

    // ---- The loader ----

    private const string Header = """
        id: crit
        name: Crit
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: half-minus-five }
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
          - { key: god, label: God, type: EntityReference, targetEntityType: god }
        entityTypes:
          - { type: weapon, label: Weapon }
          - { type: god, label: God }
          - { type: rule, label: Rule }
        sheetRules:
          skills:
            list:
              - { key: climb, label: Climb, attribute: str }
            ranks:
              - { key: trained, label: Trained, sheetKey: skillTrained, value: "level + 2" }
              - { key: master, label: Master, sheetKey: skillMaster, value: "level + 6" }
            saves:
              ranks:
                - { key: trained, label: Trained, sheetKey: saveTrained, value: "level + 2" }
          ranked:
            - { key: weapons, label: Weapons, ranksOf: skills, list: [{ key: simple, label: Simple }, { key: martial, label: Martial }] }
          actions:
            - key: hit
              label: Hit
              inventory: equipped
              attackBonus: "rankValue"
              rank: { list: weapons, property: category, byEntry: { field: god, property: favored, from: [{ feature: Deity, rank: trained }] } }
              damageDice:
                - { feature: Sneak, die: '6', fits: [{ attack: ranged }], widen: [{ feature: Racket, property: category, maxDie: { simple: 8 } }] }
        """;

    private static string Errors(string criticalEffects, string header = Header)
    {
        try
        {
            SystemDefinitionLoader.Parse(header + "\n      criticalEffects: " + criticalEffects + "\n");
            return string.Empty;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    private const string Text = "text: { type: rule, id: crit }";

    private static string Effects(string from, string text = Text, string property = "group") => $"{{ property: '{property}', {text}, from: [{from}] }}";

    [Fact]
    public void AWellFormedRuleLoads()
    {
        Assert.Equal(string.Empty, Errors(Effects("{ feature: Mastery, minRank: master }, { feature: Doctrine, favored: true }, " +
            "{ feature: Racket, when: Off-guard, widenedBy: { feature: Racket } }, { feature: Feat, minLevel: 5, fits: [{ property: traits, has: dwarf }], entries: [axe] }")));
    }

    [Theory]
    [InlineData("{ property: '', text: { type: rule, id: crit }, from: [{ feature: A }] }", "criticalEffects.property is required")]
    [InlineData("{ property: group, text: { type: '', id: crit }, from: [{ feature: A }] }", "text.type is required")]
    [InlineData("{ property: group, text: { type: nothing, id: crit }, from: [{ feature: A }] }", "text.type 'nothing' is not one of the system's entity types")]
    [InlineData("{ property: group, text: { type: rule, id: '' }, from: [{ feature: A }] }", "text.id is required")]
    [InlineData("{ property: group, text: { type: rule, id: crit }, from: [] }", "from needs at least one item")]
    [InlineData("{ property: group, text: { type: rule, id: crit } }", "from needs at least one item")]
    public void TheLoaderRefusesAnIncompleteRule(string rule, string message)
    {
        Assert.Contains(message, Errors(rule));
    }

    [Theory]
    [InlineData("{ feature: '' }", "from[0]: feature is required")]
    [InlineData("{ feature: A, minLevel: 0 }", "minLevel must be 1 or more")]
    [InlineData("{ feature: A, when: '' }", "when is empty")]
    [InlineData("{ feature: A, minRank: legendary }", "minRank 'legendary' is not a rank of weapons")]
    [InlineData("{ feature: A, fits: [{}] }", "fits[0]: nothing in it")]
    [InlineData("{ feature: A, fits: [{ attack: sideways }] }", "attack 'sideways' must be 'melee' or 'ranged'")]
    [InlineData("{ feature: A, fits: [{ property: traits }] }", "property 'traits' needs the trait it must list")]
    [InlineData("{ feature: A, entries: [''] }", "entries holds an empty id")]
    [InlineData("{ feature: A, widenedBy: { feature: '' } }", "widenedBy: feature is required")]
    [InlineData("{ feature: A, widenedBy: { feature: Nobody } }", "no damageDice widen item of 'hit' names the feature 'Nobody'")]
    [InlineData("{ feature: A, widenedBy: { feature: Racket, source: other } }", "no damageDice widen item of 'hit' names the feature 'Racket'")]
    public void TheLoaderRefusesAnItemThatCouldNeverMatchOrIsMisread(string item, string message)
    {
        Assert.Contains(message, Errors(Effects(item)));
    }

    [Fact]
    public void FavoredNeedsTheActionsByEntry_AndMinRankNeedsItsRank()
    {
        var plain = Header.Replace("rank: { list: weapons, property: category, byEntry: { field: god, property: favored, from: [{ feature: Deity, rank: trained }] } }", "attack: x");
        Assert.NotEqual(Header, plain);
        Assert.Contains("minRank needs the action's rank", Errors(Effects("{ feature: A, minRank: master }"), plain));

        var noEntry = Header.Replace(", byEntry: { field: god, property: favored, from: [{ feature: Deity, rank: trained }] }", string.Empty);
        Assert.Contains("favored needs the action's rank.byEntry", Errors(Effects("{ feature: A, favored: true }"), noEntry));
    }

    [Fact]
    public void ASourceThatReadsNothing_CannotHaveCriticalEffects()
    {
        var yaml = Header.Replace("inventory: equipped", "label2: x");
        Assert.Contains("reads neither the inventory nor a list", Errors(Effects("{ feature: A }"), yaml));
    }

    [Fact]
    public void AMisspeltKeyIsReportedAsUnknown_NotQuietlyIgnored()
    {
        var keys = new List<string>();
        SystemDefinitionLoader.Parse(Header + "\n      criticalEffects: " + Effects("{ feature: A, favourd: true }") + "\n", null, keys);
        Assert.Contains(keys, k => k.EndsWith("favourd", StringComparison.Ordinal));
    }

    [Fact]
    public void TheFourDegreesSystem_LoadsWithItsRuleAndNoProblems()
    {
        Assert.DoesNotContain(_loader.LoadProblems, p => p.SystemId == SystemId && p.Text.Contains("criticalEffects", StringComparison.Ordinal));
        Assert.Equal(13, _system.SheetRules!.Actions.Single(a => a.Key == "strike").CriticalEffects!.From.Count);
    }
}
