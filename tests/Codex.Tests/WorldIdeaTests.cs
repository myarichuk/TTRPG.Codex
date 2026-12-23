using Codex.Core.AI;
using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>A player's ideas for the world (docs/CHARACTER_CREATION_DESIGN.md): kept on the character for its player and the GM, and the page one becomes, which the GM may keep from the party.</summary>
public class WorldIdeaTests : IClassFixture<RavenDbFixture>
{
    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;
    private readonly RavenWikiRepository _wiki;

    public WorldIdeaTests(RavenDbFixture fixture)
    {
        _db = fixture.Open(fixture.DbName);
        _actors = new ActorRepository(_db);
        _wiki = new RavenWikiRepository(_db);
    }

    private async Task<(CampaignAccess Gm, CampaignAccess Owner, CampaignAccess Other, string ActorId)> TableAsync()
    {
        string User() => "user-" + Guid.NewGuid().ToString("N");
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = User(), Name = "Camp", SystemId = "srd5e" };
        campaign.Members.AddRange([new CampaignMember { UserId = User(), Role = CampaignRole.Player }, new CampaignMember { UserId = User(), Role = CampaignRole.Player }]);
        var campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), _actors, new RavenSessionRepository(_db), new RavenNoteRepository(_db),
            new RegionRepository(_db), new FactRepository(_db), new RavenHomebrewRepository(_db), new RavenEncounterRepository(_db));
        await campaigns.SaveAsync(campaign);
        ActorDocument Character(int member) => new() { Id = Guid.NewGuid().ToString(), CampaignId = campaign.Id, Kind = ActorKind.PlayerCharacter, OwnerUserId = campaign.Members[member].UserId, Name = "Mara" };
        var actor = Character(0);
        await _actors.SaveAsync(actor);
        // The other player has a character too: owning one is not what opens a page.
        await _actors.SaveAsync(Character(1));
        CampaignAccess As(string user, CampaignRole role) => new(campaign.Id, user, role);
        return (As(campaign.OwnerId, CampaignRole.DM), As(campaign.Members[0].UserId, CampaignRole.Player), As(campaign.Members[1].UserId, CampaignRole.Player), actor.Id);
    }

    [Fact]
    public async Task AnIdea_IsForItsPlayerAndTheGm_AndHoldsNoGmBlock()
    {
        var (gm, owner, other, id) = await TableAsync();
        var mine = (await _actors.GetVisibleAsync(id, owner))!;
        Assert.True(await _actors.TryChangeWorldIdeasAsync(mine, list => list.Add(new WorldIdea { Name = "Old Marrek", Text = "My teacher.\n:::dm\nnot a player's to write\n:::" }), owner));

        var asked = Assert.Single((await _actors.GetVisibleAsync(id, gm))!.WorldIdeas);
        Assert.True(asked.Waiting);
        Assert.Equal("My teacher.", asked.Text.Trim());
        var stranger = (await _actors.GetVisibleAsync(id, other))!;
        Assert.Empty(stranger.WorldIdeas);
        Assert.False(await _actors.TryChangeWorldIdeasAsync(stranger, list => list.Clear(), other));

        for (var i = 1; i < WorldIdea.MaxPerCharacter; i++) Assert.True(await _actors.TryChangeWorldIdeasAsync(mine, list => list.Add(new WorldIdea()), owner));
        Assert.False(await _actors.TryChangeWorldIdeasAsync(mine, list => list.Add(new WorldIdea()), owner));
    }

    [Fact]
    public async Task APageKnownToACharacter_IsReadByItsPlayerAlone_WithoutItsSecretsOrLinksToHiddenPages()
    {
        var (gm, owner, other, id) = await TableAsync();
        async Task<WikiPageDocument> PageAsync(string title, string body, WikiVisibility visibility = WikiVisibility.DmOnly, params string[] knownTo)
        {
            var page = new WikiPageDocument { Title = title, Body = body, Visibility = visibility, KnownTo = knownTo.ToList() };
            Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(page, gm));
            return page;
        }

        await PageAsync("Lich Tower", "Hidden.");
        await PageAsync("Tallow Street", "By [[Old Marrek]].", WikiVisibility.Party);
        await PageAsync("Old Marrek", "Of [[Tallow Street]], not [[Lich Tower]].\n:::dm\nHe is the lich.\n:::", WikiVisibility.DmOnly, id);

        Assert.Equal(["Old Marrek", "Tallow Street"], (await _wiki.GetVisibleForCampaignAsync(owner)).Select(p => p.Title));
        var read = (await _wiki.GetVisibleBySlugAsync("old-marrek", owner))!;
        Assert.DoesNotContain("He is the lich", read.Body);
        Assert.Equal(["tallow-street"], read.Links);

        var party = Assert.Single(await _wiki.GetVisibleForCampaignAsync(other));
        Assert.Empty(party.Links);
        Assert.Null(await _wiki.GetVisibleBySlugAsync("old-marrek", other));
        Assert.Null(await _wiki.GetVisibleBySlugAsync("old-marrek", gm.PartyPreview()!));

        // The GM takes it back.
        var stored = (await _wiki.GetVisibleBySlugAsync("old-marrek", gm))!;
        stored.KnownTo.Clear();
        Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(stored, gm));
        Assert.Null(await _wiki.GetVisibleBySlugAsync("old-marrek", owner));
    }

    [Fact]
    public void ASuggestion_IsOneOfTheThreeKinds_NamedAndSaid_AndNotOneThePlayerOffered()
    {
        var ideas = AiAssistant.ParseWorldIdeas("""
            Here: {"ideas": [{"kind": "Person", "name": " Old Marrek ", "text": "My teacher."}, {"kind": "place", "name": "tallow street", "text": "Offered already."},
            {"kind": "quest", "name": "Revenge", "text": "Not a kind."}, {"kind": "faction", "name": "Lamp Runners"}, "junk", {"kind": "person", "name": "old marrek", "text": "Twice."}]}
            """, ["Tallow Street"]);

        Assert.Equal(new WorldIdeaDraft("person", "Old Marrek", "My teacher."), Assert.Single(ideas));
        Assert.Empty(AiAssistant.ParseWorldIdeas("{}", []));
    }
}
