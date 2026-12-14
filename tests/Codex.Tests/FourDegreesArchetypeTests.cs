using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Archetype dedications on the sheet, over the real pack: a dedication feat takes a class feat slot, an archetype's other feats need its dedication, a character does not take the dedication of its own class, and a
/// second dedication waits until the first is finished (two other feats of the archetype).
/// </summary>
public class FourDegreesArchetypeTests : IAsyncLifetime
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

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private SheetRuleEngine Engine(SystemDefinition? system = null) => new(system ?? _system, new PackResolver(_registry));

    private Dictionary<string, object> Character(string cls, long level)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 0L;
        return sheet;
    }

    private static void Put(Dictionary<string, object> sheet, string key, params string[] ids) => sheet[key] = ids.Cast<object>().ToList();

    private IEnumerable<ContentEntry> Feats => _registry.GetEntries(SystemId, "feat", Packs);

    private static string? ArchetypeOf(ContentEntry feat) => feat.Properties.GetValueOrDefault("archetype")?.ToString();

    private static bool HasTrait(ContentEntry feat, string trait) => feat.Properties.GetValueOrDefault("traits") is IEnumerable<object> traits && traits.Any(t => string.Equals(t?.ToString(), trait, StringComparison.OrdinalIgnoreCase));

    private static bool CanRepeat(ContentEntry feat) => (feat.Properties.GetValueOrDefault("special")?.ToString() ?? "").Contains("more than once", StringComparison.OrdinalIgnoreCase)
        || (feat.Properties.GetValueOrDefault("special")?.ToString() ?? "").Contains("times", StringComparison.OrdinalIgnoreCase);

    /// <summary>The ids of some feats of an archetype that are no dedication and may be taken once, by level.</summary>
    private string[] Others(string archetype, int count) =>
        Feats.Where(f => ArchetypeOf(f) == archetype && !HasTrait(f, "dedication") && !CanRepeat(f)).OrderBy(f => f.Properties.GetValueOrDefault("level") is { } l ? Convert.ToInt32(l) : 0).ThenBy(f => f.Id, StringComparer.Ordinal)
            .Take(count).Select(f => f.Id).ToArray();

    private static List<RuleViolation> Said(SheetEvaluation evaluation, string key) => evaluation.Warnings.Where(w => w.Key == key).ToList();

    private static bool Offers(SheetEvaluation evaluation, string list, string feat) => evaluation.ListOptions[list].Any(e => e.Id == feat);

    private static List<string> ArchetypeKeys(SheetEvaluation evaluation) =>
        evaluation.Warnings.Where(w => w.Key != null && w.Key.StartsWith("Actor.Rule.Archetype", StringComparison.Ordinal)).Select(w => w.Key!).ToList();

    // ---- A dedication takes a class feat slot ----

    [Fact]
    public void ALevel2Wizard_TakesFighterDedication_InAClassFeatSlot_AndTheSlotIsUsed()
    {
        var sheet = Character("wizard-class", 2);
        Assert.True(Offers(Engine().Recompute(sheet), "classFeats", "fighter-dedication"));

        Put(sheet, "classFeats", "fighter-dedication");
        var evaluation = Engine().Recompute(sheet);

        Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "classFeats");
        Assert.Empty(ArchetypeKeys(evaluation));
        var slot = evaluation.Slots.Single(s => s.Key == "classFeats");
        Assert.Equal((1, 1), (slot.Earned, slot.Used));
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.SlotOverKey);
        Assert.DoesNotContain(evaluation.Warnings, w => w.Key == SheetRuleEngine.FeatLevelKey);
    }

    [Fact]
    public void AtLevel1_TheLevel2Dedication_IsTooLow_ByTheSlotsOwnLevelCheck()
    {
        var sheet = Character("wizard-class", 1);
        Put(sheet, "classFeats", "fighter-dedication");
        var evaluation = Engine().Recompute(sheet);

        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.FeatLevelKey && ((ContentEntry)w.Args![0]!).Id == "fighter-dedication");
        Assert.Contains(evaluation.Warnings, w => w.Key == SheetRuleEngine.SlotOverKey); // a wizard has no class feat slot at level 1
    }

    // ---- An archetype's other feats need its dedication ----

    [Fact]
    public void AnArchetypeFeat_TakesASlot_WhenTheDedicationIsHeld_AndIsOffered()
    {
        var sheet = Character("wizard-class", 4);
        Put(sheet, "classFeats", "fighter-dedication", "basic-maneuver");
        var evaluation = Engine().Recompute(sheet);

        Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "classFeats");
        Assert.Empty(ArchetypeKeys(evaluation));
        Assert.Equal((2, 2), (evaluation.Slots.Single(s => s.Key == "classFeats").Earned, evaluation.Slots.Single(s => s.Key == "classFeats").Used));

        Put(sheet, "classFeats", "fighter-dedication");
        Assert.True(Offers(Engine().Recompute(sheet), "classFeats", "basic-maneuver"));
    }

    [Fact]
    public void AnArchetypeFeat_WithoutItsDedication_IsWarnedAndNotOffered()
    {
        var sheet = Character("wizard-class", 4);
        var none = Engine().Recompute(sheet);
        Assert.False(Offers(none, "classFeats", "basic-maneuver"));
        Assert.False(Offers(none, "feats", "basic-maneuver"));
        Assert.True(Offers(none, "classFeats", "fighter-dedication"));
        Assert.True(Offers(none, "feats", "fighter-dedication"));

        Put(sheet, "classFeats", "basic-maneuver");
        var evaluation = Engine().Recompute(sheet);
        var warning = Assert.Single(Said(evaluation, SheetRuleEngine.ArchetypeNeedsDedicationKey));
        Assert.Equal("Basic Maneuver needs Fighter Dedication.", warning.Message);
        Assert.Equal("basic-maneuver", ((ContentEntry)warning.Args![0]!).Id);
        Assert.Equal("fighter-dedication", ((ContentEntry)warning.Args![1]!).Id);
        Assert.Equal("classFeats", warning.FieldKey);
        Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "classFeats"); // it fits the slot; only its dedication is missing
    }

    [Fact]
    public void ADedicationHeldInPlainFeats_CountsForTheArchetypeFeatsInASlot()
    {
        var sheet = Character("wizard-class", 4);
        Put(sheet, "feats", "fighter-dedication");
        Put(sheet, "classFeats", "basic-maneuver");
        var evaluation = Engine().Recompute(sheet);

        Assert.Empty(ArchetypeKeys(evaluation));
        Assert.True(Offers(evaluation, "classFeats", "reactive-striker"));
    }

    [Fact]
    public void AnOldSheet_WithADedicationInPlainFeats_ShowsNoNewWarning_ButAnArchetypeFeatThereWithoutItsDedicationDoes()
    {
        var old = Character("wizard-class", 4);
        Put(old, "feats", "fighter-dedication");
        Assert.Empty(ArchetypeKeys(Engine().Recompute(old)));

        // An archetype feat in plain Feats with no dedication held is the one new warning an old sheet can get (the book's rule).
        var plain = Character("wizard-class", 4);
        Put(plain, "feats", "basic-maneuver");
        Assert.Single(Said(Engine().Recompute(plain), SheetRuleEngine.ArchetypeNeedsDedicationKey));
    }

    // ---- A character's own class ----

    [Theory]
    [InlineData("fighter-class", "fighter-dedication", "fighter")]
    [InlineData("wizard-class", "wizard-dedication", "wizard")]
    [InlineData("rogue-class", "rogue-dedication", "rogue")]
    public void TheDedicationOfYourOwnClass_IsNotOffered_AndASheetHoldingItShowsTheProblem(string cls, string dedication, string word)
    {
        var sheet = Character(cls, 2);
        var evaluation = Engine().Recompute(sheet);
        Assert.False(Offers(evaluation, "classFeats", dedication));
        Assert.False(Offers(evaluation, "feats", dedication));
        Assert.Contains(evaluation.ListOptions["classFeats"], e => e.Id.EndsWith("-dedication", StringComparison.Ordinal)); // another class's dedication is offered

        Put(sheet, "classFeats", dedication);
        var warning = Assert.Single(Said(Engine().Recompute(sheet), SheetRuleEngine.ArchetypeOwnClassKey));
        Assert.Equal(dedication, ((ContentEntry)warning.Args![0]!).Id);
        // The class goes as its entry, so the page words it in the reader's language.
        var own = Assert.IsType<ContentEntry>(warning.Args![1]);
        Assert.Equal(cls, own.Id);
        Assert.Equal(word, own.Name.ToLowerInvariant());
        Assert.EndsWith($"not for your own class ({own.Name}).", warning.Message);
    }

    [Fact]
    public void AFighter_MayTakeAnotherClassesDedication()
    {
        var sheet = Character("fighter-class", 2);
        Put(sheet, "classFeats", "wizard-dedication");
        var evaluation = Engine().Recompute(sheet);

        Assert.Empty(ArchetypeKeys(evaluation));
        Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "classFeats");
        Assert.True(Offers(Engine().Recompute(Character("fighter-class", 2)), "classFeats", "wizard-dedication"));
    }

    // ---- Two more feats before another dedication ----

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void ASecondDedication_NeedsTwoOtherFeatsOfTheFirst(int others, bool allowed)
    {
        // The picker: with the first dedication and its other feats held, is a second dedication offered?
        var first = Character("wizard-class", 12);
        Put(first, "classFeats", new[] { "fighter-dedication" }.Concat(Others("fighter-archetype", others)).ToArray());
        var one = Engine().Recompute(first);
        Assert.Equal(allowed, Offers(one, "classFeats", "rogue-dedication"));
        Assert.Equal(allowed, Offers(one, "feats", "rogue-dedication"));
        Assert.Empty(Said(one, SheetRuleEngine.ArchetypeFinishKey)); // one dedication: nothing to finish yet

        // The sheet: both held.
        var both = Character("wizard-class", 12);
        Put(both, "classFeats", new[] { "fighter-dedication" }.Concat(Others("fighter-archetype", others)).Append("rogue-dedication").ToArray());
        var warnings = Said(Engine().Recompute(both), SheetRuleEngine.ArchetypeFinishKey);
        if (allowed)
        {
            Assert.Empty(warnings);
        }
        else
        {
            // Neither is finished, so both are named (the rule cannot tell which was taken first).
            Assert.Equal(new[] { "fighter-dedication", "rogue-dedication" }, warnings.Select(w => ((ContentEntry)w.Args![0]!).Id).Order(StringComparer.Ordinal));
            var fighter = warnings.Single(w => ((ContentEntry)w.Args![0]!).Id == "fighter-dedication");
            Assert.Equal(2 - others, fighter.Args![1]);
            Assert.StartsWith("Finish Fighter Dedication (", fighter.Message);
            Assert.EndsWith(" of its archetype) before another dedication.", fighter.Message);
        }
    }

    [Fact]
    public void WhenTheFirstIsUnfinished_TheNewestMayBeUnfinishedToo_ButNotTheOneBeforeIt()
    {
        // Fighter finished, rogue open: N = 2, 1 finished = N - 1.
        var sheet = Character("wizard-class", 12);
        Put(sheet, "classFeats", new[] { "fighter-dedication" }.Concat(Others("fighter-archetype", 2)).Concat(new[] { "rogue-dedication" }).ToArray());
        Assert.Empty(Said(Engine().Recompute(sheet), SheetRuleEngine.ArchetypeFinishKey));

        // The order does not matter: rogue finished, fighter open is as good.
        var other = Character("wizard-class", 12);
        Put(other, "classFeats", new[] { "fighter-dedication", "rogue-dedication" }.Concat(Others("rogue-archetype", 2)).ToArray());
        Assert.Empty(Said(Engine().Recompute(other), SheetRuleEngine.ArchetypeFinishKey));
    }

    [Fact]
    public void ThreeDedications_NeedTwoOfThemFinished_AndNoFourthIsOfferedWhileOneIsOpen()
    {
        var fighter = Others("fighter-archetype", 2);
        var rogue = Others("rogue-archetype", 2);
        var cleric = Others("cleric-archetype", 2);
        Assert.Equal(2, fighter.Length);
        Assert.Equal(2, rogue.Length);
        Assert.Equal(2, cleric.Length);

        SheetEvaluation Run(params string[] ids)
        {
            var sheet = Character("wizard-class", 20);
            Put(sheet, "classFeats", ids);
            return Engine().Recompute(sheet);
        }

        // Two finished and the third open: fine; no fourth yet.
        var open = Run(new[] { "fighter-dedication" }.Concat(fighter).Concat(new[] { "rogue-dedication" }).Concat(rogue).Concat(new[] { "cleric-dedication" }).ToArray());
        Assert.Empty(Said(open, SheetRuleEngine.ArchetypeFinishKey));
        Assert.False(Offers(open, "classFeats", "bard-dedication"));

        // Only one finished of three: the two open ones are named, the finished one is not.
        var short1 = Run(new[] { "fighter-dedication" }.Concat(fighter).Concat(new[] { "rogue-dedication", rogue[0], "cleric-dedication" }).ToArray());
        Assert.Equal(new[] { "cleric-dedication", "rogue-dedication" }, Said(short1, SheetRuleEngine.ArchetypeFinishKey).Select(w => ((ContentEntry)w.Args![0]!).Id).Order(StringComparer.Ordinal));
        Assert.Equal(1, Said(short1, SheetRuleEngine.ArchetypeFinishKey).Single(w => ((ContentEntry)w.Args![0]!).Id == "rogue-dedication").Args![1]);

        // All three finished: a fourth is offered.
        var done = Run(new[] { "fighter-dedication" }.Concat(fighter).Concat(new[] { "rogue-dedication" }).Concat(rogue).Concat(new[] { "cleric-dedication" }).Concat(cleric).ToArray());
        Assert.Empty(Said(done, SheetRuleEngine.ArchetypeFinishKey));
        Assert.True(Offers(done, "classFeats", "bard-dedication"));
    }

    [Fact]
    public void EachCopyOfARepeatableArchetypeFeat_CountsAsAFeat()
    {
        Assert.True(CanRepeat(Feats.Single(f => f.Id == "advanced-maneuver")));
        SheetEvaluation Run(int copies)
        {
            var sheet = Character("wizard-class", 20);
            Put(sheet, "classFeats", new[] { "fighter-dedication" }.Concat(Enumerable.Repeat("advanced-maneuver", copies)).Append("rogue-dedication").ToArray());
            return Engine().Recompute(sheet);
        }

        Assert.Equal(2, Said(Run(1), SheetRuleEngine.ArchetypeFinishKey).Count);
        Assert.Empty(Said(Run(2), SheetRuleEngine.ArchetypeFinishKey));
    }

    // ---- The class's own feats, and nothing else ----

    [Fact]
    public void AFeatOfYourOwnClass_StillFitsAClassFeatSlot_AndAnotherClassesFeatStillDoesNot()
    {
        var wizardFeat = Feats.Where(f => HasTrait(f, "wizard") && ArchetypeOf(f) == null && Convert.ToInt32(f.Properties.GetValueOrDefault("level") ?? 99) <= 2).OrderBy(f => f.Id, StringComparer.Ordinal).First();
        var clericFeat = Feats.Where(f => HasTrait(f, "cleric") && !HasTrait(f, "wizard") && ArchetypeOf(f) == null && Convert.ToInt32(f.Properties.GetValueOrDefault("level") ?? 99) <= 2).OrderBy(f => f.Id, StringComparer.Ordinal).First();

        var sheet = Character("wizard-class", 2);
        var empty = Engine().Recompute(sheet);
        Assert.True(Offers(empty, "classFeats", wizardFeat.Id));
        Assert.False(Offers(empty, "classFeats", clericFeat.Id));

        Put(sheet, "classFeats", wizardFeat.Id);
        Assert.DoesNotContain(Engine().Recompute(sheet).Violations, v => v.FieldKey == "classFeats");

        Put(sheet, "classFeats", clericFeat.Id);
        var refused = Engine().Recompute(sheet);
        var violation = Assert.Single(refused.Violations, v => v.FieldKey == "classFeats");
        Assert.Equal("Actor.Rule.Pick", violation.Key);
        Assert.Contains("not a feat of your class or of an archetype.", violation.Message);

        // A general feat is no class feat either.
        Put(sheet, "classFeats", "toughness");
        Assert.Single(Engine().Recompute(sheet).Violations, v => v.FieldKey == "classFeats");
    }

    [Fact]
    public void ASkillOrGeneralSlot_DoesNotTakeAnArchetypeFeat()
    {
        // No archetype feat carries the skill or general trait, so only class feat slots and Feats hold them.
        Assert.DoesNotContain(Feats.Where(f => ArchetypeOf(f) != null), f => HasTrait(f, "skill") || HasTrait(f, "general") || f.Properties.GetValueOrDefault("traits") is IEnumerable<object> t && t.Any(x => x?.ToString() == "ancestry"));
        var evaluation = Engine().Recompute(Character("wizard-class", 6));
        foreach (var list in new[] { "skillFeats", "generalFeats", "ancestryFeats" })
        {
            Assert.DoesNotContain(evaluation.ListOptions[list], e => ArchetypeOf(e) != null);
        }
    }

    [Fact]
    public void ThePackShape_EightArchetypes_EachWithOneDedication_AndAClass()
    {
        var archetypes = _registry.GetEntries(SystemId, "archetype", Packs).ToList();
        Assert.Equal(8, archetypes.Count);
        foreach (var archetype in archetypes)
        {
            Assert.Single(Feats.Where(f => ArchetypeOf(f) == archetype.Id && HasTrait(f, "dedication")));
            Assert.EndsWith("-class", archetype.Properties["class"].ToString()!, StringComparison.Ordinal);
        }

        Assert.Equal(57, Feats.Count(f => ArchetypeOf(f) != null));
    }

    // ---- Off unless a system asks ----

    [Fact]
    public void WithoutAnArchetypesBlock_TheRulesAreOff_AndTheSlotStillTakesTheFeats()
    {
        _system.SheetRules!.Archetypes = null;
        var sheet = Character("fighter-class", 4);
        Put(sheet, "classFeats", "fighter-dedication", "basic-maneuver", "wizard-dedication");
        var evaluation = Engine().Recompute(sheet);

        Assert.Empty(ArchetypeKeys(evaluation));
        Assert.True(Offers(Engine().Recompute(Character("fighter-class", 4)), "classFeats", "fighter-dedication"));
        Assert.True(Offers(Engine().Recompute(Character("wizard-class", 4)), "classFeats", "basic-maneuver"));
    }

    [Fact]
    public void TheEntryWriter_ReadsAConditionWithAnAlternative_AsItDidBefore()
    {
        // The class feats' condition reads the class's id, which is no property of its entry, so the writer leaves the slot alone, as it did before the alternative was added; a bare "present" is not written for either.
        var sheet = Character("wizard-class", 2);
        var resolver = new PackResolver(_registry);
        var where = _system.SheetRules!.Lists.First(l => l.Key == "classFeats").Where;

        Assert.Null(EntryRequirements.For(where, _system, resolver, Engine(), sheet));
        Assert.Null(EntryRequirements.For(new[] { where.Single().Or! }, _system, resolver, Engine(), sheet));
    }

    // ---- The loader ----

    [Fact]
    public void TheLoader_ReportsAnArchetypeBlockItCannotRead()
    {
        List<string> Problems() => SystemDefinitionLoader.Validate(_system).Where(e => e.Contains("archetypes", StringComparison.Ordinal)).ToList();
        Assert.Empty(Problems());
        var rules = _system.SheetRules!.Archetypes!;

        rules.List = "nope";
        Assert.Contains(Problems(), e => e.Contains("list 'nope'"));
        rules.List = "classFeats";
        Assert.Contains(Problems(), e => e.Contains("narrows 'feats'"));
        rules.List = "feats";

        rules.Field = "traits";
        Assert.Contains(Problems(), e => e.Contains("field 'traits'") && e.Contains("EntityReference"));
        rules.Field = "missing";
        Assert.Contains(Problems(), e => e.Contains("field 'missing'"));
        rules.Field = "archetype";

        rules.ClassProperty = "gone";
        Assert.Contains(Problems(), e => e.Contains("classProperty 'gone'"));
        rules.ClassProperty = "class";

        rules.TraitsProperty = "gone";
        Assert.Contains(Problems(), e => e.Contains("traitsProperty 'gone'"));
        rules.TraitsProperty = "traits";

        rules.DedicationTrait = "";
        Assert.Contains(Problems(), e => e.Contains("dedicationTrait is required"));
        rules.DedicationTrait = "dedication";

        rules.CharacterClassField = "nobody";
        Assert.Contains(Problems(), e => e.Contains("characterClassField 'nobody'"));
        rules.CharacterClassField = "class";

        rules.CompleteAfter = -1;
        Assert.Contains(Problems(), e => e.Contains("completeAfter is -1"));
        rules.CompleteAfter = 0;
        Assert.Empty(Problems());
    }

    [Fact]
    public void TheLoader_ReportsAnAlternativeItCannotRead()
    {
        var where = _system.SheetRules!.Lists.First(l => l.Key == "classFeats").Where.Single();
        List<string> Problems() => SystemDefinitionLoader.Validate(_system).Where(e => e.Contains("'or'", StringComparison.Ordinal)).ToList();
        Assert.Empty(Problems());

        // An alternative may have one of its own (the engine follows the chain), and is read like the first.
        where.Or!.Or = new RuleCondition { Property = "x", Present = true };
        Assert.Empty(Problems());
        where.Or.Or.Message = "never shown";
        Assert.Contains(Problems(), e => e.Contains("message of its own"));
        where.Or.Or = null;

        where.Or.Message = "never shown";
        Assert.Contains(Problems(), e => e.Contains("message of its own"));
        where.Or.Message = null;

        where.Or.EqualsField = "nothing-here";
        Assert.Contains(SystemDefinitionLoader.Validate(_system), e => e.Contains("'nothing-here'", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLoader_ReportsAnUnknownKeyInTheBlockAndInAnAlternative()
    {
        var unknown = new List<string>();
        var yaml = File.ReadAllText(Path.Combine(TestPaths.ContentRoot, "systems", SystemId, "system.yaml"));
        var broken = yaml.Replace("completeAfter: 2", "completeAfter: 2\n    finishAfter: 3", StringComparison.Ordinal)
            .Replace("or: { property: archetype, present: true }", "or: { property: archetype, present: true, orElse: 1 }", StringComparison.Ordinal);
        Assert.NotEqual(yaml, broken);
        SystemDefinitionLoader.Parse(broken, "four-degrees/system.yaml", unknown);

        Assert.Contains(unknown, k => k.Contains("archetypes") && k.Contains("finishAfter"));
        Assert.Contains(unknown, k => k.Contains("orElse"));
    }

    // ---- Other languages ----

    [Theory]
    [InlineData("ru", "не черта вашего класса и не черта архетипа.")]
    [InlineData("he", "אינו כשרון של המקצוע או של ארכיטיפ.")]
    public void TheClassFeatMessage_IsTranslated_AndTheArchetypeRulesStillWork(string culture, string message)
    {
        var localized = _system.Localize(culture);
        Assert.Equal(message, localized.DisplayRuleMessage("not a feat of your class or of an archetype."));
        var engine = Engine(localized);
        var sheet = Character("wizard-class", 4);
        Put(sheet, "classFeats", "fighter-dedication", "basic-maneuver");
        var evaluation = engine.Recompute(sheet);
        Assert.Empty(ArchetypeKeys(evaluation));
        Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "classFeats");
        Assert.True(Offers(evaluation, "classFeats", "reactive-striker"));

        Put(sheet, "classFeats", "toughness");
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "classFeats" && v.Key == "Actor.Rule.Pick"); // the sheet page shows the translated message above in its place

        Put(sheet, "classFeats", "basic-maneuver");
        Assert.Single(Said(engine.Recompute(sheet), SheetRuleEngine.ArchetypeNeedsDedicationKey));
    }
}
