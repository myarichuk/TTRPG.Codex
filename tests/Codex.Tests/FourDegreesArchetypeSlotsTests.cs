using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// What a multiclass archetype's spellcasting feats give a character of another class: cantrips, slots of the archetype's own, and the rank of its spell attack and DC. The expected slots are worked out from the
/// pack's rules entry <c>spellcasting-archetypes</c>, not read back from the system file.
/// </summary>
public class FourDegreesArchetypeSlotsTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesArchetypeSlotsTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));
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

    private Dictionary<string, object> Character(string cls, int level, params string[] feats)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        sheet["level"] = (long)level;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" })
        {
            sheet[SheetRuleEngine.BasePrefix + key] = 2L;
        }

        sheet["classFeats"] = feats.Cast<object>().ToList();
        return sheet;
    }

    private static Dictionary<int, int> Slots(SheetEvaluation evaluation, string pool) =>
        evaluation.SlotPools.FirstOrDefault(p => p.Rule.Key == pool)?.Max.ToDictionary(m => m.Key, m => m.Value) ?? new();

    [Theory]
    [InlineData(4, "1", "wizard-dedication", "basic-wizard-spellcasting")]
    [InlineData(5, "1", "wizard-dedication", "basic-wizard-spellcasting")]
    [InlineData(6, "1/1", "druid-dedication", "basic-druid-spellcasting")]
    [InlineData(8, "1/1/1", "cleric-dedication", "basic-cleric-spellcasting")]
    [InlineData(8, "2/1/1", "wizard-dedication", "basic-wizard-spellcasting", "arcane-scope")] // one more of each rank but the two highest
    [InlineData(16, "2/2/2/2/1/1", "witch-dedication", "basic-witch-spellcasting", "expert-witch-spellcasting", "patron-s-scope")]
    [InlineData(20, "1/1/1/1/1/1/1/1", "wizard-dedication", "basic-wizard-spellcasting", "expert-wizard-spellcasting", "master-wizard-spellcasting")]
    [InlineData(20, "1/1/1", "wizard-dedication", "basic-wizard-spellcasting", "divine-scope")] // another archetype's scope adds nothing
    public void TheFeatsGiveTheirSlots_AtTheirLevels(int level, string expected, params string[] feats)
    {
        var evaluation = Engine().Recompute(Character("fighter-class", level, feats));
        var pool = Assert.Single(evaluation.SlotPools); // the archetype's own, and no other
        Assert.Equal(feats[0].Split('-')[0] + "ArchetypeSlots", pool.Rule.Key);
        Assert.Equal(expected, string.Join("/", pool.Max.OrderBy(s => s.Key).Select(s => s.Value)));
    }

    [Fact]
    public void ASpellIsPreparedInTheArchetypesSlot_AndCastFromIt_AndTheClassesOwnSlotsAreNotTouched()
    {
        var sheet = Character("cleric-class", 6, "wizard-dedication", "basic-wizard-spellcasting");
        sheet["wizardArchetypeSpells"] = new List<object> { "force-barrage" };
        var evaluation = Engine().Recompute(sheet);
        Assert.NotEmpty(Slots(evaluation, "slots"));
        Assert.DoesNotContain(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage").Costs, c => c.Slot != null); // prepared in no slot yet

        sheet["wizardArchetypeSlots_2_s1_Spell"] = "force-barrage";
        evaluation = Engine().Recompute(sheet);
        var cost = Assert.Single(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage").Costs);
        Assert.Equal("wizardArchetypeSlots", cost.Slot!.Key);
        Assert.Equal(2, cost.Level);
        // The class's own slots do not offer the archetype's spell.
        Assert.DoesNotContain(evaluation.PreparedSlots.Where(s => s.Rule.Key == "slots").SelectMany(s => s.Choices), e => e.Id == "force-barrage");
    }

    [Fact]
    public void ABardsArchetype_CastsFromAnySlotOfItsRepertoire()
    {
        var sheet = Character("fighter-class", 6, "bard-dedication", "basic-bard-spellcasting");
        sheet["bardArchetypeSpells"] = new List<object> { "soothe" };
        var evaluation = Engine().Recompute(sheet);
        Assert.Equal(new[] { 1, 2 }, evaluation.Actions.Single(a => a.Entry.Id == "soothe").Costs.Select(c => c.Level));
    }

    [Fact]
    public void TheList_IsClosedWithoutSlots_AndHoldsNoSpellAboveThem()
    {
        var engine = Engine();
        Assert.Equal(0, engine.Recompute(Character("fighter-class", 6, "wizard-dedication")).ListLimits["wizardArchetypeSpells"]);

        var sheet = Character("fighter-class", 4, "wizard-dedication", "basic-wizard-spellcasting");
        var evaluation = engine.Recompute(sheet);
        Assert.Null(evaluation.ListLimits["wizardArchetypeSpells"]);
        Assert.NotEmpty(evaluation.ListOptions["wizardArchetypeSpells"]);
        Assert.All(evaluation.ListOptions["wizardArchetypeSpells"], s => Assert.Equal("1", s.Properties["rank"].ToString()));

        sheet["wizardArchetypeSpells"] = new List<object> { "fireball" };
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "wizardArchetypeSpells" && v.Message.Contains("above your highest spell slot of this archetype"));
    }

    [Fact]
    public void ADedication_OffersCantripsOfItsTradition_AndAWitchChoosesTheTradition()
    {
        var engine = Engine();
        var sheet = Character("fighter-class", 2, "wizard-dedication");
        var choice = engine.Recompute(sheet).PendingChoices.Single(c => c.Target == "grantedSpells");
        Assert.Equal(2, choice.Count);
        Assert.NotEmpty(choice.Options);
        Assert.All(choice.Options, o => Assert.Contains("arcane", (IEnumerable<object>)new PackResolver(_registry).Resolve("spell", o.Key)!.Properties["traditions"]));

        Assert.Empty(engine.Recompute(Character("fighter-class", 2, "witch-dedication")).PendingChoices.Single(c => c.Target == "grantedSpells").Options);
    }

    [Theory]
    [InlineData(2, 1, "wizard-dedication")]
    [InlineData(12, 2, "wizard-dedication", "basic-wizard-spellcasting", "expert-wizard-spellcasting")]
    [InlineData(18, 3, "wizard-dedication", "basic-wizard-spellcasting", "expert-wizard-spellcasting", "master-wizard-spellcasting")]
    public void TheFeatsRaiseTheSpellDc(int level, int rank, params string[] feats) =>
        // 10, the level, two for each rank, and Intelligence +2.
        Assert.Equal(10 + level + 2 * rank + 2, Convert.ToInt32(Engine().Recompute(Character("fighter-class", level, feats)).Derived["spellDc"]));

    [Fact]
    public void AnArchetypesList_HoldsOnlySpellsOfItsTradition()
    {
        var engine = Engine();
        var sheet = Character("fighter-class", 4, "wizard-dedication", "basic-wizard-spellcasting");
        Assert.All(engine.Recompute(sheet).ListOptions["wizardArchetypeSpells"], s => Assert.Contains("arcane", Traditions(s)));
        sheet["wizardArchetypeSpells"] = new List<object> { "heal" }; // divine and primal
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "wizardArchetypeSpells" && v.Message.Contains("not an arcane spell"));
    }

    [Fact]
    public void AWitchArchetypesSpells_FollowTheTraditionTheDedicationChose()
    {
        var engine = Engine();
        var sheet = Character("fighter-class", 4, "witch-dedication", "basic-witch-spellcasting");
        Assert.Empty(engine.Recompute(sheet).ListOptions["witchArchetypeSpells"]);
        SheetRuleEngine.SetChoice(sheet, "choice__witch-dedication__archetype-tradition", new[] { "primal" });
        var options = engine.Recompute(sheet).ListOptions["witchArchetypeSpells"];
        Assert.NotEmpty(options);
        Assert.All(options, s => Assert.Contains("primal", Traditions(s)));
    }

    [Fact]
    public void TwoArchetypes_KeepTheirSlotsAndSpellsApart()
    {
        var sheet = Character("fighter-class", 8, "wizard-dedication", "basic-wizard-spellcasting", "arcane-scope", "cleric-dedication", "basic-cleric-spellcasting");
        sheet["wizardArchetypeSpells"] = new List<object> { "force-barrage" };
        sheet["clericArchetypeSpells"] = new List<object> { "heal" };
        sheet["wizardArchetypeSlots_1_s1_Spell"] = "force-barrage";
        sheet["clericArchetypeSlots_1_s1_Spell"] = "force-barrage"; // not the cleric archetype's spell: the slot stays empty
        var evaluation = Engine().Recompute(sheet);
        Assert.Equal(2, Slots(evaluation, "wizardArchetypeSlots")[1]);
        Assert.Equal(1, Slots(evaluation, "clericArchetypeSlots")[1]);
        Assert.All(evaluation.PreparedSlots.Where(s => s.Rule.Key == "wizardArchetypeSlots").SelectMany(s => s.Choices), c => Assert.Equal("force-barrage", c.Id));
        Assert.All(evaluation.PreparedSlots.Where(s => s.Rule.Key == "clericArchetypeSlots").SelectMany(s => s.Choices), c => Assert.Equal("heal", c.Id));
        Assert.Null(evaluation.PreparedSlots.Single(s => s.Rule.Key == "clericArchetypeSlots" && s.Level == 1).Spell);
        Assert.Equal("wizardArchetypeSlots", Assert.Single(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage").Costs).Slot!.Key);
    }

    private static IEnumerable<string> Traditions(ContentEntry spell) => ((IEnumerable<object>)spell.Properties["traditions"]).Select(t => t.ToString()!);

    private Dictionary<string, object> Wizard(int level, string thesis)
    {
        var sheet = Character("wizard-class", level);
        SheetRuleEngine.SetChoice(sheet, "choice__wizard-class__arcane-thesis", new[] { thesis });
        return sheet;
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(5, 1, 2)] // half of 5 is 2.5: a feat of level 2 at most
    [InlineData(10, 1, 5)]
    public void ExperimentalSpellshaping_GivesASpellshapeFeat_AndOneADayFrom4th(int level, int first, int daily)
    {
        var sheet = Wizard(level, "Experimental Spellshaping");
        var choices = Engine().Recompute(sheet).PendingChoices.Where(c => c.Target == "feats" && c.Key.Contains("thesis")).ToList();
        Assert.Equal(daily == 0 ? 1 : 2, choices.Count);
        var resolver = new PackResolver(_registry);
        foreach (var (choice, max) in choices.Zip(new[] { first, daily }))
        {
            Assert.NotEmpty(choice.Options);
            Assert.All(choice.Options, o =>
            {
                var feat = resolver.Resolve("feat", o.Key)!;
                Assert.Superset(new HashSet<string> { "wizard", "spellshape" }, ((IEnumerable<object>)feat.Properties["traits"]).Select(t => t.ToString()!).ToHashSet());
                Assert.True(Convert.ToInt32(feat.Properties["level"]) <= max);
            });
        }

        // The feat goes on the sheet, and leaves with the thesis.
        SheetRuleEngine.SetChoice(sheet, choices[0].Key, new[] { choices[0].Options[0].Key });
        Assert.Contains(Engine().Recompute(sheet).ListPicks["feats"], p => p.Entry.Id == choices[0].Options[0].Key);
        SheetRuleEngine.SetChoice(sheet, "choice__wizard-class__arcane-thesis", new[] { "Spell Blending" });
        Assert.DoesNotContain(Engine().Recompute(sheet).ListPicks["feats"], p => p.Entry.Id == choices[0].Options[0].Key);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(6, 2)]
    [InlineData(12, 3)]
    [InlineData(18, 4)]
    public void ImprovedFamiliarAttunement_GivesTheFamiliarFeat_AndMoreAbilities(int level, int more)
    {
        var evaluation = Engine().Recompute(Wizard(level, "Improved Familiar Attunement"));
        Assert.Contains(evaluation.ListPicks["feats"], p => p.Entry.Id == "familiar");
        Assert.Equal(more, Convert.ToInt32(evaluation.Derived["familiarAbilities"]));
        Assert.Equal(0, Convert.ToInt32(Engine().Recompute(Wizard(level, "Staff Nexus")).Derived["familiarAbilities"]));
    }

    [Fact]
    public void SpellBlending_TradesTwoSlotsForAHigherOne_AndOneForTwoCantrips()
    {
        var engine = Engine();
        var sheet = Wizard(5, "Spell Blending"); // no school yet: 3 of the 1st and 2nd rank, 2 of the 3rd
        var before = engine.Recompute(sheet);
        Assert.Equal(new[] { 3, 3, 2 }, Slots(before, "slots").OrderBy(s => s.Key).Select(s => s.Value));
        var cantrips = before.ListLimits["cantrips"];
        var trades = before.SlotPools.Single().Trades;
        Assert.Equal(new int?[] { 2, 3, null }, trades.Select(t => t.Level));
        Assert.Equal(new[] { 1, 2 }, trades.Single(t => t.Level == 3).Options);

        sheet["slots_trade_3"] = 1L;
        sheet["slots_trade_list"] = 2L;
        var after = engine.Recompute(sheet);
        Assert.Equal(new[] { 1, 2, 3 }, Slots(after, "slots").OrderBy(s => s.Key).Select(s => s.Value));
        Assert.Equal(cantrips + 2, after.ListLimits["cantrips"]);
        Assert.Equal(3, after.PreparedSlots.Count(s => s.Level == 3));
        Assert.Equal(3L, sheet["slots_3_Max"]);
        Assert.Empty(after.Violations.Where(v => v.FieldKey.StartsWith("slots", StringComparison.Ordinal)));

        // One slot of the 1st rank is left: not enough for another trade.
        sheet["slots_trade_2"] = 1L;
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "slots_trade_3" || v.FieldKey == "slots_trade_2");

        SheetRuleEngine.SetChoice(sheet, "choice__wizard-class__arcane-thesis", new[] { "Staff Nexus" });
        Assert.Equal(new[] { 3, 3, 2 }, Slots(engine.Recompute(sheet), "slots").OrderBy(s => s.Key).Select(s => s.Value));
    }

    [Fact]
    public void SpellBlending_LeavesTheTenthRankAlone()
    {
        var trades = Engine().Recompute(Wizard(20, "Spell Blending")).SlotPools.Single().Trades;
        Assert.DoesNotContain(trades, t => t.Level == 10 || t.Options.Contains(10));
        Assert.Equal(new[] { 7, 8 }, trades.Single(t => t.Level == 9).Options);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 3)]
    [InlineData(8, 8)] // two spells of the 4th rank
    [InlineData(16, 24)] // three of the 8th
    public void StaffNexus_HoldsACantripAndASpell_CastFromCharges(int level, int charges)
    {
        var sheet = Wizard(level, "Staff Nexus");
        var choices = Engine().Recompute(sheet).PendingChoices.Where(c => c.Target == "staffSpells").ToDictionary(c => c.Key.Split("__")[^1]);
        SheetRuleEngine.SetChoice(sheet, choices["staff-cantrip"].Key, new[] { "shield" });
        SheetRuleEngine.SetChoice(sheet, choices["staff-spell"].Key, new[] { "force-barrage" });
        var evaluation = Engine().Recompute(sheet);
        Assert.Empty(evaluation.ListOptions["staffSpells"]); // only the thesis fills it
        Assert.Equal((long)charges, Convert.ToInt64(sheet["staffCharges_Max"]));
        Assert.Equal(0L, Convert.ToInt64(sheet["staffCharges"]));
        Assert.Contains(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage" && a.Source.Key == "castStaff").Costs, c => c.Label == "Staff charges");
        Assert.Contains(evaluation.Actions, a => a.Entry.Id == "shield" && a.Source.Key == "castCantrip");
    }

    [Fact]
    public void AWizardPicksAnArcaneThesis_AmongTheTopicsOfTheClassRow()
    {
        var engine = Engine();
        var sheet = Character("wizard-class", 1);
        var thesis = engine.Recompute(sheet).PendingChoices.Single(c => c.Key == "choice__wizard-class__arcane-thesis");
        var row = new PackResolver(_registry).Resolve("class", "wizard-class")!.Properties["features"] as IEnumerable<object>;
        var text = row!.Cast<Dictionary<string, object>>().Single(f => f["name"].ToString() == "Arcane Thesis")["description"].ToString()!;
        Assert.Equal(5, thesis.Options.Count);
        Assert.All(thesis.Options, o => Assert.Contains($"**{o.Key}.**", text));

        SheetRuleEngine.SetChoice(sheet, thesis.Key, new[] { "Spell Blending" });
        Assert.DoesNotContain(engine.Recompute(sheet).PendingChoices, c => c.Key == thesis.Key);
    }
}
