using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Microsoft.AspNetCore.Components;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>
/// The page around the settings renders for reasons of its own (a message going away after six seconds, the table starting, the notes
/// drawer), and each time hands the section the same campaign again. That is not a reason to put the stored text back over what the GM is typing.
/// </summary>
public class SettingsKeepEditsTests : SettingsTestBase
{
    private static CampaignDocument Campaign(string id = "c1", string name = "Table") => new() { Id = id, Name = name, Description = "Old words", Tagline = "Old line", SystemId = "x", OwnerId = "gm" };

    private CampaignContext _ctx = null!;

    private CampaignContext Context(CampaignDocument campaign, Func<Task>? reload = null) => new()
    {
        Campaign = campaign, Access = new CampaignAccess(campaign.Id, "gm", CampaignRole.DM), UserId = "gm", System = new SystemDefinition { Id = "x", Name = "X" },
        Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
        ReloadAsync = reload ?? (() => Task.CompletedTask), Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
    };

    private IRenderedComponent<CascadingValue<CampaignContext>> Show(CampaignContext ctx)
    {
        _ctx = ctx;
        return Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<SettingsSection>());
    }

    private void ShowAgain(IRenderedComponent<CascadingValue<CampaignContext>> cut, CampaignContext ctx)
    {
        _ctx = ctx;
        cut.Render(p => p.Add(x => x.Value, ctx).AddChildContent<SettingsSection>());
    }

    private static string? Value(IRenderedComponent<CascadingValue<CampaignContext>> cut, string id) => cut.Find("#" + id).GetAttribute("value");

    [Fact]
    public void WhatTheGmTypedSurvivesThePageRenderingAgain()
    {
        var cut = Show(Context(Campaign()));
        cut.Find("#cs-name").Change("New name");
        cut.Find("#cs-tagline").Input("New line");
        cut.Find("#cs-desc").Input("New words");

        ShowAgain(cut, _ctx);

        Assert.Equal("New name", Value(cut, "cs-name"));
        Assert.Equal("New line", Value(cut, "cs-tagline"));
        Assert.Empty(JSInterop.Invocations["codex.setValue"]); // nothing pushed the old description back into the browser's box
    }

    // A new invite link, a changed role, a player's character: the page reads the campaign again, and it is still the same campaign.
    [Fact]
    public void WhatTheGmTypedSurvivesAReload_WhileFieldsTheyLeftAloneTakeTheStoredValue()
    {
        var cut = Show(Context(Campaign()));
        cut.Find("#cs-desc").Input("New words");
        cut.Find("#cs-name").Change("New name");

        var stored = Campaign();
        stored.Tagline = "A co-GM's line";
        ShowAgain(cut, Context(stored));

        Assert.Equal("New name", Value(cut, "cs-name"));
        Assert.Equal("A co-GM's line", Value(cut, "cs-tagline"));
        Assert.Empty(JSInterop.Invocations["codex.setValue"]);
    }

    [Fact]
    public void AnotherCampaignShowsItsOwnFields()
    {
        var cut = Show(Context(Campaign()));
        cut.Find("#cs-name").Change("New name");

        ShowAgain(cut, Context(Campaign("c2", "Other")));

        Assert.Equal("Other", Value(cut, "cs-name"));
    }

    [Fact]
    public void AfterASaveTheFieldsShowWhatWasStored()
    {
        var stored = Campaign();
        Campaigns.UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()).Returns(call =>
        {
            call.Arg<Action<CampaignDocument>>()(stored);
            return Task.FromResult<CampaignDocument?>(stored);
        });
        IRenderedComponent<CascadingValue<CampaignContext>> cut = null!;
        cut = Show(Context(Campaign(), () => { ShowAgain(cut, Context(stored)); return Task.CompletedTask; }));

        cut.Find("#cs-name").Change("  New name  ");
        cut.Find(Id("settings-save")).Click();

        cut.WaitForAssertion(() => Assert.Equal("New name", Value(cut, "cs-name")), Patience);
        Assert.Equal("New name", stored.Name);
    }
}
