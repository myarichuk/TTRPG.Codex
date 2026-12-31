using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The table for a game with a sheet of its own (Forged in the Dark had a card with a name and nothing else), and the dice to press.</summary>
public class TableLookTests : ComponentTestBase, IClassFixture<FitdContent>
{
    private readonly FitdContent content;

    public TableLookTests(FitdContent content)
    {
        this.content = content;
        Services.AddSingleton<IContentRegistry>(content.Registry);
        Services.AddSingleton(new CampaignLibrary(content.Registry, null!, null!));
    }

    private IRenderedComponent<TableCard> Card(List<IRuntimeCommand> sent, bool full = true, bool canAct = true) => Render<TableCard>(p => p
        .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "fitd-srd" })
        .Add(x => x.Actor, new ActorDocument { Id = "vesh", Name = "Vesh", Kind = ActorKind.PlayerCharacter, Sheet = FitdContent.Scoundrel() })
        .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int> { ["stress"] = 2 }, Array.Empty<EffectSnapshot>()))
        .Add(x => x.Definition, content.System)
        .Add(x => x.Resolver, content.Resolver)
        .Add(x => x.Linked, new FitdContent.Linked(FitdContent.Actor("crew-1", "The Lamplighters", FitdContent.Crew())))
        .Add(x => x.Full, full)
        .Add(x => x.Expanded, true)
        .Add(x => x.CanAct, canAct)
        .Add(x => x.CurrentUserId, "player")
        .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; }));

    [Fact]
    public void AScoundrelsCard_HasStressHarmAndTheRolls_AndLeavesTheRestToTheSheet()
    {
        var cut = Card(new List<IRuntimeCommand>());
        foreach (var shown in new[] { "track-stress", "track-trauma", "track-harm", "track-armor", "roll-action", "roll-resistance" }) Assert.Single(cut.FindAll(Id(shown)));
        foreach (var kept in new[] { "track-coin", "track-stash", "track-xp_prowess" }) Assert.Empty(cut.FindAll(Id(kept)));
        Assert.Contains("2", cut.Find(Id("track-stress-count")).TextContent);
    }

    [Fact]
    public void MarkingStressAndRolling_GoToTheTable()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Card(sent);
        cut.Find(Id("track-stress-box-4")).Click();
        var change = Assert.IsType<ChangeTrackCommand>(Assert.Single(sent));
        Assert.Equal("stress", change.Intent.Fields["track"]);
        Assert.Equal(4, change.Intent.Fields["to"]);

        cut.Find(Id("roll-action-action")).Change("prowl");
        cut.Find(Id("roll-action-go")).Click();
        var roll = Assert.IsType<MakeRollCommand>(sent[1]);
        Assert.Equal("action", roll.Request.Definition);
        Assert.Equal("prowl", roll.Request.Inputs["action"]);
    }

    [Fact]
    public void SomeoneElsesScoundrel_ShowsNoSheet() => Assert.Empty(Card(new List<IRuntimeCommand>(), full: false, canAct: false).FindAll(Id("table-card-sheet")));

    [Fact]
    public void ADieToPress_RollsItAtOnce_AndTheBoxStartsWithTheSystemsDie()
    {
        var rolled = new List<(string, bool)>();
        var cut = Render<TableDicePanel>(p => p
            .Add(x => x.RollerName, _ => "Vesh").Add(x => x.ActorHref, _ => null)
            .Add(x => x.Start, "1d6")
            .Add(x => x.OnRoll, roll => rolled.Add(roll)));
        Assert.Equal("1d6", cut.Find(Id("dice-input")).GetAttribute("value"));
        cut.Find(Id("quick-d8")).Click();
        Assert.Equal(("1d8", false), Assert.Single(rolled));
    }
}
