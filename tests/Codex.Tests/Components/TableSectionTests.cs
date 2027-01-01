using Bunit;
using Bunit.TestDoubles;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;

namespace Codex.Tests.Components;

/// <summary>What the table page hands the combat console. The console itself is replaced by a stub: it needs the whole runtime, and these tests only read what it was given.</summary>
public class TableSectionTests : ComponentTestBase
{
    [Fact]
    public void TheTablePage_PassesTheConsoleEveryActorTheCallerMaySee_RetiredOnesToo_NotOnlyTheOnesInPlay()
    {
        ComponentFactories.AddStub<CombatConsole>();
        ComponentFactories.AddStub<CampaignObjectsPanel>();
        ComponentFactories.AddStub<ShowPanel>();
        var inPlay = new ActorDocument { Id = "a1", CampaignId = "c1", Name = "Mira", Kind = ActorKind.PlayerCharacter };
        var retired = new ActorDocument { Id = "a2", CampaignId = "c1", Name = "Old Tom", Kind = ActorKind.NonPlayerCharacter, Retired = true };
        var ctx = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1" }, Access = new CampaignAccess("c1", "gm", CampaignRole.DM), UserId = "gm",
            Actors = new[] { inPlay }, AllActors = new[] { inPlay, retired },
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };

        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<TableSection>());

        var console = cut.FindComponent<Stub<CombatConsole>>().Instance.Parameters;
        Assert.Equal(new[] { "a1" }, console.Get(x => x.Actors).Select(a => a.Id).ToArray());
        Assert.Equal(new[] { "a1", "a2" }, console.Get(x => x.AllActors)!.Select(a => a.Id).ToArray());
    }
}
