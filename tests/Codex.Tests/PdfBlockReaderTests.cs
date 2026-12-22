using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

namespace Codex.Tests;

/// <summary>The PDF layer the book importers share, read directly: made-up words with positions, and none of one book's own rules.</summary>
public class PdfBlockReaderTests
{
    private static LayoutWord Word(string text, double left, double bottom, string role = "body", double width = 30) =>
        new(1, text, role == "block-header" ? "Test-Bold" : "Test", 9, left, left + width, bottom, bottom + 9, role);

    private static List<Block> Read(IEnumerable<LayoutWord> words, Regex? entryHeaderCell = null) =>
        BlockReader.ColumnBlocks(1, 0, words.ToList(), new int[1], entryHeaderCell).ToList();

    /// <summary>A heading line of two cells, with two rows under it that line up.</summary>
    private static List<LayoutWord> Table(string first, string second) => new()
    {
        Word(first, 50, 700, "block-header"), Word(second, 150, 700, "block-header"),
        Word("Rope", 50, 688), Word("10", 150, 688),
        Word("Torch", 50, 676), Word("1", 150, 676),
    };

    [Fact]
    public void AHeadingLineWithRowsThatLineUp_IsRebuiltAsATable()
    {
        var table = Assert.Single(Read(Table("Item", "Weight")));

        Assert.Equal("table", table.Role);
        Assert.Equal(new[] { "Item | Weight", "Rope | 10", "Torch | 1" }, table.Lines);
    }

    [Fact]
    public void AnEntryHeader_IsATablesHeaderOnlyForABookThatDoesNotSayOtherwise()
    {
        var words = Table("Light", "SPELL 1");

        Assert.Equal("table", Assert.Single(Read(words)).Role);
        Assert.Equal(new[] { "block-header", "body" }, Read(words, new Regex(@"^SPELL \d+$")).Select(b => b.Role));
    }

    [Fact]
    public void TwoColumns_AreReadOneAfterTheOther()
    {
        var words = Enumerable.Range(0, 10).SelectMany(i => new[]
        {
            Word($"left{i}", 50, 700 - i * 11, width: 200), Word($"right{i}", 320, 700 - i * 11, width: 200),
        }).ToList();

        var gutters = BlockReader.FindGutters(words, 600, 2);
        Assert.InRange(Assert.Single(gutters), 250, 320);

        var which = BlockReader.AssignColumns(words, gutters);
        Assert.All(words.Select((w, i) => (w.Text, Column: which[i])), w => Assert.Equal(w.Text.StartsWith("left", StringComparison.Ordinal) ? 0 : 1, w.Column));
    }

    [Fact]
    public void ASectionsPages_RunToTheNextSectionOfItsLevel()
    {
        var spine = SpineStage.Build(new List<(int Depth, string Title, string[] Path, int Page)>
        {
            (0, "Classes", new[] { "Classes" }, 10), (1, "Wizard", new[] { "Classes", "Wizard" }, 14), (0, "Spells", new[] { "Spells" }, 20),
        }, 30);

        Assert.Equal(new[] { (10, 19), (14, 19), (20, 30) }, spine.Select(n => (n.PageStart, n.PageEnd)));
        Assert.Equal(new[] { 2, 1 }, SpineStage.CountsByDepth(spine));
    }

    [Fact]
    public void AFontRuleWithABadParity_StopsTheRunWithAMessageThatIsSafeToPrint()
    {
        Assert.Throws<PdfImportException>(() => FontRoles.Parse("rules: [{ role: body, family: [Test], parity: both }]"));
    }
}
