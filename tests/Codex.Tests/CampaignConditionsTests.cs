using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>CC2 of docs/CAMPAIGN_CONDITIONS_DESIGN.md: the <c>campaignConditions</c> flag, <see cref="CampaignConditions.Read"/>, <see cref="CampaignConditions.Check"/>,
/// <see cref="CampaignConditions.Merge"/> and <see cref="ConditionVocabulary"/>, on the shipped srd5e and four-degrees systems.</summary>
public class CampaignConditionsTests
{
    private static SystemDefinition Shipped(string id) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    private sealed class NoEntries : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => null;
        public IEnumerable<ContentEntry> Candidates(string type) => Enumerable.Empty<ContentEntry>();
    }

    private static Dictionary<string, object> Map(params (string Key, object Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static List<object> Items(params object[] items) => items.ToList();

    private static ContentEntry Condition(string id, string name, params (string Key, object Value)[] properties) => new()
    {
        Id = id, Name = name, Type = "condition", PackId = "homebrew:camp-1", SystemId = "x", Description = $"{name.Trim()}, as the table reads it.",
        Properties = Map(properties)
    };

    private static (string, object) Modifiers(params Dictionary<string, object>[] modifiers) => ("modifiers", modifiers.Cast<object>().ToList());

    private static Dictionary<string, object> Modifier(string target, object amount, string? type = null) =>
        type == null ? Map(("target", target), ("amount", amount)) : Map(("target", target), ("amount", amount), ("type", type));

    private static string[] Keys(IEnumerable<CampaignConditionProblem> problems) => problems.Select(p => p.Key).ToArray();

    // ---- The flag ----

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void TheShippedSystems_MarkTheirOneConditionType(string id)
    {
        var system = Shipped(id);

        Assert.Equal("condition", Assert.Single(system.EntityTypes, t => t.CampaignConditions).Type);
        Assert.Equal("condition", CampaignConditions.TypeOf(system)!.Type);
        Assert.Empty(system.CampaignConditions);
        Assert.Empty(SystemDefinitionLoader.Validate(system));

        // The localized copy keeps it, as it keeps Hazard.
        Assert.True(system.Localize("ru").EntityTypes.Single(t => t.Type == "condition").CampaignConditions);
    }

    [Fact]
    public void ASystemWithNoConditionType_HasNoCampaignConditions()
    {
        var fitd = Shipped("fitd-srd");
        Assert.Null(CampaignConditions.TypeOf(fitd));
        var (merged, leftOut) = CampaignConditions.Merge(fitd, new[] { Condition("a", "Homesick") });
        Assert.Same(fitd, merged);
        Assert.Empty(leftOut);
    }

    private static string[] Errors(string yaml) => SystemDefinitionLoader.ErrorsOf(Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse("id: t\nname: T\n" + yaml))).ToArray();

    [Fact]
    public void TheLoader_RefusesTwoTypesWithTheFlag_ACreatureTypeWithIt_AndAFieldNamedForAReservedKey()
    {
        Assert.Contains(Errors("""
            entityTypes:
              - { type: condition, label: Condition, campaignConditions: true }
              - { type: curse, label: Curse, campaignConditions: true }
            """), e => e.Contains("'condition', 'curse' all have campaignConditions"));

        Assert.Contains(Errors("""
            entityTypes:
              - { type: monster, label: Monster, actorBlueprint: true, campaignConditions: true }
            """), e => e.Contains("'monster' is both an actorBlueprint and has campaignConditions"));

        var errors = Errors("""
            entityTypes:
              - type: condition
                label: Condition
                campaignConditions: true
                fields:
                  - { key: modifiers, label: Modifiers, type: Text }
                  - { key: ends, label: Ends, type: Text }
                  - { key: notes, label: Notes, type: Text }
            """);
        Assert.Contains(errors, e => e.Contains("keep 'modifiers' for the condition itself"));
        Assert.Contains(errors, e => e.Contains("keep 'ends' for the condition itself"));
        Assert.DoesNotContain(errors, e => e.Contains("'notes'"));
    }

    [Fact]
    public void TheHomebrewPrefix_IsThePersistenceOne()
    {
        Assert.Equal(HomebrewEntryDocument.PackIdPrefix, CampaignConditions.HomebrewPackPrefix);
        var document = new HomebrewEntryDocument { CampaignId = "camp-1", EntryId = "x", Type = "condition", Name = "X" };
        Assert.True(CampaignConditions.IsHomebrew(document.ToEntry()));
    }

    // ---- Read ----

    [Fact]
    public void Read_ATextOnlyCondition_HasNoEffectsAndNoEnding()
    {
        var read = CampaignConditions.Read(Condition("homesick", "  Homesick "));

        Assert.Empty(read.Problems);
        Assert.Empty(read.Effect.Modifiers);
        Assert.Null(read.Effect.Value);
        Assert.Empty(read.Effect.Implies);
        Assert.Equal(("homesick", "Homesick"), (read.Definition.EntryId, read.Definition.Name));
        Assert.Equal("Homesick, as the table reads it.", read.Definition.Description);
        Assert.Null(read.Definition.Ends);
    }

    [Fact]
    public void Read_ModifiersAndAMomentEnding()
    {
        var read = CampaignConditions.Read(Condition("chill", "Otherworldly chill",
            Modifiers(Modifier("save", -1L, "status"), Modifier("speed", -10L)),
            ("ends", Map(("moment", "Long Rest")))));

        Assert.Empty(read.Problems);
        Assert.Equal(new[] { "save", "speed" }, read.Effect.Modifiers.Select(m => m.Target));
        Assert.Equal(new[] { "-1", "-10" }, read.Effect.Modifiers.Select(m => m.Amount));
        Assert.Equal(new[] { "status", null }, read.Effect.Modifiers.Select(m => m.Type));
        Assert.Equal("Long Rest", read.Definition.Ends!.Moment);
        Assert.Null(read.Definition.Ends.Rounds);
    }

    [Fact]
    public void Read_AValueWithADecrease_AndImpliesAsANameAndAsAMap()
    {
        var read = CampaignConditions.Read(Condition("curse", "Fairy curse",
            ("value", Map(("max", 3L), ("decrease", Map(("on", "Long Rest"), ("by", 2L))))),
            ("implies", Items("Charmed", Map(("condition", "Frightened"), ("value", "value"), ("stays", false)), Map(("condition", "Prone"), ("stays", true))))));

        Assert.Empty(read.Problems);
        var value = read.Effect.Value!;
        Assert.Equal(("3", "Long Rest", 2), (value.Max, value.Decrease!.On, value.Decrease.By));
        Assert.Null(value.Key);
        Assert.Equal(new[] { "Charmed", "Frightened", "Prone" }, read.Effect.Implies.Select(i => i.Condition));
        Assert.Equal(new[] { null, "value", null }, read.Effect.Implies.Select(i => i.Value));
        Assert.Equal(new[] { false, false, true }, read.Effect.Implies.Select(i => i.Stays));

        // One name alone, and an empty value, are read too.
        var alone = CampaignConditions.Read(Condition("a", "A", ("implies", "Charmed"), ("value", Map())));
        Assert.Equal("Charmed", Assert.Single(alone.Effect.Implies).Condition);
        Assert.NotNull(alone.Effect.Value);
        Assert.Null(alone.Effect.Value.Max);
    }

    [Fact]
    public void Read_EveryKindOfEnding()
    {
        ConditionEnding? Ends(object ends) => CampaignConditions.Read(Condition("a", "A", ("ends", ends))).Definition.Ends;

        var rounds = Ends(Map(("rounds", 3L), ("turn", "Start")))!;
        Assert.Equal((3, "start", null), (rounds.Rounds, rounds.Turn, rounds.Moment));
        var turnDefault = Ends(Map(("rounds", 2L)))!;
        Assert.Equal((2, "end"), (turnDefault.Rounds, turnDefault.Turn));
        Assert.Equal("dailyPrep", Ends(Map(("moment", "dailyPrep")))!.Moment);

        // A date is not built: it is a problem with its own message, and no ending is left.
        var date = CampaignConditions.Read(Condition("a", "A", ("ends", Map(("date", "1st of Frost")))));
        Assert.Equal(CampaignConditionProblems.EndsDate, Assert.Single(date.Problems).Key);
        Assert.Null(date.Definition.Ends);
        Assert.Equal(CampaignConditionProblems.EndsDate, Assert.Single(CampaignConditions.Read(Condition("a", "A", ("ends", Map(("days", 7L))))).Problems).Key);
        Assert.Equal(CampaignConditionProblems.EndsShape, Assert.Single(CampaignConditions.Read(Condition("a", "A", ("ends", "Long Rest"))).Problems).Key);
    }

    // ---- Check ----

    private static IReadOnlyList<CampaignConditionProblem> Check(string system, ContentEntry entry) => CampaignConditions.Check(Shipped(system), entry);

    [Fact]
    public void Check_AGoodCondition_HasNoProblems_OnEachShippedSystem()
    {
        Assert.Empty(Check("srd5e", Condition("homesick", "Homesick")));
        Assert.Empty(Check("srd5e", Condition("chill", "Otherworldly chill", Modifiers(Modifier("save", -1L), Modifier("speed", -10L)), ("ends", Map(("moment", "Long Rest"))))));
        Assert.Empty(Check("srd5e", Condition("curse", "Fairy curse", ("value", Map(("max", 3L), ("decrease", Map(("on", "Long Rest"))))), Modifiers(Modifier("check", "-value")), ("implies", Items("Charmed")))));
        Assert.Empty(Check("four-degrees", Condition("chill", "Otherworldly chill", Modifiers(Modifier("save.con", -1L, "status"), Modifier("speed", -10L)), ("ends", Map(("moment", "dailyPrep"))))));
        Assert.Empty(Check("four-degrees", Condition("curse", "Fairy curse", ("value", Map(("max", 3L), ("decrease", Map(("on", "dailyPrep"))))),
            Modifiers(Modifier("check", "-value", "status"), Modifier("perception", "-value", "status")), ("implies", Items("Fascinated")))));
        Assert.Empty(Check("srd5e", Condition("short", "Shaken", ("ends", Map(("rounds", 3L), ("turn", "start"))))));
    }

    [Theory]
    [InlineData("Poisoned")] // a book condition
    [InlineData("poisoned ")] // without regard to case or the spaces round it
    [InlineData("Bless")] // a spell effect
    public void Check_ABookName_Clashes(string name)
    {
        var problem = Assert.Single(Check("srd5e", Condition("x", name)));
        Assert.Equal((CampaignConditionProblems.NameClashBook, "name"), (problem.Key, problem.Path));
        Assert.Equal("x", problem.EntryId); // the problem is the entry's
    }

    [Fact]
    public void Check_AVitalsName_Clashes()
    {
        Assert.Equal(CampaignConditionProblems.NameClashVitals, Assert.Single(Check("srd5e", Condition("x", "Dead"))).Key);
        Assert.Equal(CampaignConditionProblems.NameClashVitals, Assert.Single(Check("srd5e", Condition("x", "Concentrating"))).Key);
    }

    [Theory]
    [InlineData("Отравленный", "Poisoned", "ru")]
    [InlineData("מורעל", "Poisoned", "he")]
    [InlineData("Мёртв", "Dead", "ru")] // a vitals name: translated under values
    [InlineData("מת", "Dead", "he")]
    public void Check_ATranslatedLabelOfABookName_Clashes_InEveryLanguageTheSystemShips(string name, string book, string language)
    {
        var problem = Assert.Single(Check("srd5e", Condition("x", name)));
        Assert.Equal(CampaignConditionProblems.NameClashTranslation, problem.Key);
        Assert.Equal(new object?[] { name, book, language }, problem.Args);
    }

    [Fact]
    public void Check_AnotherCampaignConditionsName_Clashes_ButTheSameEntryDoesNot()
    {
        var (merged, _) = CampaignConditions.Merge(Shipped("srd5e"), new[] { Condition("homesick", "Homesick") });

        Assert.Equal(CampaignConditionProblems.NameClashCampaign, Assert.Single(CampaignConditions.Check(merged, Condition("other", " HOMESICK"))).Key);
        Assert.Empty(CampaignConditions.Check(merged, Condition("homesick", "Homesick"), editing: true)); // an edit of the same entry
        Assert.Empty(CampaignConditions.Check(merged, Condition("homesick", "Homesick", Modifiers(Modifier("save", -1L))), editing: true)); // the older version does not clash with itself
    }

    [Theory]
    [InlineData("Chill\n:::dm\nthe baron\n:::")]
    [InlineData(":::dm\nsecret\n:::")]
    [InlineData("Chill\n  :::")]
    public void Check_ANameWithAMarkerLine_IsRefused_BecauseTheMergeWouldStripItOrEmptyIt(string name)
    {
        Assert.Equal(CampaignConditionProblems.NameMarker, Assert.Single(Check("srd5e", Condition("x", name))).Key);
        Assert.Empty(Check("srd5e", Condition("x", "Chill: a ::: b")));  // ':::' inside a line is only text
    }

    [Fact]
    public void Check_TheNameIsNotEmpty_NorOver60Characters()
    {
        Assert.Equal(CampaignConditionProblems.NameEmpty, Assert.Single(Check("srd5e", Condition("x", "  "))).Key);
        var problem = Assert.Single(Check("srd5e", Condition("x", new string('a', 61))));
        Assert.Equal(CampaignConditionProblems.NameTooLong, problem.Key);
        Assert.Equal(60, problem.Args[1]);
        Assert.Empty(Check("srd5e", Condition("x", new string('a', 60))));
    }

    [Fact]
    public void Check_AnUnknownTarget_IsRefusedWithTheDocsMessage()
    {
        var problem = Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", -1L), Modifier("spd", -10L)))));

        Assert.Equal((CampaignConditionProblems.TargetUnknown, "modifiers[1]"), (problem.Key, problem.Path));
        Assert.Equal("'spd' is not a number this system's sheet has, so the effect would do nothing.", problem.English);
        Assert.Equal("modifiers[1]: 'spd' is not a number this system's sheet has, so the effect would do nothing.", problem.ToString());
        Assert.Equal("translated:Wizard.Condition.TargetUnknown:spd", problem.Text((key, args) => $"translated:{key}:{args[0]}"));
        Assert.Equal(CampaignConditionProblems.TargetEmpty, Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("", -1L))))).Key);
    }

    [Fact]
    public void Check_TheAmount_IsANumber_AFormulaThatReads_OrDiceWhereARollReadsTheTarget()
    {
        Assert.Equal(CampaignConditionProblems.AmountUnreadable, Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", "1 +* 2"))))).Key);
        var unvalued = Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", "-value")))));
        Assert.Equal((CampaignConditionProblems.AmountValueUnvalued, "modifiers[0]"), (unvalued.Key, unvalued.Path));
        Assert.Equal(CampaignConditionProblems.AmountEmpty, Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", ""))))).Key);

        // Dice on a roll a sheet reads (attack, as Bless does), but not on a plain number.
        Assert.Empty(Check("srd5e", Condition("x", "Blessed", Modifiers(Modifier("attack", "1d4")))));
        Assert.Equal(CampaignConditionProblems.AmountDiceUnread, Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("speed", "1d4"))))).Key);
        // And value in a valued condition reads.
        Assert.Empty(Check("srd5e", Condition("x", "Gloom", ("value", Map()), Modifiers(Modifier("save", "-2 * value")))));
    }

    [Fact]
    public void Check_AnUnknownModifierType_IsRefused()
    {
        var problem = Assert.Single(Check("four-degrees", Condition("x", "Gloom", Modifiers(Modifier("check", -1L, "wobbly")))));
        Assert.Equal((CampaignConditionProblems.TypeUnknown, "modifiers[0]"), (problem.Key, problem.Path));
    }

    [Fact]
    public void Check_TheEnding()
    {
        string[] For(string system, params (string, object)[] properties) => Keys(Check(system, Condition("x", "Gloom", properties)));

        Assert.Equal(new[] { CampaignConditionProblems.EndsMoment }, For("srd5e", ("ends", Map(("moment", "Elevenses")))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsMoment }, For("four-degrees", ("ends", Map(("moment", "avoidDeath"))))); // a moment only a script offers
        Assert.Equal(new[] { CampaignConditionProblems.EndsMoment }, For("four-degrees", ("ends", Map(("moment", "heroicRecovery"))))); // one creature's own act
        Assert.Equal(new[] { CampaignConditionProblems.EndsMoment }, For("srd5e", ("ends", Map(("moment", "turnEnd")))));
        Assert.Empty(For("four-degrees", ("ends", Map(("moment", "dailyPrep")))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsOnValued }, For("srd5e", ("value", Map()), ("ends", Map(("moment", "Long Rest")))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsDate }, For("srd5e", ("ends", Map(("date", "1st of Frost")))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsKind }, For("srd5e", ("ends", Map(("rounds", 2L), ("moment", "Long Rest")))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsKind }, For("srd5e", ("ends", Map())));
        Assert.Equal(new[] { CampaignConditionProblems.EndsRounds }, For("srd5e", ("ends", Map(("rounds", 0L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsRounds }, For("srd5e", ("ends", Map(("rounds", 101L)))));
        Assert.Empty(For("srd5e", ("ends", Map(("rounds", 100L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsTurn }, For("srd5e", ("ends", Map(("rounds", 2L), ("turn", "middle")))));
    }

    [Fact]
    public void Check_TimesCountsAMoment_WholeFromOneToThirty_AndOnlyWithAMoment()
    {
        string[] For(string system, params (string, object)[] properties) => Keys(Check(system, Condition("x", "Gloom", properties)));

        Assert.Empty(For("four-degrees", ("ends", Map(("moment", "dailyPrep"), ("times", 7L)))));
        Assert.Empty(For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", 1L)))));
        Assert.Empty(For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", 30L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsTimes }, For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", 0L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsTimes }, For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", 31L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsTimes }, For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", 2.5)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsTimes }, For("srd5e", ("ends", Map(("moment", "Long Rest"), ("times", "often")))));
        // With rounds it says so; with nothing to count it is only the missing kind.
        Assert.Equal(new[] { CampaignConditionProblems.EndsTimesMoment }, For("srd5e", ("ends", Map(("rounds", 3L), ("times", 2L)))));
        Assert.Equal(new[] { CampaignConditionProblems.EndsKind }, For("srd5e", ("ends", Map(("times", 2L)))));
        // Read keeps the number, and says nothing of one it could not read twice.
        Assert.Equal(7, CampaignConditions.Read(Condition("a", "A", ("ends", Map(("moment", "dailyPrep"), ("times", 7L))))).Definition.Ends!.Times);
        Assert.Null(CampaignConditions.Read(Condition("a", "A", ("ends", Map(("moment", "Long Rest"))))).Definition.Ends!.Times);
        Assert.Equal("ends.times", Assert.Single(CampaignConditions.Read(Condition("a", "A", ("ends", Map(("moment", "Long Rest"), ("times", "often"))))).Problems).Path);
    }

    [Fact]
    public void Check_AValueKeyWritten_IsRefused_AndAValuesOwnChecksRun()
    {
        Assert.Equal(CampaignConditionProblems.ValueKeyWritten, Assert.Single(Check("srd5e", Condition("x", "Gloom", ("value", Map(("key", "fear")))))).Key);

        // The loader's checks of a value, kept at the entry: a decrease at a moment the system does not know.
        var problem = Assert.Single(Check("srd5e", Condition("x", "Gloom", ("value", Map(("decrease", Map(("on", "Elevenses"))))))));
        Assert.Equal((CampaignConditionProblems.LoaderDecreaseOn, "value.decrease.on"), (problem.Key, problem.Path));
        Assert.Equal(new object?[] { "Elevenses" }, problem.Args);
        Assert.StartsWith("'Elevenses' is not turnEnd", problem.English);
    }

    [Fact]
    public void Check_AModifierWritesOnlyTargetAmountAndType_SoNoOptInNoSourceNoWhen()
    {
        var optIn = Map(("spends", Map(("key", "x"), ("amount", "ask"))));
        var modifier = Modifier("attack", 1L);
        modifier["optIn"] = optIn;
        modifier["source"] = "Gloom";
        modifier["when"] = "true";

        var problems = Check("srd5e", Condition("x", "Gloom", Modifiers(modifier)));

        Assert.All(problems, p => Assert.Equal((CampaignConditionProblems.ModifierKey, "modifiers[0]"), (p.Key, p.Path)));
        Assert.Equal(new[] { "optIn", "source", "when" }, problems.Select(p => (string)p.Args[0]!).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("A modifier is written as { target, amount, type }; 'optIn' is not part of it.", problems.First(p => (string)p.Args[0]! == "optIn").English);
    }

    [Fact]
    public void Check_Implies()
    {
        var (merged, _) = CampaignConditions.Merge(Shipped("srd5e"), new[] { Condition("homesick", "Homesick") });

        // Another campaign condition, or itself: no.
        var campaign = Assert.Single(CampaignConditions.Check(merged, Condition("x", "Gloom", ("implies", Items("Homesick")))));
        Assert.Equal((CampaignConditionProblems.ImpliesCampaign, "implies[0]"), (campaign.Key, campaign.Path));
        Assert.Equal(CampaignConditionProblems.ImpliesCampaign, Assert.Single(Check("srd5e", Condition("x", "Gloom", ("implies", Items("Gloom"))))).Key);

        // A name the vocabulary does not list, and one twice (the loader's own message).
        var unknown = Assert.Single(Check("srd5e", Condition("x", "Gloom", ("implies", Items("Nothing")))));
        Assert.Equal((CampaignConditionProblems.ImpliesUnknown, "implies[0]"), (unknown.Key, unknown.Path));
        var twice = Check("srd5e", Condition("x", "Gloom", ("implies", Items("Charmed", "Charmed"))));
        var loader = Assert.Single(twice);
        Assert.Equal((CampaignConditionProblems.LoaderImpliesTwice, "implies[1]"), (loader.Key, loader.Path));
        Assert.Equal(new object?[] { "Charmed", "Gloom" }, loader.Args);
        Assert.Contains("is implied twice", loader.English);

        // stays under a valued source.
        var stays = Assert.Single(Check("srd5e", Condition("x", "Gloom", ("value", Map()), ("implies", Items(Map(("condition", "Prone"), ("stays", true)))))));
        Assert.Equal((CampaignConditionProblems.LoaderStaysUnderValued, "implies[0]"), (stays.Key, stays.Path));
        Assert.Equal(new object?[] { "Gloom" }, stays.Args);
        Assert.Contains("'stays' is not allowed under 'Gloom', which is valued", stays.English);
    }

    [Fact]
    public void Check_TheCaps_AreTwelveModifiersAndSixImpliedConditions()
    {
        var thirteen = Enumerable.Range(0, 13).Select(_ => Modifier("save", -1L)).ToArray();
        Assert.Equal(new[] { CampaignConditionProblems.TooManyModifiers }, Keys(Check("srd5e", Condition("x", "Gloom", Modifiers(thirteen)))));
        Assert.Empty(Check("srd5e", Condition("x", "Gloom", Modifiers(thirteen.Take(12).ToArray()))));

        var seven = Items("Blinded", "Charmed", "Deafened", "Frightened", "Grappled", "Invisible", "Prone");
        Assert.Equal(new[] { CampaignConditionProblems.TooManyImplies }, Keys(Check("srd5e", Condition("x", "Gloom", ("implies", seven)))));
        Assert.Empty(Check("srd5e", Condition("x", "Gloom", ("implies", seven.Take(6).ToList()))));
    }

    [Fact]
    public void Check_EveryKeyHasEnglishText_AndTheTextFillsItsArguments()
    {
        foreach (var field in typeof(CampaignConditionProblems).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)))
        {
            Assert.True(CampaignConditionProblems.Formats.ContainsKey((string)field.GetRawConstantValue()!), field.Name);
        }

        Assert.All(CampaignConditionProblems.Formats.Keys, key => Assert.StartsWith("Wizard.Condition.", key));
        // Every text fills with its arguments (a brace of the text itself is doubled in the format).
        Assert.All(CampaignConditionProblems.Formats.Keys, key => Assert.DoesNotContain("{4}", CampaignConditionProblems.English(key, new object?[] { "a", "b", "c" })));
    }

    // ---- Merge ----

    [Fact]
    public void Merge_AHeldCampaignConditionsModifier_LowersACheck_OnSrd5e()
    {
        var canonical = Shipped("srd5e");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("chill", "Otherworldly chill", Modifiers(Modifier("check", -2L)), ("implies", Items("Charmed")))
        });
        Assert.Empty(leftOut);

        var sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Otherworldly chill" } };
        var plain = new SheetRuleEngine(canonical, new NoEntries()).Bonuses(new Dictionary<string, object>(), new SheetRuleEngine(canonical, new NoEntries()).CheckSite("dex"));
        var engine = new SheetRuleEngine(merged, new NoEntries());
        var lowered = engine.Bonuses(sheet, engine.CheckSite("dex"));

        Assert.Equal(plain.Number - 2, lowered.Number);
        Assert.Equal("Otherworldly chill", Assert.Single(lowered.Bonuses).Source);

        // It brings Charmed, as a book condition brings what it implies.
        Assert.Equal(new[] { "Otherworldly chill", "Charmed" }, SheetConditions.Holding(merged, sheet).Select(h => h.Name));
    }

    [Fact]
    public void Merge_OnFourDegrees_ASpeedModifierGoesToTheSheetKind_AndSaveConToTheSheetRules_CountedOnce()
    {
        var canonical = Shipped("four-degrees");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("chill", "Otherworldly chill", Modifiers(Modifier("save.con", -1L, "status"), Modifier("speed", -10L)), ("implies", Items("Fascinated")))
        });
        Assert.Empty(leftOut);

        Dictionary<string, object> Character(params string[] held) => new()
        {
            ["kind"] = "character", ["level"] = 3L, [SheetModel.ConditionsKey] = held.Cast<object>().ToList()
        };

        double Speed(SystemDefinition system, Dictionary<string, object> sheet) =>
            Convert.ToDouble(new SheetModel(system, new NoEntries(), sheet).Evaluate().Values["speed"], System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(Speed(canonical, Character()) - 10, Speed(merged, Character("Otherworldly chill")));

        var engine = new SheetRuleEngine(merged, new NoEntries());
        var plain = engine.Bonuses(Character(), engine.SaveSite("con")).Number;
        var held = engine.Bonuses(Character("Otherworldly chill"), engine.SaveSite("con"));
        Assert.Equal(plain - 1, held.Number);
        Assert.Equal(1, held.Bonuses.Count(b => b.Source == "Otherworldly chill"));
        Assert.Contains(SheetConditions.Holding(merged, Character("Otherworldly chill")), h => h.Name == "Fascinated");
    }

    [Fact]
    public void Merge_AndCheck_TakeIdsWithOneValueKeyAsOneId()
    {
        var canonical = Shipped("srd5e");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("my-hex", "Hex one", Modifiers(Modifier("check", -1L))),
            Condition("my_hex", "Hex two", Modifiers(Modifier("check", -1L)))
        });

        Assert.Equal(new[] { "Hex one" }, merged.CampaignConditions.Select(c => c.Name));
        Assert.Equal(new[] { CampaignConditionProblems.IdTaken }, Keys(leftOut));
        Assert.Equal("my_hex", Assert.Single(leftOut).EntryId);
        Assert.Contains(CampaignConditions.Check(merged, Condition("My-Hex", "Hex three", Modifiers(Modifier("check", -1L)))), p => p.Key == CampaignConditionProblems.IdTaken);
        Assert.DoesNotContain(CampaignConditions.Check(merged, Condition("my-hex", "Hex one", Modifiers(Modifier("check", -1L))), editing: true), p => p.Key == CampaignConditionProblems.IdTaken);
    }

    [Fact]
    public void Merge_AValuedCondition_KeepsItsValueUnderTheEntrysKey_NotTheNamesOrTheOneWritten()
    {
        var canonical = Shipped("srd5e");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("fairy-curse", "Fairy curse", ("value", Map(("max", 3L), ("decrease", Map(("on", "Long Rest"), ("by", 1L))))), Modifiers(Modifier("check", "-value")))
        });
        Assert.Empty(leftOut);

        var valued = Assert.Single(SheetConditions.Valued(merged), v => v.Condition == "Fairy curse");
        Assert.Equal("condition_homebrew_fairy_curse", valued.Key);
        Assert.Equal(CampaignConditions.KeyOf("fairy-curse"), valued.Key);

        // A rename keeps the key: it comes from the id.
        var (renamed, _) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("fairy-curse", "Pixie curse", ("value", Map(("max", 3L))), Modifiers(Modifier("check", "-value")))
        });
        Assert.Equal(valued.Key, Assert.Single(SheetConditions.Valued(renamed), v => v.Condition == "Pixie curse").Key);

        // Held at 2: it holds, and its modifier reads the 2.
        var engine = new SheetRuleEngine(merged, new NoEntries());
        var sheet = new Dictionary<string, object> { [valued.Key] = 2L };
        Assert.Equal(new[] { "Fairy curse" }, SheetConditions.Of(merged, sheet));
        Assert.Equal(-2, engine.Bonuses(sheet, engine.CheckSite("dex")).Number);
    }

    [Fact]
    public void Merge_AFailingEntry_IsLeftOutWhole_AndTheRestStay()
    {
        var canonical = Shipped("srd5e");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, new[]
        {
            Condition("good", "Homesick"),
            Condition("bad", "Gloom", Modifiers(Modifier("save", -1L), Modifier("spd", -10L)), ("implies", Items("Charmed"))),
            Condition("clash", "Poisoned"),
            Condition("zagain", "homesick")
        });

        Assert.Equal(new[] { "good" }, merged.CampaignConditions.Select(c => c.EntryId));
        Assert.False(merged.ConditionEffects.ContainsKey("Gloom"));
        Assert.Equal(new[] { "bad", "clash", "zagain" }, leftOut.Select(p => p.EntryId).Distinct());
        Assert.Contains(leftOut, p => p.EntryId == "bad" && p.Key == CampaignConditionProblems.TargetUnknown);
    }

    [Fact]
    public void Merge_NeverChangesTheCanonicalDefinition()
    {
        var canonical = Shipped("srd5e");
        var effects = canonical.ConditionEffects;
        var count = effects.Count;
        var conditions = canonical.Conditions.ToList();

        var (merged, _) = CampaignConditions.Merge(canonical, new[] { Condition("homesick", "Homesick"), Condition("chill", "Chill", Modifiers(Modifier("save", -1L))) });

        Assert.NotSame(canonical, merged);
        Assert.Same(effects, canonical.ConditionEffects);
        Assert.Equal(count, canonical.ConditionEffects.Count);
        Assert.Empty(canonical.CampaignConditions);
        Assert.Equal(count + 2, merged.ConditionEffects.Count);
        Assert.NotSame(canonical.ConditionEffects, merged.ConditionEffects);
        Assert.Same(canonical.ConditionEffects["Exhaustion"], merged.ConditionEffects["Exhaustion"]); // the book's entries are shared
        Assert.Equal(conditions, merged.Conditions); // the book's lists stay the book's
        Assert.Equal(new[] { "Bless", "Bane", "Guided" }, merged.Effects);
        Assert.Same(merged, merged.Canonical);
        Assert.Equal(new[] { "Chill", "Homesick" }, merged.CampaignConditions.Select(c => c.Name)); // in the order of the ids
    }

    [Fact]
    public void Merge_ThenLocalize_HoldsTheCampaignConditions_EvenAfterTheCanonicalWasLocalized()
    {
        var canonical = Shipped("srd5e");
        // The canonical's own translated copy is cached first: a shallow copy would hand this one back.
        var bookRu = canonical.Localize("ru");
        Assert.Empty(bookRu.CampaignConditions);

        var (merged, _) = CampaignConditions.Merge(canonical, new[] { Condition("homesick", "Homesick") });
        var ru = merged.Localize("ru");

        Assert.NotSame(bookRu, ru);
        Assert.Equal("Homesick", Assert.Single(ru.CampaignConditions).Name);
        Assert.True(ru.ConditionEffects.ContainsKey("Homesick"));
        Assert.Same(merged, ru.Canonical);
        Assert.Same(ru, merged.Localize("ru")); // the merged copy has a cache of its own
        Assert.Equal(ru.DisplayCondition("ru", "Poisoned"), canonical.DisplayCondition("ru", "Poisoned")); // the translation is the book's
        Assert.Empty(canonical.Localize("ru").CampaignConditions);
        Assert.Empty(bookRu.CampaignConditions);
    }

    [Fact]
    public void Merge_NeverTakesAPackEntry_OrAnEntryOfAnotherType()
    {
        var pack = Condition("poison-text", "Cursed", Modifiers(Modifier("save", -1L)));
        pack.PackId = "srd5e-core";
        var spell = Condition("hex", "Hexed");
        spell.Type = "spell";

        var (merged, leftOut) = CampaignConditions.Merge(Shipped("srd5e"), new[] { pack, spell });

        Assert.Empty(merged.CampaignConditions);
        Assert.False(merged.ConditionEffects.ContainsKey("Cursed"));
        Assert.False(merged.ConditionEffects.ContainsKey("Hexed"));
        Assert.Empty(leftOut);
    }

    [Fact]
    public void Merge_OfTheShippedBookConditions_AddsNothing_AndTheMergedSystemStillValidates()
    {
        foreach (var id in new[] { "srd5e", "four-degrees" })
        {
            var canonical = Shipped(id);
            var (merged, _) = CampaignConditions.Merge(canonical, new[] { Condition("homesick", "Homesick") });
            Assert.Empty(SystemDefinitionLoader.Validate(merged));
            Assert.Empty(ConditionEffectChecks.Problems(merged));
        }
    }

    // ---- The vocabulary ----

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void TheVocabulary_OffersOnlyWhatCheckAccepts(string id)
    {
        var system = Shipped(id);
        var vocabulary = ConditionVocabulary.For(system);

        Assert.NotEmpty(vocabulary.Targets);
        Assert.All(vocabulary.Targets, t => Assert.True(CampaignConditions.TargetKnown(system, t.Key), t.Key));
        Assert.All(vocabulary.ModifierTypes, type => Assert.Empty(Keys(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("check", -1L, type)))))));
        Assert.All(vocabulary.EndMoments, m => Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("ends", Map(("moment", m.Key)))))));
        Assert.All(vocabulary.DecreaseMoments, m => Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("value", Map(("decrease", Map(("on", m.Key)))))))));
        Assert.Contains("value", vocabulary.FormulaNames);
        // The book's conditions and effects, without the names the vitals rules own (exhaustion stays).
        var vitals = CampaignConditions.VitalsNames(system).Where(n => !string.Equals(n, system.Vitals?.Exhaustion?.Condition, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(system.Conditions.Concat(system.Effects).Count(n => !vitals.Contains(n, StringComparer.OrdinalIgnoreCase)), vocabulary.Implied.Count);
        Assert.All(vocabulary.Implied, i => Assert.Empty(Keys(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items(i.Name)))))));
        Assert.DoesNotContain(vocabulary.EndMoments, m => m.Key is "turnEnd" or "turnStart");
        Assert.Equal(new[] { "turnEnd", "turnStart" }, vocabulary.DecreaseMoments.Take(2).Select(m => m.Key));
    }

    [Fact]
    public void TheVocabulary_Srd5e()
    {
        var vocabulary = ConditionVocabulary.For(Shipped("srd5e"));

        Assert.Empty(vocabulary.KindTargets);
        Assert.Contains(vocabulary.RuleTargets, t => t.Key == "speed" && t.Label.Length > 0);
        Assert.Contains(vocabulary.RuleTargets, t => t.Key == "initiative");
        Assert.Contains(vocabulary.RuleTargets, t => t.Key == "attack");
        Assert.Contains(vocabulary.RuleTargets, t => t.Key == "check.dex");
        Assert.Contains(vocabulary.EndMoments, m => m.Key == "Long Rest");
        Assert.Contains(vocabulary.EndMoments, m => m.Key == "Short Rest");
        Assert.Contains(vocabulary.ModifierTypes, t => t.Length > 0);
        var frightened = vocabulary.Implied.Single(i => i.Name == "Frightened");
        Assert.False(frightened.Valued);
        var exhaustion = vocabulary.Implied.Single(i => i.Name == "Exhaustion");
        Assert.True(exhaustion.Valued);
        Assert.Equal("6", exhaustion.Max);
    }

    [Fact]
    public void TheVocabulary_FourDegrees_HasBothSides_AndItsOwnMoments()
    {
        var vocabulary = ConditionVocabulary.For(Shipped("four-degrees"));

        Assert.Contains(vocabulary.RuleTargets, t => t.Key == "armorClass");
        Assert.Contains(vocabulary.KindTargets, t => t.Key == "speed" && t.Label == "Speed");
        Assert.Contains(vocabulary.KindTargets, t => t.Key == "senseDc" && t.Label == "Sense DC");
        Assert.Contains(vocabulary.EndMoments, m => m.Key == "dailyPrep" && m.Label == "Daily preparations");
        Assert.DoesNotContain(vocabulary.EndMoments, m => m.Key is "avoidDeath" or "heroicRecovery");
        Assert.Equal(vocabulary.Targets.Count, vocabulary.Targets.Select(t => t.Key).Distinct().Count());
        Assert.True(vocabulary.Implied.Single(i => i.Name == "Frightened").Valued);
    }

    [Fact]
    public void ASystemWithNoSheet_HasNoTargets_ButStillHasEndingsAndImplies()
    {
        var system = SystemDefinitionLoader.Parse("""
            id: bare
            name: Bare
            conditions: [Dazed]
            entityTypes:
              - { type: condition, label: Condition, campaignConditions: true }
            """);
        var vocabulary = ConditionVocabulary.For(system);

        Assert.Empty(vocabulary.Targets);
        Assert.Equal(new[] { "Dazed" }, vocabulary.Implied.Select(i => i.Name));
        Assert.Contains("dawn", vocabulary.EndMoments.Select(m => m.Key));

        Assert.Equal(CampaignConditionProblems.TargetUnknown, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("save", -1L)), ("implies", Items("Dazed"))))).Key);
        Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items("Dazed")), ("ends", Map(("moment", "dawn"))))));
    }

    // ---- The review fixes ----

    private static SystemDefinition Kindless() => SystemDefinitionLoader.Parse("""
        id: kindless
        name: Kindless
        conditions: [Dazed]
        conditionEffects:
          Dazed:
            modifiers: [{ target: initiative, amount: -1 }]
        entityTypes:
          - { type: condition, label: Condition, campaignConditions: true }
        rolls:
          - key: act
            dice: 1d20
            add: ["modifiers('initiative')"]
        """);

    [Fact]
    public void M1_ARollTargetIsKnown_OnASystemWithNoSheetRulesOrKinds_WithNoLoadWarning()
    {
        var system = Kindless();

        Assert.True(CampaignConditions.TargetKnown(system, "initiative"));
        Assert.False(CampaignConditions.TargetKnown(system, "speed"));
        Assert.Empty(PluginLoader.ProblemsOf(system));
        Assert.Equal(new[] { "initiative" }, ConditionVocabulary.For(system).Targets.Select(t => t.Key));
        Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("initiative", -2L)))));
        Assert.Equal(CampaignConditionProblems.TargetUnknown, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("speed", -2L))))).Key);
    }

    [Fact]
    public void H1_ANewEntryMayNotTakeTheIdOfACampaignCondition_AnEditMay()
    {
        var (merged, _) = CampaignConditions.Merge(Shipped("srd5e"), new[] { Condition("curse", "Curse") });

        var taken = Assert.Single(CampaignConditions.Check(merged, Condition("curse", "Curse!")));
        Assert.Equal((CampaignConditionProblems.IdTaken, string.Empty), (taken.Key, taken.Path));
        Assert.Equal(new object?[] { "curse" }, taken.Args);
        Assert.Empty(CampaignConditions.Check(merged, Condition("curse", "Curse!"), editing: true));
        Assert.Empty(CampaignConditions.Check(merged, Condition("other", "Other")));
    }

    [Fact]
    public void M7_ABlankIdIsAllowedInCheck_ComparedByNameOnly_AndRefusedByMerge()
    {
        var (merged, _) = CampaignConditions.Merge(Shipped("srd5e"), new[] { Condition("curse", "Curse") });

        Assert.Empty(CampaignConditions.Check(merged, Condition("", "Hex")));
        // Blank is not "the same entry" as another blank: a name clash still shows, also while editing.
        Assert.Equal(CampaignConditionProblems.NameClashCampaign, Assert.Single(CampaignConditions.Check(merged, Condition("", "curse"))).Key);
        Assert.Equal(CampaignConditionProblems.NameClashCampaign, Assert.Single(CampaignConditions.Check(merged, Condition("  ", "curse"), editing: true)).Key);

        var (after, leftOut) = CampaignConditions.Merge(Shipped("srd5e"), new[] { Condition("", "Hex"), Condition(" ", "Jinx") });
        Assert.Empty(after.CampaignConditions);
        Assert.Equal(new[] { CampaignConditionProblems.IdEmpty, CampaignConditionProblems.IdEmpty }, Keys(leftOut));
    }

    [Fact]
    public void H1_MergeLeavesOutALaterEntryWhoseIdIsAlreadyIn_WhateverTheNames()
    {
        // "Curse" and "Curse!" are two names; after a rename two entries may share an id. Only the first by (id, name) is kept.
        var (merged, leftOut) = CampaignConditions.Merge(Shipped("srd5e"), new[]
        {
            Condition("curse", "Curse!", Modifiers(Modifier("save", -2L))),
            Condition("curse", "Curse")
        });

        Assert.Equal(new[] { "Curse" }, merged.CampaignConditions.Select(c => c.Name));
        var problem = Assert.Single(leftOut);
        Assert.Equal((CampaignConditionProblems.IdTaken, "curse", "Curse!"), (problem.Key, problem.EntryId, problem.Name));
        Assert.False(merged.ConditionEffects.ContainsKey("Curse!"));
    }

    [Fact]
    public void M5_MergeTakesItsEntriesInAFixedOrder_SoTheInputOrderChangesNothing()
    {
        var entries = new[]
        {
            Condition("b", "Homesick"), Condition("a", "homesick"), Condition("c", "Chill", Modifiers(Modifier("save", -1L))), Condition("d", "Gloom"),
            Condition("curse", "Curse"), Condition("curse", "Curse!")
        };

        (string[] Names, string[] Problems) Run(IEnumerable<ContentEntry> input)
        {
            var (merged, leftOut) = CampaignConditions.Merge(Shipped("srd5e"), input);
            return (merged.CampaignConditions.Select(c => $"{c.EntryId}:{c.Name}").ToArray(), leftOut.Select(p => $"{p.EntryId}:{p.Name}:{p.Key}").ToArray());
        }

        var forward = Run(entries);
        foreach (var shuffled in new[] { entries.Reverse().ToArray(), entries.OrderBy(e => e.Name, StringComparer.Ordinal).ToArray() })
        {
            var again = Run(shuffled);
            Assert.Equal(forward.Names, again.Names);
            Assert.Equal(forward.Problems, again.Problems);
        }

        // "a" comes before "b", so the entry called homesick stays and the other is the one left out.
        Assert.Contains("a:homesick", forward.Names);
        Assert.Contains("b:Homesick:" + CampaignConditionProblems.NameClashCampaign, forward.Problems);
    }

    [Fact]
    public void M2_CheckAcceptsExactlyWhatTheVocabularyOffers_OnTargets()
    {
        foreach (var id in new[] { "srd5e", "four-degrees" })
        {
            var system = Shipped(id);
            var vocabulary = ConditionVocabulary.For(system);
            var level = system.FieldRoles.Level;

            // Everything offered passes (a number amount), whatever sheet side it is on.
            Assert.All(vocabulary.Targets, t => Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier(t.Key, -1L))))));

            // What the vocabulary leaves out is refused, even where the engine would read it.
            Assert.Equal(CampaignConditionProblems.TargetUnknown, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("attack.entry.longsword", -1L))))).Key);
            Assert.Equal(CampaignConditionProblems.TargetUnknown, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier("damage.entry.longsword", -1L))))).Key);

            // The converse, for the keys the vocabulary may or may not list (the level field, the armor class's misc field, a stray one): Check says what the vocabulary says.
            var offered = vocabulary.Targets.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var candidate in new[] { level, system.SheetRules?.ArmorClass?.MiscField, "nothingHere", "save.nothing" }.OfType<string>())
            {
                var problems = CampaignConditions.Check(system, Condition("x", "Gloom", Modifiers(Modifier(candidate, 1L))));
                if (offered.Contains(candidate)) Assert.Empty(problems);
                else Assert.Equal(CampaignConditionProblems.TargetUnknown, Assert.Single(problems).Key);
            }
        }
    }

    [Fact]
    public void M2_CheckRefusesAnImpliedVitalsName_AndAValueOnExhaustion_AndAnythingElseTheVocabularyLacks()
    {
        var system = Shipped("srd5e");
        var vocabulary = ConditionVocabulary.For(system);

        foreach (var vitals in new[] { "Dead", "Stable", "Concentrating", "Unconscious" })
        {
            Assert.DoesNotContain(vocabulary.Implied, i => i.Name == vitals);
            Assert.Equal(CampaignConditionProblems.ImpliesUnknown, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items(vitals))))).Key);
        }

        var exhaustion = vocabulary.Implied.Single(i => i.Name == "Exhaustion");
        Assert.True(exhaustion.Valued);
        Assert.False(exhaustion.ValueAllowed);
        Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items("Exhaustion")))));
        Assert.Equal(CampaignConditionProblems.ImpliesValue, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items(Map(("condition", "Exhaustion"), ("value", "2"))))))).Key);
        // A condition with a value of its own may be given one; one with none may not.
        Assert.All(vocabulary.Implied.Where(i => i.ValueAllowed), i => Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items(Map(("condition", i.Name), ("value", "1"))))))));
        Assert.All(vocabulary.Implied.Where(i => !i.Valued), i => Assert.Equal(CampaignConditionProblems.ImpliesValue, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", ("implies", Items(Map(("condition", i.Name), ("value", "1"))))))).Key));

        Assert.Equal(CampaignConditionProblems.TypeUnknown, Assert.Single(CampaignConditions.Check(Shipped("four-degrees"), Condition("x", "Gloom", Modifiers(Modifier("check", -1L, "nothing"))))).Key);
        Assert.Equal(CampaignConditionProblems.EndsMoment, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", ("ends", Map(("moment", "Nonesuch")))))).Key);
    }

    [Fact]
    public void M3_NothingEndsAStatusAtInitiative_ButDawnStays()
    {
        foreach (var id in new[] { "srd5e", "four-degrees" })
        {
            var system = Shipped(id);
            var vocabulary = ConditionVocabulary.For(system);

            Assert.DoesNotContain(vocabulary.EndMoments, m => m.Key == "initiative");
            Assert.Contains(vocabulary.EndMoments, m => m.Key == "dawn");
            Assert.Equal(CampaignConditionProblems.EndsMoment, Assert.Single(CampaignConditions.Check(system, Condition("x", "Gloom", ("ends", Map(("moment", "initiative")))))).Key);
            Assert.Empty(CampaignConditions.Check(system, Condition("x", "Gloom", ("ends", Map(("moment", "dawn"))))));
            // A value may still step down at initiative.
            Assert.Contains(vocabulary.DecreaseMoments, m => m.Key == "initiative");
        }
    }

    [Fact]
    public void M4_AModifiersThatIsNoList_OrAnItemThatIsNoMap_IsAProblemAtItsRawIndex()
    {
        var notAList = CampaignConditions.Read(Condition("x", "Gloom", ("modifiers", Map(("target", "save"), ("amount", -1L)))));
        var problem = Assert.Single(notAList.Problems);
        Assert.Equal((CampaignConditionProblems.ModifierShape, "modifiers"), (problem.Key, problem.Path));
        Assert.Empty(notAList.Effect.Modifiers);
        Assert.Equal(CampaignConditionProblems.ModifierShape, Assert.Single(Check("srd5e", Condition("x", "Gloom", ("modifiers", "save -1")))).Key);

        // The second item is not a map; the third keeps the index it was written at, and its own problem is said once, at index 2.
        var entry = Condition("x", "Gloom", ("modifiers", Items(Modifier("save", -1L), "save -1", Modifier("spd", -1L))));
        var problems = Check("srd5e", entry);
        Assert.Equal(new[] { ("modifiers[1]", CampaignConditionProblems.ModifierShape), ("modifiers[2]", CampaignConditionProblems.TargetUnknown) },
            problems.Select(p => (p.Path, p.Key)));
        Assert.Equal(new[] { "modifiers[1]" }, CampaignConditions.Read(entry).Problems.Select(p => p.Path));
    }

    [Fact]
    public void M6_DiceAreOnlyForATargetARollReads_NotAnAlwaysOnAmountOnAKindTarget()
    {
        // srd5e: attack is a roll target.
        Assert.Empty(Check("srd5e", Condition("x", "Blessed", Modifiers(Modifier("attack", "1d4")))));
        Assert.Equal(CampaignConditionProblems.AmountDiceUnread, Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("speed", "1d4"))))).Key);
        // four-degrees: speed is a kind value, worked out as a number (SheetModel.Reached), so dice there would be nothing.
        var problem = Assert.Single(Check("four-degrees", Condition("x", "Gloom", Modifiers(Modifier("speed", "-1d4")))));
        Assert.Equal((CampaignConditionProblems.AmountDiceUnread, "modifiers[0]"), (problem.Key, problem.Path));
        Assert.Empty(Check("four-degrees", Condition("x", "Gloom", Modifiers(Modifier("attack", "1d4")))));
    }

    [Fact]
    public void Low_TurnWithAMomentIsRefused()
    {
        var read = CampaignConditions.Read(Condition("x", "Gloom", ("ends", Map(("moment", "Long Rest"), ("turn", "start")))));
        Assert.Equal(CampaignConditionProblems.EndsTurnMoment, Assert.Single(read.Problems).Key);
        Assert.Equal(new[] { CampaignConditionProblems.EndsTurnMoment }, Keys(Check("srd5e", Condition("x", "Gloom", ("ends", Map(("moment", "Long Rest"), ("turn", "end")))))));
        Assert.Empty(Check("srd5e", Condition("x", "Gloom", ("ends", Map(("moment", "Long Rest"))))));
    }

    [Fact]
    public void Low_RoundsThatAreNotWhole_GiveOneMessage()
    {
        var problems = Check("srd5e", Condition("x", "Gloom", ("ends", Map(("rounds", 2.5)))));
        var one = Assert.Single(problems);
        Assert.Equal((CampaignConditionProblems.EndsRounds, "ends.rounds"), (one.Key, one.Path));
        Assert.Equal(CampaignConditionProblems.EndsRounds, Assert.Single(Check("srd5e", Condition("x", "Gloom", ("ends", Map(("rounds", "soon")))))).Key);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void Low_NotANumberAndInfinityAreNotAmounts(string amount)
    {
        var problem = Assert.Single(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", amount)))));
        Assert.Equal(CampaignConditionProblems.AmountUnreadable, problem.Key);
    }

    [Fact]
    public void Low_TheValueWordCheckMatchesTheNameAlone()
    {
        // Not a member (x.value), not text in quotes, not part of a longer name.
        string[] Keys(string amount) => CampaignConditionsTests.Keys(Check("srd5e", Condition("x", "Gloom", Modifiers(Modifier("save", amount)))));

        Assert.Equal(new[] { CampaignConditionProblems.AmountValueUnvalued }, Keys("-value"));
        Assert.Equal(new[] { CampaignConditionProblems.AmountValueUnvalued }, Keys("-2 * value + 1"));
        Assert.DoesNotContain(CampaignConditionProblems.AmountValueUnvalued, Keys("input.value"));
        Assert.DoesNotContain(CampaignConditionProblems.AmountValueUnvalued, Keys("1 + (\"value\" == \"value\" ? 1 : 0)"));
        Assert.DoesNotContain(CampaignConditionProblems.AmountValueUnvalued, Keys("1 + 'value'.Length"));
    }

    [Fact]
    public void Low_WithCampaignConditions_KeepsTheComparerOfTheEffects()
    {
        var canonical = Shipped("srd5e");
        var effects = new Dictionary<string, ConditionEffectDefinition>(canonical.ConditionEffects, StringComparer.OrdinalIgnoreCase);
        canonical.ConditionEffects = effects;

        var (merged, _) = CampaignConditions.Merge(canonical, new[] { Condition("homesick", "Homesick") });

        Assert.Same(StringComparer.OrdinalIgnoreCase, merged.ConditionEffects.Comparer);
        Assert.True(merged.ConditionEffects.ContainsKey("HOMESICK"));
    }

    [Fact]
    public void Low_MergeWithNothingToAdd_ReturnsTheCanonicalItself()
    {
        var canonical = Shipped("srd5e");
        var (merged, leftOut) = CampaignConditions.Merge(canonical, Array.Empty<ContentEntry>());

        Assert.Same(canonical, merged);
        Assert.Empty(leftOut);
    }

    // ---- Unknown targets in the shipped book conditions (open question 2) ----

    public static IEnumerable<object[]> ShippedSystems() =>
        new[] { "srd5e", "four-degrees", "fitd-srd" }.Select(id => new object[] { id });

    [Theory]
    [MemberData(nameof(ShippedSystems))]
    public void TheBookConditionsOfAShippedSystem_NameNoTargetNothingReads(string id)
    {
        var system = Shipped(id);
        Assert.Empty(CampaignConditions.UnknownTargets(system));
        Assert.Empty(PluginLoader.ProblemsOf(system));
    }

    [Fact]
    public void ABookConditionWithATargetNothingReads_LoadsWithAWarning_NotAnError()
    {
        // Open question 2: the shipped systems are clean, but many small systems (the tests', and a system a person writes) name a target their sheet does not
        // have, so the loader's own checks stay as they were and the load warning says it.
        var system = SystemDefinitionLoader.Parse("""
            id: bare
            name: Bare
            conditionEffects:
              Gloom:
                modifiers:
                  - { target: spd, amount: -1 }
            """);

        Assert.Empty(SystemDefinitionLoader.Validate(system));
        Assert.Equal("conditionEffects.Gloom.modifiers[0]: 'spd' is not a number this system's sheet has, so the effect would do nothing.", Assert.Single(PluginLoader.ProblemsOf(system)));
    }
}
