using AngleSharp.Dom;
using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// CC7 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (5.3), the homebrew form for a campaign condition: what it saves (read back with <see cref="CampaignConditions.Read"/> to the same
/// definition), what it offers (exactly what <see cref="ConditionVocabulary"/> offers, on a system with rules for it and one with others), what it refuses (an error stops the
/// save, said beside its field), and that editing a stored condition is checked as a new version of itself. The real srd5e and four-degrees systems throughout.
/// </summary>
public class HomebrewWizardConditionTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly IHomebrewRepository _homebrew = Substitute.For<IHomebrewRepository>();
    private readonly IActorRepository _actors = Substitute.For<IActorRepository>();
    private readonly List<ActorDocument> _inPlay = new();
    private readonly List<HomebrewEntryDocument> _stored = new();
    private HomebrewEntryDocument? _saved;

    /// <summary>A catalog of the shipped systems the book catalog does not hold.</summary>
    private sealed class ShippedCatalog : ISystemCatalog
    {
        private readonly Dictionary<string, SystemDefinition> _systems = new(StringComparer.Ordinal)
        {
            ["srd5e"] = Load("srd5e"),
            ["four-degrees"] = Load("four-degrees")
        };

        private static SystemDefinition Load(string id) => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

        public bool IsLoaded => true;
        public IReadOnlySet<string> LoadedSystemIds => _systems.Keys.ToHashSet();
        public IEnumerable<SystemSummary> Systems => [];
        public string GetDisplayName(string systemId) => _systems.TryGetValue(systemId, out var s) ? s.Name : systemId;
        public SystemDefinition? GetDefinition(string systemId) => _systems.GetValueOrDefault(systemId);
        public IEnumerable<UISchema> GetUISchemas(string systemId) => [];
    }

    private static readonly ShippedCatalog Catalog = new();

    private static ConditionVocabulary Vocabulary(string systemId) => ConditionVocabulary.For(Catalog.GetDefinition(systemId)!);

    private IRenderedComponent<HomebrewWizard> Open(string systemId = "srd5e", HomebrewEntryDocument? entry = null, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        var registry = new ContentRegistry();
        _homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(_stored.ToList()));
        _homebrew.GetOfTypeForCampaignAsync("c1", "condition").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(_stored.Where(e => e.Type == "condition").ToList()));
        _actors.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<ActorDocument>>(_inPlay.ToList()));
        _homebrew.GetVisibleAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<HomebrewEntryDocument?>(entry));
        _homebrew.TrySaveAsync(Arg.Do<HomebrewEntryDocument>(e => _saved = e), Arg.Any<CampaignAccess>()).Returns(true);
        Services.AddSingleton(_homebrew);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton<ISystemCatalog>(Catalog);
        Services.AddLogging();
        Services.AddSingleton(new CampaignLibrary(registry, _homebrew, Catalog));
        var gm = new CampaignAccess("c1", "dm", CampaignRole.DM);
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<ActiveEffectsComponent>();
        Services.AddSingleton(new CampaignConditionsService(Catalog, _homebrew, NullLogger<CampaignConditionsService>.Instance, _actors, (_, _) => Task.FromResult<CampaignAccess?>(gm), components));
        Services.AddSingleton(new AiFeatures(null!, registry, Catalog));
        Services.AddSingleton(new ArtService(null!, _homebrew, null!, null!, null!, null!));
        var context = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = systemId, Name = "Salt", OwnerId = "dm" },
            Access = gm,
            UserId = "dm",
            System = Catalog.GetLocalizedDefinition(systemId, culture),
            Actors = [],
            AllActors = [],
            ReloadAsync = () => Task.CompletedTask,
            Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<HomebrewWizard>(p => p.AddCascadingValue(context));
        cut.InvokeAsync(() => cut.Instance.OpenAsync(entry ?? Fresh(systemId))).GetAwaiter().GetResult();
        return cut;
    }

    /// <summary>Not about conditions: the same real systems and form show what a subclass with no class says, and that it can be saved all the same.</summary>
    [Theory]
    [InlineData("en", "no character is offered this entry")]
    [InlineData("ru", "не предлагается ни одному персонажу")]
    [InlineData("he", "לא מוצעת לאף דמות")]
    public void ASubclassWithNoClass_SaysNobodyIsOfferedIt_AndCanBeSaved(string culture, string expected)
    {
        var entry = new HomebrewEntryDocument { Id = "s1", CampaignId = "c1", SystemId = "srd5e", Type = "subclass", EntryId = "brine", Name = "Path of Brine" };
        var cut = Open(entry: entry, culture: culture);
        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Find("[data-testid=missing-owner]").TextContent), Wait);

        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.NotNull(_saved), Wait);
    }

    [Fact]
    public void ASubclassWithAClass_SaysNothing()
    {
        var entry = new HomebrewEntryDocument { Id = "s1", CampaignId = "c1", SystemId = "srd5e", Type = "subclass", EntryId = "brine", Name = "Path of Brine", Properties = { ["class"] = "monk" } };
        var cut = Open(entry: entry);
        Assert.Equal(string.Empty, cut.Find("[data-testid=missing-owner]").TextContent.Trim());
    }

    private static HomebrewEntryDocument Fresh(string systemId, string name = "Otherworldly chill") =>
        new() { CampaignId = "c1", SystemId = systemId, Type = "condition", Name = name, Description = "A cold that is not of this world." };

    private static void GoTo(IRenderedComponent<HomebrewWizard> cut, string step) => cut.Find($"[data-testid='wizard-step-{step}']").Click();

    private static IElement ByTestId(IRenderedComponent<HomebrewWizard> cut, string testId) => cut.Find($"[data-testid='{testId}']");

    private static IElement Row(IRenderedComponent<HomebrewWizard> cut, string testId, int row = 0) => cut.FindAll($"[data-testid='{testId}']")[row];

    private void Save(IRenderedComponent<HomebrewWizard> cut)
    {
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.NotNull(_saved), Wait);
    }

    /// <summary>What was saved, read back as the engine reads it: the saved entry must give the definition and the effect the form was told to write, with nothing the reading refuses.</summary>
    private CampaignConditionRead SavedRead()
    {
        var read = CampaignConditions.Read(_saved!.ToEntry());
        Assert.Empty(read.Problems);
        return read;
    }

    private static void AddModifier(IRenderedComponent<HomebrewWizard> cut, string target, string amount, string? type = null, int row = 0)
    {
        cut.Find("[data-testid=condition-add-modifier]").Click();
        var cells = Row(cut, "condition-modifier", row);
        var selects = cells.QuerySelectorAll("select");
        selects[0].Change(target);
        cells.QuerySelector("input")!.Change(amount);
        if (type != null) selects[1].Change(type);
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void TheModifierRows_OfferExactlyTheVocabularysTargets_AndItsTypes(string systemId)
    {
        var cut = Open(systemId);
        GoTo(cut, "cond-effects");
        cut.Find("[data-testid=condition-add-modifier]").Click();

        var vocabulary = Vocabulary(systemId);
        var row = Row(cut, "condition-modifier");
        var selects = row.QuerySelectorAll("select");
        var targets = selects[0].QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).Where(v => v.Length > 0).ToList();
        Assert.Equal(vocabulary.Targets.Select(t => t.Key).OrderBy(k => k, StringComparer.Ordinal), targets.OrderBy(k => k, StringComparer.Ordinal));
        Assert.NotEmpty(targets);
        Assert.Equal(vocabulary.ModifierTypes.OrderBy(k => k, StringComparer.Ordinal), selects[1].QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).Where(v => v.Length > 0).OrderBy(k => k, StringComparer.Ordinal));
        // The note says plainly that an effect is only offered where the sheet can apply it.
        Assert.Contains("can apply", ByTestId(cut, "condition-effects-note").TextContent);
    }

    [Fact]
    public void AModifierAndARoundsEnding_AreSaved_AndReadBackToTheSameDefinition()
    {
        var cut = Open();
        var target = Vocabulary("srd5e").Targets.First().Key;
        GoTo(cut, "cond-effects");
        AddModifier(cut, target, "-2");
        GoTo(cut, "cond-ends");
        ByTestId(cut, "condition-ends-rounds").Change(true);
        ByTestId(cut, "condition-rounds").Change("3");
        ByTestId(cut, "condition-turn").Change("start");

        Save(cut);

        var read = SavedRead();
        var modifier = Assert.Single(read.Effect.Modifiers);
        Assert.Equal(target, modifier.Target);
        Assert.Equal("-2", modifier.Amount);
        Assert.Null(modifier.Type);
        Assert.Null(read.Effect.Value);
        Assert.Equal(3, read.Definition.Ends!.Rounds);
        Assert.Equal("start", read.Definition.Ends.Turn);
        Assert.Null(read.Definition.Ends.Moment);
        Assert.Equal("Otherworldly chill", read.Definition.Name);
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void AValuedConditionThatStepsDown_IsSaved_WithItsMaxAndItsStep_AndNoEnding(string systemId)
    {
        var cut = Open(systemId);
        var vocabulary = Vocabulary(systemId);
        var moment = vocabulary.DecreaseMoments.Last().Key;
        GoTo(cut, "cond-effects");
        AddModifier(cut, vocabulary.Targets.First().Key, "-value");
        ByTestId(cut, "condition-valued").Change(true);
        ByTestId(cut, "condition-max").Change("3");
        ByTestId(cut, "condition-steps").Change(true);
        ByTestId(cut, "condition-by").Change("2");
        ByTestId(cut, "condition-on").Change(moment);

        Save(cut);

        var read = SavedRead();
        Assert.Equal("-value", Assert.Single(read.Effect.Modifiers).Amount);
        var value = read.Effect.Value!;
        Assert.Equal("3", value.Max);
        Assert.Equal(moment, value.Decrease!.On);
        Assert.Equal(2, value.Decrease.By);
        Assert.Null(read.Definition.Ends);
        Assert.False(_saved!.Properties.ContainsKey("ends"));
    }

    [Fact]
    public void AValuedCondition_HidesTheEndingStep_AndSaysItEndsAtZero_AndUntickingBringsTheEndingBack()
    {
        var cut = Open();
        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(true);

        GoTo(cut, "cond-ends");
        Assert.Equal("It ends when its value reaches 0.", ByTestId(cut, "condition-ends-valued").TextContent.Trim());
        Assert.Empty(cut.FindAll("[data-testid=condition-ends-rounds]"));
        Assert.Empty(cut.FindAll("[data-testid=condition-ends-removed]"));

        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(false);
        GoTo(cut, "cond-ends");
        Assert.Empty(cut.FindAll("[data-testid=condition-ends-valued]"));
        Assert.NotEmpty(cut.FindAll("[data-testid=condition-ends-rounds]"));
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void AnEndingAtAMoment_IsSaved_WithItsCount_AndTheOtherKindsKeysAreNotLeftBehind(string systemId)
    {
        var cut = Open(systemId);
        var moment = Vocabulary(systemId).EndMoments.First().Key;
        GoTo(cut, "cond-ends");
        // Rounds first, then a moment: nothing of the rounds may stay in what is saved.
        ByTestId(cut, "condition-ends-rounds").Change(true);
        ByTestId(cut, "condition-rounds").Change("4");
        ByTestId(cut, "condition-ends-moment").Change(true);
        ByTestId(cut, "condition-moment").Change(moment);
        ByTestId(cut, "condition-times").Change("7");

        Save(cut);

        var ends = SavedRead().Definition.Ends!;
        Assert.Equal(moment, ends.Moment, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(7, ends.Times);
        Assert.Null(ends.Rounds);
        var written = Assert.IsAssignableFrom<IDictionary<string, object>>(_saved!.Properties["ends"]);
        Assert.DoesNotContain("rounds", written.Keys);
        Assert.DoesNotContain("turn", written.Keys);
    }

    [Fact]
    public void AnEndingWhenRemoved_IsSavedAsNoEnding()
    {
        var cut = Open();
        GoTo(cut, "cond-ends");
        ByTestId(cut, "condition-ends-rounds").Change(true);
        ByTestId(cut, "condition-ends-removed").Change(true);

        Save(cut);

        Assert.Null(SavedRead().Definition.Ends);
        Assert.False(_saved!.Properties.ContainsKey("ends"));
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void ImpliedConditions_AreSaved_WithTheirValuesAndStays_AsTheVocabularyAllowsThem(string systemId)
    {
        var vocabulary = Vocabulary(systemId);
        var plain = vocabulary.Implied.First(i => !i.Valued);
        var valued = vocabulary.Implied.FirstOrDefault(i => i.ValueAllowed);
        var cut = Open(systemId);
        GoTo(cut, "cond-brings");

        cut.Find("[data-testid=condition-add-implied]").Click();
        Row(cut, "condition-implies", 0).QuerySelector("select")!.Change(plain.Name);
        Row(cut, "condition-implies", 0).QuerySelector("[data-testid=condition-stays]")!.Change(true);
        // A condition with no value of its own offers no value field.
        Assert.Empty(Row(cut, "condition-implies", 0).QuerySelectorAll("[data-testid=condition-implied-value]"));

        if (valued != null)
        {
            cut.Find("[data-testid=condition-add-implied]").Click();
            Row(cut, "condition-implies", 1).QuerySelector("select")!.Change(valued.Name);
            Row(cut, "condition-implies", 1).QuerySelector("[data-testid=condition-implied-value]")!.Change("2");
            // 'stays' is not offered on a valued condition.
            Assert.Empty(Row(cut, "condition-implies", 1).QuerySelectorAll("[data-testid=condition-stays]"));
        }

        Save(cut);

        var implies = SavedRead().Effect.Implies;
        Assert.Equal(valued != null ? 2 : 1, implies.Count);
        Assert.Equal(plain.Name, implies[0].Condition, StringComparer.OrdinalIgnoreCase);
        Assert.True(implies[0].Stays);
        Assert.Null(implies[0].Value);
        if (valued != null)
        {
            Assert.Equal(valued.Name, implies[1].Condition, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("2", implies[1].Value);
            Assert.False(implies[1].Stays);
        }
    }

    [Fact]
    public void AValuedCondition_DoesNotOfferStays_AndClearsOneAlreadyTicked()
    {
        var cut = Open();
        var plain = Vocabulary("srd5e").Implied.First(i => !i.Valued).Name;
        GoTo(cut, "cond-brings");
        cut.Find("[data-testid=condition-add-implied]").Click();
        Row(cut, "condition-implies").QuerySelector("select")!.Change(plain);
        Row(cut, "condition-implies").QuerySelector("[data-testid=condition-stays]")!.Change(true);

        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(true);
        GoTo(cut, "cond-brings");

        Assert.Empty(cut.FindAll("[data-testid=condition-stays]"));
        Save(cut);
        Assert.False(SavedRead().Effect.Implies.Single().Stays);
    }

    [Fact]
    public void AnError_StopsTheSave_IsSaidBesideItsField_LinkedByAriaDescribedby_AndOpensItsStep()
    {
        var cut = Open();
        GoTo(cut, "cond-effects");
        cut.Find("[data-testid=condition-add-modifier]").Click(); // no target chosen yet

        cut.WaitForAssertion(() => Assert.Contains("needs a target", ByTestId(cut, "condition-problems").TextContent), Wait);
        var target = Row(cut, "condition-modifier").QuerySelector("select")!;
        var describedBy = target.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrEmpty(describedBy));
        Assert.Contains("needs a target", cut.Find("#" + describedBy).TextContent);
        Assert.Equal("true", target.GetAttribute("aria-invalid"));

        GoTo(cut, "cond-ends"); // away from the field: the save must bring it back
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("needs a target", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-testid=condition-modifier]")), Wait);

        target = Row(cut, "condition-modifier").QuerySelector("select")!;
        target.Change(Vocabulary("srd5e").Targets.First().Key);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=condition-problems] li")), Wait);
        Save(cut);
        Assert.NotNull(_saved);
    }

    [Fact]
    public void AnAmountThatCannotBeRead_IsSaidBesideTheAmount_AndStopsTheSave()
    {
        var cut = Open();
        GoTo(cut, "cond-effects");
        AddModifier(cut, Vocabulary("srd5e").Targets.First().Key, "(((");

        var amount = Row(cut, "condition-modifier").QuerySelector("input")!;
        cut.WaitForAssertion(() => Assert.False(string.IsNullOrEmpty(cut.Find("[data-testid=condition-modifier] input").GetAttribute("aria-describedby"))), Wait);
        amount = Row(cut, "condition-modifier").QuerySelector("input")!;
        Assert.Contains("'(((' cannot be read", cut.Find("#" + amount.GetAttribute("aria-describedby")).TextContent);

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void ANameAnotherConditionOfTheCampaignHas_IsSaidBesideTheName_AndStopsTheSave()
    {
        _stored.Add(new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = "Fairy curse" });
        var cut = Open(entry: Fresh("srd5e", "Fairy curse"));

        cut.WaitForAssertion(() => Assert.Contains("already a condition of this campaign", ByTestId(cut, "condition-name-error").TextContent), Wait);
        var describedBy = ByTestId(cut, "homebrew-name").GetAttribute("aria-describedby");
        Assert.Equal("condition-name-error", cut.Find("#" + describedBy).GetAttribute("data-testid"));

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void EditingAStoredCondition_IsCheckedAsANewVersionOfItself_SoItsOwnIdAndNameAreNotAClash()
    {
        var stored = new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = "Fairy curse", Description = "Glamour." };
        _stored.Add(stored);
        var cut = Open(entry: stored);

        Assert.Empty(cut.FindAll("[data-testid=condition-problems] li"));
        Assert.Empty(cut.FindAll("[data-testid=condition-name-error]:not(:empty)"));
        Save(cut);
        Assert.Equal("fairy-curse", _saved!.EntryId);
        Assert.Equal("Fairy curse", _saved.Name);
    }

    [Fact]
    public void ARenamedStoredCondition_ThatTakesAnotherOnesName_IsStillAClash()
    {
        var other = new HomebrewEntryDocument { Id = "doc2", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "chill", Name = "Chill" };
        var stored = new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = "Fairy curse" };
        _stored.AddRange([other, stored]);
        var cut = Open(entry: stored);

        cut.Find("[data-testid=homebrew-name]").Change("Chill");

        cut.WaitForAssertion(() => Assert.Contains("already a condition of this campaign", ByTestId(cut, "condition-name-error").TextContent), Wait);
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void TheWizardsPreview_SaysTheEffectsInWords_AndEveryProblem()
    {
        var cut = Open();
        var target = Vocabulary("srd5e").Targets.First().Key;
        GoTo(cut, "cond-effects");
        AddModifier(cut, target, "-2");

        cut.WaitForAssertion(() =>
        {
            Assert.NotEmpty(cut.FindAll("[data-testid=condition-effects-words] li"));
            Assert.NotEmpty(cut.Find("[data-testid=condition-ending-words]").TextContent.Trim());
        }, Wait);

        cut.Find("[data-testid=condition-add-modifier]").Click(); // a second row with no target
        cut.WaitForAssertion(() => Assert.Contains("Modifier 2: A modifier needs a target.", ByTestId(cut, "condition-problems").TextContent), Wait);
    }

    [Fact]
    public void AConditionSavedAsAnotherType_LeavesNoConditionKeysBehind_ButAFeatKeepsItsOwn()
    {
        var stored = new HomebrewEntryDocument
        {
            Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "fairy-curse", Name = "Fairy curse", Description = "Glamour.",
            Properties = new()
            {
                ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = Vocabulary("srd5e").Targets.First().Key, ["amount"] = -1L } },
                ["ends"] = new Dictionary<string, object> { ["rounds"] = 2L, ["turn"] = "end" }
            }
        };
        _stored.Add(stored);
        var cut = Open(entry: stored);

        cut.Find("[data-testid=homebrew-type]").Change("feat");
        Save(cut);

        Assert.Equal("feat", _saved!.Type);
        foreach (var key in CampaignConditions.ReservedKeys) Assert.False(_saved.Properties.ContainsKey(key), key);
    }

    [Fact]
    public void TheStepsAreNavigation_AndEachStepHasLabelledFields()
    {
        var cut = Open();
        var nav = cut.Find("nav.wizard-steps");
        Assert.NotNull(nav.GetAttribute("aria-label"));
        var labels = nav.QuerySelectorAll("button").Select(b => b.TextContent.Trim()).ToList();
        Assert.Contains(labels, l => l.Contains("What it does"));
        Assert.Contains(labels, l => l.Contains("What it brings"));
        Assert.Contains(labels, l => l.Contains("How it ends"));

        foreach (var step in new[] { "cond-effects", "cond-brings", "cond-ends" })
        {
            GoTo(cut, step);
            Assert.Equal("step", cut.Find($"[data-testid='wizard-step-{step}']").GetAttribute("aria-current"));
        }

        GoTo(cut, "cond-effects");
        cut.Find("[data-testid=condition-add-modifier]").Click();
        foreach (var field in Row(cut, "condition-modifier").QuerySelectorAll("select, input"))
        {
            var id = field.GetAttribute("id");
            Assert.False(string.IsNullOrEmpty(id));
            Assert.NotEmpty(cut.FindAll($"label[for='{id}']"));
        }
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("he")]
    public void TheFormSpeaksTheReadersLanguage_InRussianAndHebrew(string culture)
    {
        var en = Localizer.For("en");
        var say = Localizer.For(culture);
        var cut = Open(culture: culture);

        GoTo(cut, "cond-effects");
        var title = cut.Find("h3.wizard-step-title").TextContent.Trim();
        Assert.Contains(say["Wizard.Condition.Step.Effects"], title);
        Assert.DoesNotContain(en["Wizard.Condition.Step.Effects"], title);
        var valued = cut.Find("label[for$='-valued']").TextContent.Trim();
        Assert.Equal(say["Wizard.Condition.Form.Valued"], valued);
        Assert.NotEqual(en["Wizard.Condition.Form.Valued"], valued);
        Assert.Contains(say["Wizard.Condition.Form.OnlyWhatApplies"], ByTestId(cut, "condition-effects-note").TextContent);

        GoTo(cut, "cond-ends");
        Assert.Equal(say["Wizard.Condition.Form.EndsRounds"], cut.Find("label[for$='-ends-rounds']").TextContent.Trim());
    }

    private HomebrewEntryDocument StoredCondition(string name, string entryId, Dictionary<string, object> properties, string type = "condition", string systemId = "srd5e")
    {
        var entry = new HomebrewEntryDocument { Id = "doc-" + entryId, CampaignId = "c1", SystemId = systemId, Type = type, EntryId = entryId, Name = name, Description = "Stored.", Properties = properties };
        _stored.Add(entry);
        return entry;
    }

    private static Dictionary<string, object> Map(params (string Key, object Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static string Json(object value) => System.Text.Json.JsonSerializer.Serialize(value);

    [Fact]
    public void ARefusedRetype_OfAHeldCondition_LeavesItsEffectsAlone_SoSavingItBackAsAConditionKeepsThem()
    {
        var target = Vocabulary("srd5e").Targets.First().Key;
        var modifiers = new List<object> { Map(("target", target), ("amount", -2L)) };
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("modifiers", modifiers), ("ends", Map(("rounds", 2L), ("turn", "end")))));
        _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Fairy curse" } } });
        var cut = Open(entry: stored);

        cut.Find("[data-testid=homebrew-type]").Change("feat");
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Held by", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
        Assert.True(stored.Properties.ContainsKey("modifiers"));
        Assert.True(stored.Properties.ContainsKey("ends"));

        cut.Find("[data-testid=homebrew-type]").Change("condition");
        Save(cut);

        Assert.Equal("condition", _saved!.Type);
        Assert.Equal(Json(modifiers), Json(_saved.Properties["modifiers"]));
        Assert.True(_saved.Properties.ContainsKey("ends"));
    }

    [Fact]
    public void AFeatKeepsItsOwnModifiers_WhateverTheConditionFormWroteWhileTheTypeSaidCondition()
    {
        var target = Vocabulary("srd5e").Targets.First().Key;
        var modifiers = new List<object>
        {
            Map(("target", target), ("amount", 1L), ("when", "1"), ("optIn", Map(("label", "Raging"))))
        };
        var stored = StoredCondition("Keen mind", "keen-mind", Map(("modifiers", modifiers)), type: "feat");
        var cut = Open(entry: stored);

        cut.Find("[data-testid=homebrew-type]").Change("condition");
        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(true);
        GoTo(cut, "basics");
        cut.Find("[data-testid=homebrew-type]").Change("feat");
        Save(cut);

        Assert.Equal("feat", _saved!.Type);
        Assert.Equal(Json(modifiers), Json(_saved.Properties["modifiers"]));
        Assert.False(_saved.Properties.ContainsKey("value"));
        Assert.False(_saved.Properties.ContainsKey("ends"));
    }

    [Fact]
    public void AFeatRetypedIntoTheConditionType_IsANewCondition_SoANameAConditionHasIsAClash()
    {
        StoredCondition("Hex", "hex", Map(), type: "condition");
        var feat = StoredCondition("Hex", "hex", Map(), type: "feat");
        feat.Id = "doc-feat-hex";
        var cut = Open(entry: feat);
        Assert.Empty(cut.FindAll("[data-testid=condition-problems] li"));

        cut.Find("[data-testid=homebrew-type]").Change("condition");

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-testid=condition-problems] li")), Wait);
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void AValuedConditionThatAlsoHoldsAnEnding_SaysSo_AndTheButtonTakesItOff()
    {
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("value", true), ("ends", Map(("rounds", 2L), ("turn", "end")))));
        var cut = Open(entry: stored);
        GoTo(cut, "cond-ends");

        Assert.Contains("no 'ends'", ByTestId(cut, "condition-ends-error").TextContent);
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);

        GoTo(cut, "cond-ends");
        ByTestId(cut, "condition-remove-ends").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=condition-remove-ends]")), Wait);
        Save(cut);
        Assert.False(_saved!.Properties.ContainsKey("ends"));
        Assert.Null(SavedRead().Definition.Ends);
    }

    [Fact]
    public void AStaysOnAConditionThatCannotHaveOne_IsSaidBesideItsRow_AndUntickingItClearsTheProblem()
    {
        var plain = Vocabulary("srd5e").Implied.First(i => !i.Valued).Name;
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("value", true), ("implies", new List<object> { Map(("condition", plain), ("stays", true)) })));
        var cut = Open(entry: stored);
        GoTo(cut, "cond-brings");

        Assert.Contains("stays", ByTestId(cut, "condition-implies-error").TextContent);
        var stays = ByTestId(cut, "condition-stays");
        Assert.Equal("true", stays.GetAttribute("checked") is null ? "false" : "true");
        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("cannot be saved", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);

        GoTo(cut, "cond-brings");
        ByTestId(cut, "condition-stays").Change(false);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=condition-implies-error]")), Wait);
        Save(cut);
        Assert.False(SavedRead().Effect.Implies.Single().Stays);
    }

    [Fact]
    public void AStoredValuedCondition_LoadsEveryFieldBack_AndASaveWithoutEditsWritesTheSameProperties()
    {
        var vocabulary = Vocabulary("srd5e");
        var moment = vocabulary.DecreaseMoments.Last().Key;
        var plain = vocabulary.Implied.First(i => !i.Valued).Name;
        var target = vocabulary.Targets.First().Key;
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(
            ("modifiers", new List<object> { Map(("target", target), ("amount", "-value")) }),
            ("value", Map(("max", 4L), ("decrease", Map(("on", moment), ("by", 2L))))),
            ("implies", new List<object> { plain })));
        var before = Json(stored.Properties);
        var cut = Open(entry: stored);

        GoTo(cut, "cond-effects");
        Assert.Equal("-value", Row(cut, "condition-modifier").QuerySelector("input")!.GetAttribute("value"));
        Assert.Equal(target, ((AngleSharp.Html.Dom.IHtmlSelectElement)Row(cut, "condition-modifier").QuerySelector("select")!).Value);
        Assert.NotNull(ByTestId(cut, "condition-valued").GetAttribute("checked"));
        Assert.Equal("4", ByTestId(cut, "condition-max").GetAttribute("value"));
        Assert.Equal("2", ByTestId(cut, "condition-by").GetAttribute("value"));
        Assert.Equal(moment, ((AngleSharp.Html.Dom.IHtmlSelectElement)ByTestId(cut, "condition-on")).Value);
        GoTo(cut, "cond-brings");
        Assert.Equal(plain, ((AngleSharp.Html.Dom.IHtmlSelectElement)ByTestId(cut, "condition-implied")).Value, StringComparer.OrdinalIgnoreCase);

        Save(cut);
        Assert.Equal(before, Json(_saved!.Properties));
    }

    [Fact]
    public void AStoredValuedCondition_WithAnImpliedValue_LoadsItBack_OnASystemWithValuedConditions()
    {
        var vocabulary = Vocabulary("four-degrees");
        var valued = vocabulary.Implied.First(i => i.ValueAllowed);
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("implies", new List<object> { Map(("condition", valued.Name), ("value", 2L)) })), systemId: "four-degrees");
        var before = Json(stored.Properties);
        var cut = Open("four-degrees", stored);
        GoTo(cut, "cond-brings");

        Assert.Equal("2", ByTestId(cut, "condition-implied-value").GetAttribute("value"));
        Save(cut);
        Assert.Equal(before, Json(_saved!.Properties));
    }

    [Fact]
    public void AStoredMomentEndingWithAStay_LoadsEveryFieldBack_AndASaveWithoutEditsWritesTheSameProperties()
    {
        var vocabulary = Vocabulary("srd5e");
        var moment = vocabulary.EndMoments.First().Key;
        var plain = vocabulary.Implied.First(i => !i.Valued).Name;
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(
            ("implies", new List<object> { Map(("condition", plain), ("stays", true)) }),
            ("ends", Map(("moment", moment), ("times", 3L)))));
        var before = Json(stored.Properties);
        var cut = Open(entry: stored);

        GoTo(cut, "cond-brings");
        Assert.NotNull(ByTestId(cut, "condition-stays").GetAttribute("checked"));
        GoTo(cut, "cond-ends");
        Assert.NotNull(ByTestId(cut, "condition-ends-moment").GetAttribute("checked"));
        Assert.Equal(moment, ((AngleSharp.Html.Dom.IHtmlSelectElement)ByTestId(cut, "condition-moment")).Value, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("3", ByTestId(cut, "condition-times").GetAttribute("value"));

        Save(cut);
        Assert.Equal(before, Json(_saved!.Properties));
    }

    [Fact]
    public void AStoredRoundsEnding_LoadsEveryFieldBack_AndASaveWithoutEditsWritesTheSameProperties()
    {
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("ends", Map(("rounds", 5L), ("turn", "start")))));
        var before = Json(stored.Properties);
        var cut = Open(entry: stored);

        GoTo(cut, "cond-ends");
        Assert.NotNull(ByTestId(cut, "condition-ends-rounds").GetAttribute("checked"));
        Assert.Equal("5", ByTestId(cut, "condition-rounds").GetAttribute("value"));
        Assert.Equal("start", ((AngleSharp.Html.Dom.IHtmlSelectElement)ByTestId(cut, "condition-turn")).Value);

        Save(cut);
        Assert.Equal(before, Json(_saved!.Properties));
    }

    [Fact]
    public void ABrandNewBlankCondition_IsNotToldItNeedsAName_UntilTheFieldIsLeft_OrASaveIsTried()
    {
        var cut = Open(entry: new HomebrewEntryDocument { CampaignId = "c1", SystemId = "srd5e", Type = "condition", Name = string.Empty });

        Assert.Empty(cut.FindAll("[data-testid=condition-name-error]"));
        Assert.DoesNotContain("needs a name", cut.Markup);

        cut.Find("[data-testid=homebrew-name]").Change(string.Empty);
        cut.WaitForAssertion(() => Assert.Contains("needs a name", ByTestId(cut, "condition-name-error").TextContent), Wait);
    }

    [Fact]
    public void LosingTheValue_OfAHeldValuedCondition_IsRefusedWithWhoHoldsIt_AndGoesThroughOnceNobodyDoes()
    {
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("value", Map(("max", 4L)))));
        var key = CampaignConditions.KeyOf("fairy-curse");
        _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [key] = 2L } });
        var cut = Open(entry: stored);
        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(false);

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Ash", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Contains("Held by", cut.Markup);
        Assert.Null(_saved);

        _inPlay.Clear();
        Save(cut);
        Assert.False(_saved!.Properties.ContainsKey("value"));
    }

    [Fact]
    public void GivingAValue_ToAHeldPlainCondition_IsRefusedWithWhoHoldsIt()
    {
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("modifiers", new List<object> { Map(("target", Vocabulary("srd5e").Targets.First().Key), ("amount", "-1")) })));
        _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Fairy curse" } } });
        var cut = Open(entry: stored);
        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(true);
        ByTestId(cut, "condition-max").Change("3");

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Ash", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void GivingAValue_ToAHeldConditionStoredWithValueFalse_IsRefusedToo()
    {
        // "value: false" is not a value: the stored entry is plain, so the form making it valued changes what a holder stores.
        var stored = StoredCondition("Fairy curse", "fairy-curse", Map(("value", false), ("modifiers", new List<object> { Map(("target", Vocabulary("srd5e").Targets.First().Key), ("amount", "-1")) })));
        _inPlay.Add(new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Ash", Sheet = new Dictionary<string, object> { [SheetModel.ConditionsKey] = new List<object> { "Fairy curse" } } });
        var cut = Open(entry: stored);
        GoTo(cut, "cond-effects");
        ByTestId(cut, "condition-valued").Change(true);
        ByTestId(cut, "condition-max").Change("3");

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Ash", cut.Find("p.text-danger[role=alert]").TextContent), Wait);
        Assert.Null(_saved);
    }

    [Fact]
    public void ANameInTheOtherDirection_IsIsolatedInTheProblemsText()
    {
        _stored.Add(new HomebrewEntryDocument { Id = "doc1", CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "chill", Name = "Chill" });
        var cut = Open(entry: Fresh("srd5e", "Chill"));

        cut.WaitForAssertion(() => Assert.Contains("⁨Chill⁩", ByTestId(cut, "condition-name-error").TextContent), Wait);
    }
}
