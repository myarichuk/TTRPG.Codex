using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>A table that starts just as a page is closed: the page's own "a table started" work is queued behind its disposal. It must not attach then,
/// because nothing would ever detach it, and a table somebody watches is never put away as idle.</summary>
public class AttachAfterDisposeTests : ComponentTestBase
{
    private static readonly SystemDefinition System = SystemDefinitionLoader.Parse("""
        id: clocks
        name: Clocks
        campaign:
          clocks: { segments: [4, 6], visibility: [gm, players] }
        """);

    private static readonly CampaignAccess Gm = new("c", "gm", CampaignRole.DM);
    private readonly CampaignDocument _campaign = new() { Id = "c", OwnerId = "gm", Name = "Salt", SystemId = "none" };
    private readonly CampaignRuntimeManager _manager;

    public AttachAfterDisposeTests()
    {
        var store = new InMemoryTableStore();
        var campaigns = Substitute.For<ICampaignRepository>();
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<ActiveEffectsComponent>();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, registry, Substitute.For<IContentPackLoader>());
        _manager = new CampaignRuntimeManager(store.ActorRepository(), store.SessionRepository(), campaigns, store.EncounterRepository(), registry, loader, NullLoggerFactory.Instance);
        Services.AddSingleton(_manager);
    }

    // Holds the page's dispatcher while the table starts on another thread, so what the page queues for it can only run after the disposal.
    private async Task<CampaignRuntime> StartWhileDisposingAsync<T>(IRenderedComponent<T> page) where T : class, IComponent, IDisposable
    {
        CampaignRuntime? runtime = null;
        await page.InvokeAsync(() =>
        {
            runtime = Task.Run(() => _manager.GetOrStartAsync(_campaign, Gm)).GetAwaiter().GetResult();
            page.Instance.Dispose();
        });
        await page.InvokeAsync(() => { }); // behind what the page queued
        return runtime!;
    }

    [Fact]
    public async Task TheClocksPanel_DoesNotAttach()
    {
        Services.AddSingleton(Substitute.For<ICampaignObjectsRepository>());
        var ctx = new CampaignContext
        {
            Campaign = _campaign, Access = Gm, UserId = "gm", System = System, Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<CampaignObjectsPanel>());

        var runtime = await StartWhileDisposingAsync(cut.FindComponent<CampaignObjectsPanel>());

        Assert.False(runtime.IsWatched);
        await _manager.EvictAsync("c");
    }

    [Fact]
    public async Task TheNotesDrawersHost_DoesNotAttach()
    {
        var library = new CampaignLibrary(Substitute.For<IContentRegistry>(), Substitute.For<IHomebrewRepository>(), Substitute.For<ISystemCatalog>());
        Services.AddSingleton(new MentionSources(Substitute.For<IRegionRepository>(), library, Substitute.For<ISessionRepository>(), Substitute.For<INoteRepository>(),
            Substitute.For<IJournalRepository>(), Substitute.For<IWikiRepository>(), Codex.Localization.Localizer.For("en")));
        var cut = Render<TableNotesHost>(p => p.Add(x => x.CampaignId, "c").Add(x => x.Campaign, _campaign).Add(x => x.Access, Gm).Add(x => x.CurrentUserId, "gm"));

        var runtime = await StartWhileDisposingAsync(cut);

        Assert.False(runtime.IsWatched);
        await _manager.EvictAsync("c");
    }
}
