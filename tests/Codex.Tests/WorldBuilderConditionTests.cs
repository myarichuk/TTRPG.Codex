using Codex.Core.AI;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Services;
using Microsoft.Extensions.AI;

namespace Codex.Tests;

/// <summary>CC8 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (5.4): the world builder proposes a campaign condition as a homebrew draft of the condition type. The parser keeps its four keys, the guide tells the
/// model the system's own vocabulary, the check is the homebrew form's (<see cref="CampaignConditionsService.CheckAsync(Codex.Persistence.CampaignDocument, ContentEntry, bool)"/>) and an error goes
/// back to the model, and the save checks again. Driven through the chat's own tool loop with the scripted model, as the other world builder tests are.</summary>
public class WorldBuilderConditionTests
{
    private static readonly SystemDefinition Srd5e = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
    private static readonly SystemDefinition Degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));

    private static WorldBuilderTests.Saving Builder(params HomebrewEntryDocument[] existing) => WorldBuilderTests.ServiceWithConditions(Srd5e, null, existing);

    private static string Condition(string name = "Otherworldly chill", string target = "attack", string reference = "c", string ends = """{"moment": "Long Rest"}""") =>
        $$$"""
        {"ref": "{{{reference}}}", "kind": "homebrew", "type": "condition", "name": "{{{name}}}", "text": "A wight's touch leaves the cold of the grave in your bones.",
         "properties": {"modifiers": [{"target": "{{{target}}}", "amount": -2}], "ends": {{{ends}}}}}
        """;

    private static string Entries(params string[] entries) => $$$"""{"entries": [{{{string.Join(",", entries)}}}]}""";

    private static string Proposal(params string[] entries) => $$$"""{"proposal": {"entries": [{{{string.Join(",", entries)}}}]}}""";

    private static HomebrewEntryDocument Chill() => new()
    {
        CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "chill", Name = "Chill", Description = "Cold.",
        Properties = new() { ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "attack", ["amount"] = -2L } } }
    };

    // ---- The parser ----

    [Fact]
    public async Task TheParser_KeepsTheFourKeysOfAConditionDraft_AndStillDropsUnknownKeysOnOtherTypes()
    {
        var saving = Builder();

        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            """
            {"ref": "c", "kind": "homebrew", "type": "condition", "name": "Fairy curse", "text": "The fair folk took offence.",
             "properties": {"modifiers": [{"target": "check", "amount": "-value"}], "value": {"max": 3, "decrease": {"on": "Long Rest", "by": 1}},
                            "implies": ["Charmed"], "ends": {"rounds": 3}, "junk": {"a": 1}}}
            """,
            """{"ref": "m", "kind": "homebrew", "type": "monster", "name": "Gull Hag", "text": "A hag.", "properties": {"modifiers": [{"target": "ac", "amount": 1}], "value": {"max": 3}, "implies": ["Charmed"], "ends": {"rounds": 3}}}"""));

        var made = check.Bundle.Drafts.Single(d => d.Ref == "c").Properties;
        Assert.Equal(new[] { "ends", "implies", "modifiers", "value" }, made.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var modifier = Assert.IsType<Dictionary<string, object>>(Assert.IsType<List<object>>(made["modifiers"]).Single());
        Assert.Equal(("check", "-value"), (modifier["target"], modifier["amount"]));
        Assert.Equal(3L, Assert.IsType<Dictionary<string, object>>(made["value"])["max"]);
        Assert.Equal("Charmed", Assert.IsType<List<object>>(made["implies"]).Single());
        Assert.Equal(3L, Assert.IsType<Dictionary<string, object>>(made["ends"])["rounds"]);
        // Another type's draft keeps only its own fields.
        Assert.Empty(check.Bundle.Drafts.Single(d => d.Ref == "m").Properties.Keys.Intersect(CampaignConditions.ReservedKeys));
    }

    [Fact]
    public void TheExtras_AreTheConditionTypesFourKeys_AndNoOtherTypesHaveThem()
    {
        Assert.Equal(new[] { "modifiers", "value", "implies", "ends" }, EntryGuide.Extras(Srd5e, "condition").Select(f => f.Key));
        Assert.All(EntryGuide.Extras(Srd5e, "condition"), f => Assert.Equal("AsWritten", f.Type));
        Assert.DoesNotContain(EntryGuide.Extras(Srd5e, "hazard"), f => CampaignConditions.ReservedKeys.Contains(f.Key));
        Assert.DoesNotContain(EntryGuide.Extras(Srd5e, "monster"), f => CampaignConditions.ReservedKeys.Contains(f.Key));
    }

    // ---- The guide ----

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void TheGuide_ListsExactlyTheVocabularysTargetsTypesAndMoments(string id)
    {
        var system = id == "srd5e" ? Srd5e : Degrees;
        var vocabulary = ConditionVocabulary.For(system);

        var guide = ConditionGuide.For(system, "condition")!;

        Assert.Contains("Targets: " + string.Join(", ", vocabulary.Targets.Select(t => t.Described)) + ". ", guide);
        Assert.Contains("one of: " + string.Join(", ", vocabulary.DecreaseMoments.Select(m => m.Described)) + ".", guide);
        Assert.Contains("Moments: " + string.Join(", ", vocabulary.EndMoments.Select(m => m.Described)) + ".", guide);
        if (vocabulary.ModifierTypes.Count > 0) Assert.Contains("Types: " + string.Join(", ", vocabulary.ModifierTypes) + ";", guide);
        // The conditions it may bring, valued ones marked: every name the vocabulary lists, and no other.
        var names = guide[(guide.IndexOf("Names: ", StringComparison.Ordinal) + "Names: ".Length)..];
        names = names[..names.IndexOf(". A \"value\" only",StringComparison.Ordinal)];
        Assert.Equal(vocabulary.Implied.Select(i => i.Name), names.Split(", ").Select(n => n.Split(" (")[0]));
        Assert.Equal(guide, EntryGuide.For(system, "condition"));
        Assert.Null(ConditionGuide.For(system, "spell"));
    }

    [Fact]
    public void TheGuide_SaysWhatACampaignConditionIs_ThatNoNumbersIsFine_AndThatTheCapsHold()
    {
        var guide = ConditionGuide.For(Srd5e, "condition")!;

        Assert.Contains("campaign condition is a condition of this campaign alone", guide);
        Assert.Contains("fine and often right", guide);
        Assert.Contains("never copy the text of a condition the rules have", guide);
        Assert.Contains("keep to few effects", guide);
        Assert.Contains($"never more than {CampaignConditions.MaxModifiers} modifiers or {CampaignConditions.MaxImplies} brought conditions", guide);
        Assert.Contains("Example: ", guide);
    }

    // ---- The check, through the chat ----

    [Fact]
    public async Task AScriptedModelProposesACondition_TheCheckPasses_ItSavesUnpublished_AndReadsBack()
    {
        var saving = Builder();
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Proposal(Condition())),
            _ => new ChatMessage(ChatRole.Assistant, "A cold curse is ready to review."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        await chat.SendAsync("A wight's chill, please.", _ => { }, CancellationToken.None);

        Assert.NotNull(chat.Proposal);
        Assert.Empty(saving.Entries); // nothing is saved by proposing
        await chat.ApplyAsync();

        var entry = Assert.Single(saving.Entries);
        Assert.False(entry.IsPublished);
        Assert.Equal("condition", entry.Type);
        var read = CampaignConditions.Read(entry.ToEntry());
        Assert.Empty(read.Problems);
        var modifier = Assert.Single(read.Effect.Modifiers);
        Assert.Equal(("attack", "-2"), (modifier.Target, modifier.Amount));
        Assert.Equal("Long Rest", read.Definition.Ends!.Moment);
        // And it is a condition the merged definition takes: the same check, as the repository's reader makes it.
        Assert.Empty(CampaignConditions.Check(Srd5e, entry.ToEntry()));
    }

    [Fact]
    public async Task AnUnknownTarget_GoesBackToTheModelAsAProblem_AndTheDraftIsNotReady()
    {
        var saving = Builder();
        string? told = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Proposal(Condition(target: "spd"))),
            sent =>
            {
                told = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "I will fix the target.");
            });
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        await chat.SendAsync("A wight's chill, please.", _ => { }, CancellationToken.None);

        Assert.Null(chat.Proposal);
        Assert.Contains("Nothing was proposed", told);
        Assert.Contains("c (homebrew 'Otherworldly chill'): modifiers[0]: 'spd' is not a number this system's sheet has, so the effect would do nothing.", told);
        Assert.Empty(saving.Entries);
    }

    [Fact]
    public async Task AnUnknownTarget_IsAnErrorOfTheCheck_WithItsFieldPath()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(target: "spd")));

        Assert.False(check.Ok);
        Assert.Contains("modifiers[0]", Assert.Single(check.Errors));
    }

    [Fact]
    public async Task ABookConditionsName_IsRefusedWithItsReason()
    {
        var book = Srd5e.Conditions[0];

        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: book)));

        Assert.False(check.Ok);
        Assert.Contains($"'{book}' is already a condition or effect of this system", Assert.Single(check.Errors));
    }

    [Fact]
    public async Task TheNameOfAnExistingCampaignCondition_IsRefusedWithItsReason()
    {
        var check = await Builder(Chill()).Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: "chill")));

        Assert.False(check.Ok);
        Assert.Contains("'chill' is already a condition of this campaign", Assert.Single(check.Errors));
    }

    [Fact]
    public async Task TwoDraftsOfOneProposal_CannotTakeOneName_NoMatterTheCase()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: "Gloom", reference: "a"), Condition(name: " gloom ", reference: "b")));

        Assert.False(check.Ok);
        var error = Assert.Single(check.Errors);
        Assert.StartsWith("b (homebrew ", error);
        Assert.Contains("'gloom' is already a condition of this campaign", error);
    }

    [Fact]
    public async Task TwoDraftsWithNamesOfTheirOwn_PassTogether_AndBothSave()
    {
        var saving = Builder();
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: "Gloom", reference: "a"), Condition(name: "Dread", reference: "b")));
        Assert.True(check.Ok, string.Join("; ", check.Errors));

        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle);

        Assert.Equal(new[] { "Dread", "Gloom" }, saving.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    // ---- An edit of an existing condition ----

    [Fact]
    public async Task AnEditOfAnExistingCondition_IsCheckedAsAnEdit_SoItsOwnNameIsNotAClash_AndItSavesThatWay()
    {
        var saving = Builder(Chill());
        const string edit = """{"ref": "e", "kind": "edit", "target": "existing:homebrew:condition/chill", "properties": {"modifiers": [{"target": "attack", "amount": -3}]}}""";

        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(edit));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        // The same name as a new draft is a clash, so the edit passed because it was judged as one.
        Assert.False((await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: "Chill")))).Ok);

        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle);

        var saved = saving.Entries.Last();
        var modifier = Assert.Single(CampaignConditions.Read(saved.ToEntry()).Effect.Modifiers);
        Assert.Equal("-3", modifier.Amount);
    }

    [Fact]
    public async Task AnEditThatRenamesToABookCondition_OrBreaksTheShape_IsRefused()
    {
        var saving = Builder(Chill());
        var book = Srd5e.Conditions[0];

        var rename = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries($$"""{"ref": "e", "kind": "edit", "target": "existing:homebrew:condition/chill", "rename": "{{book}}"}"""));
        var target = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            """{"ref": "e", "kind": "edit", "target": "existing:homebrew:condition/chill", "properties": {"modifiers": [{"target": "spd", "amount": -3}]}}"""));

        Assert.False(rename.Ok);
        Assert.Contains("is already a condition or effect of this system", Assert.Single(rename.Errors));
        Assert.False(target.Ok);
        Assert.Contains("modifiers[0]", Assert.Single(target.Errors));
    }

    // ---- Keys kept as written ----

    private static string Bare(string properties, string reference = "c", string name = "Fairy curse") =>
        $$$"""{"ref": "{{{reference}}}", "kind": "homebrew", "type": "condition", "name": "{{{name}}}", "text": "The fair folk took offence.", "properties": {{{properties}}}}""";

    [Fact]
    public async Task AValueWrittenAsTrue_IsKept_AndSavesAsAValuedCondition()
    {
        var saving = Builder();
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare("""{"value": true}""")));
        Assert.True(check.Ok, string.Join("; ", check.Errors));

        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle);

        Assert.NotNull(CampaignConditions.Read(Assert.Single(saving.Entries).ToEntry()).Effect.Value);
    }

    [Fact]
    public async Task ImpliesWrittenAsOneName_IsKept_AndBringsIt()
    {
        var saving = Builder();
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare("""{"implies": "Charmed"}""")));
        Assert.True(check.Ok, string.Join("; ", check.Errors));

        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle);

        Assert.Equal("Charmed", Assert.Single(CampaignConditions.Read(Assert.Single(saving.Entries).ToEntry()).Effect.Implies).Condition);
    }

    [Theory]
    [InlineData("""{"ends": "Long Rest"}""", "ends")]
    [InlineData("""{"ends": 3}""", "ends")]
    [InlineData("""{"value": 3}""", "value")]
    public async Task AKeyWrittenInTheWrongShape_IsAProblemWithItsPath_NotSilentlyDropped(string properties, string path)
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare(properties)));

        Assert.False(check.Ok);
        Assert.StartsWith($"c (homebrew 'Fairy curse'): {path}: ", Assert.Single(check.Errors));
    }

    [Fact]
    public void AKeyTheTypeDeclaresAsAField_IsItsOwnField_NotAnExtra()
    {
        var system = new SystemDefinition
        {
            Id = "t",
            EntityTypes = new List<ContentTypeDefinition>
            {
                new() { Type = "condition", CampaignConditions = true, Fields = { new FieldDefinition("value", "Value", FieldType.Text) } }
            }
        };

        Assert.Equal(new[] { "modifiers", "implies", "ends" }, EntryGuide.Extras(system, "condition").Select(f => f.Key));
    }

    [Fact]
    public async Task AnUnknownKeyOnAConditionDraft_IsDroppedWithAWarningTheModelIsTold()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare("""{"duration": "3 rounds"}""")));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Contains(check.Warnings, w => w.Contains("'duration' is not a property of this type and was dropped"));
    }

    // ---- What a condition may be built from, and what it may bring ----

    [Fact]
    public async Task ABookConditionIsNotABaseToCopy_ButTheCampaignsOwnIs()
    {
        var registry = new ContentRegistry();
        registry.RegisterEntry(new ContentEntry { Id = "blinded", Type = "condition", SystemId = "srd5e", PackId = "srd", Name = "Blinded", Description = "The book's own prose." }, 0);
        var saving = WorldBuilderTests.ServiceWithConditions(Srd5e, registry, Chill());

        var book = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare("{}", name: "Gloom").Replace("\"properties\"", "\"basedOn\": \"condition/blinded\", \"properties\"")));
        var own = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Bare("{}", name: "Gloom").Replace("\"properties\"", "\"basedOn\": \"existing:homebrew:condition/chill\", \"properties\"")));

        Assert.False(book.Ok);
        Assert.Contains("is a book condition", Assert.Single(book.Errors));
        Assert.True(own.Ok, string.Join("; ", own.Errors));
    }

    [Fact]
    public async Task ATextOnlyEditOfAStoredConditionThatIsNowBroken_IsRefusedAtTheProposal_WithTheReason()
    {
        var broken = Chill();
        broken.EntryId = "broken";
        broken.Name = "Broken";
        broken.Properties["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "spd", ["amount"] = -2L } };
        var saving = Builder(broken);

        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            """{"ref": "e", "kind": "edit", "target": "existing:homebrew:condition/broken", "text": "A new line of text."}"""));

        Assert.False(check.Ok);
        Assert.Contains("modifiers[0]: 'spd' is not a number this system's sheet has", Assert.Single(check.Errors));
    }

    [Fact]
    public async Task ImplyingAnotherDraftOfTheProposal_SaysItIsACampaignCondition_NotUnknown()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            Bare("""{}""", reference: "a", name: "Gloom"), Bare("""{"implies": ["gloom"]}""", reference: "b", name: "Dread"), Bare("""{"implies": ["Nothing here"]}""", reference: "d", name: "Doom")));

        Assert.False(check.Ok);
        Assert.Equal(2, check.Errors.Count);
        Assert.Contains("'gloom' is a campaign condition; a campaign condition may imply only", check.Errors.Single(e => e.StartsWith("b ")));
        Assert.Contains("'Nothing here' is not a condition or an effect of this system", check.Errors.Single(e => e.StartsWith("d ")));
    }

    // ---- The guide, more ----

    [Fact]
    public void TheGuide_MarksOnlyTheConditionsThatTakeAValue_AndOnlyOnASystemWithConditionsToCarry()
    {
        foreach (var system in new[] { Srd5e, Degrees })
        {
            var guide = ConditionGuide.For(system, "condition")!;
            foreach (var implied in ConditionVocabulary.For(system).Implied)
            {
                Assert.Equal(implied.ValueAllowed, guide.Contains($"{implied.Name} (takes a value", StringComparison.Ordinal));
            }
        }

        Assert.Contains(ConditionVocabulary.For(Degrees).Implied, i => i.ValueAllowed);
        var fitd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "fitd-srd", "system.yaml"));
        Assert.Null(ConditionGuide.For(fitd, "condition"));
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public async Task TheGuidesOwnExample_PassesTheCheck(string id)
    {
        var system = id == "srd5e" ? Srd5e : Degrees;
        var guide = ConditionGuide.For(system, "condition")!;
        var example = guide[(guide.IndexOf("Example: ", StringComparison.Ordinal) + "Example: ".Length)..].TrimEnd('.', ' ', '\n');
        var saving = WorldBuilderTests.ServiceWithConditions(system, null);

        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(example));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
    }

    // ---- The save checks again ----

    [Fact]
    public async Task ACondition_MadeAfterTheCheck_IsRefusedAtSave_WithItsReason()
    {
        var saving = Builder();
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(name: "Gloom")));
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        // Someone makes a condition of that name before the game master applies.
        saving.Entries.Add(new HomebrewEntryDocument { CampaignId = "c1", SystemId = "srd5e", Type = "condition", EntryId = "gloom", Name = "Gloom" });
        saving.Conditions!.Drop("c1");

        var refused = await Assert.ThrowsAsync<LocalizedException>(() => saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle));

        Assert.Equal("WorldBuilder.Error.ConditionRefused", refused.Key);
        Assert.Equal("⁨Gloom⁩ was not saved: '⁨Gloom⁩' is already a condition of this campaign; each needs a name of its own.", refused.Message);
        Assert.Single(saving.Entries); // only the one made meanwhile
    }

    [Fact]
    public async Task ABundleKnownToBeBad_StoresNothing_NotEvenThePagesBeforeIt_AndNamesTheDraftAndEveryProblem()
    {
        var saving = Builder();
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            """{"ref": "p", "kind": "wiki", "name": "The Wight", "text": "A wight walks the barrow."}""", Condition(name: "Gloom", reference: "a"), Condition(name: "Dread", reference: "b")));
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        // The second condition is spoiled after the check: two things wrong with it.
        var second = check.Bundle.Drafts.Single(d => d.Ref == "b");
        second.Properties["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "spd", ["amount"] = "" } };

        var refused = await Assert.ThrowsAsync<LocalizedException>(() => saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle));

        Assert.Equal("WorldBuilder.Error.ConditionRefused", refused.Key);
        Assert.StartsWith("⁨Dread⁩ was not saved: ", refused.Message);
        Assert.Contains("not a number this system's sheet has", refused.Message);
        Assert.Contains("needs an amount", refused.Message);
        Assert.Empty(saving.Pages);
        Assert.Empty(saving.Entries);
    }

    [Fact]
    public async Task AnEditRefusedAtSave_NamesTheDraft()
    {
        var saving = Builder(Chill());
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(
            """{"ref": "e", "kind": "edit", "target": "existing:homebrew:condition/chill", "properties": {"modifiers": [{"target": "attack", "amount": -3}]}}"""));
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        check.Bundle.Drafts.Single().Properties["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "spd", ["amount"] = -3L } };

        var refused = await Assert.ThrowsAsync<LocalizedException>(() => saving.Service.SaveAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, check.Bundle));

        Assert.StartsWith("⁨Chill⁩ was not saved: ", refused.Message);
        Assert.Empty(saving.Entries);
    }

    [Fact]
    public async Task ASystemWithoutAConditionsService_DoesNotCheckConditionDrafts()
    {
        var saving = WorldBuilderTests.ServiceFor(Srd5e, new ContentRegistry());

        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Entries(Condition(target: "spd")));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
    }
}
