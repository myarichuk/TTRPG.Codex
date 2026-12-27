using Bunit;
using Codex.Core.Book;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>World notes and directions in Settings, and the campaign's own card in the World Builder's review.</summary>
public class CampaignDirectionTests : SettingsTestBase
{
    private static CampaignDocument Campaign() => new() { Id = "c1", Name = "Table", SystemId = "x", OwnerId = "gm", WorldNotes = "The mayor is a ghoul.", Directions = [CampaignDirections.OneShot] };

    private static CampaignContext Context(CampaignRole role, CampaignDocument campaign) => new()
    {
        Campaign = campaign, Access = new CampaignAccess("c1", "gm", role), UserId = "gm", System = new SystemDefinition { Id = "x", Name = "X" },
        Actors = [], AllActors = [], ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
    };

    private IRenderedComponent<CascadingValue<CampaignContext>> Show(CampaignRole role, CampaignDocument campaign) =>
        Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, Context(role, campaign)).AddChildContent<SettingsSection>());

    [Fact]
    public void TheGm_MixesDirections_AndSavesThemWithTheNotes()
    {
        var stored = Campaign();
        Campaigns.UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()).Returns(call =>
        {
            call.Arg<Action<CampaignDocument>>()(stored);
            return stored;
        });
        var cut = Show(CampaignRole.DM, Campaign());
        Assert.Contains("One-shot", cut.Find(Id("settings-book-template-fits")).TextContent); // automatic would not come to it

        cut.Find("#cs-direction-intrigue").Change(true);
        cut.Find("#cs-world-notes").Input("The mayor is a lich.");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Equal("The mayor is a lich.", stored.WorldNotes), Patience);
        Assert.Equal([CampaignDirections.OneShot, CampaignDirections.Intrigue], stored.Directions);
    }

    [Theory]
    [InlineData(CampaignDirections.Investigation, "Investigation")]
    [InlineData(CampaignDirections.Intrigue, "Intrigue")]
    public void ADirectionAutomaticDoesNotComeTo_IsToldOfItsLayout(string direction, string layout)
    {
        var campaign = Campaign();
        campaign.Directions = [direction];
        Assert.Contains(layout, Show(CampaignRole.DM, campaign).Find(Id("settings-book-template-fits")).TextContent);
    }

    [Fact]
    public void APlayer_SeesNeitherTheNotesNorTheDirections()
    {
        var cut = Show(CampaignRole.Player, Campaign());
        Assert.DoesNotContain("ghoul", cut.Markup);
        Assert.Empty(cut.FindAll(Id("settings-directions")));
        Assert.DoesNotContain("One-shot", cut.Markup);
    }

    [Theory]
    [InlineData("en", "Players read this", "Sandbox, Intrigue")]
    [InlineData("ru", "Это читают игроки", "Песочница, Интриги")]
    [InlineData("he", "השחקנים קוראים את זה", "עולם פתוח, תככים")]
    public void TheReview_ShowsEachValueBesideTheOldOne_AndWhoReadsIt(string culture, string readers, string directions)
    {
        Services.AddSingleton(Localizer.For(culture));
        var bundle = new WorldBundle();
        bundle.Drafts.Add(new WorldDraft
        {
            Ref = "c", Kind = DraftKinds.Edit, Target = "existing:campaign:settings", Name = "Table", OutlineName = "Table", SharedWithPlayers = true,
            Campaign = new CampaignChange { Description = "A **dead** sun.", Directions = [CampaignDirections.Sandbox, CampaignDirections.Intrigue], BookLayout = BookTemplates.World },
            BeforeCampaign = new CampaignChange { Description = "Old words.", Directions = [], BookLayout = "" }
        });
        var cut = Render<WorldProposalPanel>(p => p.Add(x => x.Proposal, bundle).AddCascadingValue(Context(CampaignRole.DM, Campaign())));
        cut.Find(Id("world-proposal-open")).Click();

        var card = cut.WaitForElement(Id("world-proposal-campaign"), Patience);
        Assert.Equal(3, card.QuerySelectorAll("h4").Length); // nothing about the tagline and the notes, which stay
        Assert.Contains(readers, card.TextContent);
        Assert.Contains(directions, card.TextContent);
        Assert.Contains("Old words.", card.TextContent);
        Assert.Equal("dead", card.QuerySelector("strong")!.TextContent);
        Assert.DoesNotContain("WorldChat.", cut.Markup.Replace("data-", ""));
    }
}
