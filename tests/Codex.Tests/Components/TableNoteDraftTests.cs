using Bunit;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The notebook is drawn anew on every campaign page; what was half written in it is still there on the next one.</summary>
public class TableNoteDraftTests : ComponentTestBase
{
    private readonly List<IRuntimeCommand> _sent = new();

    public TableNoteDraftTests() => Services.AddScoped<TableNoteDrafts>();

    private IRenderedComponent<TableNotesDrawer> Open(string campaign = "c") => Render<TableNotesDrawer>(p => p
        .Add(x => x.CampaignId, campaign)
        .Add(x => x.Access, new CampaignAccess(campaign, "gm", CampaignRole.DM))
        .Add(x => x.CurrentUserId, "gm")
        .Add(x => x.Open, true)
        .Add(x => x.Send, command => { _sent.Add(command); return Task.CompletedTask; }));

    [Fact]
    public async Task AHalfWrittenNote_IsThereOnTheNextPage_StillSecret_AndOnlyInItsCampaign()
    {
        var first = Open();
        first.Find("#noteSecret").Change(true);
        first.FindAll(Id("note-kind"))[1].Click();
        first.Find(Id("quick-note")).Input("the butler li");
        first.Find(Id("dialogue-line")).Input("Who goes");
        await DisposeComponentsAsync();

        Assert.Equal("", Open("other").Find(Id("quick-note")).GetAttribute("value"));

        var next = Open();
        Assert.Equal("the butler li", next.Find(Id("quick-note")).GetAttribute("value"));
        Assert.Equal("Who goes", next.Find(Id("dialogue-line")).GetAttribute("value"));
        next.FindAll("form")[0].Submit();
        var note = Assert.IsType<AddSessionNoteCommand>(Assert.Single(_sent));
        Assert.Equal(("the butler li", true, SessionNotes.Kinds[1]), (note.Text, note.IsSecret, note.Kind));

        await DisposeComponentsAsync();
        Assert.Equal("", Open().Find(Id("quick-note")).GetAttribute("value")); // added, so nothing waits any more
    }
}
