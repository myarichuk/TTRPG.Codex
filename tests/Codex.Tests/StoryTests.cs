using Codex.Localization;
using Codex.Persistence;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using static Codex.Tests.ChallengeTests;

namespace Codex.Tests;

/// <summary>An improvised move at the table: whatever happens while it is open is one story in the log and one undo. Runs on srd5e.</summary>
public sealed class StoryTests
{
    private static async Task<StoryNow> StartAsync(Table t, string? name = null)
    {
        await t.Runtime.EnqueueAsync(new StartStoryCommand(name));
        return t.Runtime.Snapshot.Story!;
    }

    private static Task FinishAsync(Table t) => t.Runtime.EnqueueAsync(new FinishStoryCommand(t.Runtime.Snapshot.Story!.Id));
    private static Task UndoAsync(Table t) => t.Runtime.EnqueueAsync(new UndoStoryCommand(t.Runtime.Snapshot.StoryTold!.Id));
    private static IReadOnlyList<string> Carried(Table t, ActorDocument actor) => t.Runtime.Snapshot.Actor(actor.Id)!.Carried!;
    private static AddStatusEffectCommand Condition(ActorDocument on, string name) => new(on.Id, name, "", 0, EffectExpiry.EndOfTurn, on.Id);

    [Fact]
    public async Task AnItemIsPutOnAtTheTable_AndUndoPutsItAway()
    {
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new ChangeItemCommand(t.Grog.Id, "equipment", "torch", "Torch", 1));
        await t.Runtime.EnqueueAsync(new EquipItemCommand(t.Grog.Id, "equipment", "torch", "Torch", true));
        Assert.Contains("torch|equipped:1", Carried(t, t.Grog));
        Assert.Equal("Grog equips Torch.", t.Session.Events[^1].Description);

        // A card at the table shows it at once; the sheet page, which lays the table's state over what its player is editing, keeps the player's own list.
        var system = t.Runtime.System!;
        var editing = new Dictionary<string, object> { ["inventory"] = new List<object> { "torch" } };
        var state = t.Runtime.Snapshot.Actor(t.Grog.Id)!;
        Assert.Equal(new object[] { "torch|equipped:1" }, state.TableView(system, editing)["inventory"]);
        Assert.Equal(new object[] { "torch" }, state.LiveView(system, editing)["inventory"]);

        await t.Runtime.EnqueueAsync(new UndoLastChangeCommand(t.Grog.Id));
        Assert.Contains("torch", Carried(t, t.Grog));
    }

    [Fact]
    public async Task WhateverHappens_IsOneStory_AndOneUndoTakesAllOfItBack()
    {
        await using var t = Open();
        var before = t.Session.Events.Count;
        var story = await StartAsync(t);
        t.Dice.Next.Enqueue(17); // the roll of the chandelier
        t.Dice.Next.Enqueue(18); // a challenge in the middle of it: the check, then the damage
        t.Dice.Next.Enqueue(2);

        await t.Runtime.EnqueueAsync(new RollDiceCommand("2d6+3", t.Grog.Id, Player, false, "Swings from the chandelier") { Told = true });
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 3, ""));
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Grog.Id, "HP", 5, ""));
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));
        await t.Runtime.EnqueueAsync(new ChangeItemCommand(t.Grog.Id, "equipment", "torch", "Torch", 2));
        await t.Runtime.EnqueueAsync(new ApplyHealingCommand(t.Grog.Id, "HP", 1, ""));
        await t.Runtime.EnqueueAsync(Condition(t.Grog, "Frightened"));
        var page = InMemoryTableStore.Clone(t.Runtime.GetActorDocument(t.Grog.Id)!);
        var loaded = new Dictionary<string, object>(page.Sheet);
        page.Sheet["notes"] = "written on the sheet meanwhile";
        await t.Runtime.EnqueueAsync(new ReplaceActorCommand(page, loaded, new CampaignAccess("c", Gm, CampaignRole.DM), t.Runtime.System));
        await t.Runtime.EnqueueAsync(new NameStoryCommand(story.Id, "Chandelier"));
        await FinishAsync(t);

        Assert.Equal((2, 5, 26), (t.Hp(t.Snik), t.Hp(t.Snak), t.Hp(t.Grog)));
        Assert.Null(t.Runtime.Snapshot.Story);
        Assert.Equal(new StoryTold(story.Id, "Chandelier", true), t.Runtime.Snapshot.StoryTold);
        var told = t.Session.Events.Skip(before).ToList();
        Assert.Equal(9, told.Count);
        Assert.All(told, line => Assert.Equal(story.Id, line.StoryId));
        Assert.Equal(("Grog: Swings from the chandelier (2d6+3: 17)", "Improvised move: Chandelier."), (told[0].Description, told[^1].Description));
        Assert.Equal("Story", t.Runtime.Snapshot.Actor(t.Snik.Id)!.UndoKind);
        Assert.False(t.Runtime.Snapshot.ChallengeMade!.CanUndo); // the challenge is part of the move now, and goes back with it

        await UndoAsync(t);

        Assert.Equal((7, 7, 30), (t.Hp(t.Snik), t.Hp(t.Snak), t.Hp(t.Grog)));
        Assert.All(new[] { t.Grog, t.Snik, t.Snak }, a => Assert.Empty(t.Effects(a)));
        Assert.Empty(Carried(t, t.Grog));
        Assert.Equal("written on the sheet meanwhile", t.Runtime.GetActorDocument(t.Grog.Id)!.Sheet["notes"]);
        Assert.Null(t.Runtime.Snapshot.StoryTold);
        Assert.Equal(("Undone: Chandelier.", (string?)null), (t.Session.Events[^1].Description, t.Session.Events[^1].StoryId));
    }

    [Fact]
    public async Task WhileItIsOpen_TheGmStepsBackChangeByChange()
    {
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 1, "")); // before the move: not part of it
        await StartAsync(t);
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 2, ""));
        await t.Runtime.EnqueueAsync(Condition(t.Snik, "Prone"));

        await t.Runtime.EnqueueAsync(new UndoLastChangeCommand(t.Snik.Id));
        Assert.Equal((4, 0, "Damage"), (t.Hp(t.Snik), t.Effects(t.Snik).Count, t.Runtime.Snapshot.Actor(t.Snik.Id)!.UndoKind));
        await t.Runtime.EnqueueAsync(new UndoLastChangeCommand(t.Snik.Id));
        Assert.Equal((6, (string?)null), (t.Hp(t.Snik), t.Runtime.Snapshot.Actor(t.Snik.Id)!.UndoKind));

        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 4, ""));
        await FinishAsync(t);
        await UndoAsync(t);
        Assert.Equal(6, t.Hp(t.Snik));
    }

    [Fact]
    public async Task SomethingChangedSince_IsNotWipedOut()
    {
        await using var t = Open();
        await StartAsync(t);
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 2, ""));
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snak.Id, "HP", 2, ""));
        await FinishAsync(t);
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snak.Id, "HP", 1, ""));

        Assert.False(t.Runtime.Snapshot.StoryTold!.CanUndo);
        await Assert.ThrowsAsync<LocalizedException>(() => UndoAsync(t));
        Assert.Equal((5, 4), (t.Hp(t.Snik), t.Hp(t.Snak)));
    }

    [Fact]
    public async Task AMoveWhereNothingHappened_LeavesNoTrace()
    {
        await using var t = Open();
        await StartAsync(t, "Second thoughts");
        await FinishAsync(t);

        Assert.Empty(t.Session.Events);
        Assert.True(t.Runtime.Snapshot is { Story: null, StoryTold: null });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMoveEndsWithTheTurn_UnlessItIsToGoOn(bool keepGoing)
    {
        await using var t = Open();
        foreach (var (actor, roll) in new[] { (t.Grog, 20), (t.Snik, 10) }) await t.Runtime.EnqueueAsync(new SetInitiativeCommand(actor.Id, roll, 0, Gm));
        var story = await StartAsync(t);
        await t.Runtime.EnqueueAsync(new KeepStoryGoingCommand(story.Id, keepGoing));
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 2, ""));

        await t.Runtime.EnqueueAsync(new NextTurnCommand());

        Assert.Equal(keepGoing, t.Runtime.Snapshot.Story != null);
        Assert.Equal(!keepGoing, t.Runtime.Snapshot.StoryTold is { CanUndo: true });
        Assert.Equal(keepGoing ? story.Id : null, t.Session.Events.Single(e => e.Type == "TurnAdvance").StoryId);
        Assert.Equal(keepGoing ? 0 : 1, t.Session.Events.Count(e => e.Parts[0].Key == "Story.Unnamed"));
    }

    [Fact]
    public async Task Players_AddWordsAndRealDice_ForTheirOwnCharacterOnly()
    {
        await using var t = Open();
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, t.Grog.Id, "Too early")));
        await StartAsync(t);

        await t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, t.Grog.Id, " Swings from the chandelier ", 17));
        await t.Runtime.EnqueueAsync(new TellStoryCommand(Gm, true, null, "The rope snaps."));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, t.Snik.Id, "I give up")));
        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, null, "And they all lived")));

        Assert.Equal(new[] { "Grog: Swings from the chandelier (17 with real dice)", "The rope snaps." }, t.Runtime.Snapshot.Story!.Lines.Select(l => l.Description));
    }

    [Fact]
    public async Task APlayersCopyOfTheLog_KeepsTheStoryTogether_WithoutAMonstersNumbers()
    {
        await using var t = Open();
        var story = await StartAsync(t);
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 3, ""));
        await FinishAsync(t);

        var read = SessionEventRedactor.ForPlayers(t.Session.Events, new[] { t.Grog, t.Snik });
        Assert.Equal(2, read.Count);
        Assert.All(read, line => Assert.Equal(story.Id, line.StoryId));
        Assert.DoesNotContain("3", read[0].Description);
    }

    [Fact]
    public async Task Items_AreGivenAndTaken_AsManyAsThereAre_AndUndone()
    {
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new ChangeItemCommand(t.Snik.Id, "equipment", "torch", "Torch", 2));
        Assert.Equal(("torch|qty:2", "Snik gets Torch × 2."), (Assert.Single(Carried(t, t.Snik)), t.Session.Events[^1].Description));

        await t.Runtime.EnqueueAsync(new ChangeItemCommand(t.Snik.Id, "equipment", "torch", "Torch", -5));
        Assert.Empty(Carried(t, t.Snik));
        Assert.Equal("Snik loses Torch × 2.", t.Session.Events[^1].Description);

        var roster = t.Runtime.Snapshot.RosterVersion;
        await t.Runtime.EnqueueAsync(new UndoLastChangeCommand(t.Snik.Id));
        Assert.Equal("torch|qty:2", Assert.Single(Carried(t, t.Snik)));
        Assert.NotEqual(roster, t.Runtime.Snapshot.RosterVersion); // the pages read the sheet again
    }

    /// <summary>The name and "keep going" are two changes: sent as one, a tick taken a moment after typing wrote back the name the page had before it.</summary>
    [Fact]
    public async Task TheNameStays_WhenKeepGoingIsTicked()
    {
        await using var t = Open();
        var story = await StartAsync(t);

        await t.Runtime.EnqueueAsync(new NameStoryCommand(story.Id, "Chandelier"));
        await t.Runtime.EnqueueAsync(new KeepStoryGoingCommand(story.Id, true));

        Assert.Equal(("Chandelier", true), (t.Runtime.Snapshot.Story!.Name, t.Runtime.Snapshot.Story.PastTurn));
    }

    [Fact]
    public async Task ARealDiceTotal_IsOneADieCouldGive()
    {
        await using var t = Open();
        await StartAsync(t);

        await Assert.ThrowsAsync<LocalizedException>(() => t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, t.Grog.Id, "Leaps", 999999999)));
        await t.Runtime.EnqueueAsync(new TellStoryCommand(Player, false, t.Grog.Id, "Leaps", TellStoryCommand.MaxRolled));
    }

    /// <summary>The fight is over, and so is what was going on in it: the move is closed (still one entry, still one undo), a roll nobody made is not waited for,
    /// and the result of an older challenge no longer stands over the next scene.</summary>
    [Fact]
    public async Task TheEncountersEnd_ClosesTheMove_AndForgetsTheChallenge()
    {
        await using var t = Open();
        await t.Runtime.EnqueueAsync(new SetInitiativeCommand(t.Grog.Id, 18));
        await t.Runtime.EnqueueAsync(new SetInitiativeCommand(t.Snik.Id, 9));
        t.Dice.Next.Enqueue(18);
        t.Dice.Next.Enqueue(2);
        await t.Runtime.EnqueueAsync(new ChallengeCommand(Gm, true, Fastball(t)));
        Assert.NotNull(t.Runtime.Snapshot.ChallengeMade);
        var story = await StartAsync(t, "Chandelier");
        await t.Runtime.EnqueueAsync(new ApplyDamageCommand(t.Snik.Id, "HP", 1, ""));
        await t.Runtime.EnqueueAsync(new AskChallengeCommand(Fastball(t)));

        await t.Runtime.EnqueueAsync(new EndEncounterCommand());

        Assert.Null(t.Runtime.Snapshot.Story);
        Assert.Null(t.Runtime.Snapshot.ChallengeAsked);
        Assert.Null(t.Runtime.Snapshot.ChallengeMade);
        Assert.Equal(new StoryTold(story.Id, "Chandelier", true), t.Runtime.Snapshot.StoryTold);
        Assert.Contains(t.Session.Events, e => e.StoryId == story.Id && e.Description == "Improvised move: Chandelier.");

        // The next fight starts clean: nothing of the last one is offered to undo.
        await t.Runtime.EnqueueAsync(new SetInitiativeCommand(t.Grog.Id, 12));
        await t.Runtime.EnqueueAsync(new EndEncounterCommand());
        Assert.Null(t.Runtime.Snapshot.StoryTold);
    }
}
