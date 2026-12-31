using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>What a player reads when somebody else gave their character something, or the GM granted a level.</summary>
public class ActorNewsBannerTests : ComponentTestBase
{
    private readonly IActorRepository _actors = Substitute.For<IActorRepository>();

    private IRenderedComponent<ActorNewsBanner> Draw(string? only = null, params ActorDocument[] actors)
    {
        Services.AddSingleton(_actors);
        Services.AddSingleton(Localizer.For("en"));
        var access = new CampaignAccess("c", "p1", CampaignRole.Player);
        _actors.DismissNewsAsync(Arg.Any<string>(), access).Returns(true);
        var ctx = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c", SystemId = "srd5e" }, Access = access, UserId = "p1", Actors = actors, AllActors = actors,
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        return Render<ActorNewsBanner>(p => p.Add(x => x.Ctx, ctx).Add(x => x.OnlyActorId, only));
    }

    private static ActorDocument Hero(string id, string owner, long level, params ActorNews[] news) =>
        new() { Id = id, Name = id, CampaignId = "c", OwnerUserId = owner, Kind = ActorKind.PlayerCharacter, Sheet = { ["level"] = level }, News = news.ToList() };

    private static ActorNews Torches => new() { Kind = ActorNews.Item, Type = "equipment", Id = "torch", Name = "Torch", Count = 2 };
    private static ActorNews Level4 => new() { Kind = ActorNews.LevelUp, Id = "level", Count = 4 };

    [Fact]
    public async Task APlayerReadsTheirOwnNews_AndGotItLeavesTheLevelStillToTake()
    {
        var cut = Draw(null, Hero("Bram", "p1", 3, Torches, Level4), Hero("Taken", "p1", 4, Level4), Hero("Wren", "p2", 3, Torches));

        Assert.Contains("Bram was given: Torch × 2", Assert.Single(cut.FindAll("[data-testid='news-given']")).TextContent);
        Assert.Contains("level 4", Assert.Single(cut.FindAll("[data-testid='news-level']")).TextContent);
        Assert.EndsWith("/actors/Bram#level-up", cut.Find("[data-testid='news-level-go']").GetAttribute("href"));

        await cut.InvokeAsync(() => cut.Find("[data-testid='news-dismiss']").Click());
        await _actors.Received(1).DismissNewsAsync("Bram", Arg.Any<CampaignAccess>());
        Assert.Empty(cut.FindAll("[data-testid='news-given']"));
        Assert.Single(cut.FindAll("[data-testid='news-level']"));
        Assert.Empty(cut.FindAll("[data-testid='news-dismiss']"));
    }

    [Fact]
    public void OnASheet_OnlyThatCharactersNews()
    {
        var cut = Draw("Bram", Hero("Bram", "p1", 3), Hero("Ann", "p1", 3, Torches));
        Assert.Empty(cut.FindAll("li"));
    }
}
