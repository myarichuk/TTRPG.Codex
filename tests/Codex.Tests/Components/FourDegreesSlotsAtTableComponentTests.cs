using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>Spell slots at the table, on a Four Degrees caster: the slot tracker shows the slots left of each rank (and none for cantrips), a cast spends a slot of the chosen rank
/// and says which in its log line, a cast with none left is refused, and a prepared caster has no higher slot to choose.</summary>
public class FourDegreesSlotsAtTableComponentTests : ComponentTestBase, IAsyncLifetime
{
    private readonly ContentRegistry registry = new();
    private SystemDefinition system = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        system = loader.GetDefinition("four-degrees")!;
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private sealed class Resolver(ContentRegistry registry) : IEntryResolver
    {
        private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type, Packs);
    }

    // A level 3 caster: the table of spells per day is 3/2 (three 1st-rank slots, two 2nd-rank slots). The bard is spontaneous, the wizard prepared.
    private (SheetEvaluation Evaluation, Dictionary<string, object> Sheet) Caster(string culture, string cls, string? subclass, Action<Dictionary<string, object>>? prepare = null)
    {
        var engine = new SheetRuleEngine(system.Localize(culture), new Resolver(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "dwarf-ancestry";
        sheet["background"] = "acolyte";
        sheet["class"] = cls;
        if (subclass != null) sheet["subclass"] = subclass;
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 2L;
        sheet["spells"] = new List<object> { "charm" };
        sheet["cantrips"] = new List<object> { "guidance" };
        prepare?.Invoke(sheet);
        var evaluation = engine.Recompute(sheet);
        // The slots start full, as a sheet that has been through the daily preparations.
        foreach (var key in sheet.Keys.Where(k => k.StartsWith("slots_", StringComparison.Ordinal) && k.EndsWith("_Max", StringComparison.Ordinal)).ToList())
        {
            sheet[key[..^4]] = sheet[key];
        }

        return (evaluation, sheet);
    }

    private static int? Read(Dictionary<string, object> sheet, string key) => sheet.TryGetValue(key, out var v) ? Convert.ToInt32(v) : null;

    private IRenderedComponent<ActionsPanel> Draw(string culture, SheetEvaluation evaluation, Dictionary<string, object> sheet, List<(string Key, int Delta, string Label)> spent)
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, key => Read(sheet, key))
            .Add(x => x.Spend, change => { spent.Add(change); return Task.FromResult(true); }));
    }

    [Theory]
    [InlineData("en", "Rank 1")]
    [InlineData("ru", "Ранг 1")]
    [InlineData("he", "דרגה 1")]
    public void TheSlotTracker_ShowsTheSlotsLeftOfEachRank_InTheSystemsWord_AndNothingForCantrips(string culture, string rank)
    {
        var (evaluation, sheet) = Caster(culture, "bard-class", "maestro");
        sheet["slots_1"] = 1L;
        Services.AddSingleton(Localizer.For(culture));

        var cut = Render<SlotTracker>(p => p.Add(x => x.Definition, system.Localize(culture)).Add(x => x.Pools, evaluation.SlotPools.Select(s => s.Rule))
            .Add(x => x.Keys, sheet.Keys.ToList()).Add(x => x.Value, key => Read(sheet, key)));

        Assert.Equal(new[] { "slots_1", "slots_2" }, cut.FindAll("[data-testid^='slot-row-']").Select(r => r.GetAttribute("data-testid")!["slot-row-".Length..]));
        Assert.Equal(rank, cut.Find(Id("slot-row-slots_1")).QuerySelector(".slot-level")!.TextContent.Trim());
        Assert.Contains("1", cut.Find(Id("slot-count-slots_1")).TextContent);
        Assert.Contains("3", cut.Find(Id("slot-count-slots_1")).TextContent);
        Assert.Empty(cut.FindAll(Id("slot-row-slots_0")));
    }

    [Theory]
    [InlineData("en", "Use a spell slot, rank 1", "Regain a spell slot, rank 1")]
    [InlineData("ru", "Потратить: ячейка заклинаний, ранг 1", "Вернуть: ячейка заклинаний, ранг 1")]
    [InlineData("he", "שימוש: תא לחשים, דרגה 1", "החזרה: תא לחשים, דרגה 1")]
    public void TheSpokenUseAndRegainLabels_SayTheSameWordAsTheScreen(string culture, string use, string regain)
    {
        var (evaluation, sheet) = Caster(culture, "bard-class", "maestro");
        sheet["slots_1"] = 1L;
        Services.AddSingleton(Localizer.For(culture));

        var cut = Render<SlotTracker>(p => p.Add(x => x.Definition, system.Localize(culture)).Add(x => x.Pools, evaluation.SlotPools.Select(s => s.Rule))
            .Add(x => x.Keys, sheet.Keys.ToList()).Add(x => x.Value, key => Read(sheet, key)));

        Assert.Equal(use, cut.Find(Id("slot-use-slots_1")).GetAttribute("aria-label"));
        Assert.Equal(regain, cut.Find(Id("slot-regain-slots_1")).GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData("en", "Charm: spell slot, rank 1", "Charm: spell slot, rank 2")]
    [InlineData("ru", ": ячейка заклинаний, ранг 1", ": ячейка заклинаний, ранг 2")]
    [InlineData("he", ": תא לחשים, דרגה 1", ": תא לחשים, דרגה 2")]
    public void ACastFromTheChosenRank_SpendsOneSlotOfThatRank_AndTheLogLineSaysWhich(string culture, string first, string second)
    {
        var (evaluation, sheet) = Caster(culture, "bard-class", "maestro");
        var spent = new List<(string Key, int Delta, string Label)>();
        var cut = Draw(culture, evaluation, sheet, spent);

        // A spontaneous caster may cast a 1st-rank spell from a 2nd-rank slot; the lowest slot with one left is the default.
        Assert.Equal(2, cut.Find(Id("action-slot-spell-charm")).QuerySelectorAll("option").Length);
        cut.Find(Id("action-use-spell-charm")).Click();
        cut.WaitForAssertion(() => Assert.Single(spent), TimeSpan.FromSeconds(10));
        Assert.Equal("slots_1", spent[0].Key);
        Assert.Equal(-1, spent[0].Delta);
        Assert.EndsWith(first, spent[0].Label);

        cut.Find(Id("action-slot-spell-charm")).Change(cut.Find(Id("action-slot-spell-charm")).QuerySelectorAll("option")[1].GetAttribute("value"));
        cut.Find(Id("action-use-spell-charm")).Click();
        cut.WaitForAssertion(() => Assert.Equal(2, spent.Count), TimeSpan.FromSeconds(10));
        Assert.Equal("slots_2", spent[1].Key);
        Assert.EndsWith(second, spent[1].Label);
    }

    [Theory]
    [InlineData("en", "2 actions", "3 actions")]
    [InlineData("ru", "2 действия", "3 действия")]
    [InlineData("he", "2 פעולות", "3 פעולות")]
    public void ASpellWithAChoiceOfActions_SpendsTheSlot_ThenRollsTheDiceOfTheButtonPressed(string culture, string two, string three)
    {
        // heal: 1d8, or 1d8+8 with two actions; from a 2nd-rank slot 2d8 and 2d8+16.
        var (evaluation, sheet) = Caster(culture, "bard-class", "maestro", s => s["spells"] = new List<object> { "heal", "force-barrage" });
        var spent = new List<(string Key, int Delta, string Label)>();
        var rolls = new List<string?>();
        Services.AddSingleton(Localizer.For(culture));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system.Localize(culture)).Add(x => x.Value, key => Read(sheet, key))
            .Add(x => x.Spend, change => { spent.Add(change); return Task.FromResult(true); }).Add(x => x.OnRoll, (ActionRoll roll) => rolls.Add(roll.Expression)));

        cut.Find(Id("action-slot-spell-heal")).Change("slots_2");
        cut.Find(Id("action-use-spell-heal")).Click();
        cut.WaitForAssertion(() => Assert.Equal("slots_2", Assert.Single(spent).Key), TimeSpan.FromSeconds(10));
        Assert.Empty(rolls);

        // That was the last slot of the rank, so the picker falls back to the first; the dice are still those of the slot spent.
        sheet["slots_2"] = 0L;
        cut.Render();
        cut.FindAll("[data-testid^='action-'] button").Single(b => b.TextContent.Trim() == two && b.GetAttribute("data-testid")!.Contains("heal", StringComparison.Ordinal)).Click();
        cut.WaitForAssertion(() => Assert.Equal("2d8+16", Assert.Single(rolls)), TimeSpan.FromSeconds(10));
        Assert.Contains(cut.FindAll("button"), b => b.TextContent.Trim() == three);
    }

    [Fact]
    public void TheDiceOfAHealingSpellForTheUndead_AreDamage_AgainstTheirSave()
    {
        var (evaluation, sheet) = Caster("en", "bard-class", "maestro", s => s["spells"] = new List<object> { "heal" });
        var rolls = new List<ActionRoll>();
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<ActionsPanel>(p => p.Add(x => x.Evaluation, evaluation).Add(x => x.Definition, system).Add(x => x.Value, key => Read(sheet, key))
            .Add(x => x.Spend, _ => Task.FromResult(true)).Add(x => x.OnRoll, (ActionRoll roll) => rolls.Add(roll)));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Healing").Click();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Undead target").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, rolls.Count), TimeSpan.FromSeconds(10));
        Assert.Null(rolls[0].HarmOf(system, false));
        Assert.DoesNotContain("save", rolls[0].Label);
        Assert.Equal("1d8[vitality]", rolls[1].Expression);
        Assert.Equal(("con", "half"), rolls[1].HarmOf(system, false) is { } harm ? (harm.Save, harm.OnSave) : default);
    }

    [Fact]
    public void ACastWithNoSlotLeft_IsRefused_AndASlotOfAnotherRankStillPays()
    {
        var (evaluation, sheet) = Caster("en", "bard-class", "maestro");
        sheet["slots_1"] = 0L;
        sheet["slots_2"] = 0L;
        var spent = new List<(string Key, int Delta, string Label)>();
        var cut = Draw("en", evaluation, sheet, spent);

        Assert.True(cut.Find(Id("action-use-spell-charm")).HasAttribute("disabled"));
        Assert.NotEmpty(cut.FindAll(Id("action-cannot-pay-spell-charm")));
        Assert.Empty(spent);

        // The 1st-rank slots are out but a 2nd-rank one is left: a spontaneous caster still casts the 1st-rank spell, from the 2nd-rank slot.
        sheet["slots_2"] = 1L;
        cut.Render();
        Assert.False(cut.Find(Id("action-use-spell-charm")).HasAttribute("disabled"));
        cut.Find(Id("action-slot-spell-charm")).Change("slots_2");
        cut.Find(Id("action-use-spell-charm")).Click();
        cut.WaitForAssertion(() => Assert.Equal("slots_2", Assert.Single(spent).Key), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void APreparedCaster_HasOnlyTheSlotsTheSpellIsPreparedIn_AndACantripAsksForNoSlot()
    {
        // Charm is prepared in two of the three 1st-rank slots.
        var (evaluation, sheet) = Caster("en", "wizard-class", null, s => { s["slots_1_s1_Spell"] = "charm"; s["slots_1_s2_Spell"] = "charm"; });
        var spent = new List<(string Key, int Delta, string Label)>();
        var cut = Draw("en", evaluation, sheet, spent);

        Assert.Empty(cut.FindAll(Id("action-slot-spell-charm")));
        Assert.Equal("Rank 1 (2 left)", cut.Find(Id("action-left-spell-charm")).TextContent.Trim());
        Assert.Empty(cut.FindAll(Id("action-use-spell-guidance")));
        Assert.Empty(cut.FindAll(Id("action-left-spell-guidance")));
        Assert.Empty(cut.FindAll("[data-testid*='action-slot-spell-guidance']"));
    }

    [Theory]
    [InlineData("en", "Charm: spell slot, rank 2")]
    [InlineData("ru", ": ячейка заклинаний, ранг 2")]
    [InlineData("he", ": תא לחשים, דרגה 2")]
    public void ACastOfAPreparedSpell_SpendsThatSlotOnly_AndOffersTheUnspentOnes(string culture, string label)
    {
        // Charm is prepared in the first 1st-rank slot and heightened in the first 2nd-rank slot; the first has been cast from already.
        var (evaluation, sheet) = Caster(culture, "wizard-class", null, s => { s["slots_1_s1_Spell"] = "charm"; s["slots_2_s1_Spell"] = "charm"; });
        sheet["slots_1_s1"] = 0L;
        var spent = new List<(string Key, int Delta, string Label)>();
        var cut = Draw(culture, evaluation, sheet, spent);

        // Only the unspent slot is offered, so there is nothing to pick between.
        Assert.Empty(cut.FindAll(Id("action-slot-spell-charm")));
        cut.Find(Id("action-use-spell-charm")).Click();
        cut.WaitForAssertion(() => Assert.Single(spent), TimeSpan.FromSeconds(10));
        Assert.Equal("slots_2_s1", spent[0].Key);
        Assert.Equal(-1, spent[0].Delta);
        Assert.EndsWith(label, spent[0].Label);
    }

    [Fact]
    public void ASpellPreparedNowhere_OrWithEverySlotSpent_CannotBeCast_AndSaysWhy()
    {
        var (evaluation, sheet) = Caster("en", "wizard-class", null, s => s["slots_1_s1_Spell"] = "charm");
        var spent = new List<(string Key, int Delta, string Label)>();
        var cut = Draw("en", evaluation, sheet, spent);
        Assert.False(cut.Find(Id("action-use-spell-charm")).HasAttribute("disabled"));

        sheet["slots_1_s1"] = 0L;
        cut.Render();

        Assert.True(cut.Find(Id("action-use-spell-charm")).HasAttribute("disabled"));
        Assert.Equal("Not prepared, or its slots are spent: prepare the spell in a slot on the sheet", cut.Find(Id("action-no-slot-spell-charm")).TextContent.Trim());
        Assert.Empty(spent);
    }

    [Theory]
    [InlineData("en", "Spent", "Ready")]
    [InlineData("ru", "Потрачена", "Готова")]
    [InlineData("he", "נוצל", "פנוי")]
    public void TheSlotTracker_ListsEachPreparedSlotWithItsSpell_AndWhetherItIsSpent_AndTakesAChoice(string culture, string spentWord, string readyWord)
    {
        var (evaluation, sheet) = Caster(culture, "wizard-class", null, s => { s["slots_1_s1_Spell"] = "charm"; s["slots_1_s2_Spell"] = "charm"; });
        sheet["slots_1_s2"] = 0L;
        Services.AddSingleton(Localizer.For(culture));
        var chosen = new List<(string Key, string? SpellId)>();
        var adjusted = new List<(string Key, int Delta, string Label)>();

        var cut = Render<SlotTracker>(p => p.Add(x => x.Definition, system.Localize(culture)).Add(x => x.Pools, evaluation.SlotPools.Select(s => s.Rule))
            .Add(x => x.Keys, sheet.Keys.ToList()).Add(x => x.Value, key => Read(sheet, key)).Add(x => x.Prepared, evaluation.PreparedSlots)
            .Add(x => x.OnPrepare, c => chosen.Add(c)).Add(x => x.OnAdjust, c => adjusted.Add(c)));

        // Five slots in all; the level's count is the unspent ones (2 of 3, 2 of 2) and it has no Use or Regain of its own.
        Assert.Equal(5, cut.FindAll("[data-testid^='slot-prepared-slots_'][data-testid*='_s']").Count(e => e.TagName == "LI"));
        Assert.Contains("2", cut.Find(Id("slot-count-slots_1")).TextContent);
        Assert.Empty(cut.FindAll(Id("slot-use-slots_1")));
        Assert.Equal(readyWord, cut.Find(Id("slot-state-slots_1_s1")).TextContent.Trim());
        Assert.Equal(spentWord, cut.Find(Id("slot-state-slots_1_s2")).TextContent.Trim());
        Assert.Equal("charm", cut.Find(Id("slot-spell-slots_1_s1")).QuerySelector("option[selected]")?.GetAttribute("value"));
        // A 1st-rank slot offers the 1st-rank spells only (and an empty choice).
        Assert.Equal(2, cut.Find(Id("slot-spell-slots_1_s3")).QuerySelectorAll("option").Length);

        cut.Find(Id("slot-spell-slots_1_s3")).Change("charm");
        cut.WaitForAssertion(() => Assert.Equal(("slots_1_s3_Spell", "charm"), Assert.Single(chosen)), TimeSpan.FromSeconds(10));
        cut.Find(Id("slot-toggle-slots_1_s2")).Click();
        cut.WaitForAssertion(() => Assert.Equal(("slots_1_s2", 1), (adjusted[0].Key, adjusted[0].Delta)), TimeSpan.FromSeconds(10));
    }
}
