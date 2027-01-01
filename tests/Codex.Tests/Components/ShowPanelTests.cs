using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>What the GM holds up for the table (ShowPanel).</summary>
public class ShowPanelTests : ComponentTestBase
{
    private readonly ICampaignObjectsRepository _objects = Substitute.For<ICampaignObjectsRepository>();

    private IRenderedComponent<CascadingValue<CampaignContext>> Draw(CampaignRole role, ShownThing? shown = null, params ActorDocument[] actors)
    {
        var components = new Codex.Plugin.Abstractions.ComponentRegistry();
        Services.AddSingleton(_objects);
        Services.AddSingleton(Substitute.For<IRegionRepository>());
        Services.AddSingleton(Substitute.For<IWikiRepository>());
        var maps = Substitute.For<IMapRepository>();
        maps.ListForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Array.Empty<MapDocument>());
        Services.AddSingleton(maps);
        Services.AddSingleton(Substitute.For<IMediaStore>());
        Services.AddSingleton(new CampaignRuntimeManager(Substitute.For<IActorRepository>(), Substitute.For<ISessionRepository>(), Substitute.For<ICampaignRepository>(),
            Substitute.For<IEncounterRepository>(), components, new Codex.Rules.PluginLoader(NullLogger<Codex.Rules.PluginLoader>.Instance, components, Substitute.For<Codex.Plugin.Abstractions.IContentPackLoader>()), NullLoggerFactory.Instance));
        Services.AddSingleton(Localizer.For("en"));
        _objects.ShowAsync(Arg.Any<CampaignAccess>(), Arg.Any<ShownThing?>()).Returns(true);
        var ctx = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c" }, Access = new CampaignAccess("c", "u", role), UserId = "u", Actors = actors, AllActors = actors, Shown = shown,
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        return Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<ShowPanel>());
    }

    private static string At(string id) => $"[data-testid='{id}']";

    [Fact]
    public async Task TheGmPicksAHiddenFace_WhoseNameIsNotFilledIn_AndShowsItWithWords()
    {
        var cut = Draw(CampaignRole.DM, null,
            new ActorDocument { Id = "known", Name = "Odessa", HasPortrait = true, Visibility = ActorVisibility.Known },
            new ActorDocument { Id = "secret", Name = "The Bell-Ringer", HasPortrait = true, Visibility = ActorVisibility.Hidden });
        await cut.InvokeAsync(() => cut.Find(At("show-open")).Click());

        // Nothing chosen and nothing written is not shown.
        await cut.InvokeAsync(() => cut.Find("form").Submit());
        Assert.NotNull(cut.Find(At("show-error")));
        await cut.InvokeAsync(() => cut.FindAll(At("show-choice")).Single(c => c.TextContent.Contains("Odessa")).Click());
        Assert.Equal("Odessa", cut.Find(At("show-title")).GetAttribute("value"));
        await cut.InvokeAsync(() => cut.FindAll(At("show-choice")).Single(c => c.TextContent.Contains("Bell-Ringer")).Click());
        Assert.Equal("", cut.Find(At("show-title")).GetAttribute("value") ?? "");
        await cut.InvokeAsync(() => cut.Find(At("show-text")).Change("A shape in the fog"));
        await cut.InvokeAsync(() => cut.Find("form").Submit());

        await _objects.Received(1).ShowAsync(Arg.Any<CampaignAccess>(), Arg.Is<ShownThing?>(t => t!.PictureOn == "secret" && t.PictureName == "portrait" && t.Title == "" && t.Text == "A shape in the fog"));
        Assert.Contains("A shape in the fog", cut.Find(At("shown-thing")).TextContent);
        Assert.DoesNotContain("Bell-Ringer", cut.Markup);
    }

    [Fact]
    public void APlayerSeesIt_AndHasNoButtonsForIt()
    {
        var cut = Draw(CampaignRole.Player, new ShownThing { Title = "A letter", PictureOn = "c", PictureName = "shown", Version = 7 });
        Assert.Equal("/media/campaigns/c/shown?v=7", cut.Find(At("shown-picture")).GetAttribute("src"));
        Assert.Empty(cut.FindAll(At("show-open") + "," + At("show-stop")));
    }
}
