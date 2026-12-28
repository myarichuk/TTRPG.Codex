using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;

namespace Codex.Tests.Components;

/// <summary>The hit location of the damage input (<c>damageLocations</c>): where it is offered, how its places read, and what the damage button sends.</summary>
public class DamageLocationInputTests : ComponentTestBase
{
    private static SystemDefinition System()
    {
        var system = new SystemDefinition
        {
            Id = "places",
            DamageLocations = { new DamageLocationDefinition { Key = "torso", Label = "Torso" }, new DamageLocationDefinition { Key = "head", Label = "Head" }, new DamageLocationDefinition { Key = "tail" } }
        };
        system.Translations["ru"] = new SystemTranslation { DamageLocations = { ["head"] = "Голова" } };
        return system;
    }

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, SystemDefinition system)
    {
        var actor = new ActorDocument { Id = "brin", Name = "Brin", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 10L } };
        var participant = new ParticipantSnapshot("brin", 10, 0, TurnState.Normal, false);
        var snapshot = new RuntimeSnapshot(new EncounterSnapshot("e", 1, 0, new[] { participant }), Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["brin"] = new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()) });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "brin").Add(x => x.Name, "Brin")
            .Add(x => x.Participant, participant).Add(x => x.IsDm, true)
            .Add(x => x.Definition, system).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["brin"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));
    }

    [Fact]
    public void ItIsOffered_OnlyWhereTheSystemDeclaresLocations_AndIsLabelled()
    {
        Assert.Empty(Panel(new List<IRuntimeCommand>(), new SystemDefinition()).FindAll(Id("damage-location-select")));

        var cut = Panel(new List<IRuntimeCommand>(), System());
        var select = cut.Find(Id("damage-location-select"));
        Assert.Equal("Hit location", cut.Find($"label[for='{select.Id}']").TextContent);
        Assert.Equal(new[] { "Torso", "Head", "tail" }, select.QuerySelectorAll("option").Select(o => o.TextContent));
    }

    [Fact]
    public void ThePlaces_ReadInTheReadersLanguage()
    {
        var cut = Panel(new List<IRuntimeCommand>(), System().Localize("ru"));
        Assert.Equal(new[] { "Torso", "Голова", "tail" }, cut.FindAll(Id("damage-location-select") + " option").Select(o => o.TextContent));
    }

    [Fact]
    public void TheBlow_CarriesTheChosenPlace_AndTheNextOneIsBackAtTheFirst()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, System());
        cut.Find(Id("damage-input")).Input("4");
        cut.Find(Id("damage-location-select")).Change("head");
        cut.Find(Id("damage-btn")).Click();

        // The amount is spent with the blow: "+5" for the next one starts from nothing, and a second press sends nothing.
        Assert.Equal("0", cut.Find(Id("damage-input")).GetAttribute("value"));
        cut.Find(Id("damage-btn")).Click();
        Assert.Single(sent);

        cut.Find(Id("damage-input")).Input("4");
        cut.Find(Id("damage-btn")).Click();

        Assert.Equal(new[] { "head", "torso" }, sent.Cast<ApplyDamageCommand>().Select(c => c.Location));
        Assert.Equal("torso", cut.Find(Id("damage-location-select")).GetAttribute("value"));
    }
}
