using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>What the AI may point at in the guided creation (docs/CHARACTER_CREATION_DESIGN.md): only what is there, named by key, and never a way to pick it.</summary>
public class CreationAdvisorTests
{
    private static readonly IReadOnlyList<GuideStep> Steps = new[]
    {
        new GuideStep("Class", "What you do best.", new[] { "Skills: 2 to choose" }, new[]
        {
            new GuidePlace("class", "Class", new[] { new GuideOption("wizard", "Волшебник"), new GuideOption("fighter", "Воин") }, "class", CreationAdvisor.PlainText("<p><strong>Hit Point Die:</strong> D6 per\n level</p>"))
        }),
        new GuideStep("Abilities", null, Array.Empty<string>(), new[] { new GuidePlace("int", "Intelligence", Array.Empty<GuideOption>()) }),
        new GuideStep("Review", null, Array.Empty<string>(), Array.Empty<GuidePlace>())
    };

    private static (IReadOnlyList<GuideMark>? Marks, string Reply) Check(params GuideMarkInput[] marks) => CreationAdvisor.Check(Steps, new GuideMarksInput { Marks = marks.ToList() });

    [Fact]
    public void AMark_NamesAStep_APlace_AnOption_OrAPassage_AndKeepsItsNumber()
    {
        var (marks, reply) = Check(
            new() { Place = "step 3", Reason = "all of it" },
            new() { Place = "INT", Reason = "spells use it" },
            new() { Place = "class", Option = "class/wizard", Reason = "books" },
            new() { Place = "class", Option = "воин", Reason = "tough" },
            new() { Place = "class", Quote = "hit point die: d6", Reason = "frail" });

        Assert.Equal(new[] { (1, 2, null, null), (2, 1, "int", null), (3, 0, "class", "wizard"), (4, 0, "class", "fighter"), (5, 0, "class", (string?)null) },
            marks!.Select(m => (m.Number, m.Step, m.Key, m.Option)));
        Assert.Equal("Волшебник", marks![2].Shown);
        Assert.Contains("[2] Intelligence", reply);
    }

    [Theory]
    [InlineData("step 4", null, null, "the guide has 3 steps")]
    [InlineData("#guide-finish", null, null, "there is no place")]
    [InlineData("class", "bard", null, "can't be picked at class now")]
    [InlineData("class", null, "Hit Point Die: D8", "not in the text")]
    [InlineData("int", null, "anything", "not in the text")]
    public void SomethingThatIsNotThere_IsRefused_AndNothingIsMarked(string place, string? option, string? quote, string why)
    {
        var (marks, reply) = Check(new() { Place = "class", Reason = "fine" }, new() { Place = place, Option = option, Quote = quote, Reason = "x" });

        Assert.Null(marks);
        Assert.Contains("Mark 2: ", reply);
        Assert.Contains(why, reply);
    }

    [Fact]
    public void TooManyMarks_OrNone_OrNoReason_AreRefused()
    {
        Assert.Null(Check().Marks);
        Assert.Null(Check(new GuideMarkInput { Place = "class" }).Marks);
        Assert.Null(Check(Enumerable.Repeat(new GuideMarkInput { Place = "class", Reason = "x" }, CreationAdvisor.MaxMarks + 1).ToArray()).Marks);
    }

    [Fact]
    public void TheGuide_ListsWhatCanBePointedAt_AndOnlyTheOpenStepsText()
    {
        var open = CreationAdvisor.Guide(Steps, 0);
        Assert.Contains("step 1: Class (open now)", open);
        Assert.Contains("place \"class\" (Class, Library type class): options wizard (Волшебник), fighter (Воин)", open);
        Assert.Contains("Hit Point Die: D6 per level", open);
        Assert.DoesNotContain("Hit Point Die", CreationAdvisor.Guide(Steps, 1));
    }

    [Fact]
    public void AnAnswer_IsCutAtTheNumbersThatMarkSomething()
    {
        var mark = new GuideMark(1, 0, "class", null, null, "Class", "x");
        var pieces = CreationAdvisor.Pieces(new GuideAnswer("Take it [1], not [7].", new[] { mark })).ToList();

        Assert.Equal(new[] { ("Take it ", (GuideMark?)null), ("[1]", mark), (", not [7].", null) }, pieces);
    }
}
