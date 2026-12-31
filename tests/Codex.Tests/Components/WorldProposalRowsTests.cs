using Bunit;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>How the world builder's review shows a homebrew field that is a list of rows (a class's features, its slots by level): as the Library reads them, not as JSON.</summary>
public class WorldProposalRowsTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();

    private static Dictionary<string, object> Feature(string name, long level, string description) => new() { ["name"] = name, ["level"] = level, ["description"] = description };

    private IRenderedComponent<WorldProposalPanel> Open(WorldDraft draft, string culture = "en", Func<WorldDraft, Task<bool>>? outdated = null, EntryTryout? tried = null, Action<string>? ask = null, Action<WorldDraft>? byHand = null)
    {
        Services.AddSingleton(Localizer.For(culture));
        // What "Try it" beside a proposed script asks for.
        var registry = new ContentRegistry();
        Services.AddLogging();
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new Codex.Web.Services.CampaignLibrary(registry, Substitute.For<IHomebrewRepository>(), Catalog));
        Services.AddSingleton(Substitute.For<IActorRepository>());
        Services.AddSingleton(new ComponentRegistry());
        var context = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt" },
            Access = new CampaignAccess("c1", "dm", CampaignRole.DM),
            UserId = "dm",
            System = Catalog.GetLocalizedDefinition("srd5e", culture),
            Actors = [],
            AllActors = [],
            ReloadAsync = () => Task.CompletedTask,
            Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var bundle = new WorldBundle();
        bundle.Drafts.Add(draft);
        var cut = Render<WorldProposalPanel>(p =>
        {
            p.Add(x => x.Proposal, bundle);
            p.Add(x => x.Outdated, outdated);
            if (ask != null) p.Add(x => x.OnAsk, ask);
            if (byHand != null) p.Add(x => x.OnByHand, byHand);
            if (tried != null) p.Add(x => x.TryOut, _ => Task.FromResult<IReadOnlyDictionary<string, EntryTryout>>(new Dictionary<string, EntryTryout> { [draft.Ref] = tried }));
            p.AddCascadingValue(context);
        });
        cut.Find(Id("world-proposal-open")).Click();
        cut.WaitForState(() => cut.FindAll(Id("world-reader")).Count == 1, TimeSpan.FromSeconds(10));
        return cut;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("he")]
    [InlineData("ru")]
    public void AProposedScript_IsReadBesideTheOldOne_AndAcceptingItTicksTheEntry(string culture)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var draft = Bellwarden();
        draft.Selected = false;
        draft.Scripts.Add(new DraftScript { Ability = "Bell Hand", Before = "export const onUsed = () => [];", Script = Codex.Web.Components.Shared.AbilityScriptBox.Starter });
        var cut = Open(draft, culture);

        cut.Find(Id("world-script-review")).Click();
        cut.WaitForElement(Id("script-compare-text"));
        Assert.Equal("export const onUsed = () => [];", cut.Find(Id("script-before")).TextContent);
        Assert.Null(draft.Scripts[0].Accepted);
        cut.Find(Id("script-compare-accept")).Click();

        cut.WaitForAssertion(() => Assert.Equal(draft.Scripts[0].Script, draft.Scripts[0].Accepted));
        Assert.True(draft.Selected);
        cut.Find(Id("world-script-leave")).Click();
        Assert.Null(draft.Scripts[0].Accepted);
    }

    [Fact]
    public void AnEntryChangedSinceTheProposal_SaysSo_AndItsScriptCannotBeAccepted()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var draft = Bellwarden();
        draft.Scripts.Add(new DraftScript { Ability = "Bell Hand", Script = Codex.Web.Components.Shared.AbilityScriptBox.Starter });
        var changed = false;
        var cut = Open(draft, outdated: _ => Task.FromResult(changed));
        Assert.False(cut.Find(Id("world-script-review")).HasAttribute("disabled"));

        changed = true; // saved in the Library while the proposal was open: asked again when the script is opened
        cut.Find(Id("world-script-review")).Click();

        cut.WaitForElement(Id("world-scripts-outdated"));
        Assert.Empty(cut.FindAll(Id("script-compare-text")));
        Assert.True(cut.Find(Id("world-script-review")).HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("en", "Has a button with 3 uses. Used once: 2 left.", "Bonus Action")]
    [InlineData("he", "יש לה כפתור. מספר השימושים: 3.", "פעולה נוספת")]
    [InlineData("ru", "Есть кнопка, применений: 3.", "Бонусное действие")]
    public void EachAbility_StandsBesideWhatItDid(string culture, string uses, string cost)
    {
        var cut = Open(Bellwarden(), culture, tried: new EntryTryout(
        [
            new("Bell Hand", 1, "Your toll frightens: Prone.", [EventMessage.Of("Tryout.Uses", 3, 2), EventMessage.Of("Tryout.Takes", new EventTerm(EventTerm.SystemKind, "Bonus Action", "Bonus Action"))], [], ["Prone"]),
            new("Extra Attack", 5, "You can attack twice.", [], [], [])
        ]));

        var abilities = cut.FindAll(Id("world-ability"));
        Assert.Equal(2, abilities.Count);
        Assert.Contains(uses, abilities[0].TextContent);
        Assert.Contains(cost, abilities[0].TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Prone", abilities[0].QuerySelector("mark")!.TextContent);
        Assert.Contains("Prone", abilities[0].QuerySelector(Id("world-ability-unbacked"))!.TextContent);
        Assert.Contains("tryout-mark-TextOnly", abilities[1].QuerySelector(Id("world-ability-mark"))!.ClassName);
        Assert.Contains("\"toll\"", cut.Find(Id("world-reader-rows-raw")).TextContent); // and what is saved, word for word
        Assert.Single(cut.FindAll(Id("world-reader-rows"))); // the abilities are not told twice

        cut.Find(Id("world-reader-back")).Click();
        Assert.Single(cut.FindAll(Id("world-ability-flag")));
    }

    [Theory]
    [InlineData("en", "Broken: 1")]
    [InlineData("he", "תקולות: 1")]
    [InlineData("ru", "Сломано: 1")]
    public void TheGaps_GoToTheModelInTheReadersWords_OrIntoTheForm(string culture, string summary)
    {
        string? asked = null;
        WorldDraft? opened = null;
        var draft = Bellwarden();
        var cut = Open(draft, culture, tried: new EntryTryout(
        [
            new("Bell Hand", 1, "Frightens.", [EventMessage.Of("Tryout.AtWill")], [], ["Prone"]),
            new("Torn", 2, "Heals.", [], [EventMessage.Of("Tryout.UseFailed")], []),
            new("Fine", 2, "Heals.", [EventMessage.Of("Tryout.AtWill")], [], [])
        ]), ask: text => asked = text, byHand: d => opened = d);

        Assert.Contains(summary, cut.Find(Id("world-abilities-summary")).TextContent);
        Assert.Single(cut.FindAll(".tryout-mark-Broken"));
        cut.Find(Id("world-abilities-ask")).Click();
        cut.Find(Id("world-abilities-by-hand")).Click();
        Assert.Contains("Prone", asked);
        Assert.Contains("Torn", asked);
        Assert.DoesNotContain("Fine", asked);
        Assert.Same(draft, opened);
    }

    [Fact]
    public void AnEntryThatCouldNotBeTried_SaysSo()
    {
        var cut = Open(Bellwarden(), tried: new EntryTryout((IReadOnlyList<AbilityTryoutRow>?)null));
        Assert.Single(cut.FindAll(Id("world-abilities-failed")));
        Assert.Contains("Bell Hand", cut.Find(Id("world-reader-rows")).TextContent);
    }

    private static WorldDraft Bellwarden()
    {
        var bell = Feature("Bell Hand", 1, "Your toll is a **pool** of uses.");
        bell["uses"] = new Dictionary<string, object> { ["key"] = "toll", ["max"] = "proficiencyBonus" };
        return new WorldDraft
        {
            Ref = "h", Kind = DraftKinds.Homebrew, Type = "class", Name = "Bellwarden", OutlineName = "Bellwarden",
            Properties =
            {
                ["hitDie"] = "d10",
                ["features"] = new List<object> { bell, Feature("Extra Attack", 5, "You can attack twice.") },
                ["featSlots"] = new List<object>
                {
                    new Dictionary<string, object> { ["name"] = "Feat slot", ["level"] = 1L, ["slots"] = 0L, ["styles"] = 1L },
                    new Dictionary<string, object> { ["name"] = "Feat slot", ["level"] = 4L, ["slots"] = 1L, ["styles"] = 1L }
                }
            }
        };
    }

    [Fact]
    public void ANewClass_ShowsItsFeaturesByLevel_AndKeepsTheRawDataOneClickAway()
    {
        var cut = Open(Bellwarden());

        var lists = cut.FindAll(Id("world-reader-rows"));
        Assert.Equal(2, lists.Count);
        var features = lists[0].QuerySelectorAll("li");
        Assert.Equal(2, features.Length);
        Assert.Equal("Level 1", features[0].QuerySelector(".feature-level")!.TextContent);
        Assert.Equal("Bell Hand", features[0].QuerySelector("strong")!.TextContent);
        Assert.Contains("<strong>pool</strong>", features[0].QuerySelector(".rules-text")!.InnerHtml);

        // Only the features do something on the sheet that the rows do not say; the slots are said in full.
        var raw = Assert.Single(cut.FindAll(Id("world-reader-rows-raw")));
        Assert.False(raw.HasAttribute("open"));
        Assert.Contains("proficiencyBonus", raw.QuerySelector("pre")!.TextContent);
    }

    [Fact]
    public void RowsWithoutText_ShowTheirValues_AndNotTheNameTheyAllShare()
    {
        var slots = Open(Bellwarden()).FindAll(Id("world-reader-rows"))[1];

        Assert.DoesNotContain("Feat slot", slots.TextContent);
        Assert.DoesNotContain("{", slots.TextContent);
        Assert.Contains("Level 4 · Feats: 1, Fighting styles: 1", slots.QuerySelectorAll("li")[1].TextContent);
    }

    [Fact]
    public void AFieldTheSystemHasNoLabelFor_ShowsAReadableName()
    {
        var draft = Bellwarden();
        draft.Properties["adds"] = new List<object> { new Dictionary<string, object> { ["to"] = "skills", ["choose"] = 2L } };

        Assert.Contains("Adds", Open(draft).Find(Id("world-reader-fields")).QuerySelectorAll("dt").Select(dt => dt.TextContent));
    }

    [Fact]
    public void AnEdit_ShowsOnlyTheRowsThatChange()
    {
        var cut = Open(new WorldDraft
        {
            Ref = "e", Kind = DraftKinds.Edit, Type = "class", Name = "Bellwarden", OutlineName = "Bellwarden", Target = "existing:homebrew:class/bellwarden",
            BeforeProperties = new Dictionary<string, object> { ["features"] = new List<object> { Feature("Bell Hand", 1, "Old text."), Feature("Extra Attack", 5, "You can attack twice.") } },
            Properties = { ["features"] = new List<object> { Feature("Bell Hand", 1, "New text."), Feature("Extra Attack", 5, "You can attack twice.") } }
        });

        var rows = cut.Find(Id("world-reader-rows"));
        Assert.Contains("Old text.", Assert.Single(rows.QuerySelectorAll("del")).TextContent);
        Assert.Contains("New text.", Assert.Single(rows.QuerySelectorAll("ins")).TextContent);
        Assert.DoesNotContain("Extra Attack", rows.TextContent);
    }

    [Fact]
    public void AnEdit_ThatDropsAnAbilityWithAScript_NamesIt_AndShowsTheScriptToCopy()
    {
        var bell = Feature("Bell Hand", 1, "Old text.");
        bell["script"] = "export const onUsed = () => [];";
        var cut = Open(new WorldDraft
        {
            Ref = "e", Kind = DraftKinds.Edit, Type = "class", Name = "Bellwarden", OutlineName = "Bellwarden", Target = "existing:homebrew:class/bellwarden", Selected = false,
            BeforeProperties = new Dictionary<string, object> { ["features"] = new List<object> { bell } },
            Properties = { ["features"] = new List<object> { Feature("Gong Hand", 1, "New text.") } }
        });

        var note = cut.Find(Id("world-proposal-lost-scripts"));
        Assert.Contains("removes the script of: Bell Hand", note.TextContent);
        Assert.Contains("onUsed", note.QuerySelector("pre")!.TextContent);
        Assert.Contains("Contains a script", cut.Find(Id("world-reader-rows")).QuerySelector("del")!.TextContent);
        Assert.DoesNotContain("onUsed", cut.Find(Id("world-reader-rows")).TextContent);
    }

    [Fact]
    public void TheFooter_SaysHowManyEntriesNobodyLookedAt_AndThatApplySavesThem()
    {
        var cut = Open(Bellwarden());

        Assert.Equal("Not reviewed yet: 1. Apply saves every ticked entry.", cut.Find(Id("world-review-pending")).TextContent);
        cut.Find(Id("world-reader-include")).Change(false);
        Assert.Empty(cut.FindAll(Id("world-review-pending")));
    }

    [Fact]
    public void TheLevels_AreInTheReadersLanguage() =>
        Assert.Equal("Уровень 1", Open(Bellwarden(), "ru").Find(".feature-level").TextContent);
}
