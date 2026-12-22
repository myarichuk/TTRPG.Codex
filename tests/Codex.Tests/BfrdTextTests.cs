using Codex.ContentImport;
using Codex.ContentImport.Bfrd;

namespace Codex.Tests;

/// <summary>How the BFRD importer turns printed lines into Markdown. The lines are made here, so no test needs the PDF.</summary>
public class BfrdTextTests
{
    private const string Body = "VerdigrisMVBProText-Rg", Bold = "VerdigrisMVBProText-Bd", Italic = "VerdigrisMVBProText-It";
    private double _y = 700;

    /// <summary>A line of runs, each word spaced from the last, 10 points a word.</summary>
    private TextLine Line(double indent, params (string Text, string Font, double Size)[] runs)
    {
        var x = indent;
        var words = new List<TextWord>();
        foreach (var (text, font, size) in runs)
        {
            foreach (var word in text.Split(' '))
            {
                words.Add(new TextWord(word, font, size, x, x + 8, Spaced: true));
                x += 10;
            }
        }

        return new TextLine(1, 0, _y -= 12, indent, words);
    }

    private TextLine Text(double indent, string text) => Line(indent, (text, Body, 9.4));

    private static string Read(params TextLine[] lines) => BfrdText.Join(BfrdText.Blocks(lines));

    [Fact]
    public void AnIndentedLineStartsAParagraph_AndALineBreakIsASpace()
    {
        Assert.Equal("One two three.\n\nFour five.", Read(Text(0, "One two"), Text(0, "three."), Text(4, "Four"), Text(0, "five.")));
    }

    [Fact]
    public void ALineThatEndsInAHyphenOrADash_JoinsTheNext()
    {
        Assert.Equal("two 1st-circle spells—called rote", Read(Text(0, "two 1st-"), Text(0, "circle spells—"), Text(0, "called rote")));
    }

    [Fact]
    public void Bullets_HangAndStandTogether_AndTheTextUnderThemIsAParagraph()
    {
        var text = Read(Text(0, "Choose:"), Line(4, ("• Aim.", Bold, 9.4), ("You take", Body, 9.4)), Text(13, "time."), Text(4, "• Guard."), Text(4, "Then stop."));

        Assert.Equal("Choose:\n\n- **Aim.** You take time.\n- Guard.\n\nThen stop.", text);
    }

    [Fact]
    public void ALineInItalics_IsAParagraphOfItsOwn_AndASpellsNameIsNot()
    {
        var text = Read(Line(0, ("Requires a", Italic, 9.4)), Line(4, ("Shield", Italic, 9.4)), Line(0, ("Cast", Body, 9.4), ("fire bolt", Italic, 9.4), ("now.", Body, 9.4)));

        Assert.Equal("*Requires a Shield*\n\nCast *fire bolt* now.", text);
    }

    [Fact]
    public void ASidebar_GoesAfterTheTextItInterrupts()
    {
        var text = Read(Text(0, "Before"), Line(11, ("YOUR BOOK", "SegoeUI-Semibold", 9)), Line(11, ("Aside.", "SegoeUI-Semilight", 8.4)), Text(0, "after."));

        Assert.Equal("Before after.\n\n**Your Book**\n\nAside.", text);
    }

    [Fact]
    public void ATableInTheMiddleOfAParagraph_StandsAfterIt()
    {
        TextLine Row(string font, double size, params (double X, string Text)[] cells) => new(1, 0, _y -= 14, 0, cells.Select(c => new TextWord(c.Text, font, size, c.X, c.X + 8, true)).ToList());

        var text = Read(
            Text(0, "It costs"),
            Row("SegoeUI-Bold", 7.4, (0, "COST")),
            Row("SegoeUI-Bold", 7.4, (0, "LEVEL"), (50, "HP")),
            Row("SegoeUI-Semilight", 8, (0, "1"), (50, "2")),
            Row("SegoeUI-Semilight", 8, (0, "2"), (50, "4")),
            Text(0, "a lot."));

        Assert.Equal("It costs a lot.\n\n**Cost**\n\n| Level | HP |\n|---|---|\n| 1 | 2 |\n| 2 | 4 |", text);
    }

    [Theory]
    [InlineData("SPEAK WITH DEAD", "Speak with Dead")]
    [InlineData("ARCANIST’S MAGIC AURA", "Arcanist’s Magic Aura")]
    [InlineData("BLINDNESS/DEAFNESS", "Blindness/Deafness")]
    public void Headings_AreWrittenAsTitles(string printed, string title) => Assert.Equal(title, BfrdText.TitleCase(printed));

    [Fact]
    public void AnotherFileThanThePinnedEdition_IsRefused() => Assert.Throws<InvalidDataException>(() => BfrdSource.Verify([1, 2, 3], "x.pdf"));

    [Fact]
    public void TheCommand_TakesNoEdition()
    {
        Assert.Equal("bfrd", ImportOptions.Parse(["bfrd", "--source", "a", "--out", "b"])!.Command);
        Assert.Null(ImportOptions.Parse(["bfrd", "--source", "a", "--out", "b", "--edition", "2024"]));
    }
}
