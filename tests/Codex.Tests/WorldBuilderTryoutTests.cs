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
}
