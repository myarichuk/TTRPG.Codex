using System.Globalization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// What the Four Degrees sheet reads from the imported pack: the ancestry's size and languages, the background's trained skills (and the pick of a background that names a choice of two), the ancestry feats of the
/// ancestry and of a versatile heritage's traits, the book's 1st-level range of -1 to +4, and a rogue's racket joining the choice of the class's key attribute. Every number or id the sheet is expected to show is read from the
/// loaded entries in the test, not from memory of the book.
/// </summary>
public class FourDegreesSheetReadsPackTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesSheetReadsPackTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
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

    private ContentEntry Entry(string type, string id) => _registry.GetEntries(SystemId, type, Packs).Single(e => e.Id == id);

    private static string[] Words(ContentEntry entry, string key) => ((IEnumerable<object>)entry.Properties[key]).Select(o => (string)o).ToArray();

    private static List<string> Problems(SheetEvaluation evaluation) =>
        evaluation.Violations.Select(v => $"violation {v.Key}: {v.Message}").Concat(evaluation.Warnings.Select(v => $"warning {v.Key}: {v.Message}")).ToList();

    private static bool Says(SheetEvaluation evaluation, string key) => Problems(evaluation).Any(p => p.StartsWith("warning " + key + ":", StringComparison.Ordinal) || p.StartsWith("violation " + key + ":", StringComparison.Ordinal));

    private static int Rank(SheetEvaluation evaluation, string key) => evaluation.Skills.Single(s => s.Key == key).Rank;

    /// <summary>A 1st-level sheet with its attributes typed in (each key is the modifier), so the tests that do not build the attributes need not.</summary>
    private Dictionary<string, object> Character(string ancestry, string? heritage, string background, string cls, string? subclass = null, long level = 1, long intelligence = 0)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = ancestry;
        if (heritage != null) sheet["heritage"] = heritage;
        sheet["background"] = background;
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = key == "int" ? intelligence : 0L;
        return sheet;
    }

    // ---- Part 1: the ancestry's size and languages ----

    [Theory]
    [InlineData("human-ancestry", 0L, 1L)]  // the human's one more language
    [InlineData("human-ancestry", 2L, 3L)]  // and one for each point of a positive Intelligence modifier
    [InlineData("human-ancestry", -1L, 1L)] // a negative modifier takes none away
    [InlineData("dwarf-ancestry", 1L, 1L)]
    [InlineData("dwarf-ancestry", 0L, 0L)]
    public void TheSheet_ShowsTheAncestrysSizeAndLanguages_AndHowManyMoreMayBeChosen(string ancestry, long intelligence, long toChoose)
    {
        var entry = Entry("ancestry", ancestry);
        var sheet = Character(ancestry, null, "acolyte", "warden", intelligence: intelligence);

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal((string)entry.Properties["size"], (string)sheet["ancestrySize"]);
        Assert.Equal(Words(entry, "languages"), ((IEnumerable<object>)sheet["ancestryLanguages"]).Select(o => (string)o).ToArray());
        Assert.Equal(Convert.ToInt64(entry.Properties["extraLanguages"], CultureInfo.InvariantCulture), Convert.ToInt64(sheet["ancestryExtraLanguages"], CultureInfo.InvariantCulture));
        Assert.Equal(toChoose, Convert.ToInt64(evaluation.Derived["languagesToChoose"], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AVersatileHeritage_LeavesTheAncestrysSizeAndLanguagesAlone()
    {
        var sheet = Character("dwarf-ancestry", "half-elf", "acolyte", "warden");

        Engine().Recompute(sheet);

        Assert.Equal("Medium", (string)sheet["ancestrySize"]);
        Assert.Equal(Words(Entry("ancestry", "dwarf-ancestry"), "languages"), ((IEnumerable<object>)sheet["ancestryLanguages"]).Select(o => (string)o).ToArray());
    }

    // ---- Part 2: the background's skills ----

    [Fact]
    public void ABackgroundWithOneSkill_TrainsIt_AndAsksForNoPick()
    {
        Assert.Equal(new[] { "religion" }, Words(Entry("background", "acolyte"), "skills"));
        var evaluation = Engine().Recompute(Character("dwarf-ancestry", null, "acolyte", "warden"));

        Assert.Equal(1, Rank(evaluation, "religion"));
        Assert.DoesNotContain(evaluation.PendingChoices, c => c.Key.Contains(SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal));
    }

    [Fact]
    public void ABackgroundThatNamesAChoiceOfTwoSkills_AsksForTheOne_AndTrainsIt()
    {
        Assert.Equal(new[] { "nature|occultism" }, Words(Entry("background", "hermit"), "skills"));
        var sheet = Character("dwarf-ancestry", null, "hermit", "warden");

        var open = Engine().Recompute(sheet);

        var pending = Assert.Single(open.PendingChoices, c => c.Key.Contains(SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal));
        Assert.Equal(new[] { "nature", "occultism" }, pending.Options.Select(o => o.Key).Order());
        Assert.Equal(1, pending.Remaining);
        Assert.Equal(0, Rank(open, "nature"));
        Assert.Equal(0, Rank(open, "occultism"));

        SheetRuleEngine.SetChoice(sheet, pending.Key, new[] { "occultism" });
        var made = Engine().Recompute(sheet);

        Assert.Equal(1, Rank(made, "occultism"));
        Assert.Equal(0, Rank(made, "nature"));
        Assert.DoesNotContain(made.PendingChoices, c => c.Key == pending.Key && c.Remaining > 0);
        Assert.Contains(made.MadeChoices, c => c.Key == pending.Key);
        Assert.False(Says(made, SheetRuleEngine.SkillTrainedTwiceKey));
    }

    [Fact]
    public void APickThatTheBackgroundDoesNotOffer_TrainsNothing()
    {
        var sheet = Character("dwarf-ancestry", null, "hermit", "warden");
        var pending = Assert.Single(Engine().Recompute(sheet).PendingChoices, c => c.Key.Contains(SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal));
        SheetRuleEngine.SetChoice(sheet, pending.Key, new[] { "arcana" }); // a skill that is not one of the two

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(0, Rank(evaluation, "arcana"));
        Assert.Equal(0, Rank(evaluation, "nature"));
        Assert.Equal(0, Rank(evaluation, "occultism"));
    }

    [Fact]
    public void ASkillTrainedByTheBackgroundAndByTheClass_IsSaid_ForTheBookMovesTheSecondToAnotherSkill()
    {
        // The acolyte trains Religion, and so does a cloistered cleric: one skill from two sources.
        var twice = Engine().Recompute(Character("dwarf-ancestry", null, "acolyte", "cleric-class", "cloistered-cleric"));
        var once = Engine().Recompute(Character("dwarf-ancestry", null, "acolyte", "warden"));

        Assert.True(Says(twice, SheetRuleEngine.SkillTrainedTwiceKey), string.Join("|", Problems(twice)));
        Assert.Contains(twice.Warnings, w => w.Key == SheetRuleEngine.SkillTrainedTwiceKey && w.Message.Contains("Religion", StringComparison.Ordinal));
        Assert.False(Says(once, SheetRuleEngine.SkillTrainedTwiceKey));
    }

    // ---- Part 3: the ancestry feats ----

    [Fact]
    public void TheAncestryFeats_AreThoseOfTheAncestrysTraits_AndOfAVersatileHeritagesGrantedTraits()
    {
        var feats = _registry.GetEntries(SystemId, "feat", Packs).ToList();
        bool Has(ContentEntry feat, params string[] traits) => feat.Properties.TryGetValue("traits", out var v) && v is IEnumerable<object> list && list.Select(o => o.ToString()).Intersect(traits).Any();

        var plain = Engine().Recompute(Character("dwarf-ancestry", "rock-dwarf", "acolyte", "warden")).ListOptions["ancestryFeats"].Select(e => e.Id).ToHashSet();
        var mixed = Engine().Recompute(Character("dwarf-ancestry", "half-elf", "acolyte", "warden")).ListOptions["ancestryFeats"].Select(e => e.Id).ToHashSet();

        // The ancestry's own trait (dwarf; its creature type humanoid does not count): every feat that carries it, and nothing else.
        Assert.Equal(feats.Where(f => Has(f, "dwarf")).Select(f => f.Id).ToHashSet(), plain);
        Assert.Contains("humanoid", Words(Entry("ancestry", "dwarf-ancestry"), "traits"));
        Assert.DoesNotContain(feats.Where(f => Has(f, "humanoid") && !Has(f, "dwarf")).Select(f => f.Id), plain.Contains);
        Assert.Contains("dwarven-doughtiness", plain);
        Assert.DoesNotContain("elf-atavism", plain);
        // A versatile heritage that grants the traits elf and half-elf adds the feats that carry them (the half-elf's own feats among them).
        Assert.Equal(feats.Where(f => Has(f, "dwarf", "elf", "half-elf")).Select(f => f.Id).ToHashSet(), mixed);
        Assert.Contains("elf-atavism", mixed);
        Assert.True(mixed.IsProperSupersetOf(plain));
        // A feat of no ancestry is in neither list.
        var general = feats.First(f => !Has(f, "dwarf", "elf", "half-elf"));
        Assert.DoesNotContain(general.Id, mixed);
    }

    // ---- Part 4: the 1st-level range ----

    [Theory]
    [InlineData(-1L, 1L, false)]
    [InlineData(4L, 1L, false)]
    [InlineData(-2L, 1L, true)]
    [InlineData(5L, 1L, true)]
    [InlineData(5L, 2L, false)] // the book's range is a rule of 1st level only
    public void AModifierOutsideTheBooksRangeAtFirstLevel_IsWarnedAbout(long modifier, long level, bool warned)
    {
        var sheet = Character("dwarf-ancestry", null, "acolyte", "warden", level: level);
        sheet[SheetRuleEngine.BasePrefix + "str"] = modifier;

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(warned, Says(evaluation, SheetRuleEngine.AttributeRangeKey));
        if (warned) Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.AttributeRangeKey && w.Args is { Count: 5 } && (string?)w.Args[4] == (modifier > 0 ? "+" + modifier : "−" + -modifier) && (string?)w.Args[2] == "−1" && (string?)w.Args[3] == "+4");
    }

    // ---- Part 5: the rogue's racket ----

    private Dictionary<string, object> Rogue(string? racket, string classBoost, string cls = "rogue-class")
    {
        var sheet = Character("dwarf-ancestry", null, "acolyte", cls, racket);
        sheet[SheetRuleEngine.MethodKey] = "boosts";
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet.Remove(SheetRuleEngine.BasePrefix + key);
        sheet["boost__ancestry__dwarf-ancestry.b1"] = new List<object> { "str" };
        sheet["boost__background__acolyte.b1"] = new List<object> { "int" };
        sheet["boost__background__acolyte.b2"] = new List<object> { "con" };
        if (classBoost.Length > 0) sheet[$"boost__class__{cls}.b1"] = new List<object> { classBoost };
        foreach (var (slot, key) in new[] { ("m1", "str"), ("m2", "con"), ("m3", "wis"), ("m4", "cha") }) sheet[$"boost__lvl1__{slot}"] = new List<object> { key };
        return sheet;
    }

    [Theory]
    [InlineData("ruffian", "str")]
    [InlineData("mastermind", "int")]
    [InlineData("scoundrel", "cha")]
    public void ARoguesClassBoost_CanGoToTheRacketsKeyAttribute_AsWellAsToDexterity(string racket, string attribute)
    {
        Assert.Equal(attribute, (string)Entry("subclass", racket).Properties["keyAttribute"]);
        Assert.Equal("dex", (string)Entry("class", "rogue-class").Properties["keyAttribute"]);

        var evaluation = Engine().Recompute(Rogue(racket, string.Empty));
        var classSource = evaluation.Attributes!.Boosts!.Sources.Single(s => s.Key == "class");

        var slot = Assert.Single(classSource.Slots);
        Assert.Equal(BoostKinds.OneOf, slot.Kind);
        Assert.Equal(new[] { "dex", attribute }.Order(), slot.Options.Order());
    }

    [Fact]
    public void ARogueWithNoRacketYet_HasDexterityAsTheFixedClassBoost()
    {
        var evaluation = Engine().Recompute(Rogue(null, string.Empty));

        var slot = Assert.Single(evaluation.Attributes!.Boosts!.Sources.Single(s => s.Key == "class").Slots);
        Assert.Equal(BoostKinds.Fixed, slot.Kind);
        Assert.Equal(new[] { "dex" }, slot.Options);
    }

    private static long Mod(Dictionary<string, object> sheet, string key) => Convert.ToInt64(sheet[key], CultureInfo.InvariantCulture);

    [Fact]
    public void ARoguesClassDc_UsesTheAttributeTheClassBoostWentTo_EvenWhenAnotherEndsHigher()
    {
        // The ancestry's free boost and a free one go to Strength (+2). The class boost goes to Dexterity (+1): the ruffian's key attribute is the one chosen, so the DC is from Dexterity, not the higher Strength.
        var dexterous = Rogue("ruffian", "dex");
        var fromDex = Engine().Recompute(dexterous);
        Assert.Equal(2L, Mod(dexterous, "str"));
        Assert.Equal(1L, Mod(dexterous, "dex"));
        Assert.Equal(10 + 1 + 2 + 1, fromDex.Ranked["classDc"].Single().Bonus);

        // Put the class boost in Strength and the DC follows: +3.
        var strong = Rogue("ruffian", "str");
        var fromStr = Engine().Recompute(strong);
        Assert.Equal(3L, Mod(strong, "str"));
        Assert.Equal(10 + 1 + 2 + 3, fromStr.Ranked["classDc"].Single().Bonus);

        // A rogue with no racket has only Dexterity.
        Assert.Equal(10 + 1 + 2 + 1, Engine().Recompute(Rogue(null, "dex")).Ranked["classDc"].Single().Bonus);
    }

    [Fact]
    public void ARogueWhoHasNotPickedTheClassBoost_KeepsDexterity_AsBeforeTheRacketWasRead()
    {
        var plain = Rogue(null, string.Empty);
        var withRacket = Rogue("ruffian", string.Empty);

        var open = Engine().Recompute(withRacket);
        Engine().Recompute(plain);

        // The widened slot stands for Dexterity until the player picks: the same scores as the rogue with no racket, no open boost, and the DC from Dexterity.
        Assert.Equal(Mod(plain, "dex"), Mod(withRacket, "dex"));
        Assert.Equal(1L, Mod(withRacket, "dex"));
        var slot = Assert.Single(open.Attributes!.Boosts!.Sources.Single(s => s.Key == "class").Slots);
        Assert.Equal("dex", slot.Picked);
        Assert.DoesNotContain(open.Warnings, w => w.Key == SheetRuleEngine.BoostOpenKey && (string?)w.Args![0] == "Class");
        Assert.Equal(10 + 1 + 2 + 1, open.Ranked["classDc"].Single().Bonus);
    }

    [Theory]
    [InlineData("str", "mastermind")] // the ruffian's Strength is not the mastermind's to offer
    [InlineData("str", "scoundrel")]
    [InlineData("str", "thief")]      // the thief names no other key attribute: the boost is Dexterity's, fixed
    [InlineData("int", "ruffian")]
    public void ChangingTheRacket_DropsAClassBoostPickTheNewRacketLeavesOut_AndLeavesNoViolation(string stored, string newRacket)
    {
        var first = stored == "str" ? "ruffian" : "mastermind";
        var sheet = Rogue(first, stored);
        Engine().Recompute(sheet);
        Assert.Equal(stored, ((List<object>)sheet["boost__class__rogue-class.b1"])[0]);

        sheet["subclass"] = newRacket;
        var evaluation = Engine().Recompute(sheet);

        Assert.False(sheet.ContainsKey("boost__class__rogue-class.b1"), "the stale pick should be gone");
        Assert.Empty(evaluation.Violations.Where(v => v.Key != null && v.Key.StartsWith("Actor.Rule.Boost", StringComparison.Ordinal)));
    }

    [Fact]
    public void ChangingTheRacket_KeepsAClassBoostPickTheNewRacketStillOffers()
    {
        var sheet = Rogue("ruffian", "dex");
        Engine().Recompute(sheet);

        sheet["subclass"] = "mastermind";
        Engine().Recompute(sheet);

        Assert.Equal("dex", ((List<object>)sheet["boost__class__rogue-class.b1"])[0]);
    }

    [Fact]
    public void ATheifsClassBoost_StaysFixedOnDexterity()
    {
        var evaluation = Engine().Recompute(Rogue("thief", string.Empty));

        var slot = Assert.Single(evaluation.Attributes!.Boosts!.Sources.Single(s => s.Key == "class").Slots);
        Assert.Equal(BoostKinds.Fixed, slot.Kind);
        Assert.Equal(new[] { "dex" }, slot.Options);
    }

    [Fact]
    public void AFightersClassDc_UsesTheOneOfStrengthOrDexterityTheBoostWentTo()
    {
        // Strength gets the ancestry's free boost and a free one (+2); the fighter's boost goes to Dexterity (+1): the key attribute is Dexterity, so the DC is not the higher Strength.
        var sheet = Rogue(null, "dex", "fighter-class");
        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(2L, Mod(sheet, "str"));
        Assert.Equal(1L, Mod(sheet, "dex"));
        Assert.Equal(10 + 1 + 2 + 1, evaluation.Ranked["classDc"].Single().Bonus);
    }

    // ---- Skills trained twice ----

    [Fact]
    public void TheRepeatedTrainingWarning_GoesWhenThePlayerHasTickedAnotherSkill()
    {
        var sheet = Character("dwarf-ancestry", null, "acolyte", "cleric-class", "cloistered-cleric");
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedTwiceKey));

        // The replacement: a skill no source trains, ticked by the player.
        SheetRuleEngine.SetOwnRank(sheet, _system.SheetRules!.Skills!.SkillRanks(), 1, "athletics", "Athletics");
        var after = Engine().Recompute(sheet);

        Assert.False(Says(after, SheetRuleEngine.SkillTrainedTwiceKey), string.Join("|", Problems(after)));
    }

    // ---- Changing the ancestry ----

    [Fact]
    public void ChangingTheAncestry_ReplacesTheCopies_AndAnAncestryWithoutThemClearsThem()
    {
        var sheet = Character("human-ancestry", null, "acolyte", "warden");
        Engine().Recompute(sheet);
        Assert.Equal("Medium", (string)sheet["ancestrySize"]);
        Assert.True(sheet.ContainsKey("ancestryLanguages"));
        Assert.Equal(1L, Convert.ToInt64(sheet["ancestryExtraLanguages"], CultureInfo.InvariantCulture));
        Assert.Null(Entry("ancestry", "marshkin").Properties.GetValueOrDefault("size"));

        sheet["ancestry"] = "marshkin"; // the homebrew ancestry prints no size, languages or speed
        var evaluation = Engine().Recompute(sheet);

        Assert.False(sheet.ContainsKey("ancestrySize"));
        Assert.False(sheet.ContainsKey("ancestryLanguages"));
        Assert.Equal(0L, Convert.ToInt64(sheet.GetValueOrDefault("ancestryExtraLanguages") ?? 0L, CultureInfo.InvariantCulture));
        Assert.Equal(0L, Convert.ToInt64(evaluation.Derived["languagesToChoose"], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ASheetThatAppliedItsAncestryBeforeTheFieldsExisted_GetsThemWithoutChoosingAgain()
    {
        var sheet = Character("dwarf-ancestry", null, "acolyte", "warden");
        Engine().Recompute(sheet);
        sheet.Remove("ancestrySize");
        sheet.Remove("ancestryLanguages");
        sheet["ancestrySpeed"] = 99L; // what the player typed over stays

        Engine().Recompute(sheet);

        Assert.Equal("Medium", (string)sheet["ancestrySize"]);
        Assert.Equal(new[] { "common", "dwarven" }, ((IEnumerable<object>)sheet["ancestryLanguages"]).Select(o => (string)o));
        Assert.Equal(99L, Convert.ToInt64(sheet["ancestrySpeed"], CultureInfo.InvariantCulture));
    }

    // ---- A feat in two lists ----

    [Fact]
    public void AFeatPickedInBothTheFeatsAndTheAncestryFeats_IsOneFeat()
    {
        var sheet = Character("dwarf-ancestry", null, "acolyte", "warden");
        sheet["feats"] = new List<object> { "dwarven-doughtiness" };
        var once = Engine().Recompute(sheet).Features.Count(f => f.Source.Id == "dwarven-doughtiness");
        sheet["ancestryFeats"] = new List<object> { "dwarven-doughtiness" };

        var both = Engine().Recompute(sheet).Features.Count(f => f.Source.Id == "dwarven-doughtiness");

        Assert.True(once > 0);
        Assert.Equal(once, both);
    }
}
