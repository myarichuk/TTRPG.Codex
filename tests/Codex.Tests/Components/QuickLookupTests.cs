using Bunit;
using Codex.Core.AI;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The quick lookup: what it lists, what a player is not offered, and the way into an entry and back.</summary>
public class QuickLookupTests : ComponentTestBase
{
    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: rule
            label: Rule
            folder: rules
            playerFacing: true
          - type: monster
            label: Creature
            folder: monsters
            playerFacing: false
        """);

    private static ContentEntry Entry(string type, string id, string name) =>
        new() { Id = id, Type = type, SystemId = "demo", PackId = "base", Name = name, Description = "About " + name };

    private IRenderedComponent<QuickLookup> Open(CampaignRole role, bool withAi = false)
    {
        var registry = new ContentRegistry();
        registry.RegisterEntry(Entry("rule", "cover", "Cover"), 0);
        registry.RegisterEntry(Entry("monster", "coverling", "Coverling"), 0);
        for (var i = 0; i < 12; i++) registry.RegisterEntry(Entry("rule", "rest-" + i, "Rest " + i), 0);
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Demo);
        catalog.GetLocalizedDefinition("demo").Returns(Demo);
        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns([]);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(catalog);
        var library = new CampaignLibrary(registry, homebrew, catalog);
        Services.AddSingleton(library);
        Services.AddSingleton(new RulesAdvisor(library, catalog));
        var users = Substitute.For<IUserRepository>();
        users.GetUserByIdAsync("user-1").Returns(new UserDocument { Id = "user-1", Roles = { UserRoles.Player } });
        var config = new ConfigurationBuilder().Build();
        // The server's own local model, or none. Nothing listens there: these tests never ask it.
        var ai = new AiProviderService(new EphemeralDataProtectionProvider(), users, withAi ? new AIConfiguration { Provider = "ollama", ModelId = "local" } : new AIConfiguration(),
            new AIImageConfiguration(), Substitute.For<IHttpClientFactory>(), NullLogger<AiProviderService>.Instance, config, new ServerAiUsage(config, NullLogger<ServerAiUsage>.Instance));
        Services.AddSingleton(ai);
        Services.AddSingleton(new AiFeatures(ai, registry, catalog));
        return Render<QuickLookup>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "demo" })
            .Add(x => x.Access, new CampaignAccess("camp-1", "user-1", role)));
    }

    private static string[] Rows(IRenderedComponent<QuickLookup> cut) => cut.FindAll(Id("lookup-result") + " .row-title").Select(r => r.TextContent.Trim()).ToArray();

    [Fact]
    public async Task TheGameMasterFindsCreatures()
    {
        var gm = Open(CampaignRole.DM);
        await gm.Find(Id("lookup-input")).InputAsync("cover");
        Assert.Equal(["Cover", "Coverling"], Rows(gm));
    }

    [Fact]
    public async Task APlayerIsNotOfferedCreatures()
    {
        var player = Open(CampaignRole.Player);
        await player.Find(Id("lookup-input")).InputAsync("cover");
        Assert.Equal(["Cover"], Rows(player));
        Assert.Equal("1 result", player.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task EnterOpensTheFirstResult_AndBackReturnsToTheList()
    {
        var cut = Open(CampaignRole.DM);
        // Enter comes before the typed words were searched for: it opens their entry all the same.
        var typing = cut.Find(Id("lookup-input")).InputAsync("cover");
        await cut.Find("form").SubmitAsync();
        await typing;

        Assert.Contains("About Cover", cut.Find(Id("lookup-entry")).TextContent);
        Assert.Equal("/campaigns/camp-1/library/rule/cover", cut.Find(Id("lookup-open-library")).GetAttribute("href"));

        await cut.Find(Id("lookup-back")).ClickAsync(new());
        Assert.Equal(["Cover", "Coverling"], Rows(cut));
    }

    [Fact]
    public async Task MoreThanFit_LeadToTheLibrary_AndNoneSaysSo()
    {
        var cut = Open(CampaignRole.DM);
        await cut.Find(Id("lookup-input")).InputAsync("rest");
        Assert.Equal(8, Rows(cut).Length);
        Assert.Equal("/campaigns/camp-1/library?q=rest", cut.Find(Id("lookup-all")).GetAttribute("href"));

        await cut.Find(Id("lookup-input")).InputAsync("zzz");
        Assert.NotNull(cut.Find(Id("lookup-none")));

        await cut.Find(Id("lookup-input")).InputAsync(" ");
        Assert.Empty(cut.FindAll(Id("lookup-none")));
        Assert.False(cut.Find("#quick-lookup-hint").HasAttribute("hidden"));
    }

    [Fact]
    public async Task WithoutAModel_NobodyIsOfferedTheAi()
    {
        var without = Open(CampaignRole.DM);
        await without.Find(Id("lookup-input")).InputAsync("cover");
        Assert.Empty(without.FindAll(Id("lookup-ask")));
    }

    [Fact]
    public async Task WithAModel_TheQuestionInTheBoxCanBeAsked()
    {
        var cut = Open(CampaignRole.Player, withAi: true);
        Assert.Empty(cut.FindAll(Id("lookup-ask")));
        await cut.Find(Id("lookup-input")).InputAsync("does a tree give cover?");
        Assert.NotNull(cut.Find(Id("lookup-none")));
        Assert.Equal("Ask the AI: does a tree give cover?", cut.Find(Id("lookup-ask")).TextContent.Trim());
    }
}
