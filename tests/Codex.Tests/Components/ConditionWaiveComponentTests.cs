using Bunit;
using Codex.Core;
using Codex.Localization;
using Codex.Persistence;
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
/// The buttons and chips of a waived derived condition and of a condition's reason (docs/CONDITION_WAIVE_DESIGN.md): the GM sees "Waive" with an optional reason, and "Lift waiver" once it is
/// waived; a player sees the state and the reason and no button; the table's chips show the reason of a manual condition; the add panel sends the reason typed.
/// </summary>
public class ConditionWaiveComponentTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static SystemDefinition System() => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));

    public ConditionWaiveComponentTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
        Services.AddSingleton(Localizer.For("en"));
    }

    private static Dictionary<string, object> Carrying(string? waivedBecause = null, bool waived = false)
    {
        var sheet = new Dictionary<string, object> { [SheetModel.DerivedConditionsKey] = new List<object> { "Encumbered" } };
        if (waived) SheetConditions.SetWaived(sheet, "Encumbered", waivedBecause);
        return sheet;
    }

    private static ActorStateSnapshot Table(IReadOnlyList<EffectSnapshot>? effects = null, params string[] onSheet) =>
        new(new Dictionary<string, int>(), effects ?? Array.Empty<EffectSnapshot>(), SheetConditions: onSheet);

    // ---- The sheet page's list ----

    private IRenderedComponent<SheetConditionList> List(Dictionary<string, object> sheet, bool canWaive, List<(string, string?)>? waived = null, List<string>? lifted = null) =>
        Render<SheetConditionList>(p => p.Add(x => x.Definition, System()).Add(x => x.Lines, ConditionLines.Holding(System(), sheet)).Add(x => x.CanSet, canWaive)
            .Add(x => x.CanWaive, canWaive).Add(x => x.ActorName, "Ash")
            .Add(x => x.OnWaive, EventCallback.Factory.Create<(string Condition, string? Reason)>(this, w => waived?.Add(w)))
            .Add(x => x.OnLift, EventCallback.Factory.Create<string>(this, c => lifted?.Add(c))));

    [Fact]
    public void TheGm_SeesWaiveOnADerivedChip_OpensTheReasonField_AndConfirmSendsTheReason()
    {
        var sent = new List<(string, string?)>();
        var cut = List(Carrying(), canWaive: true, sent);

        Assert.Empty(cut.FindAll("[data-testid='condition-waive-lift']"));
        cut.Find("[data-testid='condition-waive']").Click();
        var field = cut.Find("[data-testid='condition-waive-reason']");
        Assert.Equal("80", field.GetAttribute("maxlength"));
        Assert.Contains("Encumbered", field.GetAttribute("aria-label"));
        Assert.Contains("Ash", field.GetAttribute("aria-label"));
        field.Input("Carried by the mule");
        cut.Find("[data-testid='condition-waive-confirm']").Click();

        cut.WaitForAssertion(() => Assert.Equal(("Encumbered", (string?)"Carried by the mule"), Assert.Single(sent)), Wait);
        Assert.Empty(cut.FindAll("[data-testid='condition-waive-reason']")); // the form closed
    }

    [Fact]
    public void OpeningTheForm_MovesFocusToTheReasonField_AndEscapeAnywhereInItClosesItAndReturnsFocus()
    {
        var sent = new List<(string, string?)>();
        var cut = List(Carrying(), canWaive: true, sent);

        cut.Find("[data-testid='condition-waive']").Click();
        cut.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke(), Wait);

        // Escape from a button of the form, not only the field.
        cut.Find("[data-testid='condition-waive-confirm']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-testid='condition-waive']")), Wait);
        Assert.Empty(cut.FindAll("[data-testid='condition-waive-reason']"));
        Assert.Empty(sent);
        Assert.True(JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus") >= 2); // the field, then the button again
    }

    [Fact]
    public void TheCancelButton_NamesTheConditionAndTheCreature_LikeTheOthers()
    {
        var cut = List(Carrying(), canWaive: true);

        cut.Find("[data-testid='condition-waive']").Click();

        var label = cut.Find("[data-testid='condition-waive-cancel']").GetAttribute("aria-label");
        Assert.Contains("Encumbered", label);
        Assert.Contains("Ash", label);
    }

    [Fact]
    public void AWaivedChip_OfAStatusOnTheSheetPage_ShowsTheStatusReason()
    {
        var sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Dazzled" } };

        var lines = ConditionLines.Holding(System(), sheet, new Dictionary<string, string> { ["Dazzled"] = "Fairy curse" });

        Assert.Equal("Fairy curse", Assert.Single(lines, l => l.Name == "Dazzled").Reason);
    }

    [Fact]
    public void AWaiveWithNoReasonTyped_SendsNull_AndCancelSendsNothing()
    {
        var sent = new List<(string, string?)>();
        var cut = List(Carrying(), canWaive: true, sent);

        cut.Find("[data-testid='condition-waive']").Click();
        cut.Find("[data-testid='condition-waive-cancel']").Click();
        Assert.Empty(sent);

        cut.Find("[data-testid='condition-waive']").Click();
        cut.Find("[data-testid='condition-waive-reason']").Input("   ");
        cut.Find("[data-testid='condition-waive-confirm']").Click();

        cut.WaitForAssertion(() => Assert.Equal(("Encumbered", (string?)null), Assert.Single(sent)), Wait);
    }

    [Fact]
    public void AWaivedChip_ShowsItWaivedWithTheReason_AndTheGmGetsLiftWaive()
    {
        var lifted = new List<string>();
        var cut = List(Carrying("Carried by the mule", waived: true), canWaive: true, lifted: lifted);

        var chip = cut.Find("[data-condition='Encumbered']");
        Assert.Equal("true", chip.GetAttribute("data-waived"));
        Assert.Contains("waived", chip.TextContent);
        Assert.Contains("Carried by the mule", chip.TextContent);
        Assert.NotEmpty(chip.QuerySelectorAll(".cond-waived"));
        Assert.Empty(cut.FindAll("[data-condition='Clumsy']")); // a waived condition implies nothing
        Assert.Empty(cut.FindAll("[data-testid='condition-waive']"));

        cut.Find("[data-testid='condition-waive-lift']").Click();

        cut.WaitForAssertion(() => Assert.Equal("Encumbered", Assert.Single(lifted)), Wait);
    }

    [Fact]
    public void APlayer_SeesTheWaivedStateAndReason_AndNoButton()
    {
        var cut = List(Carrying("Carried by the mule", waived: true), canWaive: false);

        var chip = cut.Find("[data-condition='Encumbered']");
        Assert.Equal("true", chip.GetAttribute("data-waived"));
        Assert.Contains("Carried by the mule", chip.TextContent);
        Assert.Empty(cut.FindAll("button"));
    }

    [Fact]
    public void ANotWaivedDerivedChip_ForAPlayer_HasNoWaiveButton()
    {
        var cut = List(Carrying(), canWaive: false);

        Assert.Empty(cut.FindAll("button"));
        Assert.Null(cut.Find("[data-condition='Encumbered']").GetAttribute("data-waived"));
    }

    [Fact]
    public void AHandListedCondition_ShowsItsReason_OnTheChip_WithATitle()
    {
        var sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Prone" } };
        SheetConditions.SetReason(sheet, "Prone", "Tripped on the root");

        var cut = List(sheet, canWaive: false);

        var reason = cut.Find("[data-testid='condition-reason']");
        Assert.Contains("Tripped on the root", reason.TextContent);
        Assert.False(string.IsNullOrWhiteSpace(reason.GetAttribute("title")));
    }

    // ---- The table's initiative row ----

    private IRenderedComponent<InitiativeRow> Row(Dictionary<string, object> sheet, ActorStateSnapshot state, bool isDm, List<(string, string?)>? waived = null, List<string>? lifted = null) =>
        Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash")
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet })
            .Add(x => x.State, state)
            .Add(x => x.Definition, System())
            .Add(x => x.IsDm, isDm)
            .Add(x => x.OnWaiveCondition, EventCallback.Factory.Create<(string Condition, string? Reason)>(this, w => waived?.Add(w)))
            .Add(x => x.OnLiftWaive, EventCallback.Factory.Create<string>(this, c => lifted?.Add(c))));

    [Fact]
    public void AtTheTable_TheGm_WaivesAndLifts_FromTheChip()
    {
        var waived = new List<(string, string?)>();
        var cut = Row(Carrying(), Table(), isDm: true, waived);

        cut.Find("[data-effect-id='Encumbered'] [data-testid='condition-waive']").Click();
        cut.Find("[data-testid='condition-waive-reason']").Input("mule");
        cut.Find("[data-testid='condition-waive-confirm']").Click();
        cut.WaitForAssertion(() => Assert.Equal(("Encumbered", (string?)"mule"), Assert.Single(waived)), Wait);

        var lifted = new List<string>();
        var again = Row(Carrying("mule", waived: true), Table(), isDm: true, lifted: lifted);
        var chip = again.Find("[data-effect-id='Encumbered']");
        Assert.Equal("true", chip.GetAttribute("data-waived"));
        Assert.Contains("mule", chip.TextContent);
        Assert.Empty(again.FindAll("[data-effect-id='Clumsy']"));
        again.Find("[data-testid='condition-waive-lift']").Click();
        again.WaitForAssertion(() => Assert.Equal("Encumbered", Assert.Single(lifted)), Wait);
    }

    [Fact]
    public void AtTheTable_APlayer_SeesTheWaivedChipAndReason_ButNoWaiveOrLiftButton()
    {
        var cut = Row(Carrying("mule", waived: true), Table(), isDm: false);

        var chip = cut.Find("[data-effect-id='Encumbered']");
        Assert.Equal("true", chip.GetAttribute("data-waived"));
        Assert.Contains("mule", chip.TextContent);
        Assert.Empty(cut.FindAll("[data-testid='condition-waive']"));
        Assert.Empty(cut.FindAll("[data-testid='condition-waive-lift']"));
    }

    [Fact]
    public void AtTheTable_AStatusChip_ShowsItsReason_InTheTextAndTheTitle()
    {
        var effects = new[] { new EffectSnapshot("Dazzled", "", 0, EffectExpiry.EndOfTurn, null, "Fairy curse") };

        var cut = Row(new Dictionary<string, object>(), Table(effects), isDm: false);

        var chip = cut.Find("[data-effect-id='Dazzled']");
        Assert.Contains("Fairy curse", chip.TextContent);
        Assert.Contains("Fairy curse", chip.OuterHtml.Split("title=\"").Skip(1).Select(s => s.Split('"')[0]).FirstOrDefault(t => t.Contains("Fairy curse")) ?? "");
    }

    [Fact]
    public void AtTheTable_ASheetListedConditions_ReasonIsShown_FromTheSheetsMap()
    {
        var sheet = new Dictionary<string, object>();
        SheetConditions.SetReason(sheet, "Prone", "Tripped on the root");

        var cut = Row(sheet, Table(null, "Prone"), isDm: false);

        Assert.Contains("Tripped on the root", cut.Find("[data-effect-id='Prone']").TextContent);
    }

    // ---- The player's table card ----

    [Fact]
    public void OnTheTableCard_AWaivedConditionAndAReason_AreShown_WithNoButton()
    {
        var effects = new[] { new EffectSnapshot("Dazzled", "", 0, EffectExpiry.EndOfTurn, null, "Fairy curse") };

        var cut = Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = Carrying("mule", waived: true) })
            .Add(x => x.State, Table(effects))
            .Add(x => x.Definition, System())
            .Add(x => x.Full, true));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[data-waived='true']")), Wait);
        var chip = cut.Find("[data-waived='true']");
        Assert.Contains("mule", chip.TextContent);
        Assert.Empty(chip.QuerySelectorAll("button"));
        Assert.Contains("Fairy curse", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid='table-card-condition'][data-implied='true']:not([data-derived])")); // no Clumsy
    }

    // ---- The add panel's reason field ----

    [Fact]
    public async Task TheAddPanel_AddingAValuedConditionAlreadyHeld_SendsTheReasonAsAChangeOfNothing()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, new Dictionary<string, int> { ["condition_frightened"] = 2 });

        cut.Find("[data-testid='condition-input']").Input("Frightened");
        cut.Find("[data-testid='condition-reason-input']").Input("Fairy curse");
        await cut.Find("[data-testid='condition-add-btn']").ClickAsync(new());

        var adjust = Assert.IsType<AdjustConditionCommand>(Assert.Single(sent));
        Assert.Equal(("Frightened", 0, "Fairy curse"), (adjust.Condition, adjust.Delta, adjust.Reason));
    }

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, Dictionary<string, int> pools)
    {
        var actor = new ActorDocument { Id = "a1", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 10L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = new(pools, Array.Empty<EffectSnapshot>()) });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Ash")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, System()).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));
    }

    [Fact]
    public async Task TheAddPanel_SendsTheReasonTyped_CleanedToOneLine_AndClearsTheField()
    {
        var sent = new List<IRuntimeCommand>();
        var actor = new ActorDocument { Id = "a1", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 10L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()) });
        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Ash")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, System()).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));

        var reason = cut.Find("[data-testid='condition-reason-input']");
        Assert.Equal("80", reason.GetAttribute("maxlength"));
        Assert.False(string.IsNullOrWhiteSpace(cut.Find("label[for='cond-reason-a1']").TextContent));
        cut.Find("[data-testid='condition-input']").Input("Prone");
        reason.Input("  Fairy   curse ");
        await cut.Find("[data-testid='condition-add-btn']").ClickAsync(new());

        var add = Assert.IsType<AddStatusEffectCommand>(Assert.Single(sent));
        Assert.Equal("Prone", add.EffectId);
        Assert.Equal("Fairy curse", add.Reason);
        cut.WaitForAssertion(() => Assert.Equal("", cut.Find("[data-testid='condition-reason-input']").GetAttribute("value") ?? ""), Wait);
    }
}
