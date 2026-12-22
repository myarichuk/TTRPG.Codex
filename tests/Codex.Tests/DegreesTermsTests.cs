using Codex.ContentImport.Degrees;
using Codex.ContentImport.Pdf;

namespace Codex.Tests;

/// <summary>
/// The <c>terms</c> parser (a glossary of bold terms with no headings) and the check of a run against another pack of the system, over invented input: a term's icon and traits become fields, the labels
/// of its text start parts, a lead is read past, the two counts must agree, and what the other pack already holds is read once, suffixed or refused.
/// </summary>
public class DegreesTermsTests
{
    private const double Edge = 60;
    private const double In = 69;

    private static (string Text, LineInfo Info) L(string text, string label = "", double left = Edge, List<string>? bold = null, bool allBold = false) =>
        (text, new LineInfo(left, 299, label, null, bold, null, allBold));

    private static Block Body(double top, params (string Text, LineInfo Info)[] lines) =>
        new(1, 0, "body", Edge, 0, 300, top, lines.Select(l => l.Text).ToList(), lines.Select(l => l.Info).ToList());

    private static readonly List<SpineNode> Spine = new() { new(0, "Book", new[] { "Book" }, 1, 1, false), new(1, "Glossary", new[] { "Book", "Glossary" }, 1, 1, false) };

    private static (List<ParsedEntry> Parsed, List<TakenRange> Ranges, BlocksResult Book) Run(string row, params Block[] body)
    {
        var blocks = new List<Block> { new(1, 0, "section", Edge, 0, 200, 740, new List<string> { "Glossary" }) };
        blocks.AddRange(body);
        var book = new BlocksResult(blocks, 0, 0, 0, new Dictionary<string, int>(), new List<int>(), new List<Block>(), new List<int>());
        var ranges = TakeStage.Resolve(Spine, book, TakeList.Parse($"rows:\n  - {{ chapter: g, book: mc, parser: terms, {row}approved: true, paths: [[\"Book\", \"Glossary\"]] }}\n").Rows);
        return (EntriesStage.Run(book, ranges, "mc", null, Spine), ranges, book);
    }

    [Fact]
    public void ABlockTheScanReadsPast_ThatOpensALineWithABoldRun_FailsTheCount()
    {
        var lead = new Block(1, 0, "rules", Edge, 0, 300, 700, new List<string> { "zap Zaps a target." }, new List<LineInfo> { L("zap Zaps a target.", "zap").Info });
        var ex = Assert.Throws<DegreesException>(() => EntriesStage.BoldLineStarts(new[] { lead }, false));
        Assert.Contains("reads past", ex.Message);

        var odd = new Block(1, 0, "body", Edge, 0, 300, 700, new List<string> { "zap Zaps.", "more" }, new List<LineInfo> { L("zap Zaps.", "zap").Info });
        Assert.Contains("do not match", Assert.Throws<DegreesException>(() => EntriesStage.BoldLineStarts(new[] { odd }, false)).Message);
    }

    [Fact]
    public void EachBoldTermIsAnAbility_WithItsIconAndTraits_AndItsLabelsStartParts_AndALeadIsReadPast()
    {
        var block = Body(700,
            L("A lead sentence about the list below."),
            L("zap [one-action] (fizz, pop) Zaps a target and", "zap"),
            L("stuns it.", left: In),
            L("bonk [reaction] Trigger A thing happens; Effect The", "bonk", bold: new List<string> { "Trigger", "Effect" }),
            L("bonk lands.", left: In),
            L("Glim, Glam, or Glum", allBold: true),
            L("Glims shine.", left: In),
            L("Critical Success The glim dazzles.", "Critical Success"));

        var (parsed, ranges, book) = Run("target: creature-ability, ", block);

        // The run orders a chapter's entries by name.
        Assert.Equal(new[] { "Bonk", "Glim, Glam, or Glum", "Zap" }, parsed.Select(e => e.Name));
        var zap = parsed[2];
        Assert.Equal("1", zap.Actions);
        Assert.Equal(new[] { "fizz", "pop" }, zap.Traits);
        Assert.Equal("Zaps a target and stuns it.", Assert.Single(zap.Paragraphs));
        var bonk = parsed[0];
        Assert.Equal("reaction", bonk.Actions);
        Assert.Equal(new[] { ("Trigger", "A thing happens"), ("Effect", "The bonk lands.") }, bonk.Fields.Select(f => (f.Label, f.Text)).ToArray());
        Assert.Equal("The glim dazzles.", Assert.Single(parsed[1].Degrees).Text);

        var scan = EntriesStage.ScanTerms(ranges[0].BlocksIn(book));
        Assert.Equal(1, scan.ReadPast);
        Assert.Equal(1, scan.KnownLabels);
        Assert.Equal(new[] { (3, 3) }, ImportPipeline.CheckTermCounts(book, ranges, parsed));
    }

    [Fact]
    public void ATermSetIn_FromTheBlocksEdge_FailsTheCount()
    {
        var block = Body(700, L("zap Zaps a target.", "zap"), L("bonk Bonks a target.", "bonk", left: In));

        var (parsed, ranges, book) = Run("target: creature-ability, ", block);

        var error = Assert.Throws<DegreesException>(() => ImportPipeline.CheckTermCounts(book, ranges, parsed));
        Assert.Contains("2 definitions but 1 body lines", error.Message);
    }

    [Fact]
    public void ATraitTheOtherPackHolds_IsReadOnce_AndAnIdOfAnotherTypeTakesASuffix()
    {
        var block = Body(700, L("glorp Glorps are invented.", "glorp"), L("fizz Fizzing words here.", "fizz"), L("zoop Zoops go round.", "zoop"), L("quib Quibs are new.", "quib"));
        var other = new Dictionary<string, List<OtherPackEntry>>(StringComparer.Ordinal)
        {
            ["glorp"] = new() { new("traits", "Glorps   are INVENTED.") },
            ["fizz"] = new() { new("traits", "Fizz is worded otherwise there.") },
            ["zoop"] = new() { new("spells", "A spell of the same name.") },
        };

        var (parsed, ranges, _) = Run("target: trait, differingWords: 1, ", block);
        var counts = ImportPipeline.CheckOtherPack(parsed, ranges, other);

        Assert.Equal(new CrossPackCounts(1, 1, 0, 0, 1), counts);
        Assert.Equal(new[] { "quib", "zoop-trait" }, parsed.Select(e => e.Id).Order(StringComparer.Ordinal));

        // The reviewed count of traits worded otherwise is compared: a row that says none fails.
        var (again, againRanges, _) = Run("target: trait, ", block);
        Assert.Contains("differingWords says 0", Assert.Throws<DegreesException>(() => ImportPipeline.CheckOtherPack(again, againRanges, other)).Message);
    }

    [Fact]
    public void AnAbilityWhoseIdTheOtherPackHoldsInTheSameType_FailsTheRun()
    {
        var (parsed, ranges, _) = Run("target: creature-ability, ", Body(700, L("zap Zaps a target.", "zap")));
        var other = new Dictionary<string, List<OtherPackEntry>>(StringComparer.Ordinal) { ["zap"] = new() { new("creature-abilities", "Zaps.") } };

        Assert.Contains("same type", Assert.Throws<DegreesException>(() => ImportPipeline.CheckOtherPack(parsed, ranges, other)).Message);
    }
}
