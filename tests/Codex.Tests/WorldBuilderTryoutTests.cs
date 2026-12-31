using System.Text.Json;
using Codex.Core.WorldBuilder;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.AI;

namespace Codex.Tests;

/// <summary>The model's words held against what happened (docs/WORLD_BUILDER.md, "Says and does"): it hears what each proposed ability did when tried, and what was stored after an apply.</summary>
public class WorldBuilderTryoutTests
{
    private static readonly CampaignAccess Dm = WorldBuilderTests.Dm;

    private static CampaignDocument Campaign(string systemId = "srd5e") => new() { Id = WorldBuilderTests.Campaign.Id, OwnerId = WorldBuilderTests.Campaign.OwnerId, Name = "Salt and Ash", SystemId = systemId };

    private static async Task<WorldBuilderTests.Saving> ServiceAsync(params HomebrewEntryDocument[] existing) =>
        WorldBuilderTests.ServiceFor((await AbilityScriptsTests.Shipped.Value).Loader.GetDefinition("srd5e")!, new ContentRegistry(), null, existing);

    /// <summary>What the model hears when it proposes <paramref name="entries"/>, and the chat it did it in.</summary>
    private static async Task<(Func<string> Heard, WorldChat Chat)> ProposeAsync(WorldBuilderTests.Saving saving, params object[] entries)
    {
        var heard = string.Empty;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", JsonSerializer.Serialize(new { entries })),
            sent =>
            {
                heard = WorldBuilderTests.ToolResult(sent)!;
                return new ChatMessage(ChatRole.Assistant, "Ready.");
            },
            sent =>
            {
                heard = string.Join("\n", sent.Select(m => m.Text));
                return new ChatMessage(ChatRole.Assistant, "Good.");
            });
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign(), Dm);
        await chat.SendAsync("Go.", _ => { }, CancellationToken.None);
        return (() => heard, chat);
    }

    private static object Binder(params object[] features) => new { @ref = "binder", kind = "homebrew", type = "class", name = "Binder", text = "Binds souls.", properties = new { hitDie = "d8", features } };

    private static readonly object Souls = new { name = "Souls", level = 1, description = "Souls to spend, back on a Long Rest.", uses = new { key = "souls", max = "classLevel", recoversOn = new[] { "Long Rest" } } };

    [Fact]
    public async Task TheModelHearsWhatEachAbilityDid_AndThatTheRestIsWords()
    {
        var (said, _) = await ProposeAsync(await ServiceAsync(),
            Binder(Souls, new { name = "Grave Hide", level = 3, description = "You have resistance to necrotic damage." }),
            new
            {
                @ref = "ghost", kind = "homebrew", type = "subclass", name = "Ghost", text = "Binds ghosts.",
                properties = new { @class = "binder", features = new[] { new { name = "Shade", level = 3, description = "Spend a soul: the target is Frightened.", spends = new { key = "souls", amount = 1 } } } }
            });
        var heard = said();

        Assert.Contains("- Souls: works. Has a button with 5 uses. Used once: 4 left. Long Rest brings it from 0 back to 5 of 5.", heard);
        Assert.Contains("text only, the app does nothing for: Grave Hide", heard);
        Assert.Contains("- Shade: partly. Costs 1 from Souls.", heard); // the class it belongs to is in the same proposal
        Assert.Contains("In the text, and nothing does it: Frightened.", heard);
        Assert.Contains("Say of these entries only what the list shows.", heard);
    }

    [Fact]
    public async Task AnEntryWithoutAbilities_IsNotTried()
    {
        var (said, _) = await ProposeAsync(await ServiceAsync(), new { @ref = "p", kind = "page", name = "Salt Quay", text = "A quay." });
        Assert.DoesNotContain("sample character", said());
    }

    [Fact]
    public async Task OfAnEdit_OnlyTheAbilitiesItChangesAreTried_AndAProposedScriptIsTriedToo()
    {
        static Dictionary<string, object> Row(string name) => new() { ["name"] = name, ["level"] = 1L, ["description"] = "Old." };
        var saving = await ServiceAsync(new HomebrewEntryDocument
        {
            Id = "hb", Type = "class", EntryId = "binder", Name = "Binder", SystemId = "srd5e", Description = "Binds.", Properties = { ["features"] = new List<object> { Row("Kept"), Row("Mended") } }
        });
        var (_, chat) = await ProposeAsync(saving, new
        {
            @ref = "e", kind = "edit", target = "existing:homebrew:class/binder", scripts = new[] { new { ability = "Mended", script = "export const onUsed = () => [{ heal: { amount: 2 } }];" } }
        });

        var row = Assert.Single((await saving.Service.TryOutAsync(Campaign(), Dm, chat.Proposal!, "en"))["e"].Rows!);
        Assert.Equal(("Mended", TryoutMark.Works), (row.Name, row.Mark));
    }

    [Fact]
    public async Task AfterAnApply_TheEntriesAreReadAgain_AndSaidToBeAsAccepted()
    {
        var saving = await ServiceAsync();
        var (said, chat) = await ProposeAsync(saving, Binder(Souls));
        var result = await chat.ApplyAsync();

        Assert.Empty(Assert.Single(result.Stored).Differs!);
        Assert.Contains(chat.Document.Lines, l => l.Text.StartsWith("Read back after saving: 1 homebrew entry", StringComparison.Ordinal));
        await chat.SendAsync("Thanks.", _ => { }, CancellationToken.None);
        Assert.Contains("every entry is stored exactly as the game master accepted it", said());
    }

    [Fact]
    public async Task WhatTheSaveLost_IsNamedToTheGameMasterAndTheModel()
    {
        var saving = await ServiceAsync();
        saving.OnHomebrewStored = entry => entry.Properties.Remove("features");
        var (said, chat) = await ProposeAsync(saving, Binder(Souls));
        var result = await chat.ApplyAsync();

        var lost = Assert.Single(Assert.Single(result.Stored).Differs!);
        Assert.Contains(chat.Document.Lines, l => l.Text == $"Binder is not stored as you accepted it. What differs: {lost}.");
        await chat.SendAsync("Thanks.", _ => { }, CancellationToken.None);
        Assert.Contains($"\"Binder\" differs from what was accepted in: {lost}.", said());
    }

    [Fact]
    public async Task ANumberTheDatabaseGivesBackForAWordOfDigits_IsTheSame()
    {
        var saving = await ServiceAsync();
        saving.OnHomebrewStored = entry => entry.Properties["spellcasting"] = new List<object> { new Dictionary<string, object> { ["level"] = 1L, ["slots"] = 2L }, new Dictionary<string, object> { ["level"] = 3L, ["slots"] = "4/2" } };
        var (_, chat) = await ProposeAsync(saving, new
        {
            @ref = "c", kind = "homebrew", type = "class", name = "Caller", text = "Calls.", properties = new { spellcasting = new[] { new { level = 1, slots = "2" }, new { level = 3, slots = "4/2" } } }
        });
        Assert.Empty(Assert.Single((await chat.ApplyAsync()).Stored).Differs!);
    }

    // ---- By hand ----

    private const string Heals = "export const onUsed = () => [{ heal: { amount: 2 } }];";

    private static object Gift => new { @ref = "f", kind = "homebrew", type = "feat", name = "Hearth Gift", text = "Warmth.", properties = new { category = "general" }, scripts = new[] { new { ability = "Hearth Gift", script = Heals } } };

    [Fact]
    public async Task AnEntryChangedByHand_IsSavedAsTheGameMasterLeftIt_AndTheModelIsTold()
    {
        var saving = await ServiceAsync();
        var (said, chat) = await ProposeAsync(saving, Binder(Souls, new { name = "Grave Hide", level = 3, description = "You have resistance to necrotic damage." }));
        var draft = chat.Proposal!.Drafts.Single();
        var form = await saving.Service.ForHandAsync(Campaign(), chat.Proposal, draft);
        var hide = ((IEnumerable<object>)form.Properties["features"]).Cast<IDictionary<string, object>>().Last();
        hide["takes"] = "Bonus Action";
        form.Description = "Binds the dead.";
        form.Properties.Remove("hitDie");
        await chat.EditByHandAsync(draft, form);

        await chat.SendAsync("Go on.", _ => { }, CancellationToken.None);
        Assert.Contains("changed the waiting entry binder by hand", said());
        await chat.ApplyAsync();
        var stored = Assert.Single(saving.Entries);
        Assert.Equal("Binds the dead.", stored.Description);
        Assert.False(stored.Properties.ContainsKey("hitDie"));
        Assert.Contains("Bonus Action", JsonSerializer.Serialize(stored.Properties));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task AProposedScript_OpensInTheForm_AndCountsAsAcceptedOnlyWhenItIsChangedThere(bool changed)
    {
        var saving = await ServiceAsync();
        var (_, chat) = await ProposeAsync(saving, Gift);
        var draft = chat.Proposal!.Drafts.Single();
        var form = await saving.Service.ForHandAsync(Campaign(), chat.Proposal, draft);
        Assert.Equal(Heals, form.Properties["script"]);
        if (changed) form.Properties["script"] = Heals.Replace("2", "5");
        form.Name = "Ember Gift";
        await chat.EditByHandAsync(draft, form);

        Assert.Equal(changed ? Heals.Replace("2", "5") : null, Assert.Single(draft.Scripts).Accepted);
        Assert.False(draft.Properties.ContainsKey("script"));
        await chat.ApplyAsync();
        var stored = Assert.Single(saving.Entries);
        Assert.Equal("Ember Gift", stored.Name);
        Assert.Equal(changed, stored.Properties.ContainsKey("script"));
    }

    [Fact]
    public async Task ARenamedAbility_KeepsItsProposedScript_AndARemovedOneLosesIt()
    {
        var saving = await ServiceAsync();
        var (_, chat) = await ProposeAsync(saving, new
        {
            @ref = "c", kind = "homebrew", type = "class", name = "Binder", text = "Binds.",
            properties = new { features = new[] { new { name = "A", level = 1, description = "a" }, new { name = "B", level = 1, description = "b" } } },
            scripts = new[] { new { ability = "A", script = Heals }, new { ability = "B", script = Heals.Replace("2", "9") } }
        });
        var draft = chat.Proposal!.Drafts.Single();
        var form = await saving.Service.ForHandAsync(Campaign(), chat.Proposal, draft);
        var rows = ((IEnumerable<object>)form.Properties["features"]).Cast<IDictionary<string, object>>().ToList();
        rows[0]["name"] = "Alpha";
        form.Properties["features"] = new List<object> { rows[0] };
        await chat.EditByHandAsync(draft, form);

        Assert.Equal(("Alpha", Heals), (Assert.Single(draft.Scripts).Ability, draft.Scripts[0].Script));
    }

    [Fact]
    public async Task AnEditChangedByHand_ChangesAndEmptiesFields_AndAScriptTakenOutStaysOut()
    {
        var saving = await ServiceAsync(new HomebrewEntryDocument
        {
            Id = "hb", Type = "class", EntryId = "binder", Name = "Binder", SystemId = "srd5e", Description = "Binds.",
            Properties = { ["hitDie"] = "d8", ["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "Mended", ["level"] = 1L, ["description"] = "Old.", ["script"] = Heals } } }
        });
        var (_, chat) = await ProposeAsync(saving, new { @ref = "e", kind = "edit", target = "existing:homebrew:class/binder", text = "Binds more." });
        var draft = chat.Proposal!.Drafts.Single();
        var form = await saving.Service.ForHandAsync(Campaign(), chat.Proposal, draft);
        Assert.Equal("Binds more.", form.Description);
        form.Properties.Remove("hitDie");
        form.Properties["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "Mended", ["level"] = 1L, ["description"] = "New." } };
        await chat.EditByHandAsync(draft, form);
        Assert.Empty(draft.LostScripts());

        var result = await chat.ApplyAsync();
        var stored = saving.Entries.Last();
        Assert.False(stored.Properties.ContainsKey("hitDie"));
        Assert.DoesNotContain("\"script\"", JsonSerializer.Serialize(stored.Properties["features"]));
        Assert.Empty(Assert.Single(result.Stored).Differs!);
    }

    [Fact]
    public async Task EntriesAddedLater_LeaveWhatWasChangedByHand()
    {
        var saving = await ServiceAsync();
        var turns = 0;
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("c1", "propose_changes", JsonSerializer.Serialize(new { entries = new[] { Gift } })),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."),
            _ => WorldBuilderTests.Calls("c2", "propose_changes", JsonSerializer.Serialize(new { add = true, entries = new[] { new { @ref = "p", kind = "wiki", name = "Quay", text = "A quay." } } })),
            _ => new ChatMessage(ChatRole.Assistant, $"Added {++turns}."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign(), Dm);
        await chat.SendAsync("Go.", _ => { }, CancellationToken.None);
        var form = await saving.Service.ForHandAsync(Campaign(), chat.Proposal!, chat.Proposal!.Drafts[0]);
        form.Description = "Warmer.";
        await chat.EditByHandAsync(chat.Proposal.Drafts[0], form);

        await chat.SendAsync("And a page.", _ => { }, CancellationToken.None);
        Assert.Equal(2, chat.Proposal!.Drafts.Count);
        Assert.Equal("Warmer.", chat.Proposal.Drafts.Single(d => d.Ref == "f").Body);
    }

    [Fact]
    public async Task TheFormsEntry_IsTriedAsItStands()
    {
        var tried = await (await ServiceAsync()).Service.TryOutAsync(Campaign(), Dm, new HomebrewEntryDocument
        {
            Type = "feat", EntryId = "gift", Name = "Gift", Description = "Warmth.", SystemId = "srd5e", Properties = { ["script"] = "nonsense(" }
        }, "en");
        Assert.Equal(TryoutMark.Broken, Assert.Single(tried!.Rows!).Mark);
    }
}
