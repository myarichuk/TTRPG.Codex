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

/// <summary>A condition set on the sheet page before the table ran (Bless on the sheet's own list) shows on the creature's row beside the table's
/// statuses, once, says where it came from, and the GM's × takes it off with the table's remove command, by the rules' name.</summary>
public class InitiativeRowConditionTests : ComponentTestBase
{
    private static readonly SystemDefinition System = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    public InitiativeRowConditionTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private IRenderedComponent<InitiativeRow> Draw(ActorStateSnapshot state, bool dm = true, List<string>? removed = null, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        return Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash")
            .Add(x => x.State, state)
            .Add(x => x.Definition, System.Localize(culture))
            .Add(x => x.IsDm, dm)
            .Add(x => x.OnRemoveCondition, EventCallback.Factory.Create<(string Condition, EffectDamage? Damage)>(this, gone => removed?.Add(gone.Condition))));
    }

    private static ActorStateSnapshot State(string[] onSheet, params string[] statuses) =>
        new(new Dictionary<string, int>(), statuses.Select(s => new EffectSnapshot(s, "ash", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn)).ToArray(),
            SheetConditions: onSheet);

    /// <summary>A complex hazard in the order has no hit points to lose: its row said "Down" and "0/0 HP" from the first round.</summary>
    [Theory]
    [InlineData(true, "Hazard")]
    [InlineData(false, "Down")]
    public void AHazardInTheOrder_IsCalledAHazard_NotDown(bool hazard, string says)
    {
        Services.AddSingleton(Localizer.For("en"));
        var cut = Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash")
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Kind = ActorKind.Monster, Hazard = hazard ? new HazardActorLink { RegionId = "r1", LocationId = "passage" } : null })
            .Add(x => x.Down, true)
            .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int> { ["HP"] = 0 }, Array.Empty<EffectSnapshot>()))
            .Add(x => x.Definition, System)
            .Add(x => x.IsDm, true));

        Assert.Equal(hazard, cut.FindAll("[data-testid='hazard-badge']").Count == 1);
        Assert.Contains(says, cut.Markup);
        if (hazard) Assert.DoesNotContain("Down", cut.Find("[data-testid='participant-row']").TextContent);
    }

    [Fact]
    public void ASheetSetCondition_ShowsOnTheRow_SayingWhereItCameFrom()
    {
        var cut = Draw(State(new[] { "Bless" }));
        var chip = cut.Find("[data-on-sheet='true']");
        Assert.Contains("Bless", chip.TextContent);
        Assert.Equal("Set on the character sheet. Until removed.", chip.GetAttribute("title"));
        Assert.Equal("condition-badge", chip.GetAttribute("data-testid"));
    }

    [Fact]
    public void ConditionThatDealsDamage_OffersHelp_WithTheCreaturesOwnChecks()
    {
        var helped = new List<bool>();
        var state = new ActorStateSnapshot(new Dictionary<string, int>(), new[]
        {
            new EffectSnapshot("Persistent Damage", "ash", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, Damage: new EffectDamage("1d6", "fire"), Checks: new EndChecks(10, 5)),
            new EffectSnapshot("Bless", "ash", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn)
        });
        var cut = Draw(state);
        cut.Render(p => p.Add(x => x.OnHelpToEnd, EventCallback.Factory.Create<(EffectSnapshot Effect, bool Fitting)>(this, h => helped.Add(h.Fitting))));

        Assert.Equal("Help: DC 10 (Ash, Persistent Damage 1d6 fire)", cut.Find("[data-testid='help-to-end']").TextContent.Trim());
        cut.Find("[data-testid='help-to-end-well']").Click();

        Assert.Equal(new[] { true }, helped);
        Assert.Single(cut.FindAll("[data-testid='help-to-end']"));
    }

    [Fact]
    public void AFlatCheck_IsForWhoeverTargetsIt_OrForTheHolderOnly()
    {
        var degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));
        var rolled = new List<RollDiceCommand>();
        var state = new ActorStateSnapshot(new Dictionary<string, int> { [SheetConditions.DefaultKey("Stupefied")] = 2 },
            new[] { "Hidden", "Grabbed" }.Select(c => new EffectSnapshot(c, "ash", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn)).ToArray(), SheetConditions: new[] { "Concealed" });
        var cut = Draw(state, dm: false);
        cut.Render(p => p.Add(x => x.Definition, degrees).Add(x => x.CurrentUserId, "pat").Add(x => x.OnRoll, EventCallback.Factory.Create<RollDiceCommand>(this, rolled.Add)));
        string[] Buttons() => cut.FindAll("[data-testid='flat-check']").Select(b => b.TextContent.Trim()).ToArray();

        // Another creature's: only the checks of those who target it.
        Assert.Equal(new[] { "Flat check: DC 11 (Ash, Hidden)", "Flat check: DC 5 (Ash, Concealed)" }, Buttons());
        cut.FindAll("[data-testid='flat-check']")[0].Click();

        // Its own player's and the GM's: the holder's too, stupefied 2 adding its value.
        cut.Render(p => p.Add(x => x.CanRollDeathSave, true));
        Assert.Equal(new[] { "Flat check: DC 7 (Ash, Stupefied)", "Flat check: DC 11 (Ash, Hidden)", "Flat check: DC 5 (Ash, Grabbed)", "Flat check: DC 5 (Ash, Concealed)" }, Buttons());
        cut.FindAll("[data-testid='flat-check']")[0].Click();

        Assert.Equal(new[] { ((string?)null, (int?)11, "1d20"), ("ash", (int?)7, "1d20") }, rolled.Select(r => (r.ActorId, r.Dc, r.Expression)));
        Assert.All(rolled, r => Assert.Equal("pat", r.RollerUserId));
    }

    [Fact]
    public void TheGmsCross_RemovesItByTheRulesName()
    {
        var removed = new List<string>();
        var cut = Draw(State(new[] { "Bless" }), removed: removed, culture: "ru");
        var button = cut.Find("[data-on-sheet='true'] button");
        Assert.Contains("Благословение", button.GetAttribute("aria-label"));
        button.Click();
        Assert.Equal(new[] { "Bless" }, removed);
    }

    [Fact]
    public void APlayer_SeesItWithoutTheCross()
    {
        var cut = Draw(State(new[] { "Bless" }), dm: false);
        Assert.Empty(cut.FindAll("[data-on-sheet='true'] button"));
        Assert.Single(cut.FindAll("[data-on-sheet='true']"));
    }

    [Fact]
    public void ACondition_BothOnTheSheetAndAStatus_ShowsOnce()
    {
        var cut = Draw(State(new[] { "Bless" }, "Bless"));
        Assert.Single(cut.FindAll(Id("condition-badge")));
        Assert.Empty(cut.FindAll("[data-on-sheet='true']"));
    }

    [Fact]
    public void ExhaustionAndTheRowsStateMarkers_OnTheSheetsList_AreNotChips()
    {
        var cut = Draw(State(new[] { "Exhaustion", System.Vitals!.Down!.DeadCondition }));
        Assert.Empty(cut.FindAll("[data-on-sheet='true']"));
    }

    [Theory]
    [InlineData("he", "ברכה", "מדף הדמות. עד להסרה.")]
    [InlineData("ru", "Благословение", "Задано в листе персонажа. Действует, пока не снято.")]
    public void TheChip_IsInTheReadersLanguage(string culture, string name, string title)
    {
        var chip = Draw(State(new[] { "Bless" }), culture: culture).Find("[data-on-sheet='true']");
        Assert.Contains(name, chip.TextContent);
        Assert.Equal(title, chip.GetAttribute("title"));
    }
}
