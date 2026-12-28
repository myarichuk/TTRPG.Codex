using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>
/// CC6 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (7.2, 7.3, 4.2): the chip's card. A campaign condition's chip has a details button that opens its card in place (a disclosure:
/// <c>aria-expanded</c>, <c>aria-controls</c>, Escape closes); a book chip has none. The card holds the description, the effects in words, the ending and the reason, all from the
/// merged definition the page holds, and names the creature as the viewer is shown it. A status with an ending is never "until removed", on any chip.
/// </summary>
public class ConditionCardTests : ComponentTestBase
{
    private const string Chill = "Otherworldly chill";
    private const string Curse = "Fairy curse";
    private const string Secret = "The wight is the mayor.";

    public ConditionCardTests()
    {
        var registry = new ContentRegistry();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, null!, null!));
    }

    private static ModifierDefinition Mod(string target, string amount, string? type = null) => new() { Target = target, Amount = amount, Type = type };

    private static SystemDefinition System(string? chillText = null) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[]
        {
            (new CampaignConditionDefinition { EntryId = "chill", Name = Chill, Ends = new ConditionEnding { Moment = "Long Rest" }, Description = chillText ?? "A **wight's** touch." },
                new ConditionEffectDefinition { Modifiers = { Mod("armorClass", "-2", "status"), Mod("speed", "-10") }, Implies = { new ConditionImplication { Condition = "Charmed" } } }),
            (new CampaignConditionDefinition { EntryId = "fairy-curse", Name = Curse },
                new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = CampaignConditions.KeyOf("fairy-curse"), Max = "3", Decrease = new ConditionDecreaseDefinition { On = "Long Rest", By = 1 } }, Modifiers = { Mod("armorClass", "-value") } })
        });

    private static EffectSnapshot Held(string name, int rounds = ActiveEffect.Indefinite, EffectEnd? ends = null, string? reason = null) =>
        new(name, "ash", rounds, EffectExpiry.EndOfTurn, Reason: reason, EndsAt: ends);

    private static ActorStateSnapshot State(IEnumerable<EffectSnapshot>? effects = null, IReadOnlyList<string>? onSheet = null, IReadOnlyDictionary<string, int>? pools = null) =>
        new(pools ?? new Dictionary<string, int>(), (effects ?? Array.Empty<EffectSnapshot>()).ToArray(), SheetConditions: onSheet);

    private IRenderedComponent<InitiativeRow> Row(SystemDefinition system, ActorStateSnapshot state, bool dm = true, string name = "Ash", ActorDocument? doc = null) => Render<InitiativeRow>(p => p
        .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
        .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
        .Add(x => x.Name, doc?.Name ?? name)
        .Add(x => x.Actor, doc ?? new ActorDocument { Id = "ash", Name = name, Sheet = new Dictionary<string, object> { ["armorClass"] = 15L, ["speed"] = 30L } })
        .Add(x => x.State, state).Add(x => x.Definition, system).Add(x => x.IsDm, dm));

    private IRenderedComponent<TableCard> Card(SystemDefinition system, ActorStateSnapshot state, string name = "Ash", bool dm = false, ActorDocument? doc = null) => Render<TableCard>(p => p
        .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
        .Add(x => x.Actor, doc ?? new ActorDocument { Id = "ash", Name = name, Kind = ActorKind.NonPlayerCharacter, Sheet = new Dictionary<string, object> { ["armorClass"] = 15L, ["speed"] = 30L } })
        .Add(x => x.State, state).Add(x => x.Definition, system).Add(x => x.IsDm, dm));

    /// <summary>A character with nothing equipped, no counters and no actions still has saves to roll, and the row of ability names says what it is.</summary>
    [Fact]
    public void ACardWithSavesAlone_Opens_AndNamesThem()
    {
        var actor = new ActorDocument { Id = "ash", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["str"] = 16L } };
        var cut = Render<TableCard>(p => p.Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" }).Add(x => x.Actor, actor)
            .Add(x => x.State, State()).Add(x => x.Definition, System()).Add(x => x.CanAct, true).Add(x => x.Full, true).Add(x => x.Expanded, true)
            .Add(x => x.Evaluation, new SheetRuleEngine(System(), NullEntryResolver.Instance).Evaluate(actor.Sheet)));

        var saves = cut.Find(Id("card-saves"));
        Assert.Equal("Saving throws", cut.Find("#" + saves.GetAttribute("aria-labelledby")).TextContent);
        Assert.Matches(@"[+−-]\d", cut.Find(Id("card-save-str")).GetAttribute("aria-label")!);
    }

    // ---- The disclosure ----

    [Fact]
    public void TheDetailsButton_IsADisclosure_ThatOpensTheCardInPlace_AndEscapeClosesIt()
    {
        var cut = Row(System(), State(new[] { Held(Chill, ends: new EffectEnd("Long Rest"), reason: "The wight's touch") }));
        var button = cut.Find(Id("condition-about"));

        Assert.Equal("About ⁨Otherworldly chill⁩", button.GetAttribute("aria-label"));
        Assert.Equal("false", button.GetAttribute("aria-expanded"));
        var cardId = button.GetAttribute("aria-controls");
        Assert.False(string.IsNullOrEmpty(cardId));
        Assert.True(cut.Find($"#{cardId}").HasAttribute("hidden"));
        Assert.Equal("button", button.TagName.ToLowerInvariant()); // a real button: the keyboard works

        button.Click();

        button = cut.Find(Id("condition-about"));
        Assert.Equal("true", button.GetAttribute("aria-expanded"));
        var card = cut.Find($"#{cardId}");
        Assert.False(card.HasAttribute("hidden"));
        // The description (markdown, rendered), what it does, how it ends, and why it was set.
        Assert.Contains("<strong>wight's</strong>", cut.Find(Id("condition-card-description")).InnerHtml);
        var effects = cut.FindAll(Id("condition-card-effects") + " li").Select(li => li.TextContent).ToList();
        Assert.Contains(effects, e => e.EndsWith("−2 (status)"));
        Assert.Contains(effects, e => e.EndsWith("−10"));
        Assert.Contains("Brings Charmed", effects);
        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨Long Rest⁩.", cut.Find(Id("condition-card-ending")).TextContent.Trim());
        Assert.Contains("The wight's touch", cut.Find(Id("condition-card-reason")).TextContent);

        button.KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Equal("false", cut.Find(Id("condition-about")).GetAttribute("aria-expanded"));
        Assert.True(cut.Find($"#{cardId}").HasAttribute("hidden"));
        Assert.Empty(cut.FindAll(Id("condition-card-effects")));
    }

    [Fact]
    public void EscapeFromInsideTheCard_ClosesIt_TooAndAnotherKeyDoesNot()
    {
        var cut = Row(System(), State(new[] { Held(Chill, ends: new EffectEnd("Long Rest")) }));
        cut.Find(Id("condition-about")).Click();

        cut.Find(Id("condition-card")).KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal("true", cut.Find(Id("condition-about")).GetAttribute("aria-expanded"));
        cut.Find(Id("condition-card")).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("false", cut.Find(Id("condition-about")).GetAttribute("aria-expanded"));
    }

    [Fact]
    public void ABookConditionsChip_HasNoDetailsButton_OnTheRowOrTheCard()
    {
        var state = State(new[] { Held("Poisoned", 3) });

        Assert.Empty(Row(System(), state).FindAll(Id("condition-about")));
        Assert.Empty(Card(System(), state).FindAll(Id("condition-about")));
    }

    [Fact]
    public void EachCampaignChipOnTheRowAndTheCard_GetsItsOwnButton_AndACardThatNamesItsOwnEnding()
    {
        var cut = Card(System(), State(new[] { Held(Chill, 2) }, pools: new Dictionary<string, int> { [CampaignConditions.KeyOf("fairy-curse")] = 2 }));

        var buttons = cut.FindAll(Id("condition-about"));
        Assert.Equal(2, buttons.Count);
        foreach (var button in buttons) button.Click();

        var endings = cut.FindAll(Id("condition-card-ending")).Select(e => e.TextContent.Trim()).ToList();
        Assert.Contains("2 rounds left", endings);
        Assert.Contains("Steps down by 1 at ⁨Long Rest⁩", endings);
    }

    [Fact]
    public void ACampaignConditionOnTheSheetsList_SaysItsMomentDefault_NotUntilRemoved()
    {
        var cut = Row(System(), State(onSheet: new[] { Chill }));

        var chip = Assert.Single(cut.FindAll("[data-on-sheet='true']"));
        Assert.Contains("Set on the character sheet.", chip.GetAttribute("title"));
        Assert.Contains("next ⁨Long Rest⁩", chip.GetAttribute("title"));
        Assert.DoesNotContain("Until removed", chip.GetAttribute("title"));
        cut.Find(Id("condition-about")).Click();
        Assert.Contains("next ⁨Long Rest⁩", cut.Find(Id("condition-card-ending")).TextContent);
    }

    // ---- A status with an ending is never "until removed" ----

    [Theory]
    [InlineData(Chill)]
    [InlineData("Dazzled")]
    public void ARowChip_ForAStatusWithAnEnding_NamesTheMoment_AndNeverSaysUntilRemoved(string name)
    {
        var cut = Row(System(), State(new[] { Held(name, ends: new EffectEnd("dawn")) }));

        var title = cut.Find("[data-effect-id]").GetAttribute("title");

        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨dawn⁩.", title);
        Assert.DoesNotContain("Until removed", title);
    }

    [Fact]
    public void ARowChip_WithNoEndingAtAll_StillSaysUntilRemoved_AndOneWithRoundsSaysThose()
    {
        var cut = Row(System(), State(new[] { Held("Dazzled"), Held("Blinded", 2) }));

        Assert.Equal("Until removed", cut.Find("[data-effect-id='Dazzled']").GetAttribute("title"));
        Assert.Contains("2 rounds", cut.Find("[data-effect-id='Blinded']").GetAttribute("title"));
    }

    [Fact]
    public void TheTableCardsChip_NamesTheMoment_InItsTooltip_AndTheCardNeverSaysUntilRemoved()
    {
        var cut = Card(System(), State(new[] { Held(Chill, ends: new EffectEnd("Long Rest", 3)), Held("Dazzled", ends: new EffectEnd("dawn")) }));

        var chips = cut.FindAll(Id("table-card-condition"));

        Assert.Contains(chips, c => c.GetAttribute("title") == "It lasts until ⁨Ash⁩'s ⁨Long Rest⁩, which must come 3 more times.");
        Assert.Contains(chips, c => c.GetAttribute("title") == "It lasts until ⁨Ash⁩'s next ⁨dawn⁩.");
        cut.Find(Id("condition-about")).Click();
        Assert.Equal("It lasts until ⁨Ash⁩'s ⁨Long Rest⁩, which must come 3 more times.", cut.Find(Id("condition-card-ending")).TextContent.Trim());
    }

    // ---- The sheet page's list ----

    [Fact]
    public void TheSheetsList_TakesTheStatusEndingFromTheMapBesideIt()
    {
        var system = System();
        var lines = ConditionLines.Holding(system, new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { Chill, "Dazzled" } }, null);
        var endings = new Dictionary<string, LiveEnding>(StringComparer.OrdinalIgnoreCase)
        {
            [Chill] = new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest")),
            ["Dazzled"] = new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("dawn"))
        };

        var cut = Render<SheetConditionList>(p => p.Add(x => x.Definition, system).Add(x => x.Lines, lines).Add(x => x.Endings, endings).Add(x => x.ActorName, "Ash"));

        var chips = cut.FindAll(Id("sheet-condition"));
        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨Long Rest⁩.", chips.Single(c => c.GetAttribute("data-condition") == Chill).GetAttribute("title"));
        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨dawn⁩.", chips.Single(c => c.GetAttribute("data-condition") == "Dazzled").GetAttribute("title"));
        Assert.Single(cut.FindAll(Id("condition-about"))); // the book condition has no card
        cut.Find(Id("condition-about")).Click();
        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨Long Rest⁩.", cut.Find(Id("condition-card-ending")).TextContent.Trim());
    }

    [Fact]
    public void ANameOnlyOnTheSheetsList_SaysItsDefault_AndHasNoEndingMapEntry()
    {
        var system = System();
        var lines = ConditionLines.Holding(system, new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { Chill } }, null);

        var cut = Render<SheetConditionList>(p => p.Add(x => x.Definition, system).Add(x => x.Lines, lines).Add(x => x.ActorName, "Ash"));
        cut.Find(Id("condition-about")).Click();

        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨Long Rest⁩.", cut.Find(Id("condition-card-ending")).TextContent.Trim());
    }

    // ---- CC10's accessibility pass: what a chip says is on the chip, not only in its tooltip ----

    [Fact]
    public void ABookConditionsMomentEnding_IsSaidOnTheChipItself_OnTheRowAndTheCard_NotOnlyInItsTooltip()
    {
        var system = System();
        var state = State(new[] { Held("Prone", ends: new EffectEnd("Long Rest"), reason: "Tripped on the stairs"), Held(Chill, ends: new EffectEnd("Long Rest")) });

        foreach (var chips in new[]
                 {
                     Row(system, state).FindAll("[data-testid='condition-badge']"),
                     Card(system, state).FindAll("[data-testid='table-card-condition']")
                 })
        {
            var book = chips.Single(c => c.TextContent.Contains("Tripped on the stairs"));
            var ending = Assert.Single(book.QuerySelectorAll("[data-testid='condition-ending']"));
            Assert.Contains("Long Rest", ending.TextContent);
            // The reason is named for a screen reader, in words before the reason itself.
            var reason = Assert.Single(book.QuerySelectorAll(".cond-reason"));
            Assert.Equal("Reason:", reason.QuerySelector(".visually-hidden")!.TextContent.Trim());
            Assert.Contains("Tripped on the stairs", reason.TextContent);
            // A campaign condition's ending is in its card; the chip does not say it twice.
            var campaign = chips.Single(c => c.QuerySelector("[data-testid='condition-about']") != null && c.TextContent.Contains(Chill));
            Assert.Empty(campaign.QuerySelectorAll("[data-testid='condition-ending']"));
        }
    }

    [Fact]
    public void TheSheetsChip_SaysABookConditionsEndingAndItsReasonAsText()
    {
        var system = System();
        var sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Prone" } };
        SheetConditions.SetReason(sheet, "Prone", "Tripped on the stairs");
        var lines = ConditionLines.Holding(system, sheet, null);
        var endings = new Dictionary<string, LiveEnding>(StringComparer.OrdinalIgnoreCase) { ["Prone"] = new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest")) };

        var cut = Render<SheetConditionList>(p => p.Add(x => x.Definition, system).Add(x => x.Lines, lines).Add(x => x.Endings, endings).Add(x => x.ActorName, "Ash"));

        Assert.Contains("Long Rest", cut.Find(Id("condition-ending")).TextContent);
        var reason = cut.Find(Id("condition-reason"));
        Assert.Equal("Reason:", reason.QuerySelector(".visually-hidden")!.TextContent.Trim());
        Assert.Contains("Tripped on the stairs", reason.TextContent);
    }

    // ---- What the player sees ----

    [Fact]
    public void APlayersCard_ShowsNoGmSecret_AndNamesAMaskedCreatureAsThePlayerIsShownIt()
    {
        // The service strips a secret block before it merges; even a definition that kept one is rendered as a player reads it.
        var text = $"A wight's touch.\n\n:::dm\n{Secret}\n:::\n\nIt itches.";
        var system = System(text);

        // What a player is given of an NPC the GM keeps unidentified: the repository's own mask, not a name typed into the test.
        var real = new ActorDocument { Id = "ash", CampaignId = "camp-1", Name = "Vorrek", PublicName = "A hooded stranger", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Unknown,
            Sheet = new Dictionary<string, object> { ["armorClass"] = 15L } };
        var masked = ActorRepository.Mask(real);
        Assert.Equal("Vorrek", real.Name);
        Assert.Equal("A hooded stranger", masked.Name);
        var state = State(new[] { Held(Chill, ends: new EffectEnd("Long Rest"), reason: "Seen at the docks") });

        Check(Row(system, state, dm: false, doc: masked));
        Check(Card(system, state, dm: false, doc: masked));

        void Check<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent
        {
            cut.Find(Id("condition-about")).Click();

            var markup = cut.Markup;
            var card = cut.Find(Id("condition-card"));
            Assert.DoesNotContain(Secret, card.TextContent);
            Assert.DoesNotContain(Secret, markup);
            Assert.Contains("It itches.", card.TextContent);
            Assert.Contains("⁨A hooded stranger⁩'s next ⁨Long Rest⁩", cut.Find(Id("condition-card-ending")).TextContent);
            Assert.Contains("A hooded stranger", markup);
            Assert.DoesNotContain("Vorrek", markup); // the NPC's real name is on no part of the player's chip or card
        }
    }

    [Fact]
    public void TheCard_ReadsOnlyTheDefinitionItWasGiven_ADefinitionWithoutTheCampaignConditionHasNoCard()
    {
        var bare = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

        var cut = Row(bare, State(new[] { Held(Chill, ends: new EffectEnd("Long Rest")) }));

        Assert.Empty(cut.FindAll(Id("condition-about")));
    }

    [Fact]
    public void TheCardsLines_AreInTheReadersLanguage()
    {
        Services.AddSingleton(Localizer.For("ru"));
        var system = System().Localize("ru");

        var cut = Render<ConditionCard>(p => p.Add(x => x.Definition, system).Add(x => x.Condition, Chill)
            .Add(x => x.Live, new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest"))).Add(x => x.Creature, "Эш"));
        cut.Find(Id("condition-about")).Click();

        Assert.StartsWith("О состоянии: ", cut.Find(Id("condition-about")).GetAttribute("aria-label")!.Replace("⁨", string.Empty));
        Assert.Equal(Localizer.For("ru")["Event.Status.UntilMoment", "⁨Эш⁩", ConditionWords.MomentIsolated(Localizer.For("ru"), system, "Long Rest")], cut.Find(Id("condition-card-ending")).TextContent.Trim());
    }
}
