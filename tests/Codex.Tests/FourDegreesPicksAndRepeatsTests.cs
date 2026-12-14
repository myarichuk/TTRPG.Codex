using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A background's skill pick that another source also trains stays a pick (the book moves the second training to another skill: the trained-twice warning), and the feats whose text says they can be taken more than
/// once are repeatable, over the real pack.
/// </summary>
public class FourDegreesPicksAndRepeatsTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    /// <summary>The feats of the pack whose <c>special</c> says "You can select / take this feat more than once", "multiple times", "up to three times" or "a second time". The last four name a cap, which the sheet enforces (FourDegreesRepeatLimitsTests).</summary>
    private static readonly string[] RepeatableFeats =
    {
        "additional-lore", "advanced-arcana", "advanced-dogma", "advanced-domain", "advanced-general-training", "advanced-hunter-s-trick", "advanced-maneuver", "advanced-muse-s-whispers",
        "advanced-trickery", "advanced-warden", "advanced-wilding", "advanced-witchcraft", "armor-proficiency", "assurance", "automatic-knowledge", "domain-initiate", "general-training",
        "initiate-warden", "masterful-warden", "multifarious-muse", "multilingual", "order-explorer", "order-magic", "peerless-warden", "skill-training", "terrain-expertise", "terrain-stalker",
        "weapon-proficiency", "witch-s-armaments",
        "skill-mastery", "specialized-companion", "specialized-companion-ranger", "major-lesson"
    };

    private readonly ContentRegistry _registry = new();
    private SystemDefinition _system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine() => new(_system, new PackResolver(_registry));

    private Dictionary<string, object> Character(string background, string cls, long level = 1, string? subclass = null, string ancestry = "dwarf-ancestry")
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = ancestry;
        sheet["background"] = background;
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return sheet;
    }

    private static void Put(Dictionary<string, object> sheet, string key, params string[] ids) => sheet[key] = ids.Cast<object>().ToList();

    private static bool Says(SheetEvaluation evaluation, string key) => evaluation.Warnings.Concat(evaluation.Violations).Any(w => w.Key == key);

    private static SlotUse Slot(SheetEvaluation evaluation, string key) => evaluation.Slots.Single(s => s.Key == key);

    private static string BackgroundPickKey(SheetEvaluation evaluation) =>
        evaluation.PendingChoices.Single(c => c.Key.EndsWith("__" + SheetRuleEngine.BackgroundSkillsChoiceId, StringComparison.Ordinal)).Key;

    // ---- The background's pick ----

    [Fact]
    public void ABackgroundsPick_AnotherSourceAlsoTrains_StaysAPick_AndTheSheetSaysTrainedTwice()
    {
        // The martial disciple picks Acrobatics or Athletics; the animal order druid is trained in Athletics too.
        var engine = Engine();
        var sheet = Character("martial-disciple", "druid-class", 1, "animal-subclass");
        var key = BackgroundPickKey(engine.Recompute(sheet));
        SheetRuleEngine.SetChoice(sheet, key, new[] { "athletics" });

        var evaluation = engine.Recompute(sheet);

        Assert.DoesNotContain(evaluation.Violations, v => v.Key == SheetRuleEngine.ChoiceStaleKey);
        Assert.False(evaluation.HasViolations); // nothing to block a save
        Assert.Contains(evaluation.MadeChoices, c => c.Key == key);
        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.SkillTrainedTwiceKey);
        Assert.Equal(1, evaluation.Skills.Single(s => s.Key == "athletics").Rank);

        // The other side of the pick is no problem either, and says nothing of training twice.
        SheetRuleEngine.SetChoice(sheet, key, new[] { "acrobatics" });
        var other = engine.Recompute(sheet);
        Assert.False(other.HasViolations);
        Assert.DoesNotContain(other.Warnings, w => w.Key == SheetRuleEngine.SkillTrainedTwiceKey);
    }

    [Fact]
    public void ABackgroundsPick_IsNeverStale_WhateverTheClassOrRacketTrains()
    {
        var engine = Engine();
        var subclasses = _registry.GetEntries(SystemId, "subclass", Packs).ToList();
        var stale = new List<string>();
        foreach (var cls in _registry.GetEntries(SystemId, "class", Packs))
        foreach (var subclass in subclasses.Where(s => s.Properties.GetValueOrDefault("class")?.ToString() == cls.Id).Select(s => s.Id).DefaultIfEmpty(null!))
        foreach (var option in new[] { "acrobatics", "athletics" })
        {
            var sheet = Character("martial-disciple", cls.Id, 1, subclass);
            SheetRuleEngine.SetChoice(sheet, BackgroundPickKey(engine.Recompute(sheet)), new[] { option });
            if (engine.Recompute(sheet).Violations.Any(v => v.Key == SheetRuleEngine.ChoiceStaleKey)) stale.Add($"{cls.Id} {subclass} {option}");
        }

        Assert.Empty(stale);
    }

    [Fact]
    public void ABackgroundsPick_ThatIsNoOptionAtAll_IsStillAViolation()
    {
        var engine = Engine();
        var sheet = Character("martial-disciple", "fighter-class", 1);
        var key = BackgroundPickKey(engine.Recompute(sheet));
        SheetRuleEngine.SetChoice(sheet, key, new[] { "arcana" });

        var evaluation = engine.Recompute(sheet);

        Assert.Contains(evaluation.Violations, v => v.Key == SheetRuleEngine.ChoiceStaleKey);
    }

    // ---- Repeatable feats ----

    [Fact]
    public void TheRepeatableFeats_AreThe33ThePacksTextSays_InEveryFeatList()
    {
        var rules = _system.SheetRules!;
        var featLists = rules.Lists.Where(l => l.TargetEntityType == "feat").ToList();
        Assert.Equal(new[] { "feats", "ancestryFeats", "classFeats", "skillFeats", "generalFeats" }, featLists.Select(l => l.Key));
        Assert.All(featLists, l => Assert.Equal("special", l.RepeatableWhen?.Property));
        Assert.Single(featLists.Select(l => l.RepeatableWhen!.Matches).Distinct());

        var pattern = new Regex(featLists[0].RepeatableWhen!.Matches, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var feats = _registry.GetEntries(SystemId, "feat", Packs).ToList();
        var matching = feats.Where(f => pattern.IsMatch(f.Properties.GetValueOrDefault("special")?.ToString() ?? string.Empty)).Select(f => f.Id).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(33, matching.Count);
        Assert.Equal(RepeatableFeats.Order(StringComparer.Ordinal), matching);
        // Every feat that says "more than once" or "multiple times" anywhere in its text is one of them (29), and so are the four that name a cap.
        var uncapped = feats.Where(f => Regex.IsMatch(f.Properties.GetValueOrDefault("special")?.ToString() ?? string.Empty, "more than once|multiple times", RegexOptions.IgnoreCase)).Select(f => f.Id).ToList();
        Assert.Equal(29, uncapped.Count);
        Assert.Equal(new[] { "major-lesson", "skill-mastery", "specialized-companion", "specialized-companion-ranger" }, matching.Except(uncapped).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ARepeatableFeatTakenTwice_IsNoViolation_UsesTwoSlots_AndIsStillOffered()
    {
        // The rogue has a skill feat at every level; Assurance (a skill and general feat) is repeatable.
        var sheet = Character("acolyte", "rogue-class", 2);
        Put(sheet, "skillFeats", "assurance");
        var once = Engine().Recompute(sheet);
        Assert.Contains(once.ListOptions["skillFeats"], e => e.Id == "assurance"); // taken, and offered again

        Put(sheet, "skillFeats", "assurance", "assurance");
        var twice = Engine().Recompute(sheet);

        Assert.DoesNotContain(twice.Violations, v => v.Key == "Actor.Rule.Once");
        Assert.False(twice.HasViolations);
        Assert.Equal(2, Slot(twice, "skillFeats").Used);
        Assert.Equal(2, Slot(twice, "skillFeats").Earned);
        Assert.False(Says(twice, SheetRuleEngine.SlotOverKey));
        Assert.False(Says(twice, SheetRuleEngine.FeatTwiceKey)); // two copies in one list
        Assert.Equal(2, twice.ListPicks["skillFeats"].Count(p => p.Entry.Id == "assurance"));
    }

    [Fact]
    public void ARepeatableFeatPastTheSlots_IsStillTheSlotWarning()
    {
        var sheet = Character("acolyte", "rogue-class", 2);
        Put(sheet, "skillFeats", "assurance", "assurance", "assurance");

        Assert.True(Says(Engine().Recompute(sheet), SheetRuleEngine.SlotOverKey));
    }

    [Fact]
    public void ARepeatableFeatInTwoSlotLists_IsTwoCopies_AndNoFeatTwiceWarning()
    {
        // Assurance is a skill feat and a general feat: one copy in each slot is the book's two copies.
        var sheet = Character("acolyte", "fighter-class", 3);
        Put(sheet, "skillFeats", "assurance");
        Put(sheet, "generalFeats", "assurance");

        var evaluation = Engine().Recompute(sheet);

        Assert.False(Says(evaluation, SheetRuleEngine.FeatTwiceKey));
        Assert.False(Says(evaluation, SheetRuleEngine.SlotOverKey));
        Assert.False(evaluation.HasViolations);
    }

    [Fact]
    public void AFeatThatCanBeTakenOnce_TakenTwice_IsStillAViolation_AndNotOfferedAgain()
    {
        var sheet = Character("acolyte", "fighter-class", 7);
        Put(sheet, "generalFeats", "toughness");
        Assert.DoesNotContain(Engine().Recompute(sheet).ListOptions["generalFeats"], e => e.Id == "toughness");

        Put(sheet, "generalFeats", "toughness", "toughness");
        var twice = Engine().Recompute(sheet);

        var violation = Assert.Single(twice.Violations, v => v.Key == "Actor.Rule.Once");
        Assert.Equal("toughness", ((ContentEntry)violation.Args![1]!).Id);
    }

    [Fact]
    public void GeneralTrainingTakenTwice_GivesTwoGeneralSlots()
    {
        // A human has an ancestry feat at 1st level and 5th; General Training twice is both of them.
        var sheet = Character("acolyte", "fighter-class", 5, ancestry: "human-ancestry");
        Put(sheet, "ancestryFeats", "general-training");
        var one = Engine().Recompute(sheet);
        var baseline = Slot(one, "generalFeats").Earned;

        Put(sheet, "ancestryFeats", "general-training", "general-training");
        var two = Engine().Recompute(sheet);

        Assert.Equal(baseline + 1, Slot(two, "generalFeats").Earned);
        Assert.DoesNotContain(two.Violations, v => v.Key == "Actor.Rule.Once");
        Assert.Equal(2, Slot(two, "ancestryFeats").Used);
        Assert.False(Says(two, SheetRuleEngine.SlotOverKey)); // 2 ancestry slots at 5th level

        // And the slots can be filled: three general feats at 5th level with the two extra.
        Put(sheet, "generalFeats", "toughness", "fleet", "incredible-initiative");
        Assert.False(Says(Engine().Recompute(sheet), SheetRuleEngine.SlotOverKey));
    }

    [Fact]
    public void AGrantedCopyOfARepeatableFeat_AndThePlayersOwn_AreCountedApart()
    {
        // The farmhand's skill feat is Assurance, granted into the skill feats and taking no slot. The rogue has 2 skill slots at 2nd level.
        var engine = Engine();
        var sheet = Character("farmhand", "rogue-class", 2);
        engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance" }, SheetRuleEngine.RawList(sheet, "skillFeats"));

        Put(sheet, "skillFeats", "assurance", "assurance"); // the player adds their own
        var evaluation = engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance", "assurance" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Equal(1, Slot(evaluation, "skillFeats").Used);
        Assert.Equal(2, Slot(evaluation, "skillFeats").Earned);
        Assert.False(evaluation.HasViolations);
        Assert.Equal(new[] { "assurance" }, SheetRuleEngine.RawList(sheet, SheetRuleEngine.GrantedPrefix + "skillFeats"));

        // Another background: the granted copy leaves, the player's own stays.
        sheet["background"] = "acolyte";
        var other = engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance", "student-of-the-canon" }, SheetRuleEngine.RawList(sheet, "skillFeats").Order(StringComparer.Ordinal));
        Assert.Equal(1, Slot(other, "skillFeats").Used);
    }

    [Fact]
    public void ARepeatableFeatThePlayerHeldFirst_IsGrantedOneMoreCopy_Once()
    {
        var engine = Engine();
        var sheet = Character("acolyte", "rogue-class", 2);
        Put(sheet, "skillFeats", "assurance");
        sheet["background"] = "farmhand";

        var evaluation = engine.Recompute(sheet);
        Assert.Equal(new[] { "assurance", "assurance" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Equal(1, Slot(evaluation, "skillFeats").Used);

        engine.Recompute(sheet); // and no third on the next run
        Assert.Equal(2, SheetRuleEngine.RawList(sheet, "skillFeats").Count);
    }

    [Fact]
    public void AGrantedCopyOfAFeatThatCanBeTakenOnce_KeepsTodaysBehaviour()
    {
        // A feat the player held before the background granted it is theirs (it takes a slot and stays when the background goes): no second copy is added. One the background granted first is the grant's, and leaves with it.
        var engine = Engine();
        var sheet = Character("acolyte", "rogue-class", 2);
        Put(sheet, "skillFeats", "student-of-the-canon");
        engine.Recompute(sheet);
        Assert.Equal(new[] { "student-of-the-canon" }, SheetRuleEngine.RawList(sheet, "skillFeats"));
        Assert.Equal(1, Slot(engine.Recompute(sheet), "skillFeats").Used);

        sheet["background"] = "criminal";
        engine.Recompute(sheet);
        Assert.Contains("student-of-the-canon", SheetRuleEngine.RawList(sheet, "skillFeats"));

        var granted = Character("acolyte", "rogue-class", 2);
        engine.Recompute(granted);
        Assert.Equal(0, Slot(engine.Recompute(granted), "skillFeats").Used);
        granted["background"] = "criminal";
        engine.Recompute(granted);
        Assert.DoesNotContain("student-of-the-canon", SheetRuleEngine.RawList(granted, "skillFeats"));
    }

    [Fact]
    public void ARepeatableFeatInAWiderAndANarrowerList_IsTwoCopies()
    {
        // The cloistered doctrine grants Domain Initiate into the feats; the cleric's own is in the class feats.
        var engine = Engine();
        var sheet = Character("acolyte", "cleric-class", 2, "cloistered-cleric");
        Put(sheet, "classFeats", "domain-initiate");

        var evaluation = engine.Recompute(sheet);

        Assert.Equal(new[] { "domain-initiate" }, SheetRuleEngine.RawList(sheet, "feats"));
        Assert.Equal(new[] { 1, 2 }, evaluation.Features.Where(f => f.Source.Id == "domain-initiate").Select(f => f.Copy).Distinct().Order());

        // One copy only (the granted one, the player's own taken out): one copy.
        Put(sheet, "classFeats");
        Assert.Equal(new[] { 1 }, engine.Recompute(sheet).Features.Where(f => f.Source.Id == "domain-initiate").Select(f => f.Copy).Distinct().Order());

        // A feat that can be taken once, in both lists, is still one feat.
        Put(sheet, "classFeats", "cantrip-expansion-cleric");
        Put(sheet, "feats", "domain-initiate", "cantrip-expansion-cleric");
        var once = engine.Recompute(sheet);
        Assert.Equal(new[] { 1 }, once.Features.Where(f => f.Source.Id == "cantrip-expansion-cleric").Select(f => f.Copy).Distinct().Order());
    }

    [Fact]
    public void TheEngine_ReadsRepeatabilityFromText_OnlyWhenAListAsks()
    {
        // The same sheet with the lists' pattern taken away: a second Assurance is the "only once" violation again. (This system object is this test's own.)
        var sheet = Character("acolyte", "rogue-class", 2);
        Put(sheet, "skillFeats", "assurance", "assurance");
        var lists = _system.SheetRules!.Lists.Where(l => l.TargetEntityType == "feat").ToList();
        foreach (var list in lists) list.RepeatableWhen = null;

        Assert.Contains(Engine().Recompute(sheet).Violations, v => v.Key == "Actor.Rule.Once");

        lists.Single(l => l.Key == "skillFeats").RepeatableWhen = new RepeatableWhen { Property = "special", Matches = "multiple times" };
        Assert.DoesNotContain(Engine().Recompute(sheet).Violations, v => v.Key == "Actor.Rule.Once");

        // A pattern that is no regular expression makes nothing repeatable, and does not throw.
        lists.Single(l => l.Key == "skillFeats").RepeatableWhen = new RepeatableWhen { Property = "special", Matches = "(" };
        Assert.Contains(Engine().Recompute(sheet).Violations, v => v.Key == "Actor.Rule.Once");
    }
}
