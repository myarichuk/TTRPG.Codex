using Bunit;
using Codex.Rules;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The counts of broken rules and warnings on the sheet's plate, and the lists they open.</summary>
public class RuleListMenuTests : ComponentTestBase
{
    private static readonly RuleViolation Choice = new("lineage", "Lineage: choose 1 more.");
    private static readonly RuleViolation Load = new("load", "Too much weight.");

    private IRenderedComponent<RuleWarningsPanel> Render(IReadOnlyList<RuleViolation> warnings, Action<RuleViolation>? show = null)
        => Render<RuleWarningsPanel>(p =>
        {
            p.Add(x => x.Warnings, warnings).Add(x => x.Describe, v => v.Message).Add(x => x.CanShow, v => v.FieldKey == "lineage");
            if (show != null) p.Add(x => x.OnShow, show);
        });

    [Fact]
    public void NoWarnings_RenderNothing() => Assert.Equal(string.Empty, Render(Array.Empty<RuleViolation>()).Markup.Trim());

    [Fact]
    public void TheCount_IsOnTheClosedMenu_AndEveryMessageInItsList()
    {
        var menu = Render(new[] { Choice, Load }).Find(Id("rule-warnings"));

        Assert.False(menu.HasAttribute("open"));
        Assert.Equal("2 worth a look", menu.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(2, menu.QuerySelectorAll(Id("rule-warning")).Length);
    }

    [Fact]
    public void Show_IsOfferedOnlyWhereTheSheetHasThePlace_AndNamesTheMessage()
    {
        RuleViolation? shown = null;
        var cut = Render(new[] { Choice, Load }, v => shown = v);

        cut.Find(Id("warning-show")).Click(); // Find takes the first; the count below says there is no other.
        Assert.Single(cut.FindAll(Id("warning-show")));
        Assert.Equal(Choice, shown);
    }
}
