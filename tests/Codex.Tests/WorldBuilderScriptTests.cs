using System.Text.Json;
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

namespace Codex.Tests;

/// <summary>Ability scripts and the world builder together (docs/ABILITY_SCRIPTS_DESIGN.md): the model reads the guide and proposes, the game master accepts, the entry is saved, and the script runs.
/// Driven through the chat's own tool loop with the scripted model.</summary>
public class WorldBuilderScriptTests
{
    private const string Heals = "export function onUsed(ev, sheet, ctx) { return [{ heal: { amount: 2 } }]; }";
    private const string Old = "export const onUsed = () => [];";

    private static readonly CampaignAccess Dm = WorldBuilderTests.Dm;

    private static CampaignDocument Campaign(string systemId) => new() { Id = WorldBuilderTests.Campaign.Id, OwnerId = WorldBuilderTests.Campaign.OwnerId, Name = "Salt and Ash", SystemId = systemId };

    private static async Task<SystemDefinition> SystemAsync(string id) => (await AbilityScriptsTests.Shipped.Value).Loader.GetDefinition(id)!;

    private static async Task<WorldBuilderTests.Saving> ServiceAsync(string systemId = "srd5e", params HomebrewEntryDocument[] existing) =>
        WorldBuilderTests.ServiceFor(await SystemAsync(systemId), new ContentRegistry(), null, existing);

    private static string Entries(params object[] entries) => JsonSerializer.Serialize(new { entries });

    private static object New(string type, params object[] scripts) => new { @ref = "h", kind = "homebrew", type, name = "Hearth Gift", text = "Warmth on demand.", scripts };

    private static object Script(string ability, string script) => new { ability, script };

    private static Dictionary<string, object> Feature(string name, string? script = null)
    {
        var row = new Dictionary<string, object> { ["name"] = name, ["level"] = 1L, ["description"] = "Old." };
        if (script != null) row["script"] = script;
        return row;
    }

    private static HomebrewEntryDocument Class(params Dictionary<string, object>[] features) => new()
    {
        Id = "hb", Type = "class", EntryId = "emberguard", Name = "Emberguard", SystemId = "srd5e", Description = "Fire keeps them.", UpdatedAt = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
        Properties = { ["features"] = features.Cast<object>().ToList() }
    };

    private static object Edit(object? properties, params object[] scripts) => properties == null
        ? new { @ref = "e", kind = "edit", target = "existing:homebrew:class/emberguard", scripts }
        : new { @ref = "e", kind = "edit", target = "existing:homebrew:class/emberguard", properties, scripts };

    private static object Rewritten(params string[] names) => new { features = names.Select(n => new { name = n, level = 1, description = "New." }) };

    private static List<IDictionary<string, object>> Rows(HomebrewEntryDocument entry) => ((IEnumerable<object>)entry.Properties["features"]).Cast<IDictionary<string, object>>().ToList();

    // ---- From the chat to the sheet ----

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task AScriptTheModelWrote_IsSavedAsTheGameMasterAcceptedIt_AndRunsOnASheet(string systemId)
    {
        var saving = await ServiceAsync(systemId);
        var (type, list) = AbilityScriptsTests.Where(systemId);
        string? guide = null, after = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "script_guide", "{}"),
            sent =>
            {
                guide = WorldBuilderTests.ToolResult(sent);
                return WorldBuilderTests.Calls("c2", "propose_changes", Entries(New(type, Script("Hearth Gift", Heals))));
            },
            _ => new ChatMessage(ChatRole.Assistant, "Ready to review."),
            sent =>
            {
                after = string.Join("\n", sent.Select(m => m.Text));
                return new ChatMessage(ChatRole.Assistant, "Good.");
            });
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign(systemId), Dm);

        await chat.SendAsync("A gift that heals.", _ => { }, CancellationToken.None);
        Assert.Contains("type OnUsed = (", guide);
        var draft = Assert.Single(chat.Proposal!.Drafts);
        draft.Scripts.Single().Accepted = Heals.Replace("amount: 2", "amount: 3");
        await chat.ApplyAsync();

        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var entry = Assert.Single(saving.Entries).ToEntry();
        var system = loader.GetDefinition(systemId)!;
        var library = new AbilityScriptsTests.Library(content, systemId, new[] { entry });
        var sheet = new Dictionary<string, object> { ["kind"] = "character", ["level"] = 5L, ["HP"] = 20L, ["HP_Max"] = 30L, [list] = new List<object> { entry.Id } };
        AbilityScripts.Raise(system, library, AbilityScripts.OnUsed, new Dictionary<string, object?>(), new SheetScriptHost(system, library, sheet, true));
        Assert.Equal(23, YamlValues.GetInt(sheet, "HP"));

        await chat.SendAsync("Thanks.", _ => { }, CancellationToken.None);
        Assert.Contains("\"Hearth Gift\" was accepted with changes of the game master's", after);
    }

    // What a real model sent in the trial of 2026-12-31: the script beside the entry's other properties, with nobody told that it was dropped.
    [Fact]
    public async Task AScriptWrittenAmongTheProperties_IsStillOfferedToTheGameMaster()
    {
        var saving = await ServiceAsync();
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(new
            {
                @ref = "h", kind = "homebrew", type = "feat", name = "Hearth Gift", text = "Warmth on demand.", properties = new { category = "general", scripts = new[] { Script("Hearth Gift", Heals) } }
            })),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("srd5e"), Dm);

        await chat.SendAsync("A gift that heals.", _ => { }, CancellationToken.None);

        var draft = Assert.Single(chat.Proposal!.Drafts);
        Assert.Equal(Heals, Assert.Single(draft.Scripts).Script);
        Assert.DoesNotContain("scripts", draft.Properties.Keys);
    }

    [Theory, InlineData("srd5e", "feat"), InlineData("bfrd", "talent")]
    public async Task TheActionCostOfAWholeEntry_ReachesTheSheet(string systemId, string type)
    {
        var saving = await ServiceAsync(systemId);
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(new
            {
                @ref = "h", kind = "homebrew", type, name = "Shield Leap", text = "Step in front.", properties = new { uses = new { max = 3, recoversOn = new[] { "Long Rest" } }, takes = "reaction" }
            })),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign(systemId), Dm);

        await chat.SendAsync("A shield-bearer's leap.", _ => { }, CancellationToken.None);
        await chat.ApplyAsync();

        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var entry = Assert.Single(saving.Entries).ToEntry();
        var sheet = new Dictionary<string, object> { ["kind"] = "character", ["level"] = 5L, [AbilityScriptsTests.Where(systemId).List] = new List<object> { entry.Id } };
        var counter = Assert.Single(new SheetRuleEngine(loader.GetDefinition(systemId)!, new AbilityScriptsTests.Library(content, systemId, new[] { entry })).Recompute(sheet).Counters, c => c.Feature.Name == "Shield Leap");
        Assert.Equal("Reaction", counter.Feature.Takes);
    }

    [Theory, InlineData("\"takes\": \"a whole minute\"", "the value of 'takes' does not fit and was dropped; it is one of Action, Bonus Action, Reaction"),
     InlineData("\"takes\": \"\", \"imposes\": null", null)]
    public async Task AValueThatDoesNotFit_IsToldToTheModel(string properties, string? warning)
    {
        var saving = await ServiceAsync();
        string? result = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", "{\"entries\": [{\"ref\": \"h\", \"kind\": \"homebrew\", \"type\": \"feat\", \"name\": \"Hearth Gift\", \"text\": \"Warmth.\", \"properties\": {" + properties + "}}]}"),
            sent =>
            {
                result = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "Ready.");
            });
        await new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("srd5e"), Dm).SendAsync("A gift.", _ => { }, CancellationToken.None);

        if (warning == null) Assert.DoesNotContain("Warnings", result);
        else Assert.Contains(warning, result);
    }

    // Two of thirty requests of the trial: every field on the entry itself, no "properties" at all, and a feat saved as only its text.
    [Fact]
    public async Task FieldsWrittenOnTheEntryItself_AreRead_AndAnUnknownOneIsToldToTheModel()
    {
        var saving = await ServiceAsync();
        string? result = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(new
            {
                @ref = "f1", kind = "homebrew", type = "feat", name = "Judgment Shove", text = "Shove with faith.", category = "general", minLevel = 4, takes = "Action",
                spends = new { key = "slots_1", amount = 1 }, properties = new { takes = "Reaction", heals = new { sides = "10" } }
            })),
            sent =>
            {
                result = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "Ready.");
            });
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("srd5e"), Dm);

        await chat.SendAsync("A shove.", _ => { }, CancellationToken.None);

        var draft = Assert.Single(chat.Proposal!.Drafts);
        Assert.Equal("slots_1", Assert.IsAssignableFrom<IDictionary<string, object>>(draft.Properties["spends"])["key"]);
        Assert.Equal("Reaction", draft.Properties["takes"]);
        Assert.DoesNotContain("name", draft.Properties.Keys);
        Assert.Contains("'heals' is not a field of this type and was dropped", result);
        Assert.DoesNotContain("'spends' is not", result);
    }

    // "Slam Down" is a feat of the book. The new one had its id, and the sheet read the book's.
    [Fact]
    public async Task AnEntryNamedLikeAPacks_GetsItsOwnId()
    {
        var (_, content) = await AbilityScriptsTests.Shipped.Value;
        var saving = WorldBuilderTests.ServiceFor(await SystemAsync("four-degrees"), content);
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(new { @ref = "f1", kind = "homebrew", type = "feat", name = "Slam Down", text = "Down they go." })),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("four-degrees"), Dm);

        await chat.SendAsync("A slam.", _ => { }, CancellationToken.None);
        await chat.ApplyAsync();

        Assert.Equal("slam-down-2", Assert.Single(saving.Entries).EntryId);
    }

    [Theory, InlineData("sea", true), InlineData("weapons", false)]
    public async Task AWeaponWithoutTheTagTheSheetAsksFor_IsToldToTheModel(string tag, bool warned)
    {
        var saving = await ServiceAsync("four-degrees");
        string? result = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(new
            {
                @ref = "w", kind = "homebrew", type = "weapon", name = "Boarding Cutlass", text = "A curved blade.", tags = new[] { tag }, properties = new { use = new { attack = "melee", abilities = new[] { "str" }, damage = "1d8" } }
            })),
            sent =>
            {
                result = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "Ready.");
            });
        await new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("four-degrees"), Dm).SendAsync("A cutlass.", _ => { }, CancellationToken.None);

        Assert.Equal(warned, result!.Contains("has 'use' but not the tag \"weapons\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATickedEntry_WhoseScriptWasNotAccepted_IsSavedWithoutIt_AndTheModelIsTold()
    {
        var saving = await ServiceAsync();
        string? after = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(New("feat", Script("Hearth Gift", Heals)))),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."),
            sent =>
            {
                after = string.Join("\n", sent.Select(m => m.Text));
                return new ChatMessage(ChatRole.Assistant, "Good.");
            });
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, Dm);

        await chat.SendAsync("A gift.", _ => { }, CancellationToken.None);
        Assert.True(chat.Proposal!.Drafts.Single().Selected);
        await chat.ApplyAsync();
        await chat.SendAsync("Thanks.", _ => { }, CancellationToken.None);

        Assert.False(AbilityScripts.Holds(Assert.Single(saving.Entries).ToEntry()));
        Assert.Contains("\"Hearth Gift\" was not accepted, so nothing of it was saved", after);
    }

    [Fact]
    public async Task AMistakeInAScript_GoesBackToTheModel_AndNothingIsProposed()
    {
        string? told = null;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", Entries(New("feat", Script("Hearth Gift", "import x from 'fs'; " + Heals)))),
            sent =>
            {
                told = WorldBuilderTests.ToolResult(sent);
                return new ChatMessage(ChatRole.Assistant, "I will fix it.");
            });
        var chat = new WorldChat((await ServiceAsync()).Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, Dm);

        await chat.SendAsync("A gift.", _ => { }, CancellationToken.None);

        Assert.Null(chat.Proposal);
        Assert.Contains("the script of \"Hearth Gift\" can't be used, it imports another module", told);
    }

    // ---- What an edit does to the scripts an entry has ----

    [Fact]
    public async Task ARewriteWithAScript_LeavesTheOldScriptUntilTheNewOneIsAccepted()
    {
        foreach (var accept in new[] { false, true })
        {
            var entry = Class(Feature("Ember Ward", Old), Feature("Cinder Step"));
            var saving = await ServiceAsync(existing: entry);
            // The model also puts a script in the row itself, where it is dropped.
            var row = new { features = new[] { new { name = "Ember Ward", level = 1, description = "New.", script = "export const onHealed = () => [];" }, new { name = "Cinder Step", level = 1, description = "New.", script = Heals } } };
            var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, Dm, Entries(Edit(row, Script("Ember Ward", Heals))));
            Assert.True(check.Ok, string.Join("; ", check.Errors));
            var script = check.Bundle.Drafts.Single().Scripts.Single();
            Assert.Equal(Old, script.Before);
            if (accept) script.Accepted = script.Script;

            await saving.Service.SaveAsync(WorldBuilderTests.Campaign, Dm, check.Bundle);

            Assert.Equal(("New.", accept ? Heals : Old), (Rows(entry)[0]["description"], Rows(entry)[0]["script"]));
            Assert.False(Rows(entry)[1].ContainsKey("script"));
        }
    }

    [Fact]
    public async Task ARenamedAbilityWithANewScript_StillWarnsOfTheOneItLoses()
    {
        var entry = Class(Feature("Ember Ward", Old));
        var saving = await ServiceAsync(existing: entry);
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, Dm, Entries(Edit(Rewritten("Cinder Ward"), Script("Cinder Ward", Heals))));
        var draft = check.Bundle.Drafts.Single();

        Assert.False(draft.Selected);
        Assert.Equal("Ember Ward", Assert.Single(draft.LostScripts()).Name);
        Assert.Equal(string.Empty, draft.Scripts.Single().Before);

        (draft.Selected, draft.Scripts.Single().Accepted) = (true, Heals);
        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, Dm, check.Bundle);
        Assert.Equal(("Cinder Ward", Heals), (Rows(entry).Single()["name"], Rows(entry).Single()["script"]));
    }

    [Fact]
    public async Task AFeat_IsOneAbility_NamedAsTheEntry_AlsoWhenTheEditRenamesIt()
    {
        foreach (var ability in new[] { "Ember Gift", "Hearth Gift" })
        {
            var feat = new HomebrewEntryDocument { Id = "f", Type = "feat", EntryId = "gift", Name = "Ember Gift", SystemId = "srd5e", Description = "Warm.", Properties = { ["script"] = Old } };
            var saving = await ServiceAsync(existing: feat);
            var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, Dm,
                Entries(new { @ref = "e", kind = "edit", target = "existing:homebrew:feat/gift", rename = "Hearth Gift", scripts = new[] { Script(ability, Heals) } }));
            Assert.True(check.Ok, string.Join("; ", check.Errors));
            var script = check.Bundle.Drafts.Single().Scripts.Single();
            Assert.Equal(Old, script.Before);
            script.Accepted = script.Script;

            await saving.Service.SaveAsync(WorldBuilderTests.Campaign, Dm, check.Bundle);

            Assert.Equal(("Hearth Gift", Heals), (feat.Name, feat.Properties["script"]));
        }
    }

    [Fact]
    public async Task AVariantOfABookEntry_TakesTheScript_AndTheBookKeepsItsOwnText()
    {
        var registry = new ContentRegistry();
        var book = new ContentEntry { Id = "warder", Type = "class", SystemId = "srd5e", PackId = "p", Name = "Warder", Properties = { ["features"] = new List<object> { Feature("Guard") } } };
        registry.RegisterEntry(book, 0);
        var saving = WorldBuilderTests.ServiceFor(await SystemAsync("srd5e"), registry);
        var check = await saving.Service.CheckAsync(WorldBuilderTests.Campaign, Dm,
            Entries(new { @ref = "h", kind = "homebrew", type = "class", name = "Salt Warder", basedOn = "class/warder", scripts = new[] { Script("Guard", Heals) } }));
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        check.Bundle.Drafts.Single().Scripts.Single().Accepted = Heals;

        await saving.Service.SaveAsync(WorldBuilderTests.Campaign, Dm, check.Bundle);

        Assert.True(AbilityScripts.Holds(Assert.Single(saving.Entries).ToEntry()));
        Assert.False(AbilityScripts.Holds(registry.GetEntries("srd5e", "class").Single()));
    }

    // ---- What is refused ----

    [Fact]
    public async Task ScriptsThatCouldGoToTwoAbilities_OrTwoForOne_AreRefused_AndOneThatChangesNothingIsDropped()
    {
        var service = (await ServiceAsync(existing: Class(Feature("Ember Ward", Old), Feature("Twin"), Feature("Twin")))).Service;
        Task<ProposalCheck> Check(params object[] scripts) => service.CheckAsync(WorldBuilderTests.Campaign, Dm, Entries(Edit(null, scripts)));

        Assert.Contains((await Check(Script("Twin", Heals))).Errors, e => e.Contains("more than one ability is called \"Twin\""));
        Assert.Contains((await Check(Script("Ember Ward", Heals), Script("ember ward", Heals + " "))).Errors, e => e.Contains("has more than one script"));
        Assert.Empty((await Check(Script("Ember Ward", Old + "\n"))).Bundle.Drafts.Single().Scripts);
    }

    [Fact]
    public async Task WithScriptsOff_OrInASystemThatRunsNone_TheGuideSaysSo_AndAProposedOneIsRefused()
    {
        var off = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        off.TurnAbilityScriptsOff();
        foreach (var (system, guide, refusal) in new[]
                 {
                     (off, "Scripts are turned off on this server", "scripts are turned off on this server"),
                     (await SystemAsync("fitd-srd"), "runs no scripts", "no abilities that can carry a script")
                 })
        {
            var service = WorldBuilderTests.ServiceFor(system, new ContentRegistry()).Service;
            var type = system.EntityTypes.First(t => system.Id != "srd5e" || t.Type == "feat").Type;

            Assert.Contains(guide, await service.ScriptGuideAsync(Campaign(system.Id), Dm));
            Assert.Contains((await service.CheckAsync(Campaign(system.Id), Dm, Entries(New(type, Script("Hearth Gift", Heals))))).Errors, e => e.Contains(refusal));
        }
    }

    [Fact]
    public async Task TheGuidesExample_IsAScriptThatRuns()
    {
        var guide = await (await ServiceAsync()).Service.ScriptGuideAsync(WorldBuilderTests.Campaign, Dm);
        var from = guide.IndexOf("/** @type {OnDamaged} */", StringComparison.Ordinal);

        Assert.Equal([AbilityScripts.OnDamaged], AbilityScripts.Check(guide[from..guide.IndexOf("What it is handed", from, StringComparison.Ordinal)]).Listens);
    }

    [Fact]
    public async Task AProposalMadeAgainWithAnotherScript_IsNotTakenForTheOneAlreadySaved()
    {
        var service = (await ServiceAsync(existing: Class(Feature("Ember Ward", Old)))).Service;
        async Task<WorldBundle> Propose(string script) => (await service.CheckAsync(WorldBuilderTests.Campaign, Dm, Entries(Edit(null, Script("Ember Ward", script))))).Bundle;
        var saved = await Propose(Heals);
        saved.Drafts.Single().SavedAs["edit"] = "hb";
        var (same, other) = (await Propose(Heals), await Propose(Heals.Replace("2", "4")));

        WorldChat.CarryOver(saved, same, decisions: false);
        WorldChat.CarryOver(saved, other, decisions: false);

        Assert.NotEmpty(same.Drafts.Single().SavedAs);
        Assert.Empty(other.Drafts.Single().SavedAs);
    }
}

/// <summary>What the database keeps of scripts: the earlier versions, for the game master alone, and what was accepted in a proposal that waits.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public sealed class AbilityScriptStoreTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db = fixture.Open("AbilityScriptStore_" + Guid.NewGuid());

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task ASaveThatChangesAScript_KeepsTheOldOne_ForTheGameMasterAlone()
    {
        var repository = new RavenHomebrewRepository(_db);
        var dm = TestAccess.Member(_db, "c1", "dm", CampaignRole.DM);
        HomebrewEntryDocument Entry(string id, string script, List<ScriptCopy>? claimed = null) => new()
        {
            Id = id, CampaignId = "c1", SystemId = "srd5e", Type = "feat", Name = "Ward", Properties = { ["script"] = script }, EarlierScripts = claimed ?? new()
        };
        var first = Entry(string.Empty, "a");
        Assert.True(await repository.TrySaveAsync(first, dm));

        // What the caller says of the history is not taken: it is the repository's to write.
        Assert.True(await repository.TrySaveAsync(Entry(first.Id, "b", [new ScriptCopy("Ward", "made up", DateTime.UtcNow)]), dm));

        var copy = Assert.Single((await repository.GetVisibleAsync(first.Id, dm))!.EarlierScripts);
        Assert.Equal(("Ward", "a"), (copy.Name, copy.Script));
        var player = TestAccess.Member(_db, "c1", "vex", CampaignRole.Player);
        Assert.Empty((await repository.GetVisibleAsync(first.Id, player))!.EarlierScripts);
        Assert.All(await repository.GetVisibleForCampaignAsync(player), e => Assert.Empty(e.EarlierScripts));
    }

    [Fact]
    public async Task AWaitingProposal_ComesBackWithWhatWasAccepted()
    {
        var bundle = new WorldBundle { Drafts = { new WorldDraft { Ref = "e", Kind = DraftKinds.Edit, Scripts = { new DraftScript { Ability = "Ward", Script = "b", Before = "a", Accepted = "c" }, new DraftScript { Ability = "Step", Script = "s" } } } } };
        using (var session = _db.Store.OpenAsyncSession())
        {
            await session.StoreAsync(new WorldChatDocument { Id = "chat", CampaignId = "c1", Proposal = bundle });
            await session.SaveChangesAsync();
        }

        using var again = _db.Store.OpenAsyncSession();
        var scripts = (await again.LoadAsync<WorldChatDocument>("chat")).Proposal!.Drafts.Single().Scripts;
        Assert.Equal([("Ward", "a", "c"), ("Step", "", null)], scripts.Select(s => (s.Ability, s.Before, s.Accepted)));
    }
}

/// <summary>A running table takes homebrew that changes while it is open: through the manager, wired as the host does it.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class LiveTableHomebrewTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    [Fact]
    public async Task AScriptSavedWhileTheTableIsOpen_RunsFromTheNextCommand_AndItsNewCounterIsThere()
    {
        using var db = fixture.Open("LiveHomebrew_" + Guid.NewGuid());
        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<AttributesComponent>();
        registry.Register<ActiveEffectsComponent>();
        var actors = new ActorRepository(db);
        var sessions = new RavenSessionRepository(db);
        var encounters = new RavenEncounterRepository(db);
        var homebrew = new RavenHomebrewRepository(db, loader);
        var campaigns = new CampaignRepository(db, loader, actors, sessions, new RavenNoteRepository(db), new RegionRepository(db), new FactRepository(db), homebrew, encounters, lifecycle: new CampaignLifecycleHooks());
        await using var manager = new CampaignRuntimeManager(actors, sessions, campaigns, encounters, registry, loader, NullLoggerFactory.Instance);

        static string Heals(int amount) => $"export function onDamaged(ev, sheet, ctx) {{ return ctx.me.uses < 1 ? [] : [{{ uses: {{ by: -1 }} }}, {{ heal: {{ amount: {amount} }} }}]; }}";
        // The library as the host would load it: what is current when it is asked.
        var ability = AbilityScriptsTests.Ability("srd5e", "ward", "export function onDamaged() { return []; }", null);
        var loads = 0;
        var held = Task.CompletedTask;
        manager.EntryResolvers = async (_, _, _) =>
        {
            Interlocked.Increment(ref loads);
            await held;
            return new AbilityScriptsTests.Library(content, "srd5e", ability);
        };
        var refreshed = Task.CompletedTask;
        homebrew.HomebrewChanged += (id, _) => refreshed = manager.RefreshEntriesAsync(id);

        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = "gm", Name = "Camp", SystemId = "srd5e" };
        await campaigns.SaveAsync(campaign);
        var gm = new CampaignAccess(campaign.Id, "gm", CampaignRole.DM);
        var hero = new ActorDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = campaign.Id, Name = "Vex", Kind = ActorKind.PlayerCharacter, OwnerUserId = "vex",
            Sheet = new() { ["kind"] = "character", ["level"] = 5L, ["HP"] = 20L, ["HP_Max"] = 30L, [AbilityScriptsTests.Where("srd5e").List] = new List<object> { "ward" } }
        };
        ActorSheetSync.ApplySheetToState(hero, loader.GetDefinition("srd5e")!, registry);
        await actors.SaveAsync(hero);
        var runtime = await manager.GetOrStartAsync(campaign, gm);
        int Hp() => runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>().Get("HP");

        await runtime.EnqueueAsync(new ApplyDamageCommand(hero.Id, "HP", 2, "gm"));
        Assert.Equal(18, Hp());

        ability = AbilityScriptsTests.Ability("srd5e", "ward", Heals(1), 2);
        Assert.True(await homebrew.TrySaveAsync(new HomebrewEntryDocument { CampaignId = campaign.Id, SystemId = "srd5e", Type = "feat", Name = "Ward", Description = "Holds." }, gm));
        await refreshed;
        Assert.Equal(2, loads);
        // What happened at the table stays, and the table is the same one.
        Assert.Same(runtime, manager.TryGet(campaign.Id));
        Assert.Equal(18, Hp());
        await runtime.EnqueueAsync(new ApplyDamageCommand(hero.Id, "HP", 2, "gm"));
        Assert.Equal(17, Hp());

        // A use spent stays spent when the script is corrected again: one of two is left, so the third hit is not answered.
        ability = AbilityScriptsTests.Ability("srd5e", "ward", Heals(2), 2);
        await manager.RefreshEntriesAsync(campaign.Id);
        await runtime.EnqueueAsync(new ApplyDamageCommand(hero.Id, "HP", 2, "gm"));
        Assert.Equal(17, Hp());
        await runtime.EnqueueAsync(new ApplyDamageCommand(hero.Id, "HP", 2, "gm"));
        Assert.Equal(15, Hp());

        // A proposal that saves twenty entries while the first is being read is read once more, not twenty times.
        var before = loads;
        var release = new TaskCompletionSource();
        held = release.Task;
        var first = manager.RefreshEntriesAsync(campaign.Id);
        while (Volatile.Read(ref loads) == before) await Task.Delay(5);
        var rest = Enumerable.Range(0, 20).Select(_ => manager.RefreshEntriesAsync(campaign.Id)).ToList();
        release.SetResult();
        await Task.WhenAll(rest.Append(first));
        Assert.Equal(before + 2, loads);
        await manager.RefreshEntriesAsync("no-such-table");
    }
}
