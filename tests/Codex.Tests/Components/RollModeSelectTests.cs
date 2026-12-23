using Bunit;
using Codex.Rules;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The select that says how the next check rolls, with what the conditions that hold do to it listed beside it (docs/ROLL_ADVANTAGE_DESIGN.md).</summary>
public class RollModeSelectTests : ComponentTestBase
{
    private IRenderedComponent<RollModeSelect> Render(params RollEdgeSource[] edges) =>
        Render<RollModeSelect>(p => p.Add(s => s.Id, "roll-mode").Add(s => s.Edges, edges));

    [Fact]
    public void WithNothingOnTheSheet_ItIsThePlainChoice()
    {
        var select = Render();
        Assert.Equal(["Normal", "Advantage", "Disadvantage"], select.FindAll("option").Select(o => o.TextContent));
        Assert.Empty(select.FindAll(".roll-edges"));
        Assert.False(select.Find("select").HasAttribute("aria-describedby"));
    }

    [Fact]
    public void WhatHolds_IsListedByRoll_DescribesTheSelect_AndOffersOneDie()
    {
        var select = Render(new("Poisoned", RollEdge.Disadvantage, "attack"), new("Prone", RollEdge.Disadvantage, "attack"), new("Invisible", RollEdge.Advantage, "attack"));
        Assert.Equal(["Advantage on attack rolls: Invisible", "Disadvantage on attack rolls: Poisoned, Prone"], select.FindAll(".roll-edges li").Select(l => l.TextContent));
        Assert.Equal(select.Find(".roll-edges").Id, select.Find("select").GetAttribute("aria-describedby"));
        Assert.Equal(["As the sheet says", "Advantage", "Disadvantage", "One die, whatever the sheet says"], select.FindAll("option").Select(o => o.TextContent));
    }

    [Fact]
    public void AChoice_IsHandedToTheOwner()
    {
        var chosen = RollMode.Normal;
        var select = Render<RollModeSelect>(p => p.Add(s => s.Id, "roll-mode").Add(s => s.ValueChanged, mode => chosen = mode));
        select.Find("select").Change("Disadvantage");
        Assert.Equal(RollMode.Disadvantage, chosen);
    }
}
