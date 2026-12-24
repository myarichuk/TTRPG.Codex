using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The GM's form for a move no rule covers, and what the player asked to roll sees of it.</summary>
public class ChallengePanelTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static readonly ActorDocument[] Actors =
    {
        new() { Id = "grog", Name = "Grog", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player" },
        new() { Id = "snik", Name = "Snik", Kind = ActorKind.Monster },
        new() { Id = "snak", Name = "Snak", Kind = ActorKind.Monster }
    };

    private (ChallengePlan Plan, bool Ask)? _sent;

    private IRenderedComponent<ChallengePanel> Form(string acting, SystemDefinition? system = null) => Render<ChallengePanel>(p => p
        .Add(x => x.Actors, Actors).Add(x => x.Definition, system ?? Srd).Add(x => x.ActingId, acting).Add(x => x.CurrentUserId, "gm").Add(x => x.OnReady, ready => { _sent = ready; }));

    [Fact]
    public void AGoblinFastball_IsAName_TwoTapsAndSomeDice()
    {
        var cut = Form("grog");
        cut.Find(Id("challenge-name")).Input("Goblin fastball");
        foreach (var target in new[] { 0, 1 }) cut.FindAll(Id("challenge-target"))[target].Click();
        cut.Find(Id("challenge-works-dice")).Input("1d6");
        cut.Find(Id("challenge-ask")).Click();

        var (plan, ask) = _sent!.Value;
        Assert.True(ask);
        Assert.Equal(("Goblin fastball", "grog", new ChallengeRoll(new CheckChoice(CheckKind.Skill, "athletics"), 15)), (plan.Name, plan.ActorId, plan.Rolls.Single()));
        Assert.Null(plan.Degrees);
        Assert.Equal(new[] { "snak", "snik" }, plan.TargetIds.Order());
        Assert.Equal(new ChallengeHarm(new EffectDamage("1d6")), plan.OnSuccess);
        Assert.Null(plan.OnFailure);
    }

    [Fact]
    public void RollsInARow_AreAddedAndTakenOut_UpToAsManyAsTheTableTakes()
    {
        var cut = Form("grog");
        while (cut.FindAll(Id("challenge-add-roll")).Count > 0) cut.Find(Id("challenge-add-roll")).Click();
        Assert.Equal(ChallengePlan.MaxRolls - 1, cut.FindAll(Id("challenge-then")).Count);
        foreach (var _ in new[] { 1, 2 }) cut.FindAll(Id("challenge-remove-roll"))[^1].Click();

        cut.Find(Id("challenge-2-check")).Change("Skill:acrobatics");
        cut.Find(Id("challenge-2-dc")).Input("");
        cut.Find(Id("challenge-roll")).Click();
        Assert.Null(_sent);
        Assert.Single(cut.FindAll(Id("challenge-2-dc-error")));
        Assert.Empty(cut.FindAll(Id("challenge-dc-error")));

        cut.Find(Id("challenge-2-dc")).Input("12");
        cut.Find(Id("challenge-roll")).Click();
        Assert.Equal(new[] { ("athletics", 15), ("acrobatics", 12) }, _sent!.Value.Plan.Rolls.Select(r => (r.Check.Key, r.Dc!.Value)));
    }

    [Fact]
    public void ASystemWithDegrees_OffersEachItsOwnResult_AndOthersDoNot()
    {
        Assert.Empty(Form("grog").FindAll(Id("challenge-degree")));

        var cut = Form("grog", SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml")));
        Assert.Equal(new[] { "Critical success", "Critical failure" }, cut.FindAll(Id("challenge-degree")).Select(d => d.TextContent));
        Assert.Contains("times 2", cut.Markup);
        cut.Find(Id("challenge-criticalSuccess-dice")).Input("4d6");
        cut.Find(Id("challenge-roll")).Click();

        Assert.Equal(new ChallengeHarm(new EffectDamage("4d6")), Assert.Single(_sent!.Value.Plan.Degrees!).Value);
    }

    [Fact]
    public void OnePreparedBefore_FillsTheFormIn_AndNeedsOnlyThePeople()
    {
        var prepared = new ChallengePlan("Lasso", string.Empty, new[] { new ChallengeRoll(new CheckChoice(CheckKind.Skill, "acrobatics"), 12), new ChallengeRoll(new CheckChoice(CheckKind.Skill, "athletics"), null, new CheckChoice(CheckKind.Save, "Dexterity")) },
            Array.Empty<string>(), new ChallengeHarm(new EffectDamage("1d6", "fire"), "Restrained", 3, new EffectEscape("Skill", "athletics", 13)), new ChallengeHarm(new EffectDamage("2")));
        var cut = Render<ChallengePanel>(p => p.Add(x => x.Actors, Actors).Add(x => x.Definition, Srd).Add(x => x.ActingId, "grog").Add(x => x.CurrentUserId, "gm").Add(x => x.Start, prepared)
            .Add(x => x.OnReady, ready => { _sent = ready; }));
        cut.Find(Id("challenge-target")).Click();
        cut.Find(Id("challenge-ask")).Click();

        var plan = _sent!.Value.Plan;
        Assert.NotEqual(prepared.Id, plan.Id); // each time it is run is a challenge of its own
        Assert.Equal(("Lasso", "grog", "snik"), (plan.Name, plan.ActorId, plan.TargetIds.Single()));
        Assert.Equal(prepared.Rolls, plan.Rolls);
        Assert.Equal((prepared.OnSuccess, prepared.OnFailure), (plan.OnSuccess, plan.OnFailure));
    }

    [Fact]
    public void OnlyAPlayersCharacter_IsAsked_AndNobodyIsTheirOwnTarget()
    {
        var cut = Form("snik");

        Assert.Empty(cut.FindAll(Id("challenge-ask")));
        Assert.Equal(new[] { "Grog", "Snak" }, cut.FindAll(Id("challenge-target")).Select(t => t.TextContent));
    }

    [Fact]
    public void ACondition_AsksHowItEnds_AndCarriesTheWayOut()
    {
        var cut = Form("snik");
        Assert.Empty(cut.FindAll(Id("challenge-works-escape")));
        cut.Find(Id("challenge-works-condition")).Input("restrained");
        cut.Find(Id("challenge-works-escape")).Change("Save:str");
        cut.Find(Id("challenge-works-escape-dc")).Input("14");
        cut.Find(Id("challenge-roll")).Click();

        Assert.Equal(new ChallengeHarm(null, "Restrained", 0, new EffectEscape("Save", "str", 14)), _sent!.Value.Plan.OnSuccess);
        Assert.False(_sent.Value.Ask);
        Assert.Equal("Challenge", _sent.Value.Plan.Name);
    }

    [Fact]
    public void WhatCannotBeRead_IsSaidAtItsField_AndNothingIsSent()
    {
        var cut = Form("grog");
        cut.Find(Id("challenge-dc")).Input("");
        cut.Find(Id("challenge-works-dice")).Input("lots");
        cut.Find(Id("challenge-roll")).Click();

        Assert.Null(_sent);
        Assert.Equal("challenge-dc-error", cut.Find(Id("challenge-dc")).GetAttribute("aria-describedby"));
        Assert.Equal("true", cut.Find(Id("challenge-works-dice")).GetAttribute("aria-invalid"));

        cut.Find(Id("challenge-against")).Change("roll");
        cut.Find(Id("challenge-works-dice")).Input("1d6");
        cut.Find(Id("challenge-roll")).Click();
        Assert.Null(_sent);
        Assert.Single(cut.FindAll(Id("challenge-targets-error")));
    }

    private IRenderedComponent<ChallengePrompt> Strip(RuntimeSnapshot snapshot, string user, bool dm, List<IRuntimeCommand>? sent = null) => Render<ChallengePrompt>(p => p
        .Add(x => x.Snapshot, snapshot).Add(x => x.Definition, Srd).Add(x => x.ActorsById, Actors.ToDictionary(a => a.Id)).Add(x => x.IsDm, dm).Add(x => x.CurrentUserId, user)
        .Add(x => x.Send, command => { sent?.Add(command); return Task.CompletedTask; }));

    private static readonly ChallengePlan Plan = new("Goblin fastball", "grog", new[] { new ChallengeRoll(new CheckChoice(CheckKind.Skill, "athletics"), 15) }, new[] { "snik" }, new ChallengeHarm(new EffectDamage("1d6")));

    [Fact]
    public void TheAskedPlayer_IsToldWhatToRoll_AndNobodyElseSeesIt()
    {
        var sent = new List<IRuntimeCommand>();
        var asked = RuntimeSnapshot.Empty with { ChallengeAsked = new ChallengeRequest(Plan, Array.Empty<int>()) };
        var cut = Strip(asked, "player", false, sent);

        Assert.Contains("Goblin fastball", cut.Markup);
        Assert.Contains("Athletics, 15 or more", cut.Markup);
        Assert.Empty(cut.FindAll(Id("challenge-cancel")));
        cut.Find(Id("challenge-roll-asked")).Click();
        Assert.Equal(new ChallengeCommand("player", false, AskedId: Plan.Id).ToString(), sent.Single().ToString());
        Assert.Empty(Strip(asked, "another", false).FindAll(Id("challenge-prompt")));
        Assert.Single(Strip(asked, "gm", true).FindAll(Id("challenge-cancel")));
    }

    [Fact]
    public void AfterTheFirstRoll_ThePlayerIsToldItWasMade_AndWhatComesNext()
    {
        var sent = new List<IRuntimeCommand>();
        var leap = Plan with { Rolls = new[] { Plan.Rolls[0], new ChallengeRoll(new CheckChoice(CheckKind.Skill, "acrobatics"), 12) } };
        var cut = Strip(RuntimeSnapshot.Empty with { ChallengeAsked = new ChallengeRequest(leap, new[] { 18 }) }, "player", false, sent);

        Assert.Equal("Roll 2 of 2", cut.Find(Id("challenge-step")).TextContent);
        Assert.Equal("Athletics 18, made it!", cut.Find(Id("challenge-so-far")).TextContent);
        Assert.Contains("Acrobatics, 12 or more", cut.Markup);
        cut.Find(Id("challenge-roll-asked")).Click();
        Assert.Equal(1, Assert.IsType<ChallengeCommand>(sent.Single()).Made);
    }

    [Fact]
    public void TheOutcome_IsShown_AndOnlyTheGmCanTakeItBack()
    {
        var made = RuntimeSnapshot.Empty with { ChallengeMade = new ChallengeOutcome(Plan, true, new[] { 18 }, true) };
        var player = Strip(RuntimeSnapshot.Empty, "player", false);
        player.Render(p => p.Add(x => x.Snapshot, made));

        Assert.Contains("It works!", player.Find(Id("challenge-outcome")).TextContent);
        Assert.Empty(player.FindAll(Id("challenge-undo")));
        player.Find(Id("challenge-dismiss")).Click();
        Assert.Empty(player.FindAll(Id("challenge-outcome")));

        Assert.Single(Strip(made, "gm", true).FindAll(Id("challenge-undo")));
        Assert.Empty(Strip(made, "player", false).FindAll(Id("challenge-outcome"))); // a page opened later
    }

    [Theory]
    [InlineData("srd5e", true)]
    [InlineData("four-degrees", true)]
    [InlineData("fitd-srd", false)]
    public void TheButtonIsForSystemsThatRollSkillChecks(string system, bool offered) =>
        Assert.Equal(offered, CheckWords.Offered(SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", system, "system.yaml"))));
}
