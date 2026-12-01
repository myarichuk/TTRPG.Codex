using Bunit;
using Codex.Core;
using Codex.Core.Components;
using Codex.Core.Rules;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The same button on a table card: what it sends, who sees it, and when it is left out (not their turn in the order, a viewer who cannot act, the effect already held).</summary>
public class RaiseShieldTableCardTests : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private readonly FourDegreesShieldContent content;

    public RaiseShieldTableCardTests(FourDegreesShieldContent content)
    {
        this.content = content;
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private IRenderedComponent<TableCard> Card(List<IRuntimeCommand> sent, string[]? inventory = null, string? turn = "1:0", bool canAct = true, bool full = true, bool held = false)
    {
        var sheet = content.Character(2, 2, inventory ?? new[] { "wooden-shield|equipped:1" });
        var actor = new ActorDocument { Id = "aria", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        var evaluation = content.Evaluate(sheet);
        var effects = held ? new[] { new EffectSnapshot("Shield raised", string.Empty, 1, EffectExpiry.StartOfTurn) } : Array.Empty<EffectSnapshot>();
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Actor, actor)
            .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int>(), effects))
            .Add(x => x.Definition, content.System)
            .Add(x => x.Evaluation, evaluation)
            .Add(x => x.Engine, content.Engine())
            .Add(x => x.IsDm, false)
            .Add(x => x.Full, full)
            .Add(x => x.Expanded, true)
            .Add(x => x.CanAct, canAct)
            .Add(x => x.TurnKey, turn)
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; }));
    }

    [Fact]
    public void TheButton_SendsTheEffectAnchoredToTheCreatureItself_ForOneRoundUntilItsNextTurnStarts()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Card(sent);
        cut.Find(Id("raise-shield-button")).Click();

        var command = Assert.IsType<AddStatusEffectCommand>(Assert.Single(sent));
        Assert.Equal("aria", command.ActorId);
        Assert.Equal(command.ActorId, command.AnchorActorId);
        Assert.Equal("Shield raised", command.EffectId);
        Assert.Equal(1, command.Rounds);
        Assert.Equal(EffectExpiry.StartOfTurn, command.Expiry);
    }

    [Fact]
    public void ACreatureWithAShieldAndNothingElseToDo_StillGetsItsPanel()
    {
        var cut = Card(new List<IRuntimeCommand>(), new[] { "buckler|equipped:1" });
        Assert.NotEmpty(cut.FindAll(Id("actions-panel")));
        Assert.Single(cut.FindAll(Id("raise-shield-button")));
    }

    [Fact]
    public void AViewerWhoSeesEverythingButCannotAct_GetsNoButton()
    {
        var cut = Card(new List<IRuntimeCommand>(), canAct: false);
        Assert.Empty(cut.FindAll(Id("raise-shield")));
        Assert.Empty(cut.FindAll(Id("actions-panel")));
    }

    [Fact]
    public void ACreatureOutsideItsOwnTurnOrOutsideTheOrder_GetsNoButton()
    {
        var cut = Card(new List<IRuntimeCommand>(), turn: null);
        Assert.Empty(cut.FindAll(Id("raise-shield")));
        Assert.Empty(cut.FindAll(Id("actions-panel")));
    }

    [Fact]
    public void AnEffectTheCreatureAlreadyHolds_IsNotSentAgain()
    {
        var sent = new List<IRuntimeCommand>();
        // The card's evaluation has not caught up with the state (it is not raised there), so the button is still on screen: pressing it adds nothing.
        var cut = Card(sent, held: true);
        cut.Find(Id("raise-shield-button")).Click();
        Assert.Empty(sent);
    }
}

/// <summary>The table's Raise a Shield button (sheetRules.armorClass.raise) on the Actions panel: it needs a shield in hand, a callback that puts the effect on the creature, and a sheet that
/// is not read-only; once the shield is up it says so instead of offering a second effect.</summary>
public class RaiseShieldButtonTests(FourDegreesShieldContent content) : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private IRenderedComponent<ActionsPanel> Draw(string[] inventory, bool callback, bool readOnly = false, bool raised = false, List<EffectRequest>? asked = null,
        string? turn = "1:0", bool manualArmorClass = false)
    {
        var sheet = content.Character(2, 2, inventory, raised ? new[] { "Shield raised" } : Array.Empty<string>());
        if (manualArmorClass) sheet["acMode"] = "manual";
        var evaluation = content.Evaluate(sheet);
        return Render<ActionsPanel>(p =>
        {
            p.Add(x => x.Evaluation, evaluation)
                .Add(x => x.Value, _ => (int?)null)
                .Add(x => x.Definition, content.System)
                .Add(x => x.ReadOnly, readOnly)
                .Add(x => x.TurnKey, turn)
                .Add(x => x.Bare, true);
            if (callback) p.Add(x => x.OnApplyEffect, EventCallback.Factory.Create<EffectRequest>(this, r => asked?.Add(r)));
        });
    }

    [Fact]
    public void AShieldAndACallback_OfferTheButton_ThatAsksForTheEffectForOneRoundUntilTheirNextTurn()
    {
        var asked = new List<EffectRequest>();
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, asked: asked);

        var button = cut.Find(Id("raise-shield-button"));
        Assert.Equal("Raise a Shield", button.TextContent.Trim());
        Assert.Empty(cut.FindAll(Id("raise-shield-held")));
        button.Click();

        var request = Assert.Single(asked);
        Assert.Equal("Shield raised", request.Effect);
        Assert.Equal(1, request.Rounds);
        Assert.Equal(EffectExpiry.StartOfTurn, request.Expiry);
    }

    [Fact]
    public void ACreatureWithNoWeaponsOrSpells_StillGetsThePanel_ForTheButton()
    {
        var cut = Draw(new[] { "buckler|equipped:1" }, callback: true);
        Assert.NotEmpty(cut.FindAll(Id("actions-panel")));
        Assert.Empty(cut.FindAll(".action-list"));
        Assert.Single(cut.FindAll(Id("raise-shield-button")));
    }

    [Fact]
    public void WithoutAShieldInHand_NoButton()
    {
        Assert.Empty(Draw(Array.Empty<string>(), callback: true).FindAll(Id("raise-shield")));
        // Carried, not equipped: not in hand.
        Assert.Empty(Draw(new[] { "wooden-shield" }, callback: true).FindAll(Id("raise-shield")));
        // Body armor is no shield.
        Assert.Empty(Draw(new[] { "breastplate|equipped:1" }, callback: true).FindAll(Id("raise-shield")));
    }

    [Fact]
    public void WithoutACallback_ThatIsOnTheCharacterSheetWithNoTurns_NoButton()
    {
        Assert.Empty(Draw(new[] { "wooden-shield|equipped:1" }, callback: false).FindAll(Id("raise-shield")));
    }

    [Fact]
    public void OutsideTheirOwnTurnInTheOrder_NoButton_BecauseNothingWouldEverEndTheEffect()
    {
        // No turn key: the creature is not acting now, or is not in the running order at all (a player's card with no encounter).
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, turn: null);
        Assert.Empty(cut.FindAll(Id("raise-shield")));
    }

    [Fact]
    public void WhereArmorClassIsTypedInByHand_NoButton_BecauseRaisingWouldChangeNothing()
    {
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, manualArmorClass: true);
        Assert.Empty(cut.FindAll(Id("raise-shield")));
    }

    [Fact]
    public void PressedTwiceBeforeTheSheetCatchesUp_AsksOnce()
    {
        var asked = new List<EffectRequest>();
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, asked: asked);
        cut.Find(Id("raise-shield-button")).Click();
        cut.Find(Id("raise-shield-button")).Click();
        Assert.Single(asked);
    }

    [Fact]
    public void ReadOnly_NoButton()
    {
        var asked = new List<EffectRequest>();
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, readOnly: true, asked: asked);
        Assert.Empty(cut.FindAll(Id("raise-shield")));
        Assert.Empty(asked);
    }

    [Theory]
    [InlineData("en", "Wooden Shield, when raised: +2 (not counted now)")]
    [InlineData("ru", "Wooden Shield, когда поднят: +2 (сейчас не учитывается)")]
    [InlineData("he", "Wooden Shield, כשהוא מורם: +2 (לא נספר כרגע)")]
    public void ThePanelsBreakdown_SaysWhatARaisedShieldWouldGive_InTheReadersLanguage(string culture, string line)
    {
        Services.AddSingleton(Codex.Localization.Localizer.For(culture));
        Services.AddSingleton<IContentRegistry>(new Codex.Core.ContentRegistry());
        var sheet = content.Character(2, 2, new[] { "wooden-shield|equipped:1" });
        var evaluation = content.Evaluate(sheet);
        var cut = Render<ArmorClassPanel>(p => p
            .Add(x => x.Rules, content.System.SheetRules!.ArmorClass!)
            .Add(x => x.Summary, evaluation.ArmorClass)
            .Add(x => x.Sheet, sheet)
            .Add(x => x.Definition, content.System));

        Assert.Equal(line, cut.Find(Id("armor-class-shield-when-raised")).TextContent.Trim());
        // It is a note, not part of the working: the total is the one without the shield.
        Assert.Equal(evaluation.ArmorClass!.Total.ToString(), cut.Find(Id("armor-class")).TextContent.Trim());
    }

    [Fact]
    public void ARaisedShield_ShowsThatItIsRaised_AndOffersNoSecondEffect()
    {
        var asked = new List<EffectRequest>();
        var cut = Draw(new[] { "wooden-shield|equipped:1" }, callback: true, raised: true, asked: asked);

        Assert.Empty(cut.FindAll(Id("raise-shield-button")));
        Assert.Equal("Shield raised", cut.Find(Id("raise-shield-held")).TextContent.Trim());
        Assert.Empty(asked);
    }
}
