using Bunit;
using Codex.Persistence;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The wiki list's link count: the pages a page is joined to, whichever of the two holds the link.</summary>
public class WikiListLinkCountTests : ComponentTestBase
{
    private static WikiPageDocument Page(string slug, string title, params string[] links) => new() { Id = slug, Slug = slug, Title = title, Links = links.ToList() };

    [Fact]
    public void AHubPageThatOnlyOthersLinkTo_CountsThem_AndABrokenLinkIsNotCounted()
    {
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        var cut = Render<WikiList>(p => p
            .Add(x => x.Pages, new List<WikiPageDocument>
            {
                Page("saltmere", "Saltmere"),
                Page("orla", "Orla Venn", "saltmere", "the-guild"),
                // Reached by its new title as well as its slug, and linking back: still one page.
                Page("guild", "The Guild", "saltmere", "orla", "aldo-pell")
            })
            .Add(x => x.IllustrationOf, _ => null));

        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(cut.Markup, "2 links").Count);
    }
}
