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
        Assert.Equal(expected, string.Join("/", Slots(evaluation, "archetypeSlots").OrderBy(s => s.Key).Select(s => s.Value)));
        Assert.Empty(Slots(evaluation, "slots"));
        Assert.Empty(Slots(evaluation, "repertoireSlots"));
    }

    [Fact]
    public void ASpellIsPreparedInTheArchetypesSlot_AndCastFromIt_AndTheClassesOwnSlotsAreNotTouched()
    {
        var sheet = Character("cleric-class", 6, "wizard-dedication", "basic-wizard-spellcasting");
        sheet["archetypeSpells"] = new List<object> { "force-barrage" };
        var evaluation = Engine().Recompute(sheet);
        Assert.NotEmpty(Slots(evaluation, "slots"));
        Assert.DoesNotContain(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage").Costs, c => c.Slot != null); // prepared in no slot yet

        sheet["archetypeSlots_2_s1_Spell"] = "force-barrage";
        evaluation = Engine().Recompute(sheet);
        var cost = Assert.Single(evaluation.Actions.Single(a => a.Entry.Id == "force-barrage").Costs);
        Assert.Equal("archetypeSlots", cost.Slot!.Key);
        Assert.Equal(2, cost.Level);
        // The class's own slots do not offer the archetype's spell.
        Assert.DoesNotContain(evaluation.PreparedSlots.Where(s => s.Rule.Key == "slots").SelectMany(s => s.Choices), e => e.Id == "force-barrage");
    }

    [Fact]
    public void ABardsArchetype_CastsFromAnySlotOfItsRepertoire()
    {
        var sheet = Character("fighter-class", 6, "bard-dedication", "basic-bard-spellcasting");
        sheet["archetypeSpells"] = new List<object> { "soothe" };
        var evaluation = Engine().Recompute(sheet);
        Assert.Equal(new[] { 1, 2 }, evaluation.Actions.Single(a => a.Entry.Id == "soothe").Costs.Select(c => c.Level));
        Assert.Empty(Slots(evaluation, "archetypeSlots"));
    }

    [Fact]
    public void TheList_IsClosedWithoutSlots_AndHoldsNoSpellAboveThem()
    {
        var engine = Engine();
        Assert.Equal(0, engine.Recompute(Character("fighter-class", 6, "wizard-dedication")).ListLimits["archetypeSpells"]);

        var sheet = Character("fighter-class", 4, "wizard-dedication", "basic-wizard-spellcasting");
        var evaluation = engine.Recompute(sheet);
        Assert.Null(evaluation.ListLimits["archetypeSpells"]);
        Assert.NotEmpty(evaluation.ListOptions["archetypeSpells"]);
        Assert.All(evaluation.ListOptions["archetypeSpells"], s => Assert.Equal("1", s.Properties["rank"].ToString()));

        sheet["archetypeSpells"] = new List<object> { "fireball" };
        Assert.Contains(engine.Recompute(sheet).Violations, v => v.FieldKey == "archetypeSpells" && v.Message.Contains("above your highest archetype spell slot"));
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
