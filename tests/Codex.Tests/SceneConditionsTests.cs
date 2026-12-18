using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>
/// CC9 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (6.1, 6.2): the conditions a place or a prepared encounter lists, and what the running scene suggests from them. Plain data in and out:
/// the order (the prepared encounter's, its place's, the places around it), the repeats, a loop of parents, a stale entry, and the stored form of an item (a rules name, or
/// <c>homebrew:&lt;EntryId&gt;</c>). The real srd5e definition with campaign conditions added.
/// </summary>
public class SceneConditionsTests
{
    private const string Chill = "Otherworldly chill";
    private const string Curse = "Fairy curse";
    private const string Homesick = "Homesick";

    private static SystemDefinition System() =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[]
        {
            (new CampaignConditionDefinition { EntryId = "chill", Name = Chill, Ends = new ConditionEnding { Moment = "Long Rest" } }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "homesick", Name = Homesick }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "fairy-curse", Name = Curse },
                new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = CampaignConditions.KeyOf("fairy-curse"), Max = "3" } })
        });

    private static LocationDocument Place(string id, string name, string? parent = null, params string[] listed) =>
        new() { Id = id, Name = name, ParentId = parent, Conditions = listed.ToList() };

    private static EncounterSnapshot Running(string? place, string? plan = null) =>
        new("e1", 1, 0, Array.Empty<ParticipantSnapshot>(), place, plan);

    [Fact]
    public void TheScene_IsThePlansListThenThePlacesThenEachParentUp_WithoutRepeats()
    {
        var region = new RegionDocument { Id = "r1", Name = "Vale", Locations =
        {
            Place("wood", "Greywood", null, "Blinded", "Prone"),
            Place("glade", "Glade", "wood", "homebrew:homesick", "Prone"),
            Place("hollow", "Hollow", "glade", "homebrew:chill")
        } };
        var plan = new PreparedEncounterDocument { Id = "plan-1", Name = "Ambush", Conditions = { "homebrew:chill", "Prone" } };

        var scene = SceneConditions.Gather(Running("hollow", "plan-1"), new[] { region }, plan)!;

        // The plan's own, then the hollow's (chill again: once), the glade's, the wood's: nearest first, the first sight of each kept.
        Assert.Equal(new[] { "homebrew:chill", "Prone", "homebrew:homesick", "Blinded" }, scene.Items);
        Assert.Equal("Ambush", scene.Label);
        Assert.Equal(new[] { "Otherworldly chill", "Prone", "Homesick", "Blinded" }, SceneConditions.Suggest(System(), scene).Select(s => s.Shown));
    }

    [Fact]
    public void DeadItems_DoNotPushALiveItemOfAParentPlaceOutOfTheRow()
    {
        // The plan's own list is full of conditions that no longer exist; the wood above lists a live one. The cap applies to what survives, not to what was listed.
        var dead = Enumerable.Range(1, ConditionLists.MaxItems + 5).Select(i => $"homebrew:gone-{i}").ToArray();
        var region = new RegionDocument { Id = "r1", Name = "Vale", Locations = { Place("wood", "Greywood", null, "Blinded"), Place("glade", "Glade", "wood", dead) } };

        var scene = SceneConditions.Gather(Running("glade"), new[] { region }, null)!;

        Assert.Contains("Blinded", scene.Items);
        Assert.Equal(new[] { "Blinded" }, SceneConditions.Suggest(System(), scene).Select(s => s.Shown));
        // And what survives is capped, so the row is a handful of buttons.
        var many = new SceneSource("x", ConditionLists.Tidy(Enumerable.Range(1, 40).Select(i => i % 2 == 0 ? "Blinded" : $"homebrew:gone-{i}"), int.MaxValue));
        Assert.True(SceneConditions.Suggest(System(), many).Count <= ConditionLists.MaxItems);
    }

    [Fact]
    public void WithoutAPlan_TheRow_IsNamedAfterThePlace_AndAPlaceWithoutAPlanStillSuggests()
    {
        var region = new RegionDocument { Id = "r1", Name = "Vale", Locations = { Place("cellar", "Cellar", null, "Prone") } };

        var scene = SceneConditions.Gather(Running("cellar"), new[] { region }, null)!;

        Assert.Equal("Cellar", scene.Label);
        Assert.Equal(new[] { "Prone" }, scene.Items);
    }

    [Fact]
    public void ALoopOfParents_IsWalkedOnce_AndEndsTheWalk()
    {
        var region = new RegionDocument { Id = "r1", Name = "Vale", Locations =
        {
            Place("a", "A", "b", "Prone"),
            Place("b", "B", "a", "Blinded")
        } };

        var scene = SceneConditions.Gather(Running("a"), new[] { region }, null)!;

        Assert.Equal(new[] { "Prone", "Blinded" }, scene.Items);
    }

    [Fact]
    public void NoEncounterRunning_IsNoSceneAndNoSuggestions()
    {
        var region = new RegionDocument { Id = "r1", Name = "Vale", Locations = { Place("cellar", "Cellar", null, "Prone") } };

        Assert.Null(SceneConditions.Gather(null, new[] { region }, new PreparedEncounterDocument { Conditions = { "Prone" } }));
        Assert.Empty(SceneConditions.Suggest(System(), null));
    }

    [Fact]
    public void APlaceThatIsGone_OrAFightWithNoPlace_StillGivesThePlansList()
    {
        var plan = new PreparedEncounterDocument { Id = "plan-1", Name = "Ambush", Conditions = { "Prone" } };

        Assert.Equal(new[] { "Prone" }, SceneConditions.Gather(Running("vanished", "plan-1"), Array.Empty<RegionDocument>(), plan)!.Items);
        Assert.Equal(new[] { "Prone" }, SceneConditions.Gather(Running(null, "plan-1"), Array.Empty<RegionDocument>(), plan)!.Items);
    }

    [Fact]
    public void AStaleEntry_IsSkipped_ABookOneTheSystemDroppedAndACampaignOneThatWasDeleted()
    {
        var scene = new SceneSource("Ambush", new[] { "homebrew:deleted-long-ago", "Not a condition of this system", "Prone", "homebrew:chill" });

        var suggestions = SceneConditions.Suggest(System(), scene);

        Assert.Equal(new[] { "Prone", Chill }, suggestions.Select(s => s.Name));
    }

    [Fact]
    public void AValuedCondition_IsFlagged_SoAPressRaisesIt()
    {
        var suggestions = SceneConditions.Suggest(System(), new SceneSource("Ambush", new[] { "homebrew:fairy-curse", "homebrew:homesick" }));

        Assert.Equal(new[] { (Curse, true), (Homesick, false) }, suggestions.Select(s => (s.Name, s.Valued)));
    }

    // ---- The stored form ----

    [Fact]
    public void ABookConditionIsStoredByItsRulesName_AndACampaignOneByItsEntryId_NeverByName()
    {
        var system = System();

        Assert.Equal("Prone", ConditionLists.Item(system, "prone"));
        Assert.Equal("homebrew:chill", ConditionLists.Item(system, Chill));
        Assert.Equal("homebrew:chill", ConditionLists.Item(system, "otherworldly CHILL"));
        Assert.Null(ConditionLists.Item(system, "Marked by the hunter"));
        Assert.Null(ConditionLists.Item(system, "  "));
    }

    [Fact]
    public void ATranslatedBookName_IsStoredAsTheRulesName()
    {
        var russian = System().Localize("ru");
        var condition = russian.Conditions.First(c => russian.DisplayCondition(c) != c);
        var written = russian.DisplayCondition(condition);

        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru");
            Assert.Equal(condition, ConditionLists.Item(russian, written));
            // And the same word twice (or the rules name beside it) is one item once the list is tidied.
            Assert.Equal(new[] { condition }, ConditionLists.Tidy(new[] { ConditionLists.Item(russian, written), ConditionLists.Item(russian, condition) }));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void AnItemThatNamesNothingNow_DoesNotResolve_ButKeepsWhatIsLeftOfIt()
    {
        var system = System();

        var gone = ConditionLists.Resolve(system, "homebrew:deleted-long-ago");
        var live = ConditionLists.Resolve(system, "homebrew:chill");
        var book = ConditionLists.Resolve(system, "Prone");

        Assert.False(gone.Resolves);
        Assert.Equal("deleted-long-ago", gone.Shown);
        Assert.Null(gone.RulesName);
        Assert.Equal((true, true, Chill, Chill), (live.Resolves, live.Campaign, live.Shown, live.RulesName));
        Assert.Equal((true, false, "Prone"), (book.Resolves, book.Campaign, book.RulesName));
    }

    [Fact]
    public void ACampaignConditionRenamed_ShowsItsNewName_BecauseTheListNamesTheEntry()
    {
        var renamed = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[] { (new CampaignConditionDefinition { EntryId = "chill", Name = "Winter's breath" }, new ConditionEffectDefinition()) });

        Assert.Equal("Winter's breath", ConditionLists.Resolve(renamed, "homebrew:chill").Shown);
        Assert.Equal("Winter's breath", Assert.Single(SceneConditions.Suggest(renamed, new SceneSource("x", new[] { "homebrew:chill" }))).Name);
    }

    [Fact]
    public void Tidy_TrimsDropsBlanksAndRepeats_AndCapsTheList()
    {
        var tidy = ConditionLists.Tidy(new[] { " Prone ", "prone", "", "  ", "Blinded", null });

        Assert.Equal(new[] { "Prone", "Blinded" }, tidy);
        Assert.Equal(ConditionLists.MaxItems, ConditionLists.Tidy(Enumerable.Range(0, 60).Select(i => "c" + i)).Count);
    }

    [Fact]
    public void TheSceneHolds_OnlyIds_AndNeverReachesTheRuntimesSnapshots()
    {
        // The suggestions are the GM's page's own: the runtime's snapshot types carry the ids of the place and plan (as today) and no list of conditions.
        var names = new[] { typeof(EncounterSnapshot), typeof(RuntimeSnapshot), typeof(ParticipantSnapshot) }
            .SelectMany(t => t.GetProperties().Select(p => p.Name + ":" + p.PropertyType.Name)).ToList();

        Assert.DoesNotContain(names, n => n.Contains("Suggest", StringComparison.OrdinalIgnoreCase) || n.Contains("SceneSource", StringComparison.Ordinal));
        Assert.DoesNotContain(names, n => n.StartsWith("Conditions:", StringComparison.Ordinal));
        Assert.Contains("PreparedEncounterId:String", names);
    }
}
