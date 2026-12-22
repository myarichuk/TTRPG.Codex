using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>The detail path honours the same player-facing rule as the browser's chips and search.</summary>
public class CampaignLibraryTests
{
    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: spell
            label: Spell
            folder: spells
          - type: monster
            label: Creature
            folder: monsters
            playerFacing: false
        """);

    private static readonly CampaignDocument Campaign = new() { Id = "c1", SystemId = "demo" };

    private static CampaignLibrary Build(params HomebrewEntryDocument[] brews)
    {
        var registry = new ContentRegistry();
        registry.RegisterEntry(new ContentEntry { Id = "bolt", Type = "spell", SystemId = "demo", PackId = "base", Name = "Bolt" }, 0);
        registry.RegisterEntry(new ContentEntry { Id = "dragon", Type = "monster", SystemId = "demo", PackId = "base", Name = "Dragon" }, 0);

        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(brews.AsEnumerable());
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Demo);
        return new CampaignLibrary(registry, homebrew, catalog);
    }

    private static readonly CampaignAccess Dm = new("c1", "dm", CampaignRole.DM);
    private static readonly CampaignAccess Player = new("c1", "p", CampaignRole.Player);

    [Fact]
    public async Task APlayer_CannotOpenAStatBlock_ByUrl_ButTheDmCan()
    {
        var library = Build();

        Assert.Null(await library.GetAsync(Campaign, Player, "monster", "dragon"));
        Assert.NotNull(await library.GetAsync(Campaign, Dm, "monster", "dragon"));
    }

    [Fact]
    public async Task APlayer_CannotOpenAPublishedHomebrewCreature_Either()
    {
        var brew = new HomebrewEntryDocument { CampaignId = "c1", SystemId = "demo", Type = "monster", EntryId = "my-beast", Name = "My Beast" };
        var library = Build(brew);

        Assert.Null(await library.GetAsync(Campaign, Player, "monster", "my-beast"));
        Assert.NotNull(await library.GetAsync(Campaign, Dm, "monster", "my-beast"));
    }

    [Fact]
    public async Task APlayersSearch_ListsOnlyEntriesTheyCanOpen_AndHiddenOnesTakeNoPlaces()
    {
        var beast = new HomebrewEntryDocument { CampaignId = "c1", SystemId = "demo", Type = "monster", EntryId = "a-beast", Name = "A Beast" };
        var charm = new HomebrewEntryDocument { CampaignId = "c1", SystemId = "demo", Type = "spell", EntryId = "charm", Name = "Charm" };
        var library = Build(beast, charm);

        var shown = (await library.SearchAsync(Campaign, Player, "", null)).Select(i => i.Entry.Id).Order();
        Assert.Equal(["bolt", "charm"], shown);
        Assert.Empty(await library.SearchAsync(Campaign, Player, "", "monster"));
        Assert.Equal("bolt", Assert.Single(await Build().SearchAsync(Campaign, Player, "", null, limit: 1)).Entry.Id);

        Assert.Equal(["a-beast", "bolt", "charm", "dragon"], (await library.SearchAsync(Campaign, Dm, "", null)).Select(i => i.Entry.Id).Order());
    }

    [Fact]
    public async Task APlayer_CanStillOpenPlayerFacingEntries()
    {
        var library = Build();

        Assert.NotNull(await library.GetAsync(Campaign, Player, "spell", "bolt"));
    }
}
