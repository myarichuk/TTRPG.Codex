using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A preparing caster of Four Degrees (spell-slots, heightened-spells): the sheet keeps a spell and a spent counter for each slot, a cast spends the slot the spell was prepared in (at that slot's
/// rank), a spell prepared nowhere has no slot to cast from, the daily preparations un-spend the slots and keep the spells, and a spontaneous caster is not asked.
/// </summary>
public class FourDegreesPreparedSlotsTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public FourDegreesPreparedSlotsTests()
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

    // A level 3 caster: three 1st-rank slots and two 2nd-rank slots. The wizard prepares, the bard has a repertoire.
    private Dictionary<string, object> Caster(string cls, string? subclass = null)
    {
        var sheet = new Dictionary<string, object>();
        Engine().InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 2L;
        // charm is a spell of the 1st rank, spiritual-armament one of the 2nd.
        sheet["spells"] = new List<object> { "charm", "spiritual-armament" };
        return sheet;
    }

    private static SheetAction Cast(SheetEvaluation evaluation, string spell) => evaluation.Actions.Single(a => a.Entry.Id == spell && a.Source.Key == "cast");

    [Fact]
    public void APreparedCasters_EachSlotHasItsOwnCounter_AndASpontaneousCasterHasNone()
    {
        var wizard = Caster("wizard-class");
        var evaluation = Engine().Recompute(wizard);

        // 3 slots of the 1st rank and 2 of the 2nd, each unspent (a counter of 1 with a maximum of 1); the level's count is the unspent slots.
        Assert.Equal(5, evaluation.PreparedSlots.Count);
        foreach (var (level, count) in new[] { (1, 3), (2, 2) })
        {
            for (var index = 1; index <= count; index++)
            {
                Assert.Equal(1L, wizard[$"slots_{level}_s{index}"]);
                Assert.Equal(1L, wizard[$"slots_{level}_s{index}_Max"]);
            }

            Assert.Equal((long)count, wizard[$"slots_{level}"]);
        }

        Assert.DoesNotContain(wizard.Keys, k => k.StartsWith("slots_1_s4", StringComparison.Ordinal) || k.StartsWith("slots_2_s3", StringComparison.Ordinal));

        var bard = Caster("bard-class", "maestro");
        var bardEvaluation = Engine().Recompute(bard);
        Assert.Empty(bardEvaluation.PreparedSlots);
        Assert.DoesNotContain(bard.Keys, k => k.Contains("_s", StringComparison.Ordinal) && k.StartsWith("slots_", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("school-of-battle-magic", 6, 4, 3, 7)]
    [InlineData("school-of-unified-magical-theory", 5, 3, 2, 5)] // it has no curriculum
    public void AWizardsSchool_AddsACantripAndASlotOfEachRank(string school, int cantrips, int first, int second, int spells)
    {
        var wizard = Caster("wizard-class", school);
        var evaluation = Engine().Recompute(wizard);

        Assert.Equal((cantrips, spells), (evaluation.ListLimits["cantrips"]!.Value, evaluation.ListLimits["spells"]!.Value));
        var slots = Assert.Single(evaluation.SlotPools).Max;
        Assert.Equal((first, second), (slots[1], slots[2]));
        Assert.Equal((long)first, wizard["slots_1"]);
    }

    [Theory]
    [InlineData("en", "Religion", "Acrobatics / Athletics")]
    [InlineData("ru", "Религия", "Акробатика / Атлетика")]
    public void ABackgroundsSkills_AreShownByTheSkillsNames(string culture, string one, string either)
    {
        var skills = _system.Localize(culture).FindType("background")!.Fields.Single(f => f.Key == "skills");
        Assert.Equal((one, either), (skills.Display("religion"), skills.Display("acrobatics|athletics")));
    }

    [Fact]
    public void ASchoolAddsNoTenthRankSlot()
    {
        var wizard = Caster("wizard-class", "school-of-battle-magic");
        wizard["level"] = 20L;
        var slots = Assert.Single(Engine().Recompute(wizard).SlotPools).Max;
        Assert.Equal((4, 1), (slots[9], slots[10]));
    }

    [Fact]
    public void ASeerElf_CanCastDetectMagic()
    {
        var elf = Caster("fighter-class");
        elf["ancestry"] = "elf-ancestry";
        elf["heritage"] = "seer-elf";
        Assert.Contains(Engine().Recompute(elf).Actions, a => a.Entry.Id == "detect-magic" && a.Source.Key == "castCantrip");
    }

    [Theory]
    [InlineData("fighter-class", 15)] // 10, trained at level 3 (5), and Charisma, which is 0 here
    [InlineData("wizard-class", 19)] // the wizard's own Intelligence of 4
    public void AnInnateCantrip_IsPickedFromItsTradition_AndRunsOnCharismaForWhoDoesNotCast(string cls, int dc)
    {
        var gnome = Caster(cls);
        gnome["ancestry"] = "gnome-ancestry";
        gnome["heritage"] = "wellspring-gnome";
        gnome[SheetRuleEngine.BasePrefix + "cha"] = 0L;
        gnome[SheetRuleEngine.BasePrefix + "int"] = 4L;
        var key = "choice__wellspring-gnome__innate-";
        Assert.Empty(Engine().Recompute(gnome).PendingChoices.Single(c => c.Key == key + "cantrip").Options);

        SheetRuleEngine.SetChoice(gnome, key + "tradition", new[] { "occult" });
        Assert.Contains(Engine().Recompute(gnome).PendingChoices.Single(c => c.Key == key + "cantrip").Options, o => o.Key == "daze");
        SheetRuleEngine.SetChoice(gnome, key + "cantrip", new[] { "daze" });

        Assert.Equal(dc, Engine().Recompute(gnome).Actions.Single(a => a.Entry.Id == "daze").SaveDc);
    }

    [Fact]
    public void ASpellPreparedNowhere_CannotBeCastFromSlots()
    {
        var evaluation = Engine().Recompute(Caster("wizard-class"));

        var charm = Cast(evaluation, "charm");
        Assert.True(charm.Spends);
        Assert.Empty(charm.Costs);
    }

    [Fact]
    public void ACast_SpendsTheSlotTheSpellWasPreparedIn_AtThatSlotsRank_AndTheSameSpellMayFillSeveralSlots()
    {
        var wizard = Caster("wizard-class");
        wizard["slots_1_s1_Spell"] = "charm";
        wizard["slots_1_s3_Spell"] = "charm";
        wizard["slots_2_s2_Spell"] = "charm"; // heightened: a 1st-rank spell in a 2nd-rank slot
        wizard["slots_2_s1_Spell"] = "spiritual-armament";
        var evaluation = Engine().Recompute(wizard);

        var charm = Cast(evaluation, "charm");
        Assert.Equal(new[] { "slots_1_s1", "slots_1_s3", "slots_2_s2" }, charm.Costs.Select(c => c.Key));
        Assert.Equal(new[] { 1, 1, 2 }, charm.Costs.Select(c => c.Level));
        Assert.All(charm.Costs, c => { Assert.True(c.IsPrepared); Assert.Equal(1, c.Amount); Assert.NotNull(c.Slot); });
        Assert.Equal("slots_2_s2_Max", charm.Costs[2].MaxKey);

        // The 2nd-rank spell has only its own slot: it is not in a slot of the 1st rank, and a slot's spell may not be heightened by a lower rank.
        var armament = Cast(evaluation, "spiritual-armament");
        Assert.Equal("slots_2_s1", Assert.Single(armament.Costs).Key);

        // The spent counter is what pays: 1 is unspent, 0 is spent.
        Assert.True(charm.Costs[0].CanPay(key => key == "slots_1_s1" ? 0 : null) == false);
        Assert.True(charm.Costs[1].CanPay(key => key == "slots_1_s1" ? 0 : null));
    }

    [Fact]
    public void AnAssignedSpell_OfAHigherRankThanItsSlot_PaysNothing_AndIsNotOffered()
    {
        var wizard = Caster("wizard-class");
        wizard["slots_1_s1_Spell"] = "spiritual-armament"; // a 2nd-rank spell cannot be prepared in a 1st-rank slot
        var evaluation = Engine().Recompute(wizard);

        Assert.Empty(Cast(evaluation, "spiritual-armament").Costs);
        var slot = evaluation.PreparedSlots.Single(s => s.Level == 1 && s.Index == 1);
        Assert.Null(slot.Spell);
        Assert.Equal(new[] { "charm" }, slot.Choices.Select(c => c.Id));
        Assert.Equal(new[] { "charm", "spiritual-armament" }, evaluation.PreparedSlots.Single(s => s.Level == 2 && s.Index == 1).Choices.Select(c => c.Id).Order());
    }

    [Fact]
    public void TheDailyPreparations_UnspendEverySlot_AndKeepTheSpellsInThem()
    {
        var wizard = Caster("wizard-class");
        wizard["slots_1_s1_Spell"] = "charm";
        Engine().Recompute(wizard);
        wizard["slots_1_s1"] = 0L;
        wizard["slots_2_s2"] = 0L;
        Engine().Recompute(wizard);
        Assert.Equal(2L, wizard["slots_1"]); // the level's count follows its slots

        var filled = SystemMoments.RefillSlots(_system, wizard, "dailyPrep");

        Assert.Contains("slots_1_s1", filled);
        Assert.Contains("slots_2_s2", filled);
        Assert.Equal(1L, wizard["slots_1_s1"]);
        Assert.Equal(1L, wizard["slots_2_s2"]);
        Assert.Equal("charm", wizard["slots_1_s1_Spell"]);
        Assert.Equal(1L, Convert.ToInt64(Engine().Recompute(wizard).PreparedSlots.Count(s => s.Spell != null)));
    }

    [Fact]
    public void ACharacterFromBeforeTheCounters_StartsThemFromItsLevelCount_SoSpentSlotsStaySpent()
    {
        var wizard = Caster("wizard-class");
        Engine().Recompute(wizard);
        foreach (var key in wizard.Keys.Where(k => k.Contains("_s", StringComparison.Ordinal) && k.StartsWith("slots_", StringComparison.Ordinal)).ToList()) wizard.Remove(key);
        wizard["slots_1"] = 1L; // one of three 1st-rank slots left
        wizard["slots_2"] = 0L;

        Engine().Recompute(wizard);

        Assert.Equal(new long[] { 1, 0, 0 }, new[] { "slots_1_s1", "slots_1_s2", "slots_1_s3" }.Select(k => (long)wizard[k]));
        Assert.Equal(new long[] { 0, 0 }, new[] { "slots_2_s1", "slots_2_s2" }.Select(k => (long)wizard[k]));
        Assert.Equal(1L, wizard["slots_1"]);
        Assert.Equal(0L, wizard["slots_2"]);
    }

    [Fact]
    public void TheSpellsInTheSlots_AreKeptWhileThePoolIsGone_AndTheGuardHoldsForAShortKey()
    {
        var wizard = Caster("wizard-class");
        wizard["slots_1_s1_Spell"] = "charm";
        Engine().Recompute(wizard);

        wizard["class"] = "no-such-class"; // no class entry resolves: the pool is not there for this recompute
        Engine().Recompute(wizard);
        Assert.Equal("charm", wizard["slots_1_s1_Spell"]);

        var rule = new SlotPoolRule();
        Assert.False(rule.OwnsSpell("slots_Spell"));
        Assert.False(rule.OwnsSpell("slots__Spell"));
        Assert.True(rule.OwnsSpell("slots_1_s1_Spell"));
        Assert.True(rule.TryAnyLevel("slots_2_s3_Max", out var level) && level == 2);
    }

    [Fact]
    public void ASlotThatGoes_TakesItsSpellWithIt_AndANewSlotStartsUnspent()
    {
        var wizard = Caster("wizard-class");
        wizard["slots_2_s2_Spell"] = "charm";
        Engine().Recompute(wizard);
        Assert.Contains("slots_2_s2_Spell", wizard.Keys);

        wizard["level"] = 1L; // one 1st-rank slot... the table of a level 1 wizard has no 2nd-rank slot
        Engine().Recompute(wizard);

        Assert.DoesNotContain(wizard.Keys, k => k.StartsWith("slots_2", StringComparison.Ordinal));

        wizard["level"] = 3L;
        Engine().Recompute(wizard);
        Assert.Equal(1L, wizard["slots_2_s2"]);
        Assert.DoesNotContain("slots_2_s2_Spell", wizard.Keys);
    }
}
