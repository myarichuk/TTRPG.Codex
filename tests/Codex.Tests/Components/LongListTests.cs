using Bunit;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.Components;

namespace Codex.Tests.Components;

/// <summary>What keeps a page of hundreds of rows light: details made when opened, a list left alone behind a dialog, and rows shown some at a time.</summary>
public class LongListTests : ComponentTestBase
{
    [Fact]
    public void LazyDetails_MakesItsContentWhenFirstOpened_AndKeepsIt()
    {
        var made = 0;
        RenderFragment body = b => { made++; b.AddMarkupContent(0, "<p>Long story</p>"); };
        var cut = Render<LazyDetails>(p => p.Add(x => x.Summary, "Short").Add(x => x.ChildContent, body));

        Assert.Equal("Short", cut.Find("summary").TextContent);
        Assert.Equal(0, made);
        Assert.Empty(cut.FindAll("p"));

        cut.Find("details").TriggerEvent("ontoggle", EventArgs.Empty);
        Assert.Equal("Long story", cut.Find("p").TextContent);
        cut.Find("details").TriggerEvent("ontoggle", EventArgs.Empty);
        Assert.Equal("Long story", cut.Find("p").TextContent);
    }

    [Fact]
    public void RenderHold_LeavesItsContentWhileHeld_AndCatchesUpAfter()
    {
        var name = "before";
        RenderFragment content = b => b.AddContent(0, name);
        var cut = Render<RenderHold>(p => p.Add(x => x.When, false).Add(x => x.ChildContent, content));

        name = "after";
        cut.Render(p => p.Add(x => x.When, true).Add(x => x.ChildContent, content));
        Assert.Equal("before", cut.Markup);
        cut.Render(p => p.Add(x => x.When, false).Add(x => x.ChildContent, content));
        Assert.Equal("after", cut.Markup);
    }

    [Fact]
    public void ShowMore_IsNotThereForAShortList()
    {
        Assert.Empty(Render<ShowMore>(p => p.Add(x => x.Total, ShowMore.PageSize)).Markup.Trim());
    }

    [Fact]
    public void ShowMore_AddsAPage_AndHandsItsFocusToTheCount_OnceAllIsShown()
    {
        var shown = ShowMore.PageSize;
        IRenderedComponent<ShowMore> cut = null!;
        cut = Render<ShowMore>(p => p.Add(x => x.Total, 70).Add(x => x.TestId, "more").Add(x => x.Shown, shown)
            .Add(x => x.ShownChanged, next => { shown = next; cut.Render(q => q.Add(x => x.Shown, next)); }));

        Assert.Equal("Showing 30 of 70 results", cut.Find("[role=status]").TextContent);
        cut.Find(Id("more")).Click();
        Assert.Equal(60, shown);
        Assert.Equal("Show 10 more", cut.Find(Id("more")).TextContent.Trim());
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");

        cut.Find(Id("more")).Click();
        Assert.Empty(cut.FindAll(Id("more")));
        Assert.Equal("70 results", cut.Find("[role=status]").TextContent);
        JSInterop.VerifyInvoke("Blazor._internal.domWrapper.focus");
    }
}
