using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>
/// CC3b of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.3, 3.5, 3.7): what the table card, the initiative row and the stepper RENDER for a creature that holds a campaign's own
/// condition. The definition is the shipped system merged with a homebrew entry (<see cref="CampaignConditions.Merge"/>), as <c>CampaignConditionsService</c> builds it;
/// the card is given what <c>CombatConsole</c> gives it (the live sheet, worked out, as <c>WorkedSheet</c>).
/// </summary>
public class CampaignConditionCardTests : ComponentTestBase
{
    private const string Chill = "Otherworldly chill";
    private const string Curse = "Fairy curse";

    public CampaignConditionCardTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private static Dictionary<string, object> Map(params (string Key, object Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static Dictionary<string, object> Modifier(string target, object amount, string? type = null) =>
        type == null ? Map(("target", target), ("amount", amount)) : Map(("target", target), ("amount", amount), ("type", type));

    private static ContentEntry Entry(string id, string name, IEnumerable<Dictionary<string, object>> modifiers, params (string Key, object Value)[] more) => new()
    {
        Id = id, Name = name, Type = "condition", PackId = "homebrew:camp-1", SystemId = "x", Description = $"{name}, as the table reads it.",
        Properties = Map(more.Prepend(("modifiers", modifiers.Cast<object>().ToList())).ToArray())
    };

    private static SystemDefinition Merged(string systemId, params ContentEntry[] entries)
    {
        var canonical = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", systemId, "system.yaml"));
        var (merged, leftOut) = CampaignConditions.Merge(canonical, entries);
        Assert.Empty(leftOut.Select(p => $"{p.Name}: {p.Key} {p.Path}"));
        Assert.NotSame(canonical, merged);
        return merged;
    }

    private static SystemDefinition SrdWithChill() =>
        Merged("srd5e", Entry("chill", Chill, new[] { Modifier("armorClass", -2L), Modifier("speed", -10L) }));

    private static SystemDefinition SrdWithCurse() =>
        Merged("srd5e", Entry("fairy-curse", Curse, new[] { Modifier("armorClass", "-value") }, ("value", Map(("max", 3L), ("decrease", Map(("on", "Long Rest"), ("by", 1L)))))));

    private static ActorStateSnapshot State(IReadOnlyDictionary<string, int>? pools = null, IEnumerable<string>? statuses = null, IReadOnlyList<string>? onSheet = null) =>
        new(pools ?? new Dictionary<string, int>(), (statuses ?? Array.Empty<string>()).Select(s => new EffectSnapshot(s, "ash", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn)).ToArray(),
            SheetConditions: onSheet);

    private static Dictionary<string, object> Character(params string[] held)
    {
        var sheet = new Dictionary<string, object> { ["armorClass"] = 15L, ["speed"] = 30L };
        if (held.Length > 0) sheet[SheetModel.ConditionsKey] = held.Cast<object>().ToList();
        return sheet;
    }

    /// <summary>The card as the console draws it: the creature's live sheet, worked out, is what the card reads its numbers from.</summary>
    private IRenderedComponent<TableCard> Card(SystemDefinition system, Dictionary<string, object> sheet, ActorStateSnapshot state, bool full = true, bool dm = true,
        string kind = "srd5e")
    {
        var engine = new SheetRuleEngine(system, NullEntryResolver.Instance);
        var live = state.LiveView(system, sheet);
        var evaluation = engine.EvaluateLive(live, null);
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = kind })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = sheet })
            .Add(x => x.State, state)
            .Add(x => x.Definition, system)
            .Add(x => x.Evaluation, evaluation)
            .Add(x => x.WorkedSheet, live)
            .Add(x => x.Engine, engine)
            .Add(x => x.Full, full)
            .Add(x => x.IsDm, dm));
    }

    private static string Stat(IRenderedComponent<TableCard> cut, string label)
    {
        var row = cut.FindAll("[data-testid='table-card-stats'] div").Single(d => d.QuerySelector("dt")!.TextContent.Contains(label));
        return row.QuerySelector("dd")!.TextContent.Trim();
    }

    private static string[] Chips(IRenderedComponent<TableCard> cut) => cut.FindAll(Id("table-card-condition")).Select(c => c.TextContent.Trim().Split('\n').Last().Trim()).ToArray();

    // ---- The table card ----

    [Fact]
    public void ACreatureHoldingTheConditionAsAStatus_ShowsLoweredNumbers_AndItsChip()
    {
        var system = SrdWithChill();

        var plain = Card(system, Character(), State());
        var held = Card(system, Character(), State(statuses: new[] { Chill }));

        Assert.StartsWith("15", Stat(plain, "AC"));
        Assert.StartsWith("30", Stat(plain, "Speed"));
        Assert.StartsWith("13", Stat(held, "AC"));
        Assert.StartsWith("20", Stat(held, "Speed"));
        Assert.Contains(Chill, Chips(held));
        Assert.Empty(plain.FindAll(Id("table-card-condition")));
    }

    [Fact]
    public void ACreatureWithTheConditionAsANameOnItsSheet_ShowsTheSameNumbers_AndItsChip()
    {
        var system = SrdWithChill();

        // Set on the sheet page before any table ran: the name is in the sheet's own conditions, and the table has no status for it.
        var cut = Card(system, Character(Chill), State(onSheet: new[] { Chill }));

        Assert.StartsWith("13", Stat(cut, "AC"));
        Assert.StartsWith("20", Stat(cut, "Speed"));
        var chip = Assert.Single(cut.FindAll(Id("table-card-condition")));
        Assert.Contains(Chill, chip.TextContent);
        Assert.Equal("true", chip.GetAttribute("data-on-sheet"));
    }

    [Fact]
    public void ThePlayersView_ShowsTheSameNumbers_AndTheSameChip_AsTheGms()
    {
        var system = SrdWithChill();
        var state = State(statuses: new[] { Chill });

        var gm = Card(system, Character(), state, full: true, dm: true);
        var player = Card(system, Character(), state, full: true, dm: false);

        Assert.Equal(Stat(gm, "AC"), Stat(player, "AC"));
        Assert.Equal(Stat(gm, "Speed"), Stat(player, "Speed"));
        Assert.Equal(Chips(gm), Chips(player));
        Assert.Contains(Chill, Chips(player));
    }

    [Fact]
    public void AnotherPlayersCard_ShowsTheChip_ButNoNumbers()
    {
        var cut = Card(SrdWithChill(), Character(), State(statuses: new[] { Chill }), full: false, dm: false);

        Assert.Contains(Chill, Chips(cut));
        Assert.Empty(cut.FindAll(Id("table-card-stats")));
    }

    [Fact]
    public void AValuedCampaignCondition_ShowsItsLevelOnTheChip_AndLowersByIt()
    {
        var system = SrdWithCurse();

        var cut = Card(system, Character(), State(new Dictionary<string, int> { [CampaignConditions.KeyOf("fairy-curse")] = 2 }));

        var chip = Assert.Single(cut.FindAll("[data-level]"));
        Assert.Equal("2", chip.GetAttribute("data-level"));
        Assert.Equal(Curse, chip.GetAttribute("data-condition"));
        Assert.Contains($"{Curse} 2", chip.TextContent);
        Assert.StartsWith("13", Stat(cut, "AC"));
    }

    [Fact]
    public void AValuedCampaignCondition_HasAStepperForTheGm_NamedByItsCondition()
    {
        var system = SrdWithCurse();
        var steps = new List<(string, int)>();
        var key = CampaignConditions.KeyOf("fairy-curse");

        var cut = Render<ConditionSteppers>(p => p.Add(x => x.Definition, system).Add(x => x.Name, "Ash").Add(x => x.Values, new Dictionary<string, int> { [key] = 2 })
            .Add(x => x.Sheet, Character())
            .Add(x => x.OnAdjust, EventCallback.Factory.Create<(string Condition, int Delta)>(this, step => steps.Add(step))));

        Assert.Equal("2", cut.Find(Id("condition-value-fairy_curse")).TextContent);
        Assert.Equal("Raise Fairy curse for Ash", cut.Find(Id("condition-up-fairy_curse")).GetAttribute("aria-label"));
        cut.Find(Id("condition-up-fairy_curse")).Click();
        cut.Find(Id("condition-down-fairy_curse")).Click();
        Assert.Equal(new[] { (Curse, 1), (Curse, -1) }, steps);
    }

    [Fact]
    public void TheCommandPanel_OffersTheStepper_ForAHeldValuedCampaignCondition()
    {
        var system = SrdWithCurse();
        var sent = new List<IRuntimeCommand>();
        var actor = new ActorDocument { Id = "a1", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = Character() };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = State(new Dictionary<string, int> { [CampaignConditions.KeyOf("fairy-curse")] = 1 }) });

        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Ash")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, system).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; }));

        Assert.Equal("1", cut.Find(Id("condition-value-fairy_curse")).TextContent);
        cut.Find(Id("condition-up-fairy_curse")).Click();
        cut.WaitForAssertion(() => Assert.Single(sent), TimeSpan.FromSeconds(10));
        var adjust = Assert.IsType<AdjustConditionCommand>(sent[0]);
        Assert.Equal(("a1", Curse, 1), (adjust.ActorId, adjust.Condition, adjust.Delta));
    }

    [Fact]
    public void WithoutTheMerge_TheSameHoldingChangesNothing_ThatIsWhatTheRenderGuards()
    {
        var bare = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

        var cut = Card(bare, Character(), State(statuses: new[] { Chill }));

        Assert.StartsWith("15", Stat(cut, "AC"));
    }

    // ---- The initiative row ----

    private IRenderedComponent<InitiativeRow> Row(SystemDefinition system, ActorStateSnapshot state, bool dm)
    {
        var actor = new ActorDocument { Id = "ash", Name = "Ash", Sheet = Character() };
        return Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash").Add(x => x.Actor, actor)
            .Add(x => x.State, state).Add(x => x.Definition, system).Add(x => x.IsDm, dm));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheInitiativeRow_ShowsTheCampaignConditionsChip_ToTheGmAndToAPlayer(bool dm)
    {
        var system = SrdWithChill();

        var cut = Row(system, State(statuses: new[] { Chill }), dm);

        var chip = Assert.Single(cut.FindAll("[data-effect-id]"), c => c.GetAttribute("data-effect-id") == Chill);
        Assert.Contains(Chill, chip.TextContent);
    }

    [Fact]
    public void TheInitiativeRow_ShowsAValuedCampaignConditionsLevel()
    {
        var cut = Row(SrdWithCurse(), State(new Dictionary<string, int> { [CampaignConditions.KeyOf("fairy-curse")] = 3 }), dm: true);

        var badge = cut.Find(Id("valued-badge"));
        Assert.Equal("3", badge.GetAttribute("data-level"));
        Assert.Contains($"{Curse} 3", badge.TextContent);
    }

    // ---- A hybrid system ----

    [Fact]
    public void OnFourDegrees_ASpeedModifier_ReachesTheSheetKindsValue_AndAnArmorClassOneTheCard()
    {
        var system = Merged("four-degrees", Entry("chill", Chill, new[] { Modifier("save.con", -1L, "status"), Modifier("speed", -10L), Modifier("armorClass", -1L, "status") }));
        var engine = new SheetRuleEngine(system, NullEntryResolver.Instance);

        double Speed(Dictionary<string, object> live) => Convert.ToDouble(engine.EvaluateLive(live, null).Model!.Values["speed"], System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, object> Hero() => Map(("kind", "character"), ("level", 3L), ("armorClass", 15L));

        var state = State(statuses: new[] { Chill });
        var plain = Speed(State().LiveView(system, Hero()));
        var held = Speed(state.LiveView(system, Hero()));
        Assert.Equal(plain - 10, held);

        // The card of a hybrid system reads armor class from the rules side, and shows the chip.
        var cut = Card(system, Hero(), state, kind: "four-degrees");
        Assert.Contains(Chill, Chips(cut));
        Assert.StartsWith("14", Stat(cut, "Armor Class"));
    }

    [Fact]
    public void OnFourDegrees_TheChipAndTheStepper_AreThereForAValuedCampaignCondition()
    {
        var system = Merged("four-degrees", Entry("fairy-curse", Curse, new[] { Modifier("check", "-value", "status") }, ("value", Map(("max", 3L), ("decrease", Map(("on", "dailyPrep"), ("by", 1L)))))));
        var key = CampaignConditions.KeyOf("fairy-curse");

        var cut = Card(system, new Dictionary<string, object> { ["kind"] = "character", ["level"] = 3L }, State(new Dictionary<string, int> { [key] = 2 }), kind: "four-degrees");
        var steppers = Render<ConditionSteppers>(p => p.Add(x => x.Definition, system).Add(x => x.Name, "Ash").Add(x => x.Values, new Dictionary<string, int> { [key] = 2 }));

        Assert.Equal("2", Assert.Single(cut.FindAll("[data-level]")).GetAttribute("data-level"));
        Assert.Equal("2", steppers.Find(Id("condition-value-fairy_curse")).TextContent);
    }
}
