using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The GM's form for a move no rule covers, and what the player asked to roll sees of it.</summary>
public class ImprovisePanelTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static readonly ActorDocument[] Actors =
    {
        new() { Id = "grog", Name = "Grog", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player" },
        new() { Id = "snik", Name = "Snik", Kind = ActorKind.Monster },
        new() { Id = "snak", Name = "Snak", Kind = ActorKind.Monster }
    };

    private (Improvisation Plan, bool Ask)? _sent;

    private IRenderedComponent<ImprovisePanel> Form(string acting) => Render<ImprovisePanel>(p => p
        .Add(x => x.Actors, Actors).Add(x => x.Definition, Srd).Add(x => x.ActingId, acting).Add(x => x.CurrentUserId, "gm").Add(x => x.OnReady, ready => { _sent = ready; }));

    [Fact]
    public void AGoblinFastball_IsAName_TwoTapsAndSomeDice()
    {
        var cut = Form("grog");
        cut.Find(Id("improvise-name")).Input("Goblin fastball");
        foreach (var target in new[] { 0, 1 }) cut.FindAll(Id("improvise-target"))[target].Click();
        cut.Find(Id("improvise-works-dice")).Input("1d6");
        cut.Find(Id("improvise-ask")).Click();

        var (plan, ask) = _sent!.Value;
        Assert.True(ask);
        Assert.Equal(("Goblin fastball", "grog", new CheckChoice(CheckKind.Skill, "athletics"), 15), (plan.Name, plan.ActorId, plan.Check, plan.Dc));
        Assert.Equal(new[] { "snak", "snik" }, plan.TargetIds.Order());
        Assert.Equal(new ImprovisedHarm(new EffectDamage("1d6")), plan.OnSuccess);
        Assert.Null(plan.OnFailure);
    }

    [Fact]
    public void OnlyAPlayersCharacter_IsAsked_AndNobodyIsTheirOwnTarget()
    {
        var cut = Form("snik");

        Assert.Empty(cut.FindAll(Id("improvise-ask")));
        Assert.Equal(new[] { "Grog", "Snak" }, cut.FindAll(Id("improvise-target")).Select(t => t.TextContent));
    }

    [Fact]
    public void ACondition_AsksHowItEnds_AndCarriesTheWayOut()
    {
        var cut = Form("snik");
        Assert.Empty(cut.FindAll(Id("improvise-works-escape")));
        cut.Find(Id("improvise-works-condition")).Input("restrained");
        cut.Find(Id("improvise-works-escape")).Change("Save:str");
        cut.Find(Id("improvise-works-escape-dc")).Input("14");
        cut.Find(Id("improvise-roll")).Click();

        Assert.Equal(new ImprovisedHarm(null, "Restrained", 0, new EffectEscape("Save", "str", 14)), _sent!.Value.Plan.OnSuccess);
        Assert.False(_sent.Value.Ask);
        Assert.Equal("Improvised move", _sent.Value.Plan.Name);
    }

    [Fact]
    public void WhatCannotBeRead_IsSaidAtItsField_AndNothingIsSent()
    {
        var cut = Form("grog");
        cut.Find(Id("improvise-dc")).Input("");
        cut.Find(Id("improvise-works-dice")).Input("lots");
        cut.Find(Id("improvise-roll")).Click();

        Assert.Null(_sent);
        Assert.Equal("improvise-dc-error", cut.Find(Id("improvise-dc")).GetAttribute("aria-describedby"));
        Assert.Equal("true", cut.Find(Id("improvise-works-dice")).GetAttribute("aria-invalid"));

        cut.Find(Id("improvise-against")).Change("roll");
        cut.Find(Id("improvise-works-dice")).Input("1d6");
        cut.Find(Id("improvise-roll")).Click();
        Assert.Null(_sent);
        Assert.Single(cut.FindAll(Id("improvise-targets-error")));
    }

    private IRenderedComponent<ImprovisePrompt> Strip(RuntimeSnapshot snapshot, string user, bool dm, List<IRuntimeCommand>? sent = null) => Render<ImprovisePrompt>(p => p
        .Add(x => x.Snapshot, snapshot).Add(x => x.Definition, Srd).Add(x => x.ActorsById, Actors.ToDictionary(a => a.Id)).Add(x => x.IsDm, dm).Add(x => x.CurrentUserId, user)
        .Add(x => x.Send, command => { sent?.Add(command); return Task.CompletedTask; }));

    private static readonly Improvisation Plan = new("Goblin fastball", "grog", new CheckChoice(CheckKind.Skill, "athletics"), 15, null, new[] { "snik" }, new ImprovisedHarm(new EffectDamage("1d6")));

    [Fact]
    public void TheAskedPlayer_IsToldWhatToRoll_AndNobodyElseSeesIt()
    {
        var sent = new List<IRuntimeCommand>();
        var asked = RuntimeSnapshot.Empty with { ImproviseAsked = Plan };
        var cut = Strip(asked, "player", false, sent);

        Assert.Contains("Goblin fastball", cut.Markup);
        Assert.Contains("Athletics, 15 or more", cut.Markup);
        Assert.Empty(cut.FindAll(Id("improvise-cancel")));
        cut.Find(Id("improvise-roll-asked")).Click();
        Assert.Equal(new ImproviseCommand("player", false, AskedId: Plan.Id).ToString(), sent.Single().ToString());
        Assert.Empty(Strip(asked, "another", false).FindAll(Id("improvise-prompt")));
        Assert.Single(Strip(asked, "gm", true).FindAll(Id("improvise-cancel")));
    }

    [Fact]
    public void TheOutcome_IsShown_AndOnlyTheGmCanTakeItBack()
    {
        var made = RuntimeSnapshot.Empty with { Improvised = new ImproviseOutcome(Plan, true, 18, true) };
        var player = Strip(RuntimeSnapshot.Empty, "player", false);
        player.Render(p => p.Add(x => x.Snapshot, made));

        Assert.Contains("It works!", player.Find(Id("improvise-outcome")).TextContent);
        Assert.Empty(player.FindAll(Id("improvise-undo")));
        player.Find(Id("improvise-dismiss")).Click();
        Assert.Empty(player.FindAll(Id("improvise-outcome")));

        Assert.Single(Strip(made, "gm", true).FindAll(Id("improvise-undo")));
        Assert.Empty(Strip(made, "player", false).FindAll(Id("improvise-outcome"))); // a page opened later
    }

    [Theory]
    [InlineData("srd5e", true)]
    [InlineData("four-degrees", true)]
    [InlineData("fitd-srd", false)]
    public void TheButtonIsForSystemsThatRollSkillChecks(string system, bool offered) =>
        Assert.Equal(offered, CheckWords.Offered(SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", system, "system.yaml"))));
}
