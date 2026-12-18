using Codex.Core;
using Codex.Core.WorldBuilder;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// CC9 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (6.1, 5.4): the world builder's <c>place</c> and <c>encounter</c> entries (and edits of them) list conditions. A name is a book condition (as the system
/// or the game master's language writes it), the ref of a condition entry in the same proposal, or <c>existing:homebrew:condition/&lt;id&gt;</c>; the check settles each, and a name that is none of
/// them goes back to the model. Saving stores the rules name or <c>homebrew:&lt;EntryId&gt;</c>, with the conditions saved before the places and encounters that list them. An edit that leaves
/// the list out keeps it; one that gives it replaces it. The campaign's real srd5e system over the encounter tests' small campaign.
/// </summary>
public class WorldBuilderConditionListTests
{
    private static readonly SystemDefinition Srd5e = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private sealed class Kit
    {
        public EncounterWorld W { get; } = new(system: Srd5e);
        public WorldBuilderService Builder { get; }
        public CampaignConditionsService Conditions { get; }

        /// <summary>How many condition entries were stored when each place was, so the order of saving is on the record.</summary>
        public List<(string Place, int Entries)> PlaceOrder { get; } = new();

        public Kit(params HomebrewEntryDocument[] existing)
        {
            W.Brews.AddRange(existing);
            var catalog = Substitute.For<ISystemCatalog>();
            catalog.GetDefinition("demo").Returns(Srd5e);
            catalog.GetDisplayName(Arg.Any<string>()).Returns("Demo");
            catalog.GetUISchemas(Arg.Any<string>()).Returns(Enumerable.Empty<UISchema>());
            var components = new ComponentRegistry();
            components.Register<ResourcePoolComponent>();
            components.Register<ActiveEffectsComponent>();
            Conditions = new CampaignConditionsService(catalog, W.HomebrewRepo, NullLogger<CampaignConditionsService>.Instance, W.ActorRepo,
                (_, _) => Task.FromResult<CampaignAccess?>(W.Gm), components, null, W.RegionRepo, W.Plans);
            W.HomebrewRepo.GetOfTypeForCampaignAsync(Arg.Any<string>(), Arg.Any<string>())
                .Returns(ci => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(W.Brews.Where(e => string.Equals(e.Type, ci.ArgAt<string>(1), StringComparison.OrdinalIgnoreCase)).ToList()));
            W.HomebrewRepo.GetVisibleAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>()).Returns(ci => Task.FromResult(W.Brews.FirstOrDefault(e => e.Id == ci.ArgAt<string>(0))));
            W.HomebrewRepo.TrySaveAsync(Arg.Any<HomebrewEntryDocument>(), Arg.Any<CampaignAccess>()).Returns(ci =>
            {
                var entry = ci.Arg<HomebrewEntryDocument>();
                if (string.IsNullOrEmpty(entry.Id)) entry.Id = $"entry-{W.Brews.Count + 1}";
                if (!W.Brews.Contains(entry)) W.Brews.Add(entry);
                Conditions.Drop(entry.CampaignId);
                return true;
            });
            W.HomebrewRepo.TryDeleteAsync(Arg.Any<string>(), Arg.Any<CampaignAccess>()).Returns(ci =>
            {
                Conditions.Drop(W.Campaign.Id);
                return W.Brews.RemoveAll(e => e.Id == ci.ArgAt<string>(0)) > 0;
            });
            // A place is stored in the region the encounter tests' regions repository hands out: a new one is added, one it already has is replaced.
            W.RegionRepo.UpsertLocationAsync(Arg.Any<string>(), Arg.Any<LocationDocument>(), Arg.Any<CampaignAccess>()).Returns(ci =>
            {
                var place = ci.ArgAt<LocationDocument>(1);
                PlaceOrder.Add((place.Name, W.Brews.Count));
                var at = W.Region.Locations.FindIndex(l => l.Id == place.Id);
                if (at >= 0) W.Region.Locations[at] = place;
                else W.Region.Locations.Add(place);
                return true;
            });
            W.RegionRepo.RemoveListedConditionAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(ci =>
                Task.FromResult(W.Region.Locations.Count(l => l.Conditions.RemoveAll(c => c == ci.ArgAt<string>(1)) > 0)));
            var wiki = Substitute.For<IWikiRepository>();
            var pages = new List<WikiPageDocument>();
            wiki.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => pages.ToList().AsEnumerable());
            wiki.TrySaveAsync(Arg.Any<WikiPageDocument>(), Arg.Any<CampaignAccess>()).Returns(ci =>
            {
                var page = ci.Arg<WikiPageDocument>();
                if (string.IsNullOrEmpty(page.Id))
                {
                    page.Id = $"page-{pages.Count + 1}";
                    page.Slug = WikiText.Slugify(page.Title);
                    pages.Add(page);
                }

                return SaveOutcome.Saved;
            });
            var facts = Substitute.For<IFactRepository>();
            facts.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>(), Arg.Any<IReadOnlySet<string>>()).Returns(_ => Array.Empty<FactDocument>().AsEnumerable());
            Builder = new WorldBuilderService(catalog, W.Library, W.HomebrewRepo, wiki, facts, null!, W.RegionRepo, Substitute.For<ICampaignRepository>(), W.ActorRepo, null!,
                encounters: W.Service, conditions: Conditions);
        }

        public Task<ProposalCheck> CheckAsync(string entries) => Builder.CheckAsync(W.Campaign, W.Gm, $$"""{"entries": [{{entries}}]}""");

        public WorldChat Chat(IChatClient model) => new(Builder, () => Task.FromResult(model), W.Campaign, W.Gm);
    }

    private static string Condition(string reference = "c", string name = "Otherworldly chill") =>
        $$$"""
        {"ref": "{{{reference}}}", "kind": "homebrew", "type": "condition", "name": "{{{name}}}", "text": "A wight's touch leaves the cold of the grave in your bones.",
         "properties": {"modifiers": [{"target": "attack", "amount": -2}], "ends": {"moment": "Long Rest"} }}
        """;

    private static string Place(string conditions, string reference = "p") =>
        $$$"""{"ref": "{{{reference}}}", "kind": "place", "name": "Wine cellar", "placeKind": "room", "parent": "existing:place:hall", "text": "Casks and a strongbox.", "conditions": {{{conditions}}}}""";

    private static string Proposal(params string[] entries) => $$$"""{"proposal": {"entries": [{{{string.Join(",", entries)}}}]}}""";

    private static HomebrewEntryDocument ExistingChill() => new()
    {
        Id = "doc-chill", CampaignId = EncounterWorld.CampaignId, SystemId = "demo", Type = "condition", EntryId = "chill", Name = "Chill", Description = "Cold.",
        Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -2L } } }
    };

    // ---- The model proposes, the check settles, saving stores ----

    [Fact]
    public async Task AScriptedModel_ProposesAConditionAndAPlaceThatListsItByRef_BothSaveInOrder_AndThePlaceStoresTheEntryId()
    {
        var kit = new Kit();
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Proposal(Condition(), Place("""["c", "prone"]"""))),
            _ => new ChatMessage(ChatRole.Assistant, "A cellar with a cold curse is ready to review."));
        var chat = kit.Chat(model);

        await chat.SendAsync("A cellar a wight haunts.", _ => { }, CancellationToken.None);

        Assert.NotNull(chat.Proposal);
        Assert.Empty(kit.W.Brews); // nothing is saved by proposing
        var card = chat.Proposal!.Drafts.Single(d => d.Ref == "p").Conditions;
        Assert.Equal(new[] { "Otherworldly chill", "Prone" }, card.Select(c => c.Shown)); // the card says what it lists, as the game master reads it
        await chat.ApplyAsync();

        var entry = Assert.Single(kit.W.Brews);
        var cellar = Assert.Single(kit.W.Region.Locations, l => l.Name == "Wine cellar");
        // A campaign condition is stored by its entry id, never its name; the book one by its rules name (typed in lower case).
        Assert.Equal(new[] { "homebrew:" + entry.EntryId, "Prone" }, cellar.Conditions);
        // Conditions are saved before the places that list them.
        Assert.Equal(("Wine cellar", 1), Assert.Single(kit.PlaceOrder));
    }

    [Fact]
    public async Task AnUnknownName_GoesBackToTheModelAsAProblem_AndTheDraftIsNotReady()
    {
        var kit = new Kit();
        string? told = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Proposal(Place("""["Blorp"]"""))),
            sent =>
            {
                told = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "I will fix the name.");
            });
        var chat = kit.Chat(model);

        await chat.SendAsync("A cellar.", _ => { }, CancellationToken.None);

        Assert.Null(chat.Proposal);
        Assert.Contains("Nothing was proposed", told);
        Assert.Contains("p (place 'Wine cellar'): conditions: 'Blorp' is not a condition of this system or of the campaign", told);
    }

    [Fact]
    public async Task ARefThatIsNotAConditionEntry_AnEntryTheSameProposalDeletes_AndAnUnknownExistingId_AreProblems()
    {
        var kit = new Kit(ExistingChill());

        var wrongRef = await kit.CheckAsync(Condition() + "," + Place("""["h"]""") + """,{"ref": "h", "kind": "wiki", "name": "Notes", "text": "x"}""");
        var deleted = await kit.CheckAsync(Place("""["existing:homebrew:condition/chill"]""") + """,{"ref": "d", "kind": "edit", "target": "existing:homebrew:condition/chill", "delete": true}""");
        var unknown = await kit.CheckAsync(Place("""["existing:homebrew:condition/never-made"]"""));

        Assert.False(wrongRef.Ok);
        Assert.Contains("which is not a campaign condition", Assert.Single(wrongRef.Errors));
        Assert.False(deleted.Ok);
        Assert.Contains("is deleted by this same proposal", Assert.Single(deleted.Errors));
        Assert.False(unknown.Ok);
        Assert.Contains("is not a campaign condition the campaign has", Assert.Single(unknown.Errors));
    }

    [Fact]
    public async Task AnExistingCampaignCondition_IsListedByItsEntryId_AndTheNameItHasNowIsShownOnTheCard()
    {
        var kit = new Kit(ExistingChill());

        var check = await kit.CheckAsync(Place("""["existing:homebrew:condition/chill", "Chill"]"""));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        // The two spellings are one condition, listed once.
        var listed = Assert.Single(check.Bundle.Drafts).Conditions;
        Assert.Equal(("chill", "Chill"), (Assert.Single(listed).EntryId, listed[0].Shown));
        await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);
        Assert.Equal(new[] { "homebrew:chill" }, kit.W.Region.Locations.Single(l => l.Name == "Wine cellar").Conditions);
    }

    [Fact]
    public async Task AnEncounter_ListsConditionsAtSave_ByTheEntryIdOfTheOneThisProposalMade()
    {
        var kit = new Kit();
        var check = await kit.CheckAsync(Condition() + """
            ,{"ref": "e", "kind": "encounter", "name": "Cellar ambush", "place": "existing:place:cellar", "creatures": [{"entry": "monster/bandit", "count": 2}], "conditions": ["c", "Blinded"]}
            """);
        Assert.True(check.Ok, string.Join("; ", check.Errors));

        await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);

        var plan = Assert.Single(kit.W.Plans.Held.Values);
        Assert.Equal(new[] { "homebrew:" + Assert.Single(kit.W.Brews).EntryId, "Blinded" }, plan.Conditions);
    }

    [Fact]
    public async Task LeavingOutTheCondition_LeavesOutTheListersToo_AndKeepingAListerBringsTheConditionBack()
    {
        var kit = new Kit();
        var check = await kit.CheckAsync(Condition() + "," + Place("""["c"]""") + """
            ,{"ref": "e", "kind": "encounter", "name": "Cellar ambush", "place": "p", "creatures": [{"entry": "monster/bandit"}], "conditions": ["c"]}
            """);
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        var bundle = check.Bundle;

        var skipped = bundle.Skip(bundle.Find("c")!);

        // The place and the encounter would be saved listing nothing: both go with it.
        Assert.Equal(new[] { "e", "p" }, skipped.Select(d => d.Ref).Order(StringComparer.Ordinal));
        Assert.All(bundle.Drafts, d => Assert.False(d.Selected));
        var back = bundle.Select(bundle.Find("e")!);
        Assert.Contains(bundle.Find("c")!, back);
        Assert.True(bundle.Find("c")!.Selected && bundle.Find("p")!.Selected);
    }

    [Fact]
    public async Task ABookNameWrittenInTheGameMastersLanguage_IsStoredAsTheRulesName_Once()
    {
        var russian = Srd5e.Localize("ru");
        var condition = russian.Conditions.First(c => russian.DisplayCondition(c) != c);
        var written = russian.DisplayCondition(condition);
        var kit = new Kit();
        var previous = Thread.CurrentThread.CurrentUICulture;
        try
        {
            Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("ru");

            var check = await kit.CheckAsync(Place($"""["{written}", "{condition}"]"""));

            Assert.True(check.Ok, string.Join("; ", check.Errors));
            await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);
        }
        finally
        {
            Thread.CurrentThread.CurrentUICulture = previous;
        }

        Assert.Equal(new[] { condition }, kit.W.Region.Locations.Single(l => l.Name == "Wine cellar").Conditions);
    }

    // ---- An edit keeps the list, or replaces it ----

    [Fact]
    public async Task APlaceEdit_ThatLeavesOutConditions_KeepsTheStoredList_AndOneThatGivesThemReplacesIt_OrClearsIt()
    {
        var kit = new Kit(ExistingChill());
        var cellar = kit.W.Region.Locations.Single(l => l.Id == "cellar");
        cellar.Conditions.AddRange(new[] { "Prone", "homebrew:chill" });

        async Task ApplyAsync(string edit)
        {
            var check = await kit.CheckAsync(edit);
            Assert.True(check.Ok, string.Join("; ", check.Errors));
            await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);
        }

        // Text only: the list is not touched (an empty list says nothing either).
        await ApplyAsync("""{"ref": "x", "kind": "edit", "target": "existing:place:cellar", "text": "Damp, with a draught.", "conditions": []}""");
        var after = kit.W.Region.Locations.Single(l => l.Id == "cellar");
        Assert.Equal("Damp, with a draught.", after.Description);
        Assert.Equal(new[] { "Prone", "homebrew:chill" }, after.Conditions);

        // Given: replaces it in full.
        await ApplyAsync("""{"ref": "x", "kind": "edit", "target": "existing:place:cellar", "conditions": ["Blinded"]}""");
        Assert.Equal(new[] { "Blinded" }, kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions);

        // ["none"] clears it.
        await ApplyAsync("""{"ref": "x", "kind": "edit", "target": "existing:place:cellar", "conditions": ["none"]}""");
        Assert.Empty(kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions);
    }

    [Fact]
    public async Task AnEncounterEdit_ThatLeavesOutConditions_KeepsTheStoredList_AndOneThatGivesThemReplacesIt()
    {
        var kit = new Kit();
        var plan = new PreparedEncounterDocument { CampaignId = EncounterWorld.CampaignId, Name = "Ambush", PlaceId = "cellar", RegionId = "r1", Conditions = { "Prone", "homebrew:chill" }, Lines = { EncounterWorld.Bandits(2) } };
        Assert.True((await kit.W.Service.SaveAsync(kit.W.Campaign, kit.W.Gm, plan)).Saved);
        var target = "existing:encounter:" + plan.Id["preparedencounters/".Length..];

        async Task ApplyAsync(string edit)
        {
            var check = await kit.CheckAsync(edit);
            Assert.True(check.Ok, string.Join("; ", check.Errors));
            await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);
        }

        await ApplyAsync($$"""{"ref": "x", "kind": "edit", "target": "{{target}}", "rename": "Cellar ambush"}""");
        Assert.Equal("Cellar ambush", kit.W.Plans.Held[plan.Id].Name);
        Assert.Equal(new[] { "Prone", "homebrew:chill" }, kit.W.Plans.Held[plan.Id].Conditions);

        await ApplyAsync($$"""{"ref": "x", "kind": "edit", "target": "{{target}}", "conditions": ["Blinded"]}""");
        Assert.Equal(new[] { "Blinded" }, kit.W.Plans.Held[plan.Id].Conditions);
    }

    [Fact]
    public async Task AnEditThatOnlyGivesConditions_IsAnEdit_AndADeleteWithThemIsNotADelete()
    {
        var kit = new Kit();

        var only = await kit.CheckAsync("""{"ref": "x", "kind": "edit", "target": "existing:place:cellar", "conditions": ["Prone"]}""");
        var mixed = await kit.CheckAsync("""{"ref": "y", "kind": "edit", "target": "existing:place:cellar", "delete": true, "conditions": ["Prone"]}""");

        Assert.True(only.Ok, string.Join("; ", only.Errors));
        Assert.True(only.Bundle.Drafts.Single().ConditionsGiven);
        Assert.False(mixed.Ok);
        Assert.Contains("a \"delete\" stands alone", Assert.Single(mixed.Errors));
    }

    // ---- The model sees the list it would replace ----

    [Fact]
    public async Task ReadingAPlaceOrAnEncounter_ShowsItsStoredList_AndAnEditThatReplacesItCarriesWhatItWas()
    {
        var kit = new Kit(ExistingChill());
        kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions.AddRange(new[] { "Prone", "homebrew:chill", "homebrew:long-gone" });
        var plan = new PreparedEncounterDocument { CampaignId = EncounterWorld.CampaignId, Name = "Ambush", PlaceId = "cellar", RegionId = "r1", Conditions = { "Blinded", "homebrew:chill" }, Lines = { EncounterWorld.Bandits(2) } };
        Assert.True((await kit.W.Service.SaveAsync(kit.W.Campaign, kit.W.Gm, plan)).Saved);
        var route = plan.Id["preparedencounters/".Length..];

        var place = await kit.Builder.PageAsync(kit.W.Gm, "existing:place:cellar", kit.W.Campaign);
        var fight = await kit.Builder.PageAsync(kit.W.Gm, "existing:encounter:" + route, kit.W.Campaign);
        var bare = await kit.Builder.PageAsync(kit.W.Gm, "existing:place:hall", kit.W.Campaign);

        // The shown name, and the key the model writes it by; a stale one says so.
        Assert.Contains("Prone", place);
        Assert.Contains("Chill (existing:homebrew:condition/chill)", place);
        Assert.Contains("long-gone (no longer in the rules)", place);
        Assert.Contains("Blinded", fight);
        Assert.Contains("Chill (existing:homebrew:condition/chill)", fight);
        Assert.Contains("conditions: none", bare);

        var placeEdit = await kit.CheckAsync("""{"ref": "x", "kind": "edit", "target": "existing:place:cellar", "conditions": ["Frightened"]}""");
        var fightEdit = await kit.CheckAsync($$"""{"ref": "y", "kind": "edit", "target": "existing:encounter:{{route}}", "conditions": ["none"]}""");
        var textOnly = await kit.CheckAsync("""{"ref": "z", "kind": "edit", "target": "existing:place:cellar", "text": "Damp."}""");

        Assert.True(placeEdit.Ok, string.Join("; ", placeEdit.Errors));
        Assert.True(fightEdit.Ok, string.Join("; ", fightEdit.Errors));
        Assert.Contains("Chill (existing:homebrew:condition/chill)", placeEdit.Bundle.Drafts.Single().ConditionsBefore);
        Assert.Contains("Prone", placeEdit.Bundle.Drafts.Single().ConditionsBefore);
        Assert.Equal("Blinded, Chill (existing:homebrew:condition/chill)", fightEdit.Bundle.Drafts.Single().ConditionsBefore);
        Assert.Null(textOnly.Bundle.Drafts.Single().ConditionsBefore); // an edit that keeps the list has nothing to say about it
    }

    // ---- The removal ----

    [Fact]
    public async Task ARemovalOfAListedCondition_NamesWhatItIsTakenOff_AndTakesItOffThoseListsWhenApplied()
    {
        var kit = new Kit(ExistingChill());
        kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions.AddRange(new[] { "homebrew:chill", "Prone" });
        kit.W.Region.Locations.Single(l => l.Id == "hall").Conditions.Add("homebrew:chill");
        var plan = new PreparedEncounterDocument { CampaignId = EncounterWorld.CampaignId, Name = "Ambush", Conditions = { "homebrew:chill" }, Lines = { EncounterWorld.Bandits(2) } };
        Assert.True((await kit.W.Service.SaveAsync(kit.W.Campaign, kit.W.Gm, plan)).Saved);
        var stamp = kit.W.Plans.Held[plan.Id].UpdatedAt;

        var check = await kit.CheckAsync("""{"ref": "d", "kind": "edit", "target": "existing:homebrew:condition/chill", "delete": true}""");

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        var removal = Assert.Single(check.Bundle.Drafts);
        Assert.Equal(new[] { "Cellar", "Hall", "Ambush" }, removal.TakenOffNames);
        removal.Selected = true;
        await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);

        Assert.Empty(kit.W.Brews);
        Assert.Equal(new[] { "Prone" }, kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions);
        Assert.Empty(kit.W.Region.Locations.Single(l => l.Id == "hall").Conditions);
        Assert.Empty(kit.W.Plans.Held[plan.Id].Conditions);
        Assert.Equal(stamp, kit.W.Plans.Held[plan.Id].UpdatedAt);
    }

    [Fact]
    public async Task ARemoval_WhoseSweepFails_StillRemovesTheEntry_AndSaysWhichListsStillHoldIt()
    {
        var kit = new Kit(ExistingChill());
        kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions.Add("homebrew:chill");
        kit.W.RegionRepo.RemoveListedConditionAsync(Arg.Any<string>(), Arg.Any<string>()).Returns<Task<int>>(_ => throw new InvalidOperationException("db down"));
        var check = await kit.CheckAsync("""{"ref": "d", "kind": "edit", "target": "existing:homebrew:condition/chill", "delete": true}""");
        check.Bundle.Drafts.Single().Selected = true;

        var result = await kit.Builder.SaveAsync(kit.W.Campaign, kit.W.Gm, check.Bundle);

        Assert.Empty(kit.W.Brews);
        var removed = Assert.Single(result.Changes);
        Assert.True(removed.Removed);
        Assert.Equal(new[] { "Cellar" }, removed.StillListedBy);
        // The place still lists it: the GM is told so, not left to find a dead name.
        Assert.Contains("homebrew:chill", kit.W.Region.Locations.Single(l => l.Id == "cellar").Conditions);
    }
}
