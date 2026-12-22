using Bunit;
using Bunit.TestDoubles;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>Campaign settings with something typed and not saved: leaving asks first, the page drawing again does not drop it, and a confirmed delete does not ask twice.</summary>
public class SettingsUnsavedTests : SettingsTestBase
{
    private BunitNavigationManager Nav => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private static CampaignDocument Campaign() => new() { Id = "c1", Name = "Table", SystemId = "x", OwnerId = "gm" };

    [Fact]
    public void NothingChanged_LeavesWithoutAsking()
    {
        var cut = Draw(null, Campaign());
        cut.WaitForElement(Id("settings-tagline"), Patience);

        Nav.NavigateTo("/elsewhere");

        Assert.EndsWith("/elsewhere", Nav.Uri);
        Assert.Empty(cut.FindAll(Id("confirm-accept")));
    }

    [Fact]
    public void AChangedField_IsMarked_AndLeavingAsks_ThenGoesOnceAccepted()
    {
        var cut = Draw(null, Campaign());
        Assert.Empty(cut.FindAll(Id("settings-save-bar-dirty")));
        cut.WaitForElement(Id("settings-tagline"), Patience).Input("A tale of salt");
        cut.WaitForElement(Id("settings-save-bar-dirty"), Patience);

        var before = Nav.Uri;
        Nav.NavigateTo("/elsewhere");
        var accept = cut.WaitForElement(Id("confirm-accept"), Patience);
        Assert.Equal(before, Nav.Uri);

        accept.Click();
        Assert.True(SpinWait.SpinUntil(() => Nav.Uri.EndsWith("/elsewhere"), Patience), Nav.Uri); // going away draws nothing here to wait for
    }

    [Fact]
    public void ThePageDrawingAgain_KeepsWhatIsTyped_AndSoDoesAReload()
    {
        var campaign = Campaign();
        var cut = Draw(null, campaign);
        cut.WaitForElement(Id("settings-tagline"), Patience).Input("A tale of salt");
        var ctx = cut.Instance.Value!;

        // A toast or the table starting: the same campaign again.
        cut.Render(p => p.Add(x => x.Value, ctx).AddChildContent<SettingsSection>());
        Assert.Equal("A tale of salt", cut.Find(Id("settings-tagline")).GetAttribute("value"));

        // A new cover, a member's role: the campaign read afresh.
        var reloaded = new CampaignContext
        {
            Campaign = Campaign(), Access = ctx.Access, UserId = ctx.UserId, Actors = ctx.Actors, AllActors = ctx.AllActors,
            ReloadAsync = ctx.ReloadAsync, Notify = ctx.Notify, AccessChangedAsync = ctx.AccessChangedAsync
        };
        cut.Render(p => p.Add(x => x.Value, reloaded).AddChildContent<SettingsSection>());
        Assert.Equal("A tale of salt", cut.Find(Id("settings-tagline")).GetAttribute("value"));
        Assert.NotEmpty(cut.FindAll(Id("settings-save-bar-dirty")));
    }

    [Fact]
    public void DeletingTheCampaign_AsksOnlyAboutTheDelete()
    {
        Campaigns.DeleteAsync("c1", "gm").Returns(CampaignDeleteResult.Deleted);
        Nav.NavigateTo("/campaigns/c1/settings");
        var cut = Draw(null, Campaign());
        cut.WaitForElement(Id("settings-tagline"), Patience).Input("A tale of salt");

        cut.Find(Id("settings-delete")).Click();
        cut.WaitForElement(Id("confirm-accept"), Patience).Click();

        Assert.True(SpinWait.SpinUntil(() => new Uri(Nav.Uri).AbsolutePath == "/", Patience), Nav.Uri);
    }
}
