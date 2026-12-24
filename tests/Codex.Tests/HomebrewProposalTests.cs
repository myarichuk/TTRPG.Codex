using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>An item a player made up and asks the GM for (docs/CHARACTER_CREATION_DESIGN.md, "The player's own item"): stored beside the sheet, seen by its player and the GM.</summary>
public class HomebrewProposalTests : IClassFixture<RavenDbFixture>
{
    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;
    private readonly CampaignRepository _campaigns;

    public HomebrewProposalTests(RavenDbFixture fixture)
    {
        _db = fixture.Open(fixture.DbName);
        _actors = new ActorRepository(_db);
        _campaigns = new CampaignRepository(_db, new NoOpSystemCatalog(), _actors, new RavenSessionRepository(_db), new RavenNoteRepository(_db),
            new RegionRepository(_db), new FactRepository(_db), new RavenHomebrewRepository(_db), new RavenEncounterRepository(_db));
    }

    private static HomebrewProposal Compass() => new()
    {
        Entry = new CarriedEntry { Type = "equipment", Name = "Storm Compass", Description = "Points at liars.\n:::dm\nnot a player's to write\n:::", Properties = { ["armorBase"] = 14 } }
    };

    private async Task<(CampaignAccess Gm, CampaignAccess Owner, CampaignAccess Other, string ActorId)> TableAsync()
    {
        string User() => "user-" + Guid.NewGuid().ToString("N");
        var campaign = new CampaignDocument { Id = Guid.NewGuid().ToString(), OwnerId = User(), Name = "Camp", SystemId = "srd5e" };
        campaign.Members.AddRange([new CampaignMember { UserId = User(), Role = CampaignRole.Player }, new CampaignMember { UserId = User(), Role = CampaignRole.Player }]);
        await _campaigns.SaveAsync(campaign);
        var actor = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaign.Id, Kind = ActorKind.PlayerCharacter, OwnerUserId = campaign.Members[0].UserId, Name = "Mara" };
        await _actors.SaveAsync(actor);
        CampaignAccess As(string user, CampaignRole role) => new(campaign.Id, user, role);
        return (As(campaign.OwnerId, CampaignRole.DM), As(campaign.Members[0].UserId, CampaignRole.Player), As(campaign.Members[1].UserId, CampaignRole.Player), actor.Id);
    }

    [Fact]
    public async Task AnItemWaitsBesideTheSheet_ForItsPlayerAndTheGm_AndTheOpenSheetCanStillBeSaved()
    {
        var (gm, owner, other, id) = await TableAsync();
        var open = (await _actors.GetVisibleAsync(id, owner))!;
        open.Sheet["level"] = 1L;

        Assert.True(await _actors.TryChangeProposalsAsync(open, list => list.Add(Compass()), owner));

        // The page's own edits are neither stored by it nor lost to it.
        Assert.Equal("Storm Compass", Assert.Single(open.Proposals).Entry.Name);
        Assert.False((await _actors.GetVisibleAsync(id, gm))!.Sheet.ContainsKey("level"));
        Assert.True(await _actors.TrySaveAsync(open, owner));

        var stored = (await _actors.GetVisibleAsync(id, gm))!;
        Assert.Equal("1", stored.Sheet["level"].ToString());
        Assert.Equal(["level"], stored.Sheet.Keys);
        var asked = Assert.Single(stored.Proposals);
        Assert.Equal("Points at liars.", asked.Entry.Description!.Trim());
        Assert.Equal(14L, asked.Entry.ToEntry("srd5e").Properties["armorBase"]);

        var stranger = (await _actors.GetVisibleAsync(id, other))!;
        Assert.Empty(stranger.Proposals);
        Assert.False(await _actors.TryChangeProposalsAsync(stranger, list => list.Clear(), other));
        Assert.Single((await _actors.GetVisibleAsync(id, gm))!.Proposals);
    }

    [Fact]
    public async Task TheGmsAnswer_ReachesThePlayer_AndACharacterHoldsOnlySoMany()
    {
        var (gm, owner, _, id) = await TableAsync();
        var mine = (await _actors.GetVisibleAsync(id, owner))!;
        await _actors.TryChangeProposalsAsync(mine, list => list.Add(Compass()), owner);
        Assert.True(await _actors.TryChangeProposalsAsync((await _actors.GetVisibleAsync(id, gm))!, list => (list[0].TurnedDown, list[0].Answer) = (true, "Too early."), gm));
        mine = (await _actors.GetVisibleAsync(id, owner))!;
        Assert.Equal((true, "Too early."), (mine.Proposals[0].TurnedDown, mine.Proposals[0].Answer));

        for (var i = 1; i < HomebrewProposal.MaxPerCharacter; i++) Assert.True(await _actors.TryChangeProposalsAsync(mine, list => list.Add(Compass()), owner));
        Assert.False(await _actors.TryChangeProposalsAsync(mine, list => list.Add(Compass()), owner));
        Assert.Equal(HomebrewProposal.MaxPerCharacter, (await _actors.GetVisibleAsync(id, gm))!.Proposals.Count);
    }

    [Fact]
    public async Task HandingOverTheApprovedItem_TakesTheRequestOffInTheSameSave()
    {
        var (gm, owner, _, id) = await TableAsync();
        var mine = (await _actors.GetVisibleAsync(id, owner))!;
        await _actors.TryChangeProposalsAsync(mine, list => list.Add(Compass()), owner);

        Assert.Equal(ItemMoveResult.Moved, await _actors.TryMoveItemAsync(new ItemMove(null, id, "storm-compass", 1), new InventoryRules { Key = "inventory" }, gm, a => a.Proposals.Clear()));

        mine = (await _actors.GetVisibleAsync(id, owner))!;
        Assert.Empty(mine.Proposals);
        Assert.StartsWith("storm-compass", Assert.Single(Codex.Rules.SheetRuleEngine.RawList(mine.Sheet, "inventory")));
    }

    [Fact]
    public async Task OpenPagesHear_ThatAnItemWasAskedFor_AndThatItWasGiven()
    {
        var (gm, owner, _, id) = await TableAsync();
        var heard = 0;
        void Hear(string campaignId) => heard += campaignId == gm.CampaignId ? 1 : 0;
        _actors.RequestsChanged += Hear;
        try
        {
            Assert.True(await _actors.TryChangeProposalsAsync((await _actors.GetVisibleAsync(id, owner))!, list => list.Add(Compass()), owner));
            Assert.Equal(1, heard);

            var given = await _actors.TryMoveItemAsync(new ItemMove(null, id, "storm-compass", 1), new InventoryRules { Key = "inventory" }, gm, to => to.Proposals.Clear());
            Assert.Equal(ItemMoveResult.Moved, given);
            Assert.Equal(2, heard);
        }
        finally
        {
            _actors.RequestsChanged -= Hear;
        }
    }
}
