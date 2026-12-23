using Bunit;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The result of a roll asked for on the Actions panel is drawn under the weapon that asked, and moves with the next one.</summary>
public class RollBesideTests(FourDegreesShieldContent content) : ComponentTestBase, IClassFixture<FourDegreesShieldContent>
{
    private IRenderedComponent<ActionsPanel> Draw(bool withResult) => Render<ActionsPanel>(p =>
    {
        p.Add(x => x.Evaluation, content.Evaluate(content.Character(2, 2, new[] { "fist|equipped:1", "dagger|equipped:1" })))
            .Add(x => x.Value, _ => (int?)null)
            .Add(x => x.Definition, content.System)
            .Add(x => x.Bare, true);
        if (withResult) p.Add(x => x.Result, "<i data-testid=\"result\">17</i>");
    });

    [Fact]
    public void TheResult_IsUnderTheRowThatAsked_AndFollowsTheNextRoll()
    {
        var cut = Draw(withResult: true);
        Assert.Empty(cut.FindAll(Id("result")));

        cut.Find(Id("action-use-weapon-fist")).Click();
        Assert.Single(cut.FindAll(Id("result")));
        Assert.NotNull(cut.Find(Id("action-weapon-fist")).QuerySelector(Id("result")));

        cut.Find(Id("action-damage-weapon-dagger")).Click();
        Assert.Single(cut.FindAll(Id("result")));
        Assert.NotNull(cut.Find(Id("action-weapon-dagger")).QuerySelector(Id("result")));
    }

    [Fact]
    public void AHostThatShowsRollsElsewhere_GetsNothingUnderTheRow()
    {
        var cut = Draw(withResult: false);
        cut.Find(Id("action-use-weapon-fist")).Click();
        Assert.Empty(cut.FindAll(Id("result")));
    }
}
