using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;

namespace Codex.Tests.Components;

/// <summary>Adding a condition that deals damage at the end of each turn (<c>conditionEffects.&lt;name&gt;.damage</c>): the panel asks how much and of what type instead of how long
/// it lasts, and refuses dice it cannot read.</summary>
public class OngoingDamageInputTests : ComponentTestBase
{
    private static readonly SystemDefinition FourDegrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, string culture = "en")
    {
        var participant = new ParticipantSnapshot("brin", 10, 0, TurnState.Normal, false);
        var snapshot = new RuntimeSnapshot(new EncounterSnapshot("e", 1, 0, new[] { participant }), Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["brin"] = new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()) });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "brin").Add(x => x.Name, "Brin")
            .Add(x => x.Participant, participant).Add(x => x.IsDm, true)
            .Add(x => x.Definition, FourDegrees.Localize(culture)).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["brin"] = new() { Id = "brin", Name = "Brin" } })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));
    }

    [Theory]
    [InlineData("en", "Persistent Damage")]
    [InlineData("ru", "Постоянный урон")]
    [InlineData("he", "נזק מתמשך")]
    public void ItAsksForDiceAndType_NotHowLong_AndSendsThem(string culture, string typed)
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, culture);
        Assert.Empty(cut.FindAll(Id("condition-dice-input")));

        cut.Find(Id("condition-input")).Input(typed);
        Assert.Empty(cut.FindAll(Id("condition-lasts-select")));
        cut.Find(Id("condition-dice-input")).Input("1d6");
        cut.Find(Id("condition-dice-type-select")).Change("fire");
        cut.Find(Id("condition-add-btn")).Click();

        var add = Assert.IsType<AddStatusEffectCommand>(Assert.Single(sent));
        Assert.Equal(("Persistent Damage", 0, new EffectDamage("1d6", "fire")), (add.EffectId, add.Rounds, add.Damage));
    }

    [Fact]
    public void DiceItCannotRead_AreRefusedBesideTheField_AndNothingIsSent()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        cut.Find(Id("condition-input")).Input("Persistent Damage");
        cut.Find(Id("condition-dice-input")).Input("lots");
        cut.Find(Id("condition-add-btn")).Click();

        Assert.Empty(sent);
        Assert.NotNull(cut.Find(Id("condition-dice-error")));
        Assert.Equal("true", cut.Find(Id("condition-dice-input")).GetAttribute("aria-invalid"));
        Assert.Equal("Persistent Damage", cut.Find(Id("condition-input")).GetAttribute("value"));
    }
}
