using Bunit;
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

/// <summary>
/// CC6 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (7.1, 4.3, 4.1): the table's picker for a campaign's own conditions. "Lasts" is one control that starts at the chosen
/// condition's default and sends exactly what it shows; text that is no condition gets a hint and a link to make it one; and a creature holding something that ends at a moment
/// gets that moment's button. The real srd5e definition with campaign conditions added (<see cref="SystemDefinition.WithCampaignConditions"/>).
/// </summary>
public class CampaignConditionPickerTests : ComponentTestBase
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private const string Chill = "Otherworldly chill";   // ends at the next Long Rest
    private const string Wight = "Wight's grip";         // ends at the third Long Rest
    private const string Burning = "Burning cold";       // two rounds, end of turn
    private const string Frost = "Creeping frost";       // one round, start of turn
    private const string Homesick = "Homesick";          // no ending: until removed
    private const string Curse = "Fairy curse";          // valued

    private static ModifierDefinition Mod(string target, string amount) => new() { Target = target, Amount = amount };

    private static (CampaignConditionDefinition, ConditionEffectDefinition) Entry(string name, ConditionEnding? ends, ConditionEffectDefinition? effect = null) =>
        (new CampaignConditionDefinition { EntryId = name.ToLowerInvariant().Replace(' ', '-'), Name = name, Ends = ends }, effect ?? new ConditionEffectDefinition());

    private static SystemDefinition System() =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[]
        {
            Entry(Chill, new ConditionEnding { Moment = "Long Rest" }, new ConditionEffectDefinition { Modifiers = { Mod("speed", "-10") } }),
            Entry(Wight, new ConditionEnding { Moment = "Long Rest", Times = 3 }),
            Entry(Burning, new ConditionEnding { Rounds = 2, Turn = "end" }),
            Entry(Frost, new ConditionEnding { Rounds = 1, Turn = "start" }),
            Entry(Homesick, null),
            Entry(Curse, null, new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = CampaignConditions.KeyOf("fairy-curse"), Max = "3" }, Modifiers = { Mod("armorClass", "-value") } })
        });

    private static ActorStateSnapshot State(IEnumerable<EffectSnapshot>? effects = null, IReadOnlyList<string>? onSheet = null) =>
        new(new Dictionary<string, int>(), (effects ?? Array.Empty<EffectSnapshot>()).ToArray(), SheetConditions: onSheet);

    private static EffectSnapshot Held(string name, EffectEnd? ends) => new(name, "a1", ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, EndsAt: ends);

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, ActorStateSnapshot? state = null, IReadOnlyList<string>? rests = null,
        string? libraryHref = "/campaigns/camp-1/library/condition", bool dm = true, SystemDefinition? system = null)
    {
        var actor = new ActorDocument { Id = "a1", Name = "Goblin", Kind = ActorKind.Monster, Sheet = new Dictionary<string, object> { ["HP"] = 7L, ["armorClass"] = 13L, ["speed"] = 30L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = state ?? State() });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Goblin")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, dm)
            .Add(x => x.Definition, system ?? System()).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Rests, rests ?? Array.Empty<string>())
            .Add(x => x.ConditionsLibraryHref, libraryHref)
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, _ => { })));
    }

    private static void Pick(IRenderedComponent<TableCommandPanel> cut, string name) => cut.Find(Id("condition-input")).Input(name);

    private static string? Lasts(IRenderedComponent<TableCommandPanel> cut) => cut.Find(Id("condition-lasts-select")).GetAttribute("value");

    private static async Task<AddStatusEffectCommand> AddAsync(IRenderedComponent<TableCommandPanel> cut, List<IRuntimeCommand> sent)
    {
        sent.Clear();
        await cut.Find(Id("condition-add-btn")).ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Single(sent), Patience);
        return Assert.IsType<AddStatusEffectCommand>(sent[0]);
    }

    // ---- CC10's accessibility pass ----

    [Fact]
    public void TheFreeTextHint_ComesIntoAPoliteLiveRegionThatWasThereBeforeIt_AndTheFieldNamesIt()
    {
        var cut = Panel(new List<IRuntimeCommand>());

        // The region is in the page before the hint is, so a screen reader announces the hint when it arrives; it says nothing while the text names a condition.
        var region = cut.Find(Id("condition-free-hint-live"));
        Assert.Equal("polite", region.GetAttribute("aria-live"));
        Assert.Empty(region.QuerySelectorAll(Id("condition-free-hint")));
        Assert.Null(cut.Find(Id("condition-input")).GetAttribute("aria-describedby"));

        Pick(cut, "Marked by the hunter");

        var hint = Assert.Single(cut.Find(Id("condition-free-hint-live")).QuerySelectorAll(Id("condition-free-hint")));
        Assert.Equal(hint.Id, cut.Find(Id("condition-input")).GetAttribute("aria-describedby"));
        Assert.Contains("changes nothing on the sheet", hint.TextContent);
        // The link opens a new tab and says so in words for a screen reader.
        var link = hint.QuerySelector("a[data-testid='condition-make-campaign']")!;
        Assert.Equal("_blank", link.GetAttribute("target"));
        Assert.Contains("opens in a new tab", link.QuerySelector(".visually-hidden")!.TextContent);
    }

    [Fact]
    public void TheSuggestionGroupAndTheLastsControl_AreLabelled_AndEveryFieldHasItsOwnVisibleLabel()
    {
        var cut = Panel(new List<IRuntimeCommand>());
        Pick(cut, Chill);

        foreach (var field in cut.FindAll("#cond-a1, #lasts-a1, #lasts-times-a1, #cond-reason-a1"))
        {
            var label = cut.Find($"label[for='{field.Id}']");
            Assert.False(string.IsNullOrWhiteSpace(label.TextContent));
        }

        // The times field names its hint, and says what is wrong in the same place when it is wrong.
        Assert.Contains("lasts-times-hint-a1", cut.Find("#lasts-times-a1").GetAttribute("aria-describedby"));
        Assert.NotNull(cut.Find("#lasts-times-hint-a1"));
    }

    // ---- "Lasts" ----

    [Fact]
    public async Task ACampaignConditionWithAMomentDefault_StartsThere_AndLeftAloneSendsItsMomentWhole_WithoutTheFlag()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);

        Pick(cut, Chill);

        Assert.Equal("moment:Long Rest", Lasts(cut));
        Assert.Empty(cut.FindAll(Id("condition-rounds-input")));
        Assert.Equal("1", cut.Find(Id("condition-times-input")).GetAttribute("value"));
        // "Until Goblin's next Long Rest": the creature is named in the option, with the system's own word for the rest.
        Assert.Contains(cut.FindAll("#lasts-a1 option"), o => o.GetAttribute("value") == "moment:Long Rest" && o.TextContent.Contains("Goblin") && o.TextContent.Contains("Long Rest"));
        var add = await AddAsync(cut, sent);
        Assert.Equal(Chill, add.EffectId);
        // The moment goes whole, so a page with an out-of-date copy of the entry cannot make the table apply another ending.
        Assert.Equal(new EffectEnd("Long Rest", 1), add.EndsAt);
        Assert.Equal(0, add.Rounds); // what "Lasts" shows: not a count of rounds
    }

    [Fact]
    public async Task ChangedToAnotherMoment_SendsThatEndsAt_AtOneTime()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Wight);
        Assert.Equal("3", cut.Find(Id("condition-times-input")).GetAttribute("value")); // the entry's own count

        cut.Find(Id("condition-lasts-select")).Change("moment:Short Rest");

        Assert.Equal("1", cut.Find(Id("condition-times-input")).GetAttribute("value"));
        var add = await AddAsync(cut, sent);
        Assert.Equal(new EffectEnd("Short Rest", 1), add.EndsAt);
        Assert.Equal(0, add.Rounds);
    }

    [Fact]
    public async Task TheDefaultMoment_KeepsItsTimes_AndAChangedCountIsSentAsEndsAt()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Wight);

        // Left alone at "3 times": the entry's own ending, sent whole.
        var left = await AddAsync(cut, sent);
        Assert.Equal(new EffectEnd("Long Rest", 3), left.EndsAt);

        // The same moment with another count is the GM's own ending.
        Pick(cut, Wight);
        cut.Find(Id("condition-times-input")).Input("5");
        var counted = await AddAsync(cut, sent);
        Assert.Equal(new EffectEnd("Long Rest", 5), counted.EndsAt);

        // Away to another moment and back: the entry's count again.
        Pick(cut, Wight);
        cut.Find(Id("condition-lasts-select")).Change("moment:dawn");
        cut.Find(Id("condition-lasts-select")).Change("moment:Long Rest");
        Assert.Equal("3", cut.Find(Id("condition-times-input")).GetAttribute("value"));
    }

    [Fact]
    public async Task Rounds_SendTheRoundsAndTheBoundaryShown_AndNothingElse()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);

        // A campaign condition that counts rounds starts there, with its own numbers.
        Pick(cut, Burning);
        Assert.Equal("rounds", Lasts(cut));
        Assert.Equal("2", cut.Find(Id("condition-rounds-input")).GetAttribute("value"));
        var same = await AddAsync(cut, sent);
        Assert.Equal((2, EffectExpiry.EndOfTurn, null), (same.Rounds, same.Expiry, same.EndsAt));

        Pick(cut, Frost);
        Assert.Equal("StartOfTurn", cut.Find(Id("condition-expiry-select")).GetAttribute("value"));
        var start = await AddAsync(cut, sent);
        Assert.Equal((1, EffectExpiry.StartOfTurn), (start.Rounds, start.Expiry));

        // Changed to other rounds: what is shown is what is sent.
        Pick(cut, Burning);
        cut.Find(Id("condition-rounds-input")).Input("4");
        cut.Find(Id("condition-expiry-select")).Change(nameof(EffectExpiry.StartOfTurn));
        var changed = await AddAsync(cut, sent);
        Assert.Equal((4, EffectExpiry.StartOfTurn, null), (changed.Rounds, changed.Expiry, changed.EndsAt));
    }

    [Fact]
    public async Task ABlankOrOutOfRangeTimes_IsShownAsTyped_AndRefusedWithALinkedError_NeverClamped()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Wight);

        foreach (var typed in new[] { "0", "", "300", "-2", "2.5" })
        {
            cut.Find(Id("condition-times-input")).Input(typed);
            sent.Clear();
            await cut.Find(Id("condition-add-btn")).ClickAsync(new());

            Assert.Empty(sent); // nothing is sent behind the GM's back
            Assert.Equal(typed, cut.Find(Id("condition-times-input")).GetAttribute("value") ?? string.Empty); // what is shown is what was typed
            var error = cut.Find(Id("condition-times-error"));
            Assert.Contains("1 to 30", error.TextContent);
            Assert.Contains(error.Id, cut.Find(Id("condition-times-input")).GetAttribute("aria-describedby")!.Split(' '));
            Assert.Equal("true", cut.Find(Id("condition-times-input")).GetAttribute("aria-invalid"));
        }

        // A good count clears the error and is sent as typed.
        cut.Find(Id("condition-times-input")).Input("30");
        Assert.Empty(cut.FindAll(Id("condition-times-error")));
        var add = await AddAsync(cut, sent);
        Assert.Equal(new EffectEnd("Long Rest", 30), add.EndsAt);
    }

    [Fact]
    public async Task SwitchingBackToRounds_RestoresTheEntrysOwnRoundsAndTurn_WhenItHasThem()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Frost); // one round, start of turn
        cut.Find(Id("condition-rounds-input")).Input("6");
        cut.Find(Id("condition-expiry-select")).Change(nameof(EffectExpiry.EndOfTurn));

        cut.Find(Id("condition-lasts-select")).Change("removed");
        cut.Find(Id("condition-lasts-select")).Change("rounds");

        Assert.Equal("1", cut.Find(Id("condition-rounds-input")).GetAttribute("value"));
        Assert.Equal("StartOfTurn", cut.Find(Id("condition-expiry-select")).GetAttribute("value"));
        var add = await AddAsync(cut, sent);
        Assert.Equal((1, EffectExpiry.StartOfTurn), (add.Rounds, add.Expiry));
    }

    [Fact]
    public async Task ChoosingForRoundsOnAMomentCondition_SendsRounds_NotTheMoment()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Chill);

        cut.Find(Id("condition-lasts-select")).Change("rounds");
        cut.Find(Id("condition-rounds-input")).Input("3");

        var add = await AddAsync(cut, sent);
        Assert.Equal((3, EffectExpiry.EndOfTurn, null), (add.Rounds, add.Expiry, add.EndsAt));
    }

    [Fact]
    public async Task UntilRemoved_SendsRoundsZero_AsTheInfinitySignDoes()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Chill);

        cut.Find(Id("condition-lasts-select")).Change("removed");

        Assert.Empty(cut.FindAll(Id("condition-rounds-input")));
        Assert.Empty(cut.FindAll(Id("condition-times-input")));
        var add = await AddAsync(cut, sent);
        Assert.Equal((0, null), (add.Rounds, add.EndsAt));
    }

    [Fact]
    public async Task ACampaignConditionWithNoEnds_StartsAtUntilRemoved_AndSendsRoundsZero()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);

        Pick(cut, Homesick);

        Assert.Equal("removed", Lasts(cut));
        var add = await AddAsync(cut, sent);
        Assert.Equal((Homesick, 0, null), (add.EffectId, add.Rounds, add.EndsAt));
    }

    [Fact]
    public async Task ABookConditionStartsAtOneRound_TheEndOfTheTurn_AsToday_AndFollowsTheFieldUntilTouched()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);

        Pick(cut, "Prone");
        Assert.Equal("rounds", Lasts(cut));
        Assert.Equal("1", cut.Find(Id("condition-rounds-input")).GetAttribute("value"));
        Assert.Equal("EndOfTurn", cut.Find(Id("condition-expiry-select")).GetAttribute("value"));

        // Another condition resets it to that one's default while the GM has not touched the control...
        Pick(cut, Chill);
        Assert.Equal("moment:Long Rest", Lasts(cut));
        Pick(cut, "Prone");
        Assert.Equal("rounds", Lasts(cut));

        var add = await AddAsync(cut, sent);
        Assert.Equal(("Prone", 1, EffectExpiry.EndOfTurn, null), (add.EffectId, add.Rounds, add.Expiry, add.EndsAt));

        // ...and not once the GM has touched it.
        Pick(cut, Chill);
        cut.Find(Id("condition-lasts-select")).Change("removed");
        Pick(cut, Wight);
        Assert.Equal("removed", Lasts(cut));
    }

    [Fact]
    public void AValuedCondition_HasNoLasts_ItsValueIsItsEnding()
    {
        var cut = Panel(new List<IRuntimeCommand>());

        Pick(cut, Curse);

        Assert.Empty(cut.FindAll(Id("condition-lasts-select")));
        Assert.Empty(cut.FindAll(Id("condition-rounds-input")));
        Assert.Empty(cut.FindAll(Id("condition-expiry-select")));
        // Not a status either: it is raised as a value.
        Pick(cut, "Prone");
        Assert.Single(cut.FindAll(Id("condition-lasts-select")));
    }

    [Fact]
    public async Task AValuedCampaignCondition_IsAddedByItsStepper_NotAsAStatus()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);
        Pick(cut, Curse);
        sent.Clear();

        await cut.Find(Id("condition-add-btn")).ClickAsync(new());

        var adjust = Assert.IsType<AdjustConditionCommand>(Assert.Single(sent));
        Assert.Equal((Curse, 1), (adjust.Condition, adjust.Delta));
    }

    [Fact]
    public void TheCampaignConditionsComeLastInTheList_WithTheirLabel()
    {
        var cut = Panel(new List<IRuntimeCommand>());

        var options = cut.FindAll("#conditions-a1 option").Select(o => (Name: o.GetAttribute("value"), Label: o.GetAttribute("label"))).ToList();

        var first = options.FindIndex(o => o.Label!.EndsWith("(Campaign condition)"));
        Assert.True(first > 0);
        Assert.All(options.Skip(first), o => Assert.EndsWith("(Campaign condition)", o.Label));
        Assert.Contains(options, o => o.Name == Chill);
        Assert.Contains(options.Take(first), o => o.Label!.EndsWith("(Spell effects)"));
    }

    // ---- Free text ----

    [Fact]
    public async Task TextThatIsNoCondition_SaysItChangesNothing_AndLinksToMakeOne_ButIsStillAdded()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent);

        Pick(cut, "Marked by the hunter");

        Assert.Contains("changes nothing on the sheet", cut.Find(Id("condition-free-hint")).TextContent);
        var link = cut.Find(Id("condition-make-campaign"));
        Assert.Equal("/campaigns/camp-1/library/condition?new=1&name=Marked%20by%20the%20hunter", link.GetAttribute("href"));
        Assert.Equal("_blank", link.GetAttribute("target"));
        Assert.Contains("noopener", link.GetAttribute("rel"));
        Assert.Equal("cond-free-hint-a1", cut.Find(Id("condition-input")).GetAttribute("aria-describedby"));
        var add = await AddAsync(cut, sent);
        Assert.Equal("Marked by the hunter", add.EffectId);
    }

    [Theory]
    [InlineData("Prone")]
    [InlineData("prone")]
    [InlineData(Chill)]
    [InlineData(Curse)]
    [InlineData("")]
    public void TextThatNamesAKnownCondition_ShowsNoHint(string typed)
    {
        var cut = Panel(new List<IRuntimeCommand>());

        Pick(cut, typed);

        Assert.Empty(cut.FindAll(Id("condition-free-hint")));
        Assert.Null(cut.Find(Id("condition-input")).GetAttribute("aria-describedby"));
    }

    [Fact]
    public void TheLinkNeedsASystemWithCampaignConditions_AndTheGm()
    {
        var noType = Panel(new List<IRuntimeCommand>(), libraryHref: null);
        Pick(noType, "Marked by the hunter");
        Assert.Single(noType.FindAll(Id("condition-free-hint")));
        Assert.Empty(noType.FindAll(Id("condition-make-campaign")));

        var player = Panel(new List<IRuntimeCommand>(), dm: false);
        Pick(player, "Marked by the hunter");
        Assert.Empty(player.FindAll(Id("condition-make-campaign")));
    }

    // ---- This creature's moments ----

    [Fact]
    public async Task AStatusEndingAtDawn_GivesThisCreatureADawnButton_ThatSendsItsOwnMoment()
    {
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, State(new[] { Held("Dazzled", new EffectEnd("dawn")) }));

        var button = cut.Find(Id("moment-dawn"));
        Assert.Equal("⁨Dawn⁩ for ⁨Goblin⁩",button.GetAttribute("aria-label"));
        Assert.Equal("Dawn", button.TextContent.Trim());
        await button.ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Single(sent), Patience);
        var moment = Assert.IsType<MomentCommand>(sent[0]);
        Assert.Equal(("a1", "dawn"), (moment.ActorId, moment.Moment));
    }

    [Fact]
    public void ACreatureHoldingNothingThatEndsAtAMoment_HasNoMomentButton_AndNoRestRowWithoutRests()
    {
        var plain = Panel(new List<IRuntimeCommand>());
        var otherMoment = Panel(new List<IRuntimeCommand>(), State(new[] { Held("Dazzled", new EffectEnd("Long Rest")) }));

        Assert.Empty(plain.FindAll(Id("moment-dawn")));
        Assert.Empty(otherMoment.FindAll(Id("moment-dawn")));
        Assert.Empty(plain.FindAll("[data-testid^='moment-']"));
        Assert.Empty(plain.FindAll("[data-testid^='rest-']"));
    }

    [Fact]
    public void ACampaignConditionOnTheSheetsList_WhoseDefaultIsAMoment_BringsThatMomentsButton()
    {
        var withRests = Panel(new List<IRuntimeCommand>(), State(onSheet: new[] { Chill }));

        // Chill ends at the next Long Rest, a rest: the rest's button, though the table listed no rests for this creature.
        Assert.Single(withRests.FindAll(Id("rest-long-rest")));
        Assert.Empty(withRests.FindAll(Id("rest-short-rest")));
        Assert.Empty(withRests.FindAll(Id("moment-dawn")));
    }

    [Fact]
    public async Task ARestButton_OnAMonstersPanel_RaisesTheConsolesRestWithTheRestsName()
    {
        // That the console turns this into a full rest (PoolsOnly false) that ends the status is proved at the whole console, in CombatConsoleCampaignConditionTests.
        await RestButtonRaisesRestAsync();
    }

    [Theory]
    [InlineData("ru", "рассвет")]
    [InlineData("he", "עלות השחר")]
    public async Task TheBuiltInDawn_IsSaidInTheReadersLanguage_OnTheLastsOption_TheButtonAndItsName(string culture, string word)
    {
        Services.AddSingleton(Codex.Localization.Localizer.For(culture));
        var sent = new List<IRuntimeCommand>();
        var cut = Panel(sent, State(new[] { Held("Dazzled", new EffectEnd("dawn")) }), system: System().Localize(culture));

        Pick(cut, "Dazzled");
        var option = cut.FindAll("#lasts-a1 option").Single(o => o.GetAttribute("value") == "moment:dawn");
        var button = cut.Find(Id("moment-dawn"));

        Assert.Contains(word, option.TextContent);
        Assert.DoesNotContain("dawn", option.TextContent);
        Assert.Contains(word, button.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dawn", button.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(word, button.GetAttribute("aria-label"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("⁨Goblin⁩", button.GetAttribute("aria-label"));
        Assert.Contains("⁨", button.GetAttribute("aria-label")!.Replace("⁨Goblin⁩", string.Empty)); // the moment's word is isolated too
        await button.ClickAsync(new());
        Assert.Equal("dawn", Assert.IsType<MomentCommand>(Assert.Single(sent)).Moment);
    }

    private async Task RestButtonRaisesRestAsync()
    {
        var rested = new List<string>();
        var actor = new ActorDocument { Id = "a1", Name = "Goblin", Kind = ActorKind.Monster, Sheet = new Dictionary<string, object> { ["HP"] = 7L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(), new Dictionary<string, ActorStateSnapshot> { ["a1"] = State(new[] { Held(Chill, new EffectEnd("Long Rest")) }) });
        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Goblin")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, System()).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Rests, new[] { "Short Rest", "Long Rest" })
            .Add(x => x.Send, _ => Task.CompletedTask)
            .Add(x => x.OnRest, EventCallback.Factory.Create<string>(this, rest => rested.Add(rest))));

        await cut.Find(Id("rest-long-rest")).ClickAsync(new());

        Assert.Equal(new[] { "Long Rest" }, rested);
    }
}
