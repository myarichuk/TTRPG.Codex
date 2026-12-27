using Codex.Core.AI;
using Codex.Core.Book;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Runtime;
using Codex.Web.Services;
using static Codex.Tests.WorldBuilderTests;

namespace Codex.Tests;

/// <summary>The World Builder records what the campaign is: an edit of <c>existing:campaign:settings</c>, reviewed like any other (docs/WORLD_BUILDER.md, 4).</summary>
public class CampaignChangeTests
{
    private const string Whole = """
        {"entries": [{"ref": "c", "kind": "edit", "target": "existing:campaign:settings", "campaign": {
          "tagline": "Smoke and debts.", "description": "A city under a dead sun.", "worldNotes": "Gothic heists. No elves.", "directions": ["sandbox", "Intrigue"], "bookLayout": "world"}}]}
        """;

    private static WorldBuilderTests.Saving Kit(CampaignDocument? stored = null)
    {
        var kit = ServiceFor(new Codex.Plugin.Abstractions.SystemDefinition { Id = "srd5e" }, new Codex.Rules.ContentRegistry());
        kit.CampaignInStore = true;
        kit.Stored = stored ?? new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt and Ash" };
        return kit;
    }

    [Fact]
    public async Task AnAppliedChange_IsStored_AndTheNextMessageKnowsIt()
    {
        var kit = Kit(new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt and Ash", WorldNotes = "Old notes." });
        var check = await kit.Service.CheckAsync(Campaign, Dm, Whole);
        Assert.True(check.Ok, string.Join("; ", check.Errors));
        var draft = Assert.Single(check.Bundle.Drafts);
        Assert.Equal(("Salt and Ash", "Old notes.", true), (draft.Name, draft.BeforeCampaign!.WorldNotes, draft.SharedWithPlayers));
        Assert.Equal("Old notes.", kit.Stored.WorldNotes); // nothing before the review

        var caller = Campaign;
        var result = await kit.Service.SaveAsync(caller, Dm, check.Bundle);

        Assert.Equal(("Smoke and debts.", "A city under a dead sun.", "Gothic heists. No elves.", BookTemplates.World),
            (kit.Stored.Tagline, kit.Stored.Description, kit.Stored.WorldNotes, kit.Stored.BookTemplate));
        Assert.Equal([CampaignDirections.Sandbox, CampaignDirections.Intrigue], kit.Stored.Directions);
        Assert.Equal("Gothic heists. No elves.", caller.WorldNotes);
        Assert.Equal(EditTarget.Campaign, Assert.Single(result.Changes).Target);

        // The chat's own copy may be old: the prompt reads what is stored.
        var prompt = AiPrompts.WorldChat(await kit.Service.ChatRequestAsync(Campaign, Dm));
        Assert.Contains("Gothic heists. No elves.", prompt);
        Assert.Contains("sandbox (an open world", prompt);
        Assert.Contains("They are mixed", prompt);
        Assert.DoesNotContain("nothing recorded about its world yet", prompt);
        Assert.Contains("worldNotes (game master only):\nGothic heists. No elves.", await kit.Service.PageAsync(Dm, "existing:campaign:settings", Campaign));
    }

    [Fact]
    public async Task AChange_LeavesWhatItDoesNotName_AndIsRefusedOnlyWhenWhatItReplacesChangedSince()
    {
        var kit = Kit();
        kit.Stored.Description = "By hand.";
        const string notes = """{"entries": [{"kind": "edit", "campaign": {"worldNotes": "Grim.", "tagline": "", "directions": []}}]}""";
        var first = await kit.Service.CheckAsync(Campaign, Dm, notes);
        Assert.True(first.Ok, string.Join("; ", first.Errors));
        Assert.False(first.Bundle.Drafts[0].SharedWithPlayers);
        kit.Stored.Tagline = "Typed meanwhile.";
        await kit.Service.SaveAsync(Campaign, Dm, first.Bundle);
        Assert.Equal(("Typed meanwhile.", "By hand.", "Grim."), (kit.Stored.Tagline, kit.Stored.Description, kit.Stored.WorldNotes));

        var second = await kit.Service.CheckAsync(Campaign, Dm, notes.Replace("Grim.", "Bright."));
        kit.Stored.WorldNotes = "Typed meanwhile.";
        var refused = await Assert.ThrowsAsync<LocalizedException>(() => kit.Service.SaveAsync(Campaign, Dm, second.Bundle));
        Assert.Equal("WorldBuilder.Error.EditChanged", refused.Key);
        Assert.Equal("Typed meanwhile.", kit.Stored.WorldNotes);
    }

    [Theory]
    [InlineData("""{"directions": ["railroad"]}""", "direction 'railroad' is not one of")]
    [InlineData("""{"bookLayout": "scroll"}""", "bookLayout 'scroll' is not one of")]
    [InlineData("""{"description": "A port.\n:::dm\nThe mayor did it.\n:::"}""", "put what players must not know in \"worldNotes\"")]
    [InlineData("""{"tagline": " "}""", "changes nothing")]
    public async Task AChangeThatCannotBe_IsSentBack(string campaign, string says)
    {
        var check = await Kit().Service.CheckAsync(Campaign, Dm, $$"""{"entries": [{"kind": "edit", "target": "existing:campaign:settings", "campaign": {{campaign}}}]}""");
        Assert.Contains(check.Errors, e => e.Contains(says, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TextsThatAreTooLong_AndASecondEntry_AreSentBack()
    {
        var kit = Kit();
        var tooLong = await kit.Service.CheckAsync(Campaign, Dm, $$$"""{"entries": [{"kind": "edit", "campaign": {"tagline": "{{{new string('x', 161)}}}", "worldNotes": "{{{new string('x', 4001)}}}"}}]}""");
        Assert.Equal(2, tooLong.Errors.Count);
        var twice = await kit.Service.CheckAsync(Campaign, Dm, """{"entries": [{"kind": "edit", "campaign": {"tagline": "a"}}, {"kind": "edit", "campaign": {"worldNotes": "b"}}]}""");
        Assert.Contains(twice.Errors, e => e.Contains("already changed by another entry"));
    }

    [Fact]
    public void APageCalledCampaign_IsStillAPage()
    {
        Assert.Equal(EditTarget.Page, WorldBundle.ParseTarget("existing:campaign", out _));
        Assert.Equal(EditTarget.Campaign, WorldBundle.ParseTarget("existing:campaign:settings", out _));
    }

    [Fact]
    public async Task ACampaignThatSaysNothing_IsToldSo_SoTheModelAsks()
    {
        Assert.Contains("nothing recorded about its world yet", AiPrompts.WorldChat(await Kit().Service.ChatRequestAsync(Campaign, Dm)));
        var told = Kit();
        told.Stored.Tagline = "A line.";
        Assert.DoesNotContain("nothing recorded about its world yet", AiPrompts.WorldChat(await told.Service.ChatRequestAsync(Campaign, Dm)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(BookTemplates.OneShot, CampaignDirections.OneShot, CampaignDirections.Intrigue)]
    [InlineData(BookTemplates.World, CampaignDirections.OneShot, CampaignDirections.Sandbox)]
    [InlineData(BookTemplates.Adventure, CampaignDirections.Sandbox, CampaignDirections.Adventure)]
    [InlineData(BookTemplates.Investigation, CampaignDirections.Sandbox, CampaignDirections.Investigation)]
    [InlineData(BookTemplates.OneShot, CampaignDirections.OneShot, CampaignDirections.Investigation)]
    [InlineData(BookTemplates.Investigation, CampaignDirections.Intrigue, CampaignDirections.Investigation)]
    [InlineData(BookTemplates.Intrigue, CampaignDirections.Sandbox, CampaignDirections.Intrigue)]
    public void ADirection_SuggestsABookLayout(string? layout, params string[] directions) => Assert.Equal(layout, CampaignDirections.BookTemplate(directions));
}
