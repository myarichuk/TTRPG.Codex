using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The choice to avoid death by spending hero points, on the creature's table card (hero-points): who sees the button, what it sends, and when it is left out.</summary>
public class TableCardAvoidDeathTests : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private readonly FourDegreesShieldContent content;

    public TableCardAvoidDeathTests(FourDegreesShieldContent content)
    {
        this.content = content;
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private IRenderedComponent<TableCard> Card(List<IRuntimeCommand> sent, bool offered = true, bool canAct = true, bool full = true, bool isDm = false, string culture = "en")
    {
        var actor = new ActorDocument { Id = "aria", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = content.Character(2, 2, Array.Empty<string>()) };
        var state = new ActorStateSnapshot(new Dictionary<string, int> { ["HP"] = 0 }, Array.Empty<EffectSnapshot>(), "Damage", OfferedMoments: offered ? new[] { "avoidDeath" } : null);
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Actor, actor)
            .Add(x => x.State, state)
            .Add(x => x.Definition, content.System.Localize(culture))
            .Add(x => x.IsDm, isDm)
            .Add(x => x.Full, full)
            .Add(x => x.CanAct, canAct)
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; }));
    }

    [Fact]
    public void TheOwner_SeesTheButton_AndItSendsTheOfferForTheCreature()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Card(sent);

        var button = cut.Find(Id("table-offer-avoidDeath"));
        Assert.Contains("Avoid death: spend all hero points", button.TextContent);
        button.Click();

        var command = Assert.IsType<TakeOfferCommand>(Assert.Single(sent));
        Assert.Equal(("aria", "avoidDeath"), (command.ActorId, command.Moment));
    }

    [Fact]
    public void AScriptThatWentWrong_IsMarkedAsAProblem_AndWhatAScriptSaidIsNot()
    {
        var cut = Card(new List<IRuntimeCommand>());
        cut.Render(p => p.Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int> { ["HP"] = 5 }, Array.Empty<EffectSnapshot>())
        {
            ScriptLines = new[] { EventMessage.Of("Script.Said", "Aria", "Ward", "holds"), EventMessage.Of("Script.Failed", "Aria", "Echo", "line 2: oops") }
        }));

        var problem = Assert.Single(cut.FindAll(Id("script-problem")));
        Assert.Contains("line 2: oops", problem.TextContent);
        Assert.NotNull(problem.QuerySelector("svg"));
        Assert.Contains("holds", cut.Find(Id("table-card-scripts")).TextContent);
    }

    [Fact]
    public void TheGameMaster_SeesItToo()
    {
        var cut = Card(new List<IRuntimeCommand>(), isDm: true);
        Assert.Single(cut.FindAll(Id("table-offer-avoidDeath")));
    }

    [Fact]
    public void AnotherPlayer_WhoCannotActForTheCreature_SeesNoButton_AndNeitherDoesAnyoneWhenNothingIsOffered()
    {
        Assert.Empty(Card(new List<IRuntimeCommand>(), canAct: false, full: false).FindAll(Id("table-offer-avoidDeath")));
        Assert.Empty(Card(new List<IRuntimeCommand>(), offered: false).FindAll(Id("table-card-offers")));
        Assert.Empty(Card(new List<IRuntimeCommand>(), offered: false, isDm: true).FindAll(Id("table-offer-avoidDeath")));
    }

    [Theory]
    [InlineData("ru", "Избежать смерти: потратить все очки героизма")]
    [InlineData("he", "הימנעות ממוות: הוצאת כל נקודות הגבורה")]
    public void TheLabel_IsTheSystemsOwnWord_InTheReadersLanguage(string culture, string label)
    {
        var cut = Card(new List<IRuntimeCommand>(), culture: culture);
        Assert.Equal(label, cut.Find(Id("table-offer-avoidDeath")).TextContent.Trim());
    }
}

/// <summary>The Nonlethal tick of the damage input (getting-knocked-out; the weapon trait nonlethal): where it is offered, when it starts ticked, and what the damage button sends.</summary>
public class TableCommandPanelNonlethalTests : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private readonly FourDegreesShieldContent content;

    public TableCommandPanelNonlethalTests(FourDegreesShieldContent content)
    {
        this.content = content;
    }

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, IReadOnlyList<RollLogEntry>? rolls = null, SystemDefinition? system = null, DateTime? turnBegan = null)
    {
        var actor = new ActorDocument { Id = "brin", Name = "Brin", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 10L } };
        var encounter = new EncounterSnapshot("e", 1, 0, new[] { new ParticipantSnapshot("aria", 20, 0, TurnState.Normal, false, turnBegan), new ParticipantSnapshot("brin", 10, 0, TurnState.Normal, false) });
        var snapshot = new RuntimeSnapshot(encounter, rolls ?? Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["brin"] = new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()) });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "brin").Add(x => x.Name, "Brin")
            .Add(x => x.Participant, new ParticipantSnapshot("brin", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, system ?? content.System).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["brin"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));
    }

    private static RollLogEntry Roll(string id, bool nonlethal, string actor = "aria") => new() { Id = id, ActorId = actor, Expression = "1d20+5", Nonlethal = nonlethal };

    [Fact]
    public void TheTick_IsOffered_OnlyWhereTheSystemDeclaresNonlethalDamage()
    {
        Assert.Single(Panel(new List<IRuntimeCommand>()).FindAll(Id("nonlethal-input")));
        Assert.Empty(Panel(new List<IRuntimeCommand>(), system: new SystemDefinition { Vitals = new VitalsRules() }).FindAll(Id("nonlethal-input")));
        Assert.Empty(Panel(new List<IRuntimeCommand>(), system: new SystemDefinition()).FindAll(Id("nonlethal-input")));
    }

    [Fact]
    public void ItStartsUnticked_ButTicksAfterTheActingCreaturesLatestRollWasANonlethalStrike_AndTheGameMasterMayUntickIt()
    {
        Assert.False(Panel(new List<IRuntimeCommand>()).Find(Id("nonlethal-input")).HasAttribute("checked"));

        var cut = Panel(new List<IRuntimeCommand>(), new[] { Roll("r1", nonlethal: true) });
        Assert.True(cut.Find(Id("nonlethal-input")).HasAttribute("checked"));
        cut.Find(Id("nonlethal-input")).Change(false);
        Assert.False(cut.Find(Id("nonlethal-input")).HasAttribute("checked"));
    }

    [Fact]
    public void ARollOfAnotherCreature_OrALaterOrdinaryStrike_LeavesItUnticked()
    {
        // The creature acting is Aria (first in the order); a roll of Brin's own, or Aria's later ordinary Strike, is not a nonlethal Strike.
        Assert.False(Panel(new List<IRuntimeCommand>(), new[] { Roll("r1", nonlethal: true, actor: "brin") }).Find(Id("nonlethal-input")).HasAttribute("checked"));
        Assert.False(Panel(new List<IRuntimeCommand>(), new[] { Roll("r1", nonlethal: true), Roll("r2", nonlethal: false) }).Find(Id("nonlethal-input")).HasAttribute("checked"));
    }

    [Fact]
    public void ANonlethalRollOfAnEarlierTurn_TicksNothing_AndNeitherDoesOneThatAnotherRollHasFollowed()
    {
        var old = Roll("r1", nonlethal: true);
        old.Timestamp = DateTime.UtcNow.AddHours(-1);
        Assert.False(Panel(new List<IRuntimeCommand>(), new[] { old }, turnBegan: DateTime.UtcNow.AddMinutes(-5)).Find(Id("nonlethal-input")).HasAttribute("checked"));

        var fresh = Roll("r2", nonlethal: true);
        Assert.True(Panel(new List<IRuntimeCommand>(), new[] { fresh }, turnBegan: DateTime.UtcNow.AddMinutes(-5)).Find(Id("nonlethal-input")).HasAttribute("checked"));

        // Another creature's roll came after it: the very last roll of the log is not the acting creature's.
        Assert.False(Panel(new List<IRuntimeCommand>(), new[] { Roll("r3", nonlethal: true), Roll("r4", nonlethal: false, actor: "brin") }).Find(Id("nonlethal-input")).HasAttribute("checked"));
    }

    [Fact]
    public void TheDamageButton_SendsTheTickWithTheBlow_AndTheTickIsSpentWithIt()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, new[] { Roll("r1", nonlethal: true) });
        cut.Find(Id("damage-input")).Input("4");
        cut.Find(Id("damage-btn")).Click();

        var blow = Assert.IsType<ApplyDamageCommand>(Assert.Single(sent));
        Assert.True(blow.Nonlethal);
        Assert.False(cut.Find(Id("nonlethal-input")).HasAttribute("checked"));

        cut.Find(Id("damage-input")).Input("4");
        cut.Find(Id("damage-btn")).Click();
        Assert.False(Assert.IsType<ApplyDamageCommand>(sent[1]).Nonlethal);
    }
}

/// <summary>A Strike with a weapon that has the system's nonlethal trait (fists) is noted in the roll log, so the damage input that follows starts ticked.</summary>
public class TableCardNonlethalStrikeTests : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private readonly FourDegreesShieldContent content;

    public TableCardNonlethalStrikeTests(FourDegreesShieldContent content)
    {
        this.content = content;
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private IRenderedComponent<TableCard> Card(string weapon, List<IRuntimeCommand> sent)
    {
        var sheet = content.Character(2, 2, new[] { weapon + "|equipped:1" });
        var actor = new ActorDocument { Id = "aria", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "four-degrees" })
            .Add(x => x.Actor, actor)
            .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()))
            .Add(x => x.Definition, content.System)
            .Add(x => x.Evaluation, content.Evaluate(sheet))
            .Add(x => x.Engine, content.Engine())
            .Add(x => x.IsDm, false)
            .Add(x => x.Full, true)
            .Add(x => x.Expanded, true)
            .Add(x => x.CanAct, true)
            .Add(x => x.TurnKey, "1:0")
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; }));
    }

    [Theory]
    [InlineData("fist", true)]
    [InlineData("dagger", false)]
    public void TheAttackAndTheDamage_AreNotedAsNonlethal_OnlyForAWeaponWithTheTrait(string weapon, bool nonlethal)
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Card(weapon, sent);

        cut.Find(Id($"action-use-weapon-{weapon}")).Click();
        cut.Find(Id($"action-damage-weapon-{weapon}")).Click();

        var rolls = sent.OfType<RollDiceCommand>().ToList();
        Assert.Equal(2, rolls.Count);
        Assert.All(rolls, r => Assert.Equal(nonlethal, r.Nonlethal));
    }

    [Fact]
    public void TheTrait_IsReadFromTheWeaponsTraitsList_AnyCase_AndNotWhenTheSystemNamesNone()
    {
        var rules = new NonlethalRules { Trait = "Nonlethal" };
        Assert.True(rules.Marks(new Dictionary<string, object> { ["traits"] = new List<object> { "agile", "nonlethal" } }));
        Assert.True(rules.Marks(new Dictionary<string, object> { ["traits"] = "agile, NONLETHAL" }));
        Assert.False(rules.Marks(new Dictionary<string, object> { ["traits"] = new List<object> { "agile" } }));
        Assert.False(rules.Marks(new Dictionary<string, object>()));
        Assert.False(new NonlethalRules().Marks(new Dictionary<string, object> { ["traits"] = new List<object> { "nonlethal" } }));
    }
}
