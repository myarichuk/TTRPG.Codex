using Codex.ContentImport.Degrees;
using Codex.ContentImport.Pdf;

namespace Codex.Tests;

/// <summary>
/// The languages parser (leftovers batch 3) over synthetic blocks with invented words: its tables, the lines that go on, the one-line blocks it knows and the shapes that fail the run, and the
/// <c>tailLanguages</c> row option's checks. CI never sees a book.
/// </summary>
public class DegreesLanguagesTests
{
    private const double SecondColumn = 100;

    private static Block Caption(string text) => new(1, 0, "block-header", 0, 0, 0, 0, new List<string> { text });

    /// <summary>A body block: a line of two cells is a row (or the labels), a line of one cell is text that starts at the second column.</summary>
    private static Block Body(params string[][] lines) => new(1, 0, "body", 0, 0, 0, 0, lines.Select(l => string.Join(' ', l)).ToList(),
        lines.Select(l => l.Length == 2
            ? new LineInfo(10, 200, l[0], new List<LineCell> { new(10, l[0], 40), new(SecondColumn, l[1], 190) })
            : new LineInfo(SecondColumn, 200, l[0])).ToList());

    private static readonly string[] Header = { "Language", "Speakers" };

    [Fact]
    public void TheTables_AreRead_AWrappedLineGoesOn_AndTheRarityIsTheCaptionsWord()
    {
        var (rows, notes, continuations) = EntriesStage.ScanLanguages(new[]
        {
            Caption("Common languages"), Body(Header, new[] { "Alpha", "Tall folk" }, new[] { "and short ones" }, new[] { "Beta", "Anyone" }),
            Caption("Uncommon languages"), Body(Header, new[] { "Gamma", "Few" })
        });

        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, rows.Select(r => r.Name));
        Assert.Equal(new[] { "common", "common", "uncommon" }, rows.Select(r => r.Rarity));
        Assert.Equal("Tall folk and short ones", rows[0].Text);
        Assert.All(rows, r => Assert.Equal("Speakers", r.Label));
        Assert.Equal((0, 0), (notes, continuations));
    }

    [Fact]
    public void ANoteOpensWithAnAsterisk_AndTheEndOfTheLastRowsSecondColumnIsJoinedToIt_AndBothAreCounted()
    {
        var (rows, notes, continuations) = EntriesStage.ScanLanguages(new[]
        {
            Caption("Common languages"), Body(Header, new[] { "Alpha", "Tall folk" }),
            Body(new[] { "* A note about the table." }),
            Caption("Uncommon languages"), Body(Header, new[] { "Gamma", "Few and" }),
            Body(new[] { "far between" })
        });

        Assert.Equal(new[] { "Alpha", "Gamma" }, rows.Select(r => r.Name));
        Assert.Equal("Few and far between", rows[1].Text);
        Assert.Equal((1, 1), (notes, continuations));
    }

    [Fact]
    public void AnyOtherSingleLine_FailsTheRun_ASingleLineIsNeverSilentlyDropped()
    {
        // No asterisk, and it does not start at the second column.
        var stray = new Block(1, 0, "body", 0, 0, 0, 0, new List<string> { "stray words" }, new List<LineInfo> { new(10, 200, "stray words") });
        var ex = Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Caption("Common languages"), Body(Header, new[] { "Alpha", "Tall folk" }), stray }));
        Assert.Contains("neither a note", ex.Message);

        // Aligned with the second column, but with no row before it to go on from.
        var alone = Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Caption("Common languages"), Body(new[] { "far between" }) }));
        Assert.Contains("neither a note", alone.Message);
    }

    [Fact]
    public void ATableThatGoesOnInAnotherBlockWithoutTheLabels_FailsInsteadOfTakingItsFirstRowForLabels()
    {
        var ex = Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[]
        {
            Caption("Common languages"), Body(Header, new[] { "Alpha", "Tall folk" }),
            Body(new[] { "Beta", "Anyone" }, new[] { "Gamma", "Few" })
        }));
        Assert.Contains("column labels", ex.Message);

        // A table whose first block holds no line of two cells at all is refused too.
        Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Caption("Common languages"), Body(new[] { "one", "two", "three" }, new[] { "Alpha", "Tall folk" }) }));
    }

    [Theory]
    [InlineData("Rare languages")]
    [InlineData("Secret languages")]
    [InlineData("Words of the table")]
    public void ACaptionWhoseRarityTheTypeDoesNotList_OrThatSaysNone_FailsTheRun(string caption)
    {
        Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Caption(caption), Body(Header, new[] { "Alpha", "Tall folk" }) }));
    }

    [Fact]
    public void ABodyBlockWithNoCaption_OrABlockOfAnotherRole_FailsTheRun()
    {
        Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Body(Header, new[] { "Alpha", "Tall folk" }) }));
        var rules = new Block(1, 0, "rules", 0, 0, 0, 0, new List<string> { "text" }, new List<LineInfo> { new(10, 200, "text") });
        Assert.Throws<DegreesException>(() => EntriesStage.ScanLanguages(new[] { Caption("Common languages"), rules }));
    }

    // ---- the row option ----

    private const string Row = "rows:\n  - { chapter: lang, book: pc, parser: rules, target: rule, category: Languages, approved: true, columns: 1, tailFromHeader: true, tailLanguages: true, own: [[Lang]], ownName: Lang }\n";

    [Fact]
    public void TailLanguages_BelongsToARulesRowThatReadsItsTailPast()
    {
        Assert.True(TakeList.Parse(Row).Rows.Single().TailLanguages);
        Assert.Contains("tailLanguages", Assert.Throws<DegreesException>(() => TakeList.Parse(Row.Replace("tailFromHeader: true, ", string.Empty))).Message);
        Assert.Throws<DegreesException>(() => TakeList.Parse(Row.Replace("parser: rules", "parser: glossary").Replace("target: rule", "target: trait")));
    }

    [Fact]
    public void TailLanguages_NeedsALanguageTypeInItsFolder_WhoseRarityFieldListsTheRaritiesTheParserReads()
    {
        const string rule = "  - { type: rule, folder: rules }\n";
        var take = TakeList.Parse(Row);

        take.CheckAgainstSystem("entityTypes:\n" + rule + "  - { type: language, folder: languages, fields: [ { key: rarity, options: [common, uncommon] } ] }\n");
        Assert.Contains("no language type", Assert.Throws<DegreesException>(() => take.CheckAgainstSystem("entityTypes:\n" + rule)).Message);
        Assert.Contains("no language type", Assert.Throws<DegreesException>(() => take.CheckAgainstSystem("entityTypes:\n" + rule + "  - { type: language, folder: tongues }\n")).Message);
        Assert.Contains("rarity", Assert.Throws<DegreesException>(() => take.CheckAgainstSystem("entityTypes:\n" + rule + "  - { type: language, folder: languages }\n")).Message);
        Assert.Contains("rarity", Assert.Throws<DegreesException>(() => take.CheckAgainstSystem("entityTypes:\n" + rule + "  - { type: language, folder: languages, fields: [ { key: rarity, options: [common] } ] }\n")).Message);
    }
}
