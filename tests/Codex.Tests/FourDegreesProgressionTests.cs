using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Feat slots, skill increases, Lore as skills and the background's skill feat on the Four Degrees sheet, over the real pack. Every id and rule number is read from the loaded entries or the system file, so a rename or a
/// change in the pack shows here.
/// </summary>
public class FourDegreesProgressionTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private SystemDefinition _system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry, params ContentEntry[] extra) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) =>
            extra.FirstOrDefault(e => e.Type == type && e.Id == id) ?? registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs).Concat(extra.Where(e => e.Type == type));
    }

    private SheetRuleEngine Engine(params ContentEntry[] extra) => new(_system, new PackResolver(_registry, extra));

    private IReadOnlyList<ContentEntry> Entries(string type) => _registry.GetEntries(SystemId, type, Packs).ToList();

    /// <summary>The 40 backgrounds of the book's pack (the core pack's own are homebrew and carry no Lore or feat).</summary>
    private IReadOnlyList<ContentEntry> BookBackgrounds() => Entries("background").Where(b => b.PackId == "four-degrees-rules").ToList();

    private ContentEntry Entry(string type, string id) => Entries(type).Single(e => e.Id == id);

    /// <summary>A sheet with its attributes typed in at +0 (so a bonus is the level plus the rank's number), a background and a class, at <paramref name="level"/>.</summary>
    private Dictionary<string, object> Character(string background, string cls, long level = 1, SheetRuleEngine? engine = null)
    {
        var sheet = new Dictionary<string, object>();
        (engine ?? Engine()).InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = background;
        sheet["class"] = cls;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return sheet;
    }

    private static void Put(Dictionary<string, object> sheet, string key, params string[] ids) => sheet[key] = ids.Cast<object>().ToList();

    private static bool Says(SheetEvaluation evaluation, string key) => evaluation.Warnings.Concat(evaluation.Violations).Any(w => w.Key == key);

    private static SlotUse Slot(SheetEvaluation evaluation, string key) => evaluation.Slots.Single(s => s.Key == key);

    private static SkillScore Skill(SheetEvaluation evaluation, string key) => evaluation.Skills.Single(s => s.Key == key);

    // ---- Slots by level ----

    [Theory]
    //          class level  class skill general ancestry increases
    [InlineData("fighter-class", 1, 1, 0, 0, 1, 0)]
    [InlineData("fighter-class", 2, 2, 1, 0, 1, 0)]
    [InlineData("fighter-class", 3, 2, 1, 1, 1, 1)]
    [InlineData("fighter-class", 7, 4, 3, 2, 2, 3)]
    [InlineData("rogue-class", 1, 1, 1, 0, 1, 0)]
    [InlineData("rogue-class", 2, 2, 2, 0, 1, 1)]
    [InlineData("rogue-class", 3, 2, 3, 1, 1, 2)]
    [InlineData("rogue-class", 7, 4, 7, 2, 2, 6)]
    [InlineData("wizard-class", 1, 0, 0, 0, 1, 0)] // the wizard's class feats begin at 2nd level (its "Wizard Feats" row)
    [InlineData("wizard-class", 2, 1, 1, 0, 1, 0)]
    public void ASlot_IsEarnedAtTheLevelsOfTheClassesRows(string cls, long level, int classFeats, int skillFeats, int generalFeats, int ancestryFeats, int increases)
    {
        var evaluation = Engine().Recompute(Character("acolyte", cls, level));

        Assert.Equal(classFeats, Slot(evaluation, "classFeats").Earned);
        Assert.Equal(skillFeats, Slot(evaluation, "skillFeats").Earned);
        Assert.Equal(generalFeats, Slot(evaluation, "generalFeats").Earned);
        Assert.Equal(ancestryFeats, Slot(evaluation, "ancestryFeats").Earned);
        Assert.Equal(increases, Slot(evaluation, "skillIncreases").Earned);
    }

    [Fact]
    public void TheSlotsOverrides_AreForTheClassesWhoseRowsSayDifferently_AndNoOther()
    {
        // The rows that name a level-1 class feat, and the rogue's own skill feat and skill increase rows, are read from the pack, so the system file's overrides are the whole list.
        var slots = _system.SheetRules!.Progression!.Slots.ToDictionary(s => s.Key);
        static IEnumerable<IDictionary<string, object>> Rows(ContentEntry cls) => ((IEnumerable<object>)cls.Properties["features"]).OfType<IDictionary<string, object>>();
        string Feature(string cls, string name) => string.Join("|", Rows(Entry("class", cls)).Where(r => Equals(r["name"], name)).Select(r => $"{r["level"]}"));

        var firstLevelClassFeats = Entries("class").Where(c => Rows(c).Any(r => ((string)r["name"]).EndsWith(" Feats", StringComparison.Ordinal)
            && ((string)r["name"]).StartsWith(c.Name, StringComparison.Ordinal) && Equals($"{r["level"]}", "1"))).Select(c => c.Id).Order().ToList();
        Assert.Equal(slots["classFeats"].Overrides.Keys.Order(), firstLevelClassFeats);
        Assert.Equal("1", Feature("rogue-class", "Skill Feats"));
        Assert.Equal("2", Feature("rogue-class", "Skill Increases"));
        Assert.Equal(new[] { "rogue-class" }, slots["skillFeats"].Overrides.Keys);
        Assert.Equal(new[] { "rogue-class" }, slots["skillIncreases"].Overrides.Keys);
        Assert.Empty(Entries("class").Where(c => c.Id != "rogue-class" && Feature(c.Id, "Skill Feats") == "1"));
    }

    [Fact]
    public void TooManyClassFeats_AreAWarning_AndTheClassesOwnFeatsAreTheOnesOffered()
    {
        var sheet = Character("acolyte", "fighter-class");
        Put(sheet, "classFeats", "combat-assessment");
        var fine = Engine().Recompute(sheet);
        Assert.False(Says(fine, SheetRuleEngine.SlotOverKey));
        Assert.Equal(1, Slot(fine, "classFeats").Used);

        Put(sheet, "classFeats", "combat-assessment", "double-slice");
        var over = Engine().Recompute(sheet);

        var warning = Assert.Single(over.Warnings, w => w.Key == SheetRuleEngine.SlotOverKey);
        Assert.Equal(new object?[] { "Class feats", 2, 1, 1 }, warning.Args);
        Assert.Equal(0, Slot(over, "classFeats").Left);
        Assert.Contains(over.ListOptions["classFeats"], e => e.Id == "exacting-strike");
        // The class's own feats, and the dedication feats of the other classes' archetypes (an archetype's other feats wait for its dedication, and a fighter's own archetype is no use to a fighter).
        Assert.All(over.ListOptions["classFeats"], e =>
        {
            var traits = ((IEnumerable<object>)e.Properties["traits"]).Select(t => t.ToString()).ToList();
            Assert.True(traits.Contains("fighter") || (traits.Contains("dedication") && e.Id != "fighter-dedication"), e.Id);
        });
        Assert.DoesNotContain(over.ListOptions["classFeats"], e => e.Id == "fighter-dedication");
        Assert.Contains(over.ListOptions["classFeats"], e => e.Id == "wizard-dedication");

        // A feat of another class is no class feat of this one: the list says so, as the ancestry feats' does.
        Put(sheet, "classFeats", "accompany");
        Assert.Contains(Engine().Recompute(sheet).Violations, v => v.Key == "Actor.Rule.Pick");
    }

    [Fact]
    public void AFeatAboveTheCharactersLevel_IsAWarning()
    {
        var sheet = Character("acolyte", "fighter-class");
        Put(sheet, "classFeats", "aggressive-block"); // a level 2 feat
        var early = Engine().Recompute(sheet);
        var warning = Assert.Single(early.Warnings, w => w.Key == SheetRuleEngine.FeatLevelKey);
        Assert.Equal("aggressive-block", ((ContentEntry)warning.Args![0]!).Id);
        Assert.Equal(new object?[] { 2, 1 }, warning.Args.Skip(1).ToArray());

        sheet["level"] = 2L;
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.FeatLevelKey));
    }

    [Fact]
    public void ASkillFeatBeyondTheSkillSlots_FillsAGeneralSlot_UntilThoseAreFullToo()
    {
        var sheet = Character("acolyte", "fighter-class", 3);
        Put(sheet, "skillFeats", "additional-lore", "assurance"); // 1 skill slot at level 3; the general slot at 3 takes the second
        var filled = Engine().Recompute(sheet);
        Assert.False(Says(filled, SheetRuleEngine.SlotOverKey));
        Assert.Equal(1, Slot(filled, "skillFeats").Used);
        Assert.Equal(1, Slot(filled, "generalFeats").Used);

        Put(sheet, "skillFeats", "additional-lore", "assurance", "combat-climber");
        var over = Engine().Recompute(sheet);
        Assert.Single(over.Warnings, w => w.Key == SheetRuleEngine.SlotOverKey);
        Assert.Equal(2, Slot(over, "skillFeats").Used); // one slot earned, the general slot took one, and one is over
        Assert.Equal(1, Slot(over, "generalFeats").Used);
    }

    // ---- Skill increases ----

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public void MasterNeedsLevel7_ForTheSkillIncreasesUse(long level, bool warns)
    {
        var sheet = Character("acolyte", "fighter-class", level);
        // The fighter's first level trains 3 more skills and its choice of Acrobatics or Athletics (four ticks); athletics goes on to master by two increases.
        Put(sheet, "skillTrained", "arcana", "crafting", "deception");
        Put(sheet, "skillMaster", "athletics");

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(2, Slot(evaluation, "skillIncreases").Used);
        Assert.False(Says(evaluation, SheetRuleEngine.SlotOverKey));
        Assert.Equal(warns, Says(evaluation, SheetRuleEngine.SkillRankLevelKey));
        if (warns) Assert.Equal(new object?[] { "Athletics", "master", 7 }, evaluation.Warnings.Single(w => w.Key == SheetRuleEngine.SkillRankLevelKey).Args);
    }

    /// <summary>The first <paramref name="count"/> skills of the fixed list that nothing on the sheet trains yet, so each tick of them is the player's own.</summary>
    private string[] Untrained(Dictionary<string, object> sheet, int count) =>
        Engine().Recompute(sheet).Skills.Where(s => s.Rank == 0 && !s.Key.Contains(':', StringComparison.Ordinal)).Select(s => s.Key).Take(count).ToArray();

    [Fact]
    public void AnExtraTrainedSkill_BeyondTheFirstLevelsOwn_IsOnlyASofterWarning_NeverASkillIncrease()
    {
        var sheet = Character("acolyte", "fighter-class", 1);
        Put(sheet, "skillTrained", "athletics", "arcana", "crafting", "deception"); // the first level's four
        var fine = Engine().Recompute(sheet);
        Assert.False(Says(fine, SheetRuleEngine.SlotOverKey));
        Assert.False(Says(fine, SheetRuleEngine.SkillTrainedBeyondKey));

        Put(sheet, "skillTrained", "athletics", "arcana", "crafting", "deception", "diplomacy"); // a fifth: a feat, heritage or doubled training may give it, so it is not a skill increase
        var over = Engine().Recompute(sheet);
        Assert.False(Says(over, SheetRuleEngine.SlotOverKey));
        Assert.Equal(0, Slot(over, "skillIncreases").Used);
        var soft = Assert.Single(over.Warnings, w => w.Key == SheetRuleEngine.SkillTrainedBeyondKey);
        Assert.Equal(new object?[] { "Skills", 5, 4 }, soft.Args!.Take(3).ToArray());

        sheet["level"] = 3L; // an increase is earned and unspent: it could account for the fifth
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));
    }

    [Fact]
    public void ARankAboveTrained_AtFirstLevel_IsASkillIncreaseTheLevelHasNotEarned()
    {
        var sheet = Character("acolyte", "fighter-class", 1);
        Put(sheet, "skillTrained", "arcana", "crafting", "deception");
        Put(sheet, "skillExpert", "athletics");

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(new object?[] { "Skill increases", 1, 0, 1 }, evaluation.Warnings.Single(w => w.Key == SheetRuleEngine.SlotOverKey).Args);
        sheet["level"] = 3L;
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.SlotOverKey));
    }

    [Fact]
    public void AnAcolyteClericsReplacementForReligion_AndTheDeitysSkill_AreNoWarning()
    {
        // Religion comes from the background and from the cleric: the book moves the second to another skill (the trained-twice warning), and the deity gives one skill besides the class's 2 + Intelligence.
        var sheet = Character("acolyte", "cleric-class", 1);
        sheet["subclass"] = "cloistered-cleric";
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedTwiceKey));
        var skills = Untrained(sheet, 4);
        Put(sheet, "skillTrained", skills[0], skills[1], skills[2]); // 2 of the class, 1 of the deity: no skill is twice-trained yet unspent
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));

        Put(sheet, "skillTrained", skills); // and the replacement for Religion
        var replaced = Engine().Recompute(sheet);
        Assert.False(Says(replaced, SheetRuleEngine.SkillTrainedBeyondKey));
        Assert.False(Says(replaced, SheetRuleEngine.SlotOverKey));
        Assert.False(Says(replaced, SheetRuleEngine.SkillTrainedTwiceKey));
    }

    [Fact]
    public void AClericsFourthTick_IsOneMoreThanTheClassAndItsDeityGive()
    {
        var sheet = Character("criminal", "cleric-class", 1);
        sheet["subclass"] = "cloistered-cleric";
        var skills = Untrained(sheet, 5);
        Put(sheet, "skillTrained", skills.Take(4).ToArray()); // 2 + the deity's 1 + religion is the class's own grant: three ticks of the player's, so four is one too many
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));
        Put(sheet, "skillTrained", skills.Take(3).ToArray());
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));
    }

    [Fact]
    public void AMastermindRogue_TrainsOneSkillOfItsChoice_WithoutAWarning_AndAnotherRacketDoesNot()
    {
        var sheet = Character("acolyte", "rogue-class", 1);
        sheet["subclass"] = "mastermind";
        var skills = Untrained(sheet, 9);
        Put(sheet, "skillTrained", skills.Take(8).ToArray()); // the rogue's 7 and the racket's 1
        var fine = Engine().Recompute(sheet);
        Assert.False(Says(fine, SheetRuleEngine.SkillTrainedBeyondKey));
        Assert.False(Says(fine, SheetRuleEngine.SlotOverKey));

        Put(sheet, "skillTrained", skills);
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));

        sheet["subclass"] = "ruffian";
        sheet.Remove("skillTrained");
        Put(sheet, "skillTrained", Untrained(sheet, 8)); // the ruffian's own skills are granted, so they are left out of the ticks
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SkillTrainedBeyondKey));
    }

    [Fact]
    public void AnAncestryLoreFeatsTextOnlyTraining_GivesTheSoftWarningAndNeverTheIncreaseWarning()
    {
        // "Additional Lore"-style feats train a skill in their text; the sheet reads no grant from it, so the player ticks it, which is one more than the first level gives.
        var sheet = Character("acolyte", "fighter-class", 1);
        Put(sheet, "skillTrained", "athletics", "arcana", "crafting", "deception", "lore:mountains");
        Put(sheet, "ancestryFeats", "adopted-ancestry");

        var evaluation = Engine().Recompute(sheet);

        Assert.True(Says(evaluation, SheetRuleEngine.SkillTrainedBeyondKey));
        Assert.False(Says(evaluation, SheetRuleEngine.SlotOverKey));
        Assert.Equal(0, Slot(evaluation, "skillIncreases").Used);
    }

    // ---- Slots a feature gives in its text, and feats that fill two kinds ----

    [Fact]
    public void AFeatThatGivesAFeat_AddsASlotOfThatKind()
    {
        var human = Character("acolyte", "wizard-class", 1);
        human["ancestry"] = "human-ancestry";
        Assert.Equal(0, Slot(Engine().Recompute(human), "generalFeats").Earned);
        human["heritage"] = "versatile-human"; // `versatile-human`: "Select a general feat of your choice"
        Assert.Equal(1, Slot(Engine().Recompute(human), "generalFeats").Earned);

        Assert.Equal(0, Slot(Engine().Recompute(human), "classFeats").Earned);
        Put(human, "ancestryFeats", "natural-ambition"); // "You gain a 1st-level class feat for your class."
        Put(human, "ancestryFeats", "natural-ambition", "general-training"); // "You gain a 1st-level general feat."
        var both = Engine().Recompute(human);
        Assert.Equal(1, Slot(both, "classFeats").Earned);
        Assert.Equal(2, Slot(both, "generalFeats").Earned);
        Assert.Equal(2, Slot(both, "ancestryFeats").Used);

        var paragon = Character("acolyte", "fighter-class", 3);
        Assert.Equal(1, Slot(Engine().Recompute(paragon), "ancestryFeats").Earned);
        Put(paragon, "generalFeats", "ancestral-paragon"); // "You gain a 1st-level ancestry feat."
        Assert.Equal(2, Slot(Engine().Recompute(paragon), "ancestryFeats").Earned);
    }

    [Fact]
    public void AGeneralFeatWithTheSkillTrait_FillsAFreeSkillSlot_BeforeAnythingIsOver()
    {
        var sheet = Character("acolyte", "fighter-class", 2); // 1 skill slot, no general slot
        Put(sheet, "generalFeats", "additional-lore");
        var evaluation = Engine().Recompute(sheet);

        Assert.False(Says(evaluation, SheetRuleEngine.SlotOverKey));
        Assert.Equal(1, Slot(evaluation, "skillFeats").Used);
        Assert.Equal(0, Slot(evaluation, "generalFeats").Used);

        Put(sheet, "generalFeats", "ancestral-paragon"); // not a skill feat: no skill slot takes it
        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SlotOverKey));
    }

    [Fact]
    public void AFeatInTwoSlotLists_IsOneFeat_AndSaidOnce()
    {
        var sheet = Character("acolyte", "fighter-class", 3);
        // A feat that can be taken once (a repeatable one in two lists is two copies, and nothing to say: FourDegreesPicksAndRepeatsTests).
        Put(sheet, "skillFeats", "cat-fall");
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.FeatTwiceKey));
        Put(sheet, "generalFeats", "cat-fall");

        var warning = Assert.Single(Engine().Recompute(sheet).Warnings, w => w.Key == SheetRuleEngine.FeatTwiceKey);

        Assert.Equal("cat-fall", ((ContentEntry)warning.Args![0]!).Id);
        Assert.Equal("Skill feats, General feats", warning.Args[1]);
    }

    [Fact]
    public void ARankPrerequisiteWithAlternatives_NamesThemInOneMessage_AndAnAndIsNotAnOr()
    {
        var engine = Engine();
        var any = engine.ReadPrerequisite("expert in Arcana, Nature, or Religion");
        Assert.Equal(new[] { "Arcana", "Nature", "Religion" }, any!.Skills);
        // "and" joins requirements, not choices: the one skill the sheet could read is not offered as if it were the whole prerequisite.
        Assert.Null(engine.ReadPrerequisite("trained in Arcana and Nature"));

        var sheet = Character("acolyte", "fighter-class", 2); // a fighter has none of the three skills at expert
        var feat = Entries("feat").First(f => f.Properties.TryGetValue("prerequisites", out var p) && p?.ToString() == "master in Occultism or Religion");
        sheet["classFeats"] = new List<object> { feat.Id };
        var said = Engine().Recompute(sheet).Warnings.Single(w => w.Key == SheetRuleEngine.FeatPrerequisiteAnyKey);
        Assert.Equal("Occultism, Religion", said.Args![2]);
    }

    // ---- Lore subjects as typed ----

    [Theory]
    [InlineData("Desert Lore", "desert")]
    [InlineData("lore desert", "desert")]
    [InlineData("lore:desert", "desert")]
    [InlineData("LORE:Desert Lore", "desert")]
    [InlineData("Знание пустыни", "знание-пустыни")] // the English reader's sheet does not know the Russian word
    [InlineData("Desert  Lore‏", "desert")] // a no-break space and a right-to-left mark
    [InlineData("Lore", "")] // only the family's word is no subject
    [InlineData("lore:", "")]
    [InlineData("  ", "")]
    public void ASubjectTypedInEnglish_IsNormalizedWithoutItsFamilyWord(string typed, string expected)
    {
        Assert.Equal(expected, SkillRules.NormalizeSubject(typed, _system.SheetRules!.Skills!.Open.Single()));
    }

    [Theory]
    [InlineData("ru", "Знание пустыни", "пустыни")]
    [InlineData("ru", "пустыни Знание", "пустыни")]
    [InlineData("ru", "Desert Lore", "desert")] // the canonical (English) word is dropped in any language
    [InlineData("ru", "Знание", "")]
    [InlineData("he", "ידע מדבר", "מדבר")]
    [InlineData("he", "מדבר ידע", "מדבר")]
    [InlineData("he", "‏ידע מדבר", "מדבר")]
    public void ASubjectTypedInTheReadersLanguage_DropsTheFamilyWordAtEitherEnd(string culture, string typed, string expected)
    {
        var open = _system.Localize(culture).SheetRules!.Skills!.Open.Single();
        Assert.Equal(expected, SkillRules.NormalizeSubject(typed, open));
    }

    [Fact]
    public void RemovingALoreRow_RemovesEveryRawNameThatNormalizesToIt()
    {
        var sheet = Character("acolyte", "fighter-class", 1);
        sheet["skillTrained"] = new List<object> { "arcana", "lore:Desert Lore", "lore:desert", "lore:cave" };
        var skills = _system.SheetRules!.Skills!;

        SheetRuleEngine.SetOwnRank(sheet, skills.SkillRanks(), 0, skills, "lore:desert");

        Assert.Equal(new[] { "arcana", "lore:cave" }, SheetRuleEngine.RawList(sheet, "skillTrained"));
    }

    // ---- Lore ----

    [Fact]
    public void ALoreSubjectTheBackgroundNames_IsTrainedAsASkillOfItsOwn_WithTheIntelligenceModifier()
    {
        Assert.Equal("Scribing", Entry("background", "acolyte").Properties["lore"]);
        var sheet = Character("acolyte", "fighter-class");
        sheet[SheetRuleEngine.BasePrefix + "int"] = 2L;

        var evaluation = Engine().Recompute(sheet);

        var lore = Skill(evaluation, "lore:scribing");
        Assert.Equal("Scribing Lore", lore.Label);
        Assert.Equal("int", lore.Attribute);
        Assert.Equal(1, lore.Rank);
        Assert.Equal(1 + 2 + 2, lore.Bonus); // the level, the rank's 2, the Intelligence modifier
        Assert.Equal(RankSourceKinds.Background, Assert.Single(lore.Sources!).Kind);
        Assert.DoesNotContain(evaluation.PendingChoices, c => c.Key.Contains("lore", StringComparison.Ordinal));
    }

    [Fact]
    public void ARollOfALoreRow_ReadsTheCheckTargetsOfItsSubject()
    {
        var targets = Engine().SkillSite("lore:Scribing").Targets;

        Assert.Equal(new[] { "check", "check.int", "check.skill.lore:scribing" }, targets);
    }

    [Fact]
    public void ALoreTheBackgroundDescribes_IsAPickOfASubject_AWarningUntilItIsMade()
    {
        var phrase = (string)Entry("background", "hermit").Properties["lore"];
        Assert.StartsWith("related to", phrase, StringComparison.Ordinal);
        var engine = Engine();
        var sheet = Character("hermit", "fighter-class");

        var open = engine.Recompute(sheet);

        var pending = Assert.Single(open.PendingChoices, c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundLoreChoiceId, StringComparison.Ordinal));
        Assert.True(pending.TakesSubject);
        Assert.Equal("lore", pending.OpenSkill!.Key);
        Assert.Equal(1, pending.Remaining);
        Assert.Contains(open.Warnings, w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == pending.Key);
        Assert.DoesNotContain(open.Skills, s => s.Key.StartsWith("lore:", StringComparison.Ordinal));

        SheetRuleEngine.SetChoice(sheet, pending.Key, new[] { SkillRules.OpenKey(pending.OpenSkill, SkillRules.NormalizeSubject("Cave Lore", pending.OpenSkill)) });
        var made = engine.Recompute(sheet);

        Assert.DoesNotContain(made.PendingChoices, c => c.Key == pending.Key);
        Assert.Contains(made.MadeChoices, c => c.Key == pending.Key);
        var lore = Skill(made, "lore:cave");
        Assert.Equal("Cave Lore", lore.Label);
        Assert.Equal(1, lore.Rank);
        Assert.False(made.Warnings.Any(w => w.Key == SheetRuleEngine.ChoicePendingKey && w.FieldKey == pending.Key));
    }

    [Fact]
    public void ALoreOfTwoSubjectsJoinedByOr_IsAPickBetweenThem()
    {
        Assert.Equal("Legal or Warfare", Entry("background", "guard").Properties["lore"]);
        var sheet = Character("guard", "fighter-class");

        var open = Engine().Recompute(sheet);

        var pending = Assert.Single(open.PendingChoices, c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundLoreChoiceId, StringComparison.Ordinal));
        Assert.False(pending.TakesSubject);
        Assert.Equal(new[] { "lore:legal", "lore:warfare" }, pending.Options.Select(o => o.Key).Order());

        SheetRuleEngine.SetChoice(sheet, pending.Key, new[] { "lore:warfare" });
        var made = Engine().Recompute(sheet);
        Assert.Equal(1, Skill(made, "lore:warfare").Rank);
        Assert.DoesNotContain(made.Skills, s => s.Key == "lore:legal");
    }

    [Fact]
    public void TheBackgroundsLore_SplitsIntoPlainSubjectsPicksAndDescriptions_AsTheirTextSays()
    {
        var plain = 0;
        var or = 0;
        var described = 0;
        foreach (var background in BookBackgrounds())
        {
            var text = (string)background.Properties["lore"];
            var evaluation = Engine().Recompute(Character(background.Id, "fighter-class"));
            var pick = evaluation.PendingChoices.FirstOrDefault(c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundLoreChoiceId, StringComparison.Ordinal));
            if (pick == null)
            {
                plain++;
                Assert.Equal(1, Skill(evaluation, "lore:" + SkillRules.NormalizeSubject(text)).Rank);
            }
            else if (pick.TakesSubject)
            {
                described++;
                Assert.True(text.StartsWith("related to", StringComparison.Ordinal) || text.StartsWith("for the", StringComparison.Ordinal), text);
            }
            else
            {
                or++;
                Assert.Contains(" or ", text, StringComparison.Ordinal);
            }
        }

        output.WriteLine($"plain {plain}, or {or}, described {described}");
        Assert.Equal((29, 2, 9), (plain, or, described));
    }

    [Fact]
    public void ALoreTwoSourcesTrain_IsTheTrainedTwiceWarning()
    {
        var extra = new ContentEntry
        {
            Id = "test-lore-feat", Type = "feat", SystemId = SystemId, PackId = "four-degrees-rules", Name = "Test Lore",
            Properties = new Dictionary<string, object>
            {
                ["level"] = 1L,
                ["adds"] = new List<object> { new Dictionary<string, object> { ["to"] = "skills", ["entries"] = new List<object> { "lore:scribing" }, ["rank"] = "trained" } }
            }
        };
        var engine = Engine(extra);
        var sheet = Character("acolyte", "fighter-class", 1, engine);
        Put(sheet, "feats", "test-lore-feat");

        var evaluation = engine.Recompute(sheet);

        var warning = Assert.Single(evaluation.Warnings, w => w.Key == SheetRuleEngine.SkillTrainedTwiceKey);
        Assert.Equal("Scribing Lore", warning.Args![0]);
        Assert.Contains("Acolyte", (string)warning.Args[1]!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOpenSkill_IsHeldInTheRankListsOfThePlayer_AndRanksUpLikeAFixedSkill()
    {
        var sheet = Character("acolyte", "fighter-class", 5);
        Put(sheet, "skillExpert", "lore:Desert Lore");

        var evaluation = Engine().Recompute(sheet);

        var desert = Skill(evaluation, "lore:desert");
        Assert.Equal(2, desert.Rank);
        Assert.Equal(5 + 4, desert.Bonus);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Message.Contains("is not a skill", StringComparison.Ordinal));
        Assert.Equal(new[] { "lore:desert", "lore:scribing" }, evaluation.Skills.Where(s => s.Key.StartsWith("lore:", StringComparison.Ordinal)).Select(s => s.Key));
    }

    // ---- The background's skill feat ----

    [Fact]
    public void TheBackgroundsSkillFeat_IsAGrantIntoTheSkillFeats_ThatTakesNoSlot()
    {
        Assert.Equal(new[] { "student-of-the-canon" }, ((IEnumerable<object>)Entry("background", "acolyte").Properties["skillFeat"]).Select(o => o.ToString()));
        var sheet = Character("acolyte", "fighter-class", 1);

        var evaluation = Engine().Recompute(sheet);

        Assert.Equal(new[] { "student-of-the-canon" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Equal(new[] { "student-of-the-canon" }, SheetRuleEngine.RawList(sheet, SheetRuleEngine.GrantedPrefix + "skillFeats"));
        Assert.Equal(0, Slot(evaluation, "skillFeats").Used);
        Assert.False(Says(evaluation, SheetRuleEngine.SlotOverKey));
        Assert.False(Says(evaluation, SheetRuleEngine.FeatPrerequisiteKey)); // trained in Religion, which the background trains

        // Another background: the feat goes with it.
        sheet["background"] = "criminal";
        Engine().Recompute(sheet);
        Assert.DoesNotContain("student-of-the-canon", SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Equal(((IEnumerable<object>)Entry("background", "criminal").Properties["skillFeat"]).Select(o => o.ToString()), SheetRuleEngine.RawList(sheet, "skillFeats"));
    }

    [Fact]
    public void ABackgroundFeatTheSkillPickDecides_IsAWarningUntilThePickIsMade_ThenGoesWithTheSkill()
    {
        Assert.Equal(new[] { "cat-fall", "quick-jump" }, ((IEnumerable<object>)Entry("background", "martial-disciple").Properties["skillFeat"]).Select(o => o.ToString()));
        Assert.Equal("acrobatics|athletics", ((IEnumerable<object>)Entry("background", "martial-disciple").Properties["skills"]).Single());
        var engine = Engine();
        var sheet = Character("martial-disciple", "fighter-class", 1, engine);

        var open = engine.Recompute(sheet);
        Assert.True(Says(open, SheetRuleEngine.BackgroundFeatPendingKey));
        Assert.Empty(SheetRuleEngine.RawList(sheet, "skillFeats"));

        var key = open.PendingChoices.Single(c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal)).Key;
        SheetRuleEngine.SetChoice(sheet, key, new[] { "athletics" });
        var athletics = engine.Recompute(sheet);
        Assert.False(Says(athletics, SheetRuleEngine.BackgroundFeatPendingKey));
        Assert.Equal(new[] { "quick-jump" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.False(Says(athletics, SheetRuleEngine.FeatPrerequisiteKey)); // trained in Athletics, which the pick trains

        SheetRuleEngine.SetChoice(sheet, key, new[] { "acrobatics" });
        engine.Recompute(sheet);
        Assert.Equal(new[] { "cat-fall" }, SheetRuleEngine.RawList(sheet, "skillFeats"));

        SheetRuleEngine.SetChoice(sheet, key, Array.Empty<string>());
        Assert.True(Says(engine.Recompute(sheet), SheetRuleEngine.BackgroundFeatPendingKey));
        Assert.Empty(SheetRuleEngine.RawList(sheet, "skillFeats"));
    }

    [Fact]
    public void EveryBackgroundsFeat_MeetsItsOwnPrerequisite_OnceItsSkillsAreChosen()
    {
        foreach (var background in BookBackgrounds())
        {
            var engine = Engine();
            var sheet = Character(background.Id, "fighter-class", 1, engine);
            var evaluation = engine.Recompute(sheet);
            // Choose the first option of every skill pick, and recompute.
            foreach (var choice in evaluation.PendingChoices.Where(c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal)))
            {
                SheetRuleEngine.SetChoice(sheet, choice.Key, new[] { choice.Options[0].Key });
            }

            evaluation = engine.Recompute(sheet);
            Assert.False(Says(evaluation, SheetRuleEngine.BackgroundFeatPendingKey), background.Id);
            Assert.Single(SheetRuleEngine.RawList(sheet, "skillFeats"));
            Assert.False(Says(evaluation, SheetRuleEngine.FeatPrerequisiteKey), $"{background.Id}: {string.Join("; ", evaluation.Warnings.Where(w => w.Key == SheetRuleEngine.FeatPrerequisiteKey).Select(w => w.Message))}");
        }
    }

    // ---- Prerequisites of feats ----

    [Fact]
    public void ASkillFeatThatNeedsARank_IsAWarningUntilTheCharacterHoldsIt()
    {
        var feat = Entries("feat").First(f => f.Id == "combat-climber");
        Assert.Equal("trained in Athletics", feat.Properties["prerequisites"]);
        var engine = Engine();
        var sheet = Character("acolyte", "fighter-class", 2);
        Put(sheet, "skillFeats", feat.Id);

        var unmet = engine.Recompute(sheet);
        var warning = Assert.Single(unmet.Warnings, w => w.Key == SheetRuleEngine.FeatPrerequisiteKey);
        Assert.Equal(feat.Id, ((ContentEntry)warning.Args![0]!).Id);
        Assert.Equal(new object?[] { "trained", "Athletics" }, warning.Args.Skip(1).ToArray());

        Put(sheet, "skillTrained", "athletics");
        Assert.False(Says(engine.Recompute(sheet), SheetRuleEngine.FeatPrerequisiteKey));
    }

    [Fact]
    public void APrerequisiteOfAnyLoreOrOfASubject_IsMetByTheSubjectsTheCharacterHolds()
    {
        var lore = Entry("feat", "experienced-professional");
        Assert.Equal("trained in Lore", lore.Properties["prerequisites"]);
        var engine = Engine();
        var sheet = Character("criminal", "fighter-class", 2); // the criminal's Lore is Underworld
        Put(sheet, "skillFeats", lore.Id);
        Assert.False(Says(engine.Recompute(sheet), SheetRuleEngine.FeatPrerequisiteKey));

        // No Lore at all: a background with none of its own is not in the pack, so take it away by a rank the feat does not accept.
        var expert = Entry("feat", "unmistakable-lore");
        Assert.Equal("expert in Lore", expert.Properties["prerequisites"]);
        Put(sheet, "skillFeats", expert.Id);
        sheet["level"] = 3L;
        Assert.True(Says(engine.Recompute(sheet), SheetRuleEngine.FeatPrerequisiteKey)); // trained, not expert

        Put(sheet, "skillExpert", "lore:underworld");
        Assert.False(Says(engine.Recompute(sheet), SheetRuleEngine.FeatPrerequisiteKey));

        // A named subject.
        var read = engine.ReadPrerequisite("trained in Alcohol Lore, Cooking Lore, or Crafting")!;
        Assert.Equal(new[] { "Alcohol Lore", "Cooking Lore", "Crafting" }, read.Skills);
    }

    [Fact]
    public void ThePrerequisiteText_IsReadForMostOfTheRankedOnes_AndTheRestIsLeftAlone()
    {
        var engine = Engine();
        var ranked = Entries("feat").Select(f => (Feat: f, Text: f.Properties.GetValueOrDefault("prerequisites")?.ToString())).Where(p => p.Text != null
            && new[] { "trained in ", "expert in ", "master in ", "legendary in " }.Any(w => p.Text!.StartsWith(w, StringComparison.Ordinal))).ToList();
        var parsed = ranked.Where(p => engine.ReadPrerequisite(p.Text) != null).ToList();
        output.WriteLine($"{parsed.Count} of {ranked.Count} feats whose prerequisites start with a rank read; left out: {string.Join(" | ", ranked.Except(parsed).Select(p => p.Text))}");

        Assert.Equal(143, ranked.Count);
        Assert.Null(engine.ReadPrerequisite("claw unarmed attack"));
        Assert.Null(engine.ReadPrerequisite("trained in a skill with the Recall Knowledge action"));
        Assert.Equal(new[] { "Medicine" }, engine.ReadPrerequisite("trained in Medicine, Debilitating Strike")!.Skills);
        Assert.Equal(new[] { "Arcana", "Nature", "Religion" }, engine.ReadPrerequisite("trained in Arcana, Nature, or Religion; Esoteric Polymath")!.Skills);
        Assert.Equal(new[] { "Perception" }, engine.ReadPrerequisite("master in Perception")!.Skills);
        Assert.True(parsed.Count >= 135, $"{parsed.Count} read");
    }

    // ---- the chosen languages: a list field of references (leftovers batch 3) ----

    private sealed class NoEntries : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => null;

        public IEnumerable<ContentEntry> Candidates(string type) => Enumerable.Empty<ContentEntry>();
    }

    private Dictionary<string, object> WithLanguages(params string[] values)
    {
        var sheet = Character("acolyte", "fighter-class");
        Put(sheet, "chosenLanguages", values);
        return sheet;
    }

    [Fact]
    public void ChosenLanguages_AnIdATypedNameInOtherLettersAndAnUnmatchedOne_RecomputeWithNoTypeNameInTheWarnings()
    {
        var evaluation = Engine().Recompute(WithLanguages("dwarven", "DWARVEN", "hand signs of the docks"));
        Assert.DoesNotContain(evaluation.Warnings.Concat(evaluation.Violations), w => w.ToString()!.Contains("System.Collections", StringComparison.Ordinal));
        Assert.DoesNotContain(evaluation.Warnings.Concat(evaluation.Violations), w => w.Key == "chosenLanguages");
    }

    [Fact]
    public void ChosenLanguages_AVaultTransfer_ReadsEachValueAsTheEntryItStandsFor_AndFreeTextIsNeverMissingNeverAskedForAndNeverRemoved()
    {
        var resolver = new PackResolver(_registry);
        // An id, the same language in other letters, one by its name (its id is another word) and a phrase that is no language.
        var sheet = WithLanguages("dwarven", "DWARVEN", "Fey", "hand signs of the docks");

        var uses = SheetReferences.Of(_system, sheet, resolver).Where(r => r.FieldKey == "chosenLanguages").ToList();
        Assert.Equal(new[] { "dwarven", "fey-language" }, uses.Select(u => u.Id));
        Assert.All(uses, u => Assert.Equal(new[] { "language" }, u.Types));

        // A campaign that has no language misses the two it stands for, never the phrase.
        var missing = SheetReferences.Missing(_system, sheet, new NoEntries(), resolver).Where(r => r.FieldKey == "chosenLanguages").ToList();
        Assert.Equal(new[] { "dwarven", "fey-language" }, missing.Select(m => m.Id));

        // Leaving them out takes the values that stand for them, in any letters, and keeps the phrase; leaving out one takes only that one.
        var all = SheetReferences.Without(_system, sheet, missing, resolver);
        Assert.Equal(new[] { "hand signs of the docks" }, ((IEnumerable<object>)all["chosenLanguages"]).Select(o => o.ToString()));
        var one = SheetReferences.Without(_system, sheet, missing.Where(m => m.Id == "fey-language"), resolver);
        Assert.Equal(new[] { "dwarven", "DWARVEN", "hand signs of the docks" }, ((IEnumerable<object>)one["chosenLanguages"]).Select(o => o.ToString()));
        Assert.False(SheetReferences.Without(_system, WithLanguages("dwarven"), SheetReferences.Of(_system, WithLanguages("dwarven"), resolver), resolver).ContainsKey("chosenLanguages"));

        // Pointed at another language, a value that stands for the old one becomes the new one; the phrase stays.
        var swapped = SheetReferences.Repointed(_system, sheet, "language", "dwarven", "elven", resolver);
        Assert.Equal(new[] { "elven", "Fey", "hand signs of the docks" }, ((IEnumerable<object>)swapped["chosenLanguages"]).Select(o => o.ToString()));
    }

    [Fact]
    public void ReferenceValues_ReadAListAnIdOrIdsJoinedByABar_ExactFirstThenAnyLettersByIdOrName_AndFreeTextHasNoId()
    {
        var options = new[] { ("dwarven", "Dwarven"), ("fey-language", "Fey"), ("fey", "Fey Folk") };
        Assert.Equal(new[] { "a", "b" }, ReferenceValues.Split("a|b"));
        Assert.Equal(new[] { "a", "b" }, ReferenceValues.Split(new List<object> { "a", " b ", "" }));
        Assert.Empty(ReferenceValues.Split(null));
        Assert.Equal("fey", ReferenceValues.Match("fey", options)); // an exact id before a name
        Assert.Equal("fey-language", ReferenceValues.Match("FEY", options.Take(2))); // in other letters, by the name
        Assert.Equal("dwarven", ReferenceValues.Match("DWARVEN", options));
        Assert.Null(ReferenceValues.Match("hand signs of the docks", options));

        var items = ReferenceValues.Resolve("dwarven|Dwarven|hand signs of the docks|hand signs of the docks", options);
        Assert.Equal(new[] { ("dwarven", "dwarven"), ("hand signs of the docks", null) }, items.Select(i => (i.Raw, i.Id)));
        Assert.Equal(new[] { "common" }, YamlValues.GetStrings(new Dictionary<string, object> { ["chosenLanguages"] = "common" }, "chosenLanguages"));
        Assert.Equal(new[] { "a", "b" }, YamlValues.GetStrings(new Dictionary<string, object> { ["chosenLanguages"] = "a|b" }, "chosenLanguages"));
    }

    // ---- a sheet edit of the chosen languages (SheetProposal) ----

    private (SortedDictionary<string, string> Set, List<string> Errors) ReadEdit(string json)
    {
        var errors = new List<string>();
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var (set, _) = Codex.Core.WorldBuilder.SheetProposal.Read(_system, doc.RootElement, "edit", errors);
        return (set, errors);
    }

    private List<string> CheckEdit(Dictionary<string, object> sheet, SortedDictionary<string, string> set) =>
        Codex.Core.WorldBuilder.SheetProposal.Check(_system, new PackResolver(_registry), "off", sheet, set, Array.Empty<string>(), "edit").Errors.ToList();

    [Fact]
    public void ASheetEdit_OfTheChosenLanguages_TakesTheWholeNewList_AddingOneKeepsTheOthers_RemovingOneIsShown_AndASingleIdIsRefused()
    {
        var key = Codex.Core.WorldBuilder.SheetProposal.EditableKeys(_system).Single(k => k.Key == "chosenLanguages");
        Assert.Equal(Codex.Core.WorldBuilder.SheetKeyKind.References, key.Kind);
        Assert.Equal(new[] { "language" }, key.TargetTypes);

        var sheet = WithLanguages("dwarven", "hand signs of the docks");
        var before = Codex.Core.WorldBuilder.SheetProposal.Current(sheet, new[] { "chosenLanguages" })["chosenLanguages"];

        // Adding one: the list holds the others still; only the new one is checked against the Library, and the free text the sheet already holds is carried along.
        var (added, addErrors) = ReadEdit("""{"chosenLanguages": ["dwarven", "hand signs of the docks", "elven"]}""");
        Assert.Empty(addErrors);
        Assert.Empty(CheckEdit(sheet, added));
        var change = Codex.Core.WorldBuilder.SheetProposal.Difference(before, added["chosenLanguages"])!.Value;
        Assert.Equal(new[] { "elven" }, change.Added);
        Assert.Empty(change.Removed);
        Assert.Equal(new[] { "dwarven", "hand signs of the docks", "elven" }, ((IEnumerable<object>)Codex.Core.WorldBuilder.SheetProposal.Apply(sheet, added, Array.Empty<string>())["chosenLanguages"]).Select(o => o.ToString()));

        // Removing one: the card shows what goes.
        var (removed, removeErrors) = ReadEdit("""{"chosenLanguages": ["dwarven"]}""");
        Assert.Empty(removeErrors);
        Assert.Empty(CheckEdit(sheet, removed));
        var gone = Codex.Core.WorldBuilder.SheetProposal.Difference(before, removed["chosenLanguages"])!.Value;
        Assert.Empty(gone.Added);
        Assert.Equal(new[] { "hand signs of the docks" }, gone.Removed);

        // A new value that is no language (by id, by name or in other letters) is refused; one that stands for a language in other letters is not.
        Assert.Contains("is not in the Library", string.Join(" ", CheckEdit(sheet, ReadEdit("""{"chosenLanguages": ["dwarven", "a tongue nobody has"]}""").Set)));
        Assert.Empty(CheckEdit(sheet, ReadEdit("""{"chosenLanguages": ["DWARVEN", "Elven"]}""").Set));

        // One id alone is refused (not wrapped): it would drop the others.
        var (single, singleErrors) = ReadEdit("""{"chosenLanguages": "elven"}""");
        Assert.Empty(single);
        Assert.Contains("whole new list", string.Join(" ", singleErrors));
        Assert.Null(Codex.Core.WorldBuilder.SheetProposal.Difference("\"x\"", "[\"y\"]"));
    }
}
