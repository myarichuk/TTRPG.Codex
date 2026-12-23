using System.Globalization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Tests.Components;
using Codex.Web.Services;
using Microsoft.Extensions.AI;

namespace Codex.Tests;

/// <summary>The party as the GM's party view and the world builder's read_party tool show it: who counts, what stands out, and what the world has for them.</summary>
public class PartyCardsTests(FitdContent fitd) : IClassFixture<FitdContent>
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static ActorDocument Aria(Action<ActorDocument>? change = null)
    {
        var aria = new ActorDocument
        {
            Id = "aria", CampaignId = "c1", Name = "Aria Stonehelm", Kind = ActorKind.PlayerCharacter, OwnerUserId = "tomas-the-player",
            Biography = "Her brother [[actor:teodor]] vanished from the garrison.",
            Sheet =
            {
                ["class"] = "fighter", ["level"] = 5L, ["str"] = 17L, ["dex"] = 12L, ["con"] = 14L, ["int"] = 8L, ["wis"] = 13L, ["cha"] = 10L,
                ["skillProficiencies"] = new List<object> { "athletics", "perception" }
            }
        };
        change?.Invoke(aria);
        return aria;
    }

    private static PartyCard Card(ActorDocument actor, params WikiPageDocument[] pages) =>
        Assert.Single(PartyCards.Build(Srd, NullEntryResolver.Instance, new[] { actor }, pages, CultureInfo.InvariantCulture, e => e.Name));

    private static WikiPageDocument Page(string title, string body = "", string? slug = null) => new() { Id = title, Title = title, Slug = slug ?? title.ToLowerInvariant(), Body = body };

    [Fact]
    public void ACard_NamesTheHighestScores_HighestFirst()
    {
        Assert.Equal(new[] { "17 (+3)", "14 (+2)", "13 (+1)" }, Card(Aria()).Attributes.Select(a => a.Value));
    }

    [Fact]
    public void ASheetNobodyFilledIn_HasNothingThatStandsOut()
    {
        var card = Card(new ActorDocument { Id = "new", Name = "New", Kind = ActorKind.PlayerCharacter });

        Assert.Empty(card.Attributes);
        Assert.Empty(card.Skills);
    }

    [Fact]
    public void ASystemWithActionRatings_ShowsTheRatedOnes_BestFirst()
    {
        var scoundrel = new ActorDocument { Id = "s", Name = "Silk", Kind = ActorKind.PlayerCharacter, Sheet = FitdContent.Scoundrel() };

        var card = Assert.Single(PartyCards.Build(fitd.System, fitd.Resolver, new[] { scoundrel }, Array.Empty<WikiPageDocument>(), CultureInfo.InvariantCulture, e => e.Name));

        Assert.Equal(new[] { "2", "1" }, card.Skills.Select(s => s.Value));
        Assert.Contains("Skirmish", card.Skills[0].Label);
    }

    [Fact]
    public void TheParty_IsThePlayersCharactersInPlay()
    {
        var npc = new ActorDocument { Id = "n", Name = "Odessa", Kind = ActorKind.NonPlayerCharacter };
        var retired = new ActorDocument { Id = "r", Name = "Old", Kind = ActorKind.PlayerCharacter, Retired = true };

        Assert.Equal(new[] { "aria" }, PartyCards.Members(Srd, new[] { npc, retired, Aria() }).Select(a => a.Id));
    }

    [Theory]
    [InlineData("The guard remembers Aria well.", true)]
    [InlineData("the guard remembers ARIA STONEHELM.", true)]
    [InlineData("[[actor:aria]] served here.", true)]
    [InlineData("The Ariadne sails at dusk.", false)]
    [InlineData("She sang an aria.", false)] // a first name counts only as a name is written
    [InlineData("[[actor:aria-2]] served here.", false)]
    public void APageMentionsACharacter_ByMention_FullName_OrFirstName(string body, bool mentions)
    {
        Assert.Equal(mentions, PartyCards.Mentions(Page("Garrison", body), Aria()));
    }

    [Fact]
    public void ATitleIsNotAFirstName()
    {
        Assert.False(PartyCards.Mentions(Page("Garrison", "The gate was open."), Aria(a => a.Name = "The Gate Warden")));
    }

    [Fact]
    public void AnApprovedIdeasPage_CountsAsTheirs_AndAWaitingOneIsListed()
    {
        var aria = Aria(a => a.WorldIdeas = new List<WorldIdea> { new() { Name = "The Whistle", PageSlug = "whistle" }, new() { Name = "Teodor" }, new() { Name = "No", TurnedDown = true } });

        var card = Card(aria, Page("The Whistle", "A tin whistle.", "whistle"), Page("Elsewhere"));

        Assert.Equal(new[] { "The Whistle" }, card.Pages.Select(p => p.Title));
        Assert.Equal(new[] { "Teodor" }, card.Ideas.Select(i => i.Name));
    }

    [Fact]
    public async Task ReadParty_GivesTheModelTheHistory_ButNoPrivateNotes_AndNoPlayer()
    {
        var saving = WorldBuilderTests.ServiceWithPages(new List<WikiPageDocument> { Page("Garrison", "Aria served here.") });
        saving.Actors.Add(Aria(a => a.DmNotes = "SECRET_GM_NOTE"));
        var model = new WorldBuilderTests.ScriptedModel(_ => WorldBuilderTests.Calls("c1", "read_party", "{}"), _ => new ChatMessage(ChatRole.Assistant, "Read."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        await chat.SendAsync("Build around the party.", _ => { }, CancellationToken.None);

        var told = WorldBuilderTests.ToolResult(model.Calls[1]);
        Assert.Contains("# Aria Stonehelm", told);
        Assert.Contains("vanished from the garrison", told);
        Assert.Contains("Garrison (existing:garrison)", told);
        Assert.DoesNotContain("SECRET_GM_NOTE", told);
        Assert.DoesNotContain("tomas-the-player", told);
    }

    [Fact]
    public async Task ReadParty_CutsALongHistory_UntilThatCharacterIsAskedFor_AndSaysWhoThereIs()
    {
        var saving = WorldBuilderTests.ServiceWithPages(new List<WikiPageDocument>());
        saving.Actors.Add(Aria(a => a.Biography = new string('x', 3000) + " THE_END"));
        saving.Actors.Add(Aria(a => { a.Id = "bram"; a.Name = "Bram"; }));
        var dm = WorldBuilderTests.Dm;

        Assert.DoesNotContain("THE_END", await saving.Service.PartyAsync(WorldBuilderTests.Campaign, dm));
        var one = await saving.Service.PartyAsync(WorldBuilderTests.Campaign, dm, "aria");
        Assert.Contains("THE_END", one);
        Assert.DoesNotContain("# Bram", one);
        Assert.Contains("Aria Stonehelm, Bram", await saving.Service.PartyAsync(WorldBuilderTests.Campaign, dm, "Nobody"));
    }

    [Fact]
    public async Task ReadParty_IsTheGmsAlone()
    {
        var saving = WorldBuilderTests.ServiceWithPages(new List<WikiPageDocument>());

        await Assert.ThrowsAnyAsync<Exception>(() => saving.Service.PartyAsync(WorldBuilderTests.Campaign, new CampaignAccess("c1", "p1", CampaignRole.Player)));
    }

}
