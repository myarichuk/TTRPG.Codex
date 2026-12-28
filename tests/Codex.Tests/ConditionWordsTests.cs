using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Components.Campaign;

namespace Codex.Tests;

/// <summary>
/// CC6 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (7.2): <see cref="ConditionWords"/> writes a campaign condition's effects and ending in words, as plain data, from the localized
/// merged definition and the reader's language. Also the picker's list (<see cref="ConditionLines.Options"/>, <see cref="ConditionLines.Canonical"/>, <see cref="ConditionLines.Known"/>)
/// and the Library's <c>?name=</c> entry. The real srd5e definition with campaign conditions added by <see cref="SystemDefinition.WithCampaignConditions"/>.
/// </summary>
public class ConditionWordsTests
{
    private const string Chill = "Otherworldly chill";
    private const string Curse = "Fairy curse";
    private const string Homesick = "Homesick";
    private const string Wight = "Wight's grip";

    private static ModifierDefinition Mod(string target, string amount, string? type = null) => new() { Target = target, Amount = amount, Type = type };

    private static (CampaignConditionDefinition, ConditionEffectDefinition) Entry(string name, ConditionEnding? ends, ConditionEffectDefinition? effect = null, string? description = null) =>
        (new CampaignConditionDefinition { EntryId = name.ToLowerInvariant().Replace(' ', '-'), Name = name, Ends = ends, Description = description }, effect ?? new ConditionEffectDefinition());

    private static SystemDefinition Merged() =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[]
        {
            Entry(Homesick, null, description: "You think of home at every turn."),
            Entry(Chill, new ConditionEnding { Moment = "Long Rest" }, new ConditionEffectDefinition { Modifiers = { Mod("armorClass", "-2", "status"), Mod("speed", "-10") } }, "A wight's touch."),
            Entry(Curse, null, new ConditionEffectDefinition
            {
                Modifiers = { Mod("armorClass", "-value", "status") },
                Value = new ConditionValueDefinition { Max = "3", Decrease = new ConditionDecreaseDefinition { On = "Long Rest", By = 1 } },
                Implies = { new ConditionImplication { Condition = "Charmed" } }
            }),
            Entry(Wight, new ConditionEnding { Moment = "Long Rest", Times = 3 }),
            Entry("Burning cold", new ConditionEnding { Rounds = 2, Turn = "end" })
        });

    private static string Plain(string text) => text.Replace("⁨", string.Empty).Replace("⁩", string.Empty).Replace("⁦", string.Empty);

    private static string Label(SystemDefinition system, string target) => ConditionWords.VocabularyOf(system).Targets.First(t => t.Key == target).Label;

    // ---- The picker's list ----

    [Fact]
    public void TheOptions_ListCampaignConditionsLast_EachLabelled_AndAValuedOneOnlyOnce()
    {
        var system = Merged();

        var options = ConditionLines.Options(system, null, "Spell effects", (name, level) => $"{name} {level}", "Campaign condition");

        var campaign = options.Where(o => o.Campaign).Select(o => o.Name).ToList();
        Assert.Equal(new[] { Homesick, Chill, Curse, Wight, "Burning cold" }.OrderBy(n => n), campaign.OrderBy(n => n));
        Assert.All(options.Where(o => o.Campaign), o => Assert.EndsWith("(Campaign condition)", o.Value));
        // After every book condition and every spell effect.
        var firstCampaign = options.ToList().FindIndex(o => o.Campaign);
        Assert.DoesNotContain(options.Skip(firstCampaign), o => !o.Campaign);
        Assert.Contains(options.Take(firstCampaign), o => o.SpellEffect);
        Assert.Equal(1, options.Count(o => o.Name == Curse));
        // The book's own entries carry no such label.
        Assert.DoesNotContain(options.Where(o => !o.Campaign), o => o.Value.Contains("Campaign condition"));
    }

    [Fact]
    public void Canonical_MatchesACampaignConditionsName_AnyCase_AndKnownSaysSo()
    {
        var system = Merged();

        Assert.Equal(Chill, ConditionLines.Canonical(system, "  otherworldly CHILL "));
        Assert.True(ConditionLines.Known(system, "fairy curse"));
        Assert.True(ConditionLines.Known(system, "Prone"));
        Assert.False(ConditionLines.Known(system, "Marked by the hunter"));
        Assert.False(ConditionLines.Known(system, "   "));
        Assert.Equal("Marked by the hunter", ConditionLines.Canonical(system, " Marked by the hunter "));
    }

    // ---- The library link's name ----

    [Fact]
    public void TheLibrarysNameQuery_FillsTheNewEntrysName_TrimmedAndCut()
    {
        var campaign = new CampaignDocument { Id = "camp-1", SystemId = "srd5e" };

        var named = LibrarySection.NewEntry(campaign, "condition", "u1", "  Marked by the hunter ");
        var blank = LibrarySection.NewEntry(campaign, "condition", "u1", null);
        var long120 = LibrarySection.NewEntry(campaign, "condition", "u1", new string('x', 200));

        Assert.Equal("Marked by the hunter", named.Name);
        Assert.Equal(("camp-1", "srd5e", "condition", "u1"), (named.CampaignId, named.SystemId, named.Type, named.AuthorUserId));
        Assert.Equal(string.Empty, blank.Name);
        Assert.Equal(120, long120.Name.Length);
    }

    [Fact]
    public void TheNameCut_NeverSplitsASurrogatePairOrALetterWithItsMarks()
    {
        var campaign = new CampaignDocument { Id = "camp-1", SystemId = "srd5e" };
        var emoji = "\U0001F409"; // two UTF-16 units
        var pairAtTheEdge = new string('x', 119) + emoji + "tail";
        var marked = new string('x', 119) + "é" + "tail"; // e + combining acute: one letter, two units

        var cutPair = LibrarySection.NewEntry(campaign, "condition", "u1", pairAtTheEdge).Name;
        var cutMarked = LibrarySection.NewEntry(campaign, "condition", "u1", marked).Name;

        Assert.Equal(new string('x', 119), cutPair);
        Assert.Equal(new string('x', 119), cutMarked);
        Assert.All(new[] { cutPair, cutMarked }, name => Assert.False(name.Length > 0 && char.IsHighSurrogate(name[^1])));
        Assert.Equal(emoji + emoji, LibrarySection.CutTo(emoji + emoji + emoji, 4));
        Assert.Equal("short", LibrarySection.CutTo("short", 120));
    }

    // ---- The lines, in English ----

    [Fact]
    public void Effects_ReadAsModifiersWithTheirTargetLabelsAndTypes_AndImplies()
    {
        var system = Merged();

        var chill = ConditionWords.Lines(Localizer.For("en"), system, Chill)!;
        var curse = ConditionWords.Lines(Localizer.For("en"), system, Curse)!;

        Assert.Equal(new[] { $"{Label(system, "armorClass")} −2 (status)", $"{Label(system, "speed")} −10" }, chill.Effects);
        Assert.Equal("A wight's touch.", chill.Description);
        Assert.Contains($"{Label(system, "armorClass")} −1 for each step of its value (status)", curse.Effects);
        Assert.Contains("Its value goes up to 3", curse.Effects);
        Assert.Contains("Brings Charmed", curse.Effects);
    }

    [Fact]
    public void AModifierType_IsSaidByItsKey_EvenWhenAnUnrelatedValueLabelUsesTheSameWord()
    {
        var system = Merged();
        // A system's value labels translate its own words ("Long Rest"), not modifier types: a label for "status" (fitd-srd has one) must not become the type's name.
        system.ValueLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["status"] = "состояние" };

        var chill = ConditionWords.Lines(Localizer.For("ru"), system, Chill)!;

        Assert.Contains("(status)", chill.Effects[0]);
        Assert.DoesNotContain("состояние", chill.Effects[0]);
    }

    [Fact]
    public void AValuedConditionHeldAtALevel_SaysTheAmountAtThatLevel()
    {
        var system = Merged();

        var held = ConditionWords.Lines(Localizer.For("en"), system, Curse, value: 2)!;

        Assert.Contains($"{Label(system, "armorClass")} −2 (status)", held.Effects);
    }

    [Fact]
    public void ATextOnlyCondition_HasNoEffects_AndLastsUntilRemoved_AndABookNameHasNoLines()
    {
        var system = Merged();

        var homesick = ConditionWords.Lines(Localizer.For("en"), system, Homesick)!;

        Assert.Empty(homesick.Effects);
        Assert.Equal("Until removed", homesick.Ending);
        Assert.Equal("You think of home at every turn.", homesick.Description);
        Assert.Null(ConditionWords.Lines(Localizer.For("en"), system, "Prone"));
        Assert.Null(ConditionWords.Lines(Localizer.For("en"), null, Homesick));
    }

    [Fact]
    public void EachEndingKind_ReadsAsItsOwnSentence()
    {
        var system = Merged();
        var en = Localizer.For("en");
        string Ending(string name, LiveEnding? live = null, bool onSheet = false, int? value = null) => Plain(ConditionWords.Lines(en, system, name, value, live, "Ash", onSheet)!.Ending);

        Assert.Equal("3 rounds left", Ending(Homesick, new LiveEnding(3, EffectExpiry.EndOfTurn, null)));
        Assert.Equal("1 round left", Ending(Homesick, new LiveEnding(1, EffectExpiry.EndOfTurn, null)));
        Assert.Equal("Until removed", Ending(Homesick, new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, null)));
        // A status that waits for a moment is indefinite in rounds, and never reads "until removed".
        Assert.Equal("It lasts until Ash's next Long Rest.", Ending(Chill, new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest"))));
        Assert.Equal("It lasts until Ash's Long Rest, which must come 3 more times.", Ending(Wight, new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest", 3))));
        Assert.Equal("It lasts until Ash's next Long Rest.", Ending(Chill, onSheet: true));
        Assert.Equal("Steps down by 1 at Long Rest", Ending(Curse, value: 2));
        // The entry's own rounds, away from a creature (the Library); a sheet's list keeps no count of rounds.
        Assert.Equal("2 rounds, ends at the end of the turn", Ending("Burning cold"));
        Assert.Equal("Until removed", Ending("Burning cold", onSheet: true));
    }

    [Fact]
    public void ADeclaredMoment_IsNamedByTheSystemsLabel_AndATurnDecreaseByItsTurn()
    {
        var four = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml")).WithCampaignConditions(new[]
        {
            Entry(Curse, null, new ConditionEffectDefinition { Value = new ConditionValueDefinition { Max = "3", Decrease = new ConditionDecreaseDefinition { On = "dailyPrep", By = 1 } } }),
            Entry("Flicker", null, new ConditionEffectDefinition { Value = new ConditionValueDefinition { Max = "3", Decrease = new ConditionDecreaseDefinition { On = "turnEnd", By = 2 } } })
        });
        var en = Localizer.For("en");

        Assert.Equal("Steps down by 1 at Daily preparations", Plain(ConditionWords.Lines(en, four, Curse)!.Ending));
        Assert.Equal("Steps down by 2 at the end of each turn", ConditionWords.Lines(en, four, "Flicker")!.Ending);
        Assert.Equal("It lasts until ⁨Ash⁩'s next ⁨Daily preparations⁩.", ConditionWords.Moment(en, four, "Ash", "dailyPrep", 1));
    }

    [Theory]
    [InlineData("en", "dawn")]
    [InlineData("ru", "рассвет")]
    [InlineData("he", "עלות השחר")]
    public void TheBuiltInDawn_IsSaidInTheReadersLanguage_NotAsItsKey(string culture, string word)
    {
        var system = Merged().Localize(culture);
        var words = Localizer.For(culture);

        Assert.Equal(word, ConditionWords.MomentLabel(words, system, "dawn"));
        Assert.Equal("⁨" + word + "⁩", ConditionWords.MomentIsolated(words, system, "dawn"));
        Assert.Contains(word, ConditionWords.Moment(words, system, "Ash", "dawn", 1));
        if (culture != "en") Assert.DoesNotContain("dawn", ConditionWords.Moment(words, system, "Ash", "dawn", 1));
    }

    [Fact]
    public void OfTwoStatusesOfOneName_TheChipTellsTheOneWithAMoment_ThenTheMostRoundsLeft()
    {
        EffectSnapshot Status(int rounds, EffectEnd? ends = null) => new("Dazzled", "a1", rounds, EffectExpiry.EndOfTurn, EndsAt: ends);
        var plain = Status(5);
        var longer = Status(9);
        var moment = Status(ActiveEffect.Indefinite, new EffectEnd("dawn"));
        var forever = Status(ActiveEffect.Indefinite);

        Assert.Same(moment, LiveEnding.Best(new[] { plain, moment, longer }));
        Assert.Same(longer, LiveEnding.Best(new[] { plain, longer, forever }));
        Assert.Same(plain, LiveEnding.Best(new[] { forever, plain }));
    }

    // ---- The same lines in Russian and Hebrew ----

    [Theory]
    [InlineData("ru")]
    [InlineData("he")]
    public void TheLines_AreWrittenInTheReadersLanguage_WithTheCreatureNamedAndNoKeyLeftBare(string culture)
    {
        var system = Merged().Localize(culture);
        var words = Localizer.For(culture);
        var restLabel = ConditionWords.MomentIsolated(words, system, "Long Rest");

        var chill = ConditionWords.Lines(words, system, Chill, live: new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest")), creature: "Ash")!;
        var wight = ConditionWords.Lines(words, system, Wight, live: new LiveEnding(ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, new EffectEnd("Long Rest", 3)), creature: "Ash")!;
        var curse = ConditionWords.Lines(words, system, Curse)!;
        var rounds = ConditionWords.Lines(words, system, Homesick, live: new LiveEnding(2, EffectExpiry.EndOfTurn, null))!;

        // The moment line is the log's own words (Event.Status.UntilMoment), with the creature isolated and the rest named as the system names it for this reader.
        Assert.Equal(words["Event.Status.UntilMoment", "⁨Ash⁩", restLabel], chill.Ending);
        Assert.Equal(words["Event.Status.UntilMomentTimes", "⁨Ash⁩", restLabel, 3], wight.Ending);
        Assert.NotEqual(Localizer.For("en")["Event.Status.UntilMoment", "⁨Ash⁩", restLabel], chill.Ending);
        // Effects: both modifiers with the localized target labels, the value line, "brings", and the step-down ending.
        Assert.Equal(2, chill.Effects.Count);
        Assert.Contains(Label(system, "armorClass"), chill.Effects[0]);
        Assert.Contains("(status)", chill.Effects[0]);
        Assert.Contains(system.DisplayCondition("Charmed"), curse.Effects.Last());
        Assert.Equal(3, curse.Effects.Count);
        Assert.Equal(words["Combat.Words.StepsDown", Bidi.Ltr("1", words.Culture), restLabel], curse.Ending);
        Assert.Equal(words["Combat.Words.RoundsLeft", 2], rounds.Ending);
        Assert.DoesNotContain(new[] { chill.Ending, wight.Ending, curse.Ending, rounds.Ending }.Concat(chill.Effects).Concat(curse.Effects), line => line.StartsWith("Combat.") || line.StartsWith("Event."));
        Assert.Equal("You think of home at every turn.", ConditionWords.Lines(words, system, Homesick)!.Description);
    }

    [Fact]
    public void Russian_PutsTheWordsBeforeTheNumber_AndAgreesTheRoundsWithIt()
    {
        var system = Merged().Localize("ru");
        var ru = Localizer.For("ru");
        string Rounds(int n) => ConditionWords.Lines(ru, system, Homesick, live: new LiveEnding(n, EffectExpiry.EndOfTurn, null))!.Ending;

        Assert.Equal("Осталось: 1 раунд", Rounds(1));
        Assert.Equal("Осталось: 2 раунда", Rounds(2));
        Assert.Equal("Осталось: 5 раундов", Rounds(5));
        Assert.Equal("Осталось: 21 раунд", Rounds(21));
    }

    [Fact]
    public void Hebrew_AgreesTheRoundsAndNeverGluesAPrefixToAPlaceholder()
    {
        var system = Merged().Localize("he");
        var he = Localizer.For("he");
        string Rounds(int n) => Plain(ConditionWords.Lines(he, system, Homesick, live: new LiveEnding(n, EffectExpiry.EndOfTurn, null))!.Ending);

        Assert.Equal("נותר סבב אחד", Rounds(1));
        Assert.Equal("נותרו שני סבבים", Rounds(2));
        Assert.Equal("נותרו 5 סבבים", Rounds(5));
    }
}
