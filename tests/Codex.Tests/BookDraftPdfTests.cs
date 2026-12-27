using System.Text;
using Codex.Core.Book;
using Codex.Web.Book;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Codex.Tests;

/// <summary>Like <see cref="ChromiumFactAttribute"/>, for a theory.</summary>
public sealed class ChromiumTheoryAttribute : TheoryAttribute
{
    public ChromiumTheoryAttribute()
    {
        if (BookBrowser.Find(null, out _) == null && Environment.GetEnvironmentVariable("CI") == null) Skip = "No Chrome, Edge or Chromium on this machine.";
    }
}

/// <summary>The editable book printed through the real print browser: the bundled renderer lays it out in a page with no network, and the
/// result is printed with script off (docs/BOOK_EXPORT.md 41.6).</summary>
[Trait("Category", "Slow")]
public class BookDraftPdfTests
{
    private static readonly string Script = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "lib", "book", "book-render.js"));

    private static byte[]? Font(string file)
    {
        var path = Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "fonts", file);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static BookPdf Printer() =>
        new(Options.Create(new BookPdfOptions { TimeoutSeconds = 90, NoSandbox = BookPdfTests.NoSandbox }), NullLogger<BookPdf>.Instance);

    private static async Task<BookPdfResult> PrintAsync(string markdown, IReadOnlyDictionary<string, string>? art = null, string? css = null, BookTheme? theme = null,
        string pageSize = "Letter", bool homebrewery = true, BookCssWeb? web = null, bool edge = false, string language = "en")
    {
        var shell = BookDraftHtml.Shell("Saltmere", language, theme ?? BookDraftThemes.Plain, pageSize, css, homebrewery, Font, web, edge);
        Assert.NotNull(shell.Html);
        var printer = Printer();
        using var slot = printer.TryReserve("dm")!;
        return await printer.PrintAsync(slot, new BookPrintJob(shell.Html!) { Layout = new BookPrintLayout(Script, markdown, art ?? new Dictionary<string, string>()) },
            CancellationToken.None);
    }

    /// <summary>Every theme sits on Homebrewery's Blank layout, takes the book's paper size over Blank's Letter, and its page loads nothing.</summary>
    [Fact]
    public void EveryTheme_SitsOnBlank_AtTheBooksPaperSize_AndLoadsNothing()
    {
        Assert.Contains("counter-reset: page-numbers", BookDraftThemes.Blank, StringComparison.Ordinal);
        Assert.Contains("naturalcrit/homebrewery", BookDraftThemes.Blank, StringComparison.Ordinal);
        foreach (var theme in BookDraftThemes.All)
        {
            var html = BookDraftHtml.Shell("Saltmere", "en", theme, "A4", null, true, Font).Html!;
            var css = html[html.IndexOf("<style id=\"theme\">", StringComparison.Ordinal)..];
            var blank = css.IndexOf(".columnWrapper {", StringComparison.Ordinal);
            var size = css.IndexOf("width: 210mm; height: 297mm;", StringComparison.Ordinal);
            Assert.True(blank > 0 && size > blank, $"{theme.Id}: Blank first, then the book's page size");
            Assert.DoesNotMatch(@"@import\s*(url|['""])", css);
            // Only data: pictures, and the references inside an embedded SVG to its own filters (url(#r), written %23r).
            Assert.Empty(System.Text.RegularExpressions.Regex.Matches(css, @"url\(\s*(?>['""]?)(?!data:|#|%23)").Select(m => css.Substring(m.Index, Math.Min(60, css.Length - m.Index))));
        }
    }

    private static string Text(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text)))).Normalize(NormalizationForm.FormKC);
    }

    private static int PageCount(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.NumberOfPages;
    }

    [ChromiumFact]
    public async Task ThePlainTheme_PrintsInItsOwnFacesOnly_AtTheBooksPaperSize()
    {
        var chapters = string.Join("\n\n", Enumerable.Range(1, 40).Select(i => $"## Place {i}\n\nThe gulls of place {i} are loud and the tide is late.\n"));
        var result = await PrintAsync("{{chapter,#ch-coast}}\n# Coast\n\n" + chapters, pageSize: "A4");

        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(result.Pdf, 0, 5));
        Assert.Equal(0, result.BlockedRequests);
        using var pdf = PdfDocument.Open(result.Pdf);
        Assert.True(pdf.NumberOfPages >= 2, $"pages: {pdf.NumberOfPages}");

        var text = string.Join("\n", pdf.GetPages().Select(p => p.Text));
                Assert.Contains("The gulls of place 40 are loud", text);

        // Only the theme's own faces are embedded: nothing fell back to a system font. Cinzel is a variable font and Chromium
        // embeds those as Type 3 (§15 of docs/BOOK_EXPORT.md), so "Type3" is Cinzel here; any other name would be a fallback.
        var letters = pdf.GetPages().SelectMany(p => p.Letters).ToList();
        var fonts = letters.Select(l => l.FontName ?? "").Where(n => n.Length > 0).Select(n => n[(n.IndexOf('+') + 1)..]).Distinct().ToList();
        Assert.NotEmpty(fonts);
        Assert.Contains(fonts, f => f.Replace(" ", "").StartsWith("AlegreyaSans", StringComparison.Ordinal));
        Assert.All(fonts, f => Assert.Matches("^(AlegreyaSans|Cinzel|Type3)", f.Replace(" ", "")));
        // Type 3 may only be the headings' face: its letters are all ones the headings spell, never a body paragraph's.
        var headingLetters = "CoastPlace0123456789 ".ToHashSet();
        Assert.All(letters.Where(l => l.FontName == "Type3" || (l.FontName ?? "").EndsWith("Type3", StringComparison.Ordinal)), l => Assert.Contains(l.Value[0], headingLetters));

        // The page size is the one the theme asked for (A4), not the browser's default.
        Assert.InRange(pdf.GetPage(1).Width, 594, 596);
        Assert.InRange(pdf.GetPage(1).Height, 841, 843);
    }

    [ChromiumFact]
    public async Task ADraftIsLaidOutByTheRenderer_AndPrintedWithNothingFetched()
    {
        var printed = await PrintAsync("{{chapter,#ch-cast}}\n# Cast\n\n{{entry,#e-s0123456789abcdef01234567}}\n## Vera Holloway\n\nPUBLIC_VERA keeps the lamp.\n");
        var text = Text(printed.Pdf);
        Assert.Contains("Vera Holloway", text);
        Assert.Contains("PUBLIC_VERA", text);
        Assert.Equal(0, printed.BlockedRequests);
        Assert.Equal(1, printed.Pages);
        Assert.Empty(printed.Overflow);
    }

    [ChromiumFact]
    public async Task HostileMarkupInADraft_NeitherRunsNorFetches()
    {
        var md = "# Title\n\n<script>document.body.innerText='CANARY_SCRIPT'</script>\n\n<img src=\"https://example.invalid/CANARY_IMG.png\" onerror=\"document.body.innerText='CANARY_ONERROR'\">\n\n"
            + "<div style=\"background:url(https://example.invalid/CANARY_STYLE)\">PUBLIC_STYLED</div>\n\n![x](https://example.invalid/CANARY_MD.png)\n\n"
            + "<iframe src=\"https://example.invalid/CANARY_FRAME\"></iframe>\n\nPUBLIC_END\n";
        var printed = await PrintAsync(md, css: "body { background: url(https://example.invalid/CANARY_CSS); }");
        var text = Text(printed.Pdf);
        Assert.Contains("PUBLIC_STYLED", text);
        Assert.Contains("PUBLIC_END", text);
        Assert.DoesNotContain("CANARY_SCRIPT", text);
        Assert.DoesNotContain("CANARY_ONERROR", text);
        // Nothing was even asked for: the cleaner took the addresses out before the page could try them.
        Assert.Equal(0, printed.BlockedRequests);
    }

    [ChromiumFact]
    public async Task TextLongerThanAPage_FlowsOntoPagesAfterIt_AndTheContentsSayWhere()
    {
        var sb = new StringBuilder("{{toc\n# Contents\n\n- [Lore](#ch-lore)\n}}\n\n\\page\n\n{{chapter,#ch-lore}}\n# Lore\n\n");
        for (var i = 0; i < 160; i++) sb.Append("Paragraph ").Append(i).Append(" of the long chapter, which runs on past one page and must not be clipped by it.\n\n");
        sb.Append("PUBLIC_LAST_PARAGRAPH\n");
        var printed = await PrintAsync(sb.ToString());
        Assert.True(printed.Pages >= 3, $"{printed.Pages} pages");
        Assert.Equal(printed.Pages, PageCount(printed.Pdf));
        Assert.Empty(printed.Overflow);
        var text = Text(printed.Pdf);
        Assert.Contains("PUBLIC_LAST_PARAGRAPH", text);
        Assert.Contains("Paragraph 159", text);
        // The chapter begins on the second page, and the contents line says so: a "2" on the line of "Lore", to its right. (Positions, not the
        // order words are stored in: Chrome writes a flex line's items in its own order.)
        using var doc = PdfDocument.Open(printed.Pdf);
        var words = doc.GetPage(1).GetWords().ToList();
        var lore = words.First(w => w.Text == "Lore");
        Assert.Contains(words, w => w.Text == "2" && Math.Abs(w.BoundingBox.Bottom - lore.BoundingBox.Bottom) < 3 && w.BoundingBox.Left > lore.BoundingBox.Right);
    }

    [ChromiumFact]
    public async Task ABlockTallerThanAPage_IsReported_NotSilentlyLost()
    {
        var sb = new StringBuilder("# Big\n\n{{note\n");
        for (var i = 0; i < 260; i++) sb.Append("Line ").Append(i).Append(" of a note that can never fit on one page.  \n");
        sb.Append("}}\n");
        var printed = await PrintAsync(sb.ToString());
        Assert.NotEmpty(printed.Overflow);
    }

    [ChromiumFact]
    public async Task AnEditionsPicture_PrintsInItsSlot_AndAnUnknownSlotPrintsNothing()
    {
        const string key = "s0123456789abcdef01234567";
        // A 1x1 PNG.
        const string png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        var printed = await PrintAsync($"# Cast\n\n{{{{portrait\n![PUBLIC_ALT](art:{key})\n}}}}\n\n{{{{portrait\n![MISSING_ALT](art:s{new string('f', 24)})\n}}}}\n\nText.\n",
            new Dictionary<string, string> { [key] = png });
        using var doc = PdfDocument.Open(printed.Pdf);
        Assert.Single(doc.GetPages().SelectMany(p => p.GetImages()));
        Assert.Equal(0, printed.BlockedRequests);
    }

    private static async Task<BookFitted> FitAsync(IReadOnlyList<BookLayoutChapter> chapters, BookTheme? theme = null, string pageSize = "Letter")
    {
        var shell = BookDraftHtml.Shell("Saltmere", "en", theme ?? BookDraftThemes.Plain, pageSize, null, true, Font);
        var printer = Printer();
        using var slot = printer.TryReserve("dm")!;
        return await printer.FitAsync(slot, shell.Html!, new BookPrintLayout(Script, string.Empty, new Dictionary<string, string>()) { Chapters = chapters }, CancellationToken.None);
    }

    private static async Task<BookPdfResult> PrintChaptersAsync(IReadOnlyList<BookLayoutChapter> chapters)
    {
        var shell = BookDraftHtml.Shell("Saltmere", "en", BookDraftThemes.Plain, "Letter", null, true, Font);
        var printer = Printer();
        using var slot = printer.TryReserve("dm")!;
        return await printer.PrintAsync(slot, new BookPrintJob(shell.Html!)
        {
            Layout = new BookPrintLayout(Script, string.Empty, new Dictionary<string, string>()) { Chapters = chapters }
        }, CancellationToken.None);
    }

    // A long chapter of sections of uneven length, each under its own heading, so headings land near the foot of a page somewhere.
    private static string LongChapter()
    {
        var sb = new StringBuilder("{{chapter,#ch-lore\n# Lore\n}}\n\n");
        for (var i = 0; i < 40; i++)
        {
            sb.Append("## Section ").Append(i).Append("\n\n");
            for (var j = 0; j < 1 + i % 4; j++)
            {
                sb.Append("Paragraph ").Append(i).Append('.').Append(j).Append(" of the long chapter, ").Append(string.Concat(Enumerable.Repeat("which runs on and on ", 3 + (i * 7 + j) % 9))).Append("to its end.\n\n");
            }
        }

        return sb.ToString();
    }

    /// <summary>Fit pages (41.15): the breaks are written into the text where the drawing would move blocks, so the stored text lays out with
    /// nothing moved; a heading never ends a page; running it again writes the same text; and the breaks are not an edit.</summary>
    [ChromiumFact]
    public async Task FitPages_WritesTheBreaks_SoTheStoredTextPrintsWithNothingMoved_AndAgainChangesNothing()
    {
        var chapters = new List<BookLayoutChapter> { new("front", "{{frontCover}}\n\n# Saltmere\n"), new("lore", LongChapter()) };
        var fitted = await FitAsync(chapters);
        var lore = fitted.Chapters.Single(c => c.Section == "lore").Markdown;
        var breaks = lore.Split('\n').Count(l => l == @"\page {fitted}");
        Assert.True(breaks >= 3, $"{breaks} breaks written");
        Assert.Equal(0, fitted.RunOn);
        Assert.Empty(fitted.Overflow);
        Assert.Empty(fitted.Unplaced);
        Assert.Equal(chapters[0].Markdown, fitted.Chapters.Single(c => c.Section == "front").Markdown);
        Assert.Equal(Codex.Persistence.BookDraftText.Content(chapters[1].Markdown), Codex.Persistence.BookDraftText.Content(lore));

        // No page ends with a heading: the line before each break (blank lines aside) is never one.
        var lines = lore.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i] != @"\page {fitted}") continue;
            var before = lines.Take(i).Last(l => l.Trim().Length > 0);
            Assert.False(before.StartsWith('#'), $"a page ends with \"{before}\"");
        }

        // Every word is still printed, in order, and on as many pages as the drawing had made.
        var printed = await PrintChaptersAsync(fitted.Chapters);
        Assert.Empty(printed.Overflow);
        Assert.Equal(fitted.Pages, printed.Pages);
        Assert.Contains("Paragraph 39.", Text(printed.Pdf));

        var again = await FitAsync(fitted.Chapters);
        Assert.Equal(lore, again.Chapters.Single(c => c.Section == "lore").Markdown);

        // After an edit that shortens the chapter, the earlier breaks are moved, not added to: the GM's own plain break stays where it was.
        var edited = lore.Replace("## Section 3\n", "\\page\n\n## Section 3\n");
        edited = string.Join('\n', edited.Split('\n').Where(l => !l.StartsWith("Paragraph 1", StringComparison.Ordinal)));
        var refit = (await FitAsync([chapters[0], new("lore", edited)])).Chapters.Single(c => c.Section == "lore").Markdown;
        Assert.Contains("\\page\n\n## Section 3\n", refit);
        Assert.Equal(Codex.Persistence.BookDraftText.Content(edited), Codex.Persistence.BookDraftText.Content(refit));
        Assert.True(refit.Split('\n').Count(l => l == @"\page {fitted}") < breaks, "fewer pages, fewer breaks");
    }

    /// <summary>A heading never ends a page: over chapters whose heading lands lower and lower, wherever the text under a heading would start
    /// the next page, the heading goes with it (some break is written right before a heading, and none right after one).</summary>
    [ChromiumFact]
    public async Task FitPages_NeverLeavesAHeadingAtTheFootOfAPage()
    {
        var chapters = Enumerable.Range(0, 40).Select(k => new BookLayoutChapter("c" + k,
            string.Concat(Enumerable.Range(0, 70 + k).Select(i => $"Filler line {i}.\n\n")) + "## Target heading\n\nThe text under the heading, " +
            string.Concat(Enumerable.Repeat("which goes on for a while ", 12)) + "and ends.\n")).ToList();
        var fitted = await FitAsync(chapters);
        Assert.Equal(0, fitted.RunOn);
        var beforeHeading = 0;
        foreach (var chapter in fitted.Chapters)
        {
            var lines = chapter.Markdown.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i] != @"\page {fitted}") continue;
                Assert.False(lines.Take(i).Last(l => l.Trim().Length > 0).StartsWith('#'), $"{chapter.Section}: a page ends with its heading");
                if (lines.Skip(i + 1).First(l => l.Trim().Length > 0) == "## Target heading") beforeHeading++;
            }
        }

        Assert.True(beforeHeading > 0, "no heading ever fell at the foot of a page: the test proves nothing");
    }

    /// <summary>A break after a styled page carries its classes, as the drawing's own continued page does; a block too tall even for a page of
    /// its own is reported with its chapter and first words, by Fit pages and by printing.</summary>
    [ChromiumFact]
    public async Task FitPages_KeepsAStyledPagesClasses_AndReportsABlockTooTallWithItsChapter()
    {
        var styled = "Opening.\n\n\\page {reliquary}\n\n" + LongChapter();
        var big = new StringBuilder("# Big\n\nBefore the note.\n\n{{note\n");
        for (var i = 0; i < 260; i++) big.Append("Line ").Append(i).Append(" of a note that can never fit on one page.  \n");
        big.Append("}}\n");
        var fitted = await FitAsync([new("lore", styled), new("big", big.ToString())]);
        var lore = fitted.Chapters.Single(c => c.Section == "lore").Markdown;
        Assert.Contains(@"\page {reliquary,fitted}", lore);
        Assert.DoesNotContain(lore.Split('\n'), l => l == @"\page {fitted}");
        var tall = Assert.Single(fitted.Overflow);
        Assert.Equal("big", tall.Section);
        Assert.StartsWith("Line 0 of a note", tall.Words);
        // The note was moved to a page of its own first: a break before it, after the text above it.
        Assert.Contains("Before the note.\n\n\\page {fitted}\n\n{{note", fitted.Chapters.Single(c => c.Section == "big").Markdown);

        var printed = await PrintChaptersAsync(fitted.Chapters);
        var cut = Assert.Single(printed.Overflow);
        Assert.Equal(("big", tall.Page), (cut.Section, cut.Page));
        Assert.Equal(cut.Page + ":big", Codex.Web.BookEndpoints.OverflowHeader(printed.Overflow));
    }

    /// <summary>A brew that uses what Homebrewery's 5e layout styles: headings of every level, the first paragraph's drop cap, lists, a quote, a
    /// note, a descriptive box, a table, a stat block, a column break, a quote with its attribution, a footnote, a wide block and the contents. Every word to compare is a PARITY_ marker.</summary>
    private static string ParityBrew()
    {
        var md = new StringBuilder("{{toc,wide\n# Contents\n\n- [Lore](#ch-lore)\n}}\n\n\\page\n\n# PARITY_H1 Lore\n\n");
        md.Append("The PARITY_P0 tide came in grey over the reef, and the keepers of the light wrote down every sail they saw.\n\n");
        var n = 1;
        void Para(int count)
        {
            for (var i = 0; i < count; i++, n++) md.Append("A PARITY_P").Append(n).Append(" keeper wrote that the ships passed in the night, and that the lamp burned until the oil ran out at dawn.\n\n");
        }

        Para(4);
        md.Append("## PARITY_H2 The Reef\n\n");
        Para(2);
        md.Append("### PARITY_H3 Wrecks\n\n- PARITY_L1 the Gannet\n- PARITY_L2 the Tern\n\n1. PARITY_O1 first\n2. PARITY_O2 second\n\n#### PARITY_H4 Salvage\n\n");
        Para(2);
        md.Append("##### PARITY_H5 Rumours\n\n");
        md.Append("{{note\n##### PARITY_N0 A note\nPARITY_N1 The ledger has a page torn out, and the keeper will not say who took it.\n}}\n\n");
        Para(3);
        md.Append("{{descriptive\nPARITY_D1 The lamp room smells of oil and salt, and the glass is cracked in three places.\n}}\n\n");
        md.Append("##### PARITY_TC Ships lost\n| PARITY_TH Ship | Year |\n|:---|:---:|\n| PARITY_T1 Gannet | 1311 |\n| PARITY_T2 Tern | 1314 |\n| PARITY_T3 Skua | 1320 |\n\n");
        Para(3);
        md.Append("{{monster,frame\n## PARITY_M0 Reef Gull\n*Small beast, unaligned*\n___\n**Armor Class** PARITY_M1 12\n**Hit Points** PARITY_M2 4 (1d6)\n___\n");
        md.Append("|STR|DEX|CON|INT|WIS|CHA|\n|:---:|:---:|:---:|:---:|:---:|:---:|\n|6 (-2)|14 (+2)|10 (+0)|2 (-4)|12 (+1)|5 (-3)|\n___\n");
        md.Append("***Keen Sight.*** PARITY_M3 The gull has advantage on Wisdom checks that rely on sight.\n### PARITY_M4 Actions\n***Beak.*** PARITY_M5 Melee attack: +4 to hit.\n}}\n\n");
        md.Append("> PARITY_Q1 Every light on this coast was lit by a keeper who drowned.\n\n");
        Para(6);
        md.Append("\\column\n\nPARITY_C1 After the column break.\n\n");
        md.Append("{{quote\nPARITY_QQ1 The sea keeps what the lamp forgets, and gives it back at low tide.\n\n{{attribution PARITY_QA Keeper Holloway}}\n}}\n\n");
        md.Append("{{footnote PARITY_FN Part 1 | Lore}}\n\n{{wide\nPARITY_W1 A wide block runs across both columns of the page.\n}}\n\n");
        Para(30);
        return md.ToString();
    }

    private static Dictionary<string, (int Page, double X, double Y)> Markers(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        var found = new Dictionary<string, (int, double, double)>();
        foreach (var page in doc.GetPages())
        {
            foreach (var w in page.GetWords().Where(w => w.Text.Contains("PARITY_", StringComparison.Ordinal)))
            {
                var key = w.Text[w.Text.IndexOf("PARITY_", StringComparison.Ordinal)..];
                found.TryAdd(key, (page.Number, w.BoundingBox.Left, w.BoundingBox.Bottom));
            }
        }

        return found;
    }

    /// <summary>
    /// The point of the Homebrewery layer (docs/BOOK_EXPORT.md 41.12): a brew lays out under it, word for word, where it does under Homebrewery's
    /// own 5e PHB theme. The reference is that theme compiled whole (<c>Fixtures/homebrewery-5e-reference.css</c>, its look and all; its pictures
    /// load nowhere, and move nothing) pasted as the GM's stylesheet over no layer, as a GM would paste it, with the same faces.
    /// </summary>
    /// And so with Homebrewery's 5e DMG theme, which sits on the PHB one: its CSS (<c>Fixtures/homebrewery-5e-dmg.css</c>) pasted on the layer lays
    /// the brew out as the DMG theme does in Homebrewery.
    [ChromiumTheory]
    [InlineData("Letter", null)]
    [InlineData("A4", null)]
    [InlineData("Letter", "homebrewery-5e-dmg.css")]
    public async Task UnderTheHomebreweryLayer_ABrewLaysOutAsUnderHomebrewerysOwnTheme(string pageSize, string? onTop)
    {
        // Homebrewery loads its reset before any theme, so the reference has it too.
        var reference = BookDraftThemes.Reset + File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "tests", "Codex.Tests", "Fixtures", "homebrewery-5e-reference.css"));
        var extra = onTop == null ? string.Empty : "\n" + File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "tests", "Codex.Tests", "Fixtures", onTop));
        var faces = new StringBuilder();
        foreach (var face in BookDraftThemes.LayerFaces)
        {
            faces.Append("@font-face{font-family:'").Append(face.Family).Append("';font-weight:").Append(face.Weight).Append(";font-style:").Append(face.Style)
                .Append(";src:url(data:font/woff2;base64,").Append(Convert.ToBase64String(Font(face.File)!)).Append(") format('woff2')}\n");
        }

        var brew = ParityBrew();
        var theirs = Markers((await PrintAsync(brew, css: faces + reference + extra, theme: BookDraftThemes.HomebreweryLayout, pageSize: pageSize, homebrewery: false)).Pdf);
        var ours = Markers((await PrintAsync(brew, css: extra.Length == 0 ? null : extra, theme: BookDraftThemes.HomebreweryLayout, pageSize: pageSize)).Pdf);

        Assert.True(theirs.Count >= 60, $"{theirs.Count} markers found under Homebrewery's theme");
        Assert.Equal(theirs.Keys.Order(), ours.Keys.Order());
        var off = theirs.Where(t => t.Value.Page != ours[t.Key].Page || Math.Abs(t.Value.X - ours[t.Key].X) > 1 || Math.Abs(t.Value.Y - ours[t.Key].Y) > 1)
            .Select(t => $"{t.Key}: page {t.Value.Page} ({t.Value.X:0.0},{t.Value.Y:0.0}) there, page {ours[t.Key].Page} ({ours[t.Key].X:0.0},{ours[t.Key].Y:0.0}) here").ToList();
        Assert.True(off.Count == 0, $"{pageSize} {onTop}: {off.Count} of {theirs.Count} words moved:\n" + string.Join("\n", off.Take(20)));
    }

    /// <summary>Homebrewery's stains and picture masks (docs/BOOK_EXPORT.md 62) print as plain pictures with transparency: cut before printing, with no
    /// soft mask over the page (some viewers draw those wrong). A picture at a web address prints from the server's copy, in the size the brew gives.</summary>
    [ChromiumFact]
    public async Task StainsAndMaskedPictures_AreCutIntoPictures_AndAWebPicturePrintsItsCopy()
    {
        const string address = "https://pictures.example/icon.png";
        var icon = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "favicon.png")));
        const string brew = "BODYWORD\n\n{{watercolor3,top:100px,left:100px,width:200px,background-color:#ab9692}}\n\n"
            + "{{imageMaskEdge2,--offset:10%,--rotation:180\n![](" + address + "){position:absolute,bottom:0,left:0,width:100%,height:100%}\n}}\n\n"
            + "![](" + address + "){position:absolute,top:50px,left:60px,width:120px,height:90px}";
        var shapes = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "lib", "book", "shapes.json"));
        var shell = BookDraftHtml.Shell("T", "en", BookDraftThemes.HomebreweryLayout, "Letter", string.Empty, true, Font);
        var printer = Printer();
        using var slot = printer.TryReserve("masks")!;
        var printed = await printer.PrintAsync(slot, new BookPrintJob(shell.Html!)
        {
            Layout = new BookPrintLayout(Script, brew, new Dictionary<string, string> { [address] = icon }) { Shapes = shapes }
        }, CancellationToken.None);

        using var pdf = PdfDocument.Open(printed.Pdf);
        Assert.Equal(1, pdf.NumberOfPages);
        var boxes = pdf.GetPage(1).GetImages().Select(i => (W: Math.Round(i.Bounds.Width / .75), H: Math.Round(i.Bounds.Height / .75))).ToList();
        Assert.Equal(3, boxes.Count);
        Assert.Contains((120, 90), boxes);
        Assert.Contains((816, 1056), boxes);
        Assert.DoesNotContain("/Luminosity", Encoding.Latin1.GetString(printed.Pdf), StringComparison.Ordinal);
    }

    /// <summary>A stylesheet that imports a theme from the web, as Tasha's Style and Google Fonts are imported (docs/BOOK_EXPORT.md 41.14),
    /// prints with that theme's face and pictures once the server has copies: the imported sheet's own addresses are relative to it. Without the
    /// copies it prints as it always did, in the book's own faces and with no picture.</summary>
    [ChromiumFact]
    public async Task AnImportedThemesFaceAndPictures_Print_FromTheServersCopies()
    {
        const string css = "@import url('https://themes.example/tasha-like/style.css');";
        var web = new BookCssWeb([
            new BookCssWebFile("https://themes.example/tasha-like/style.css", BookCssWebKind.Sheet, "text/css", Encoding.UTF8.GetBytes(
                "@import 'fonts.css';\n.page{background-image:url(img/tex.png);background-repeat:no-repeat;background-size:100% 100%}")),
            new BookCssWebFile("https://themes.example/tasha-like/fonts.css", BookCssWebKind.Sheet, "text/css", Encoding.UTF8.GetBytes(
                "@font-face{font-family:'Web Face';src:url('face.woff2') format('woff2')}\n.page h1{font-family:'Web Face'}")),
            new BookCssWebFile("https://themes.example/tasha-like/face.woff2", BookCssWebKind.Font, "font/woff2", Font("pirata-one/pirata-one-latin-400-normal.woff2")!),
            new BookCssWebFile("https://themes.example/tasha-like/img/tex.png", BookCssWebKind.Picture, "image/png",
                File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "wwwroot", "favicon.png")))
        ]);
        const string brew = "# WEBFACE Heading\n\nBody text.";
        var theme = BookDraftThemes.Find("homebrewery")!;

        var with = (await PrintAsync(brew, css: css, theme: theme, web: web)).Pdf;
        var without = (await PrintAsync(brew, css: css, theme: theme, web: new BookCssWeb())).Pdf;

        // The face, as the GM could have written it into the sheet by hand.
        var byHand = (await PrintAsync(brew, theme: theme, css: "@font-face{font-family:'Web Face';src:url(data:font/woff2;base64,"
            + Convert.ToBase64String(Font("pirata-one/pirata-one-latin-400-normal.woff2")!) + ")}\n.page h1{font-family:'Web Face'}")).Pdf;

        // Chrome writes these faces as Type3, so a face is told by the width it sets the word at.
        static (double Width, int Pictures) Read(byte[] pdf)
        {
            using var doc = PdfDocument.Open(pdf);
            var page = doc.GetPage(1);
            return (page.GetWords().First(w => w.Text == "WEBFACE").BoundingBox.Width, page.GetImages().Count());
        }

        var (width, pictures) = Read(with);
        var (plainWidth, noPictures) = Read(without);
        Assert.Equal(Read(byHand).Width, width, 0.5);
        Assert.True(Math.Abs(width - plainWidth) > 5, $"{width:0.0} with the copies, {plainWidth:0.0} without");
        Assert.Equal((1, 0), (pictures, noPictures));
    }

    private static string Hex(UglyToad.PdfPig.Graphics.Colors.IColor? color)
    {
        if (color == null) return "";
        var (r, g, b) = color.ToRGBValues();
        return $"#{(int)Math.Round(r * 255):X2}{(int)Math.Round(g * 255):X2}{(int)Math.Round(b * 255):X2}";
    }

    private static (HashSet<string> Headings, HashSet<string> Fills) Colours(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        var pages = doc.GetPages().ToList();
        // Above the page's foot: the running footer repeats the chapter's title there, in the footnote's colour (41.24).
        var headings = pages.SelectMany(p => p.GetWords().Where(w => w.BoundingBox.Bottom > p.Height * 0.08)).Where(w => w.Text is "PARITY_H1" or "PARITY_H2" or "PARITY_H3" or "PARITY_M0")
            .Select(w => Hex(w.Letters[0].Color)).ToHashSet();
        var fills = pages.SelectMany(p => p.Paths).Where(p => p.IsFilled).Select(p => Hex(p.FillColor)).ToHashSet();
        return (headings, fills);
    }

    /// <summary>Homebrewery's colour variables (<c>--HB_Color_*</c>), set in a brew's CSS as Homebrewery's users set them, colour the book as they
    /// colour Homebrewery's: under the layout-only theme and under Plain, on the layer or off it. (Ashen Vellum keeps its own palette.) And Plain,
    /// set nothing, keeps its own colours on the layer, not the layer's greys.</summary>
    [ChromiumTheory]
    [InlineData("homebrewery", true)]
    [InlineData("plain", true)]
    [InlineData("plain", false)]
    public async Task HomebrewerysColourVariables_SetInABrewsCss_ColourTheBook(string themeId, bool homebrewery)
    {
        const string css = ":root{--HB_Color_HeaderText:#C00000;--HB_Color_Accent:#00C000;--HB_Color_MonsterStatBackground:#0000C0;--HB_Color_Background:#FFF0C0}";
        var theme = BookDraftThemes.Find(themeId)!;

        var set = Colours((await PrintAsync(ParityBrew(), css: css, theme: theme, homebrewery: homebrewery)).Pdf);

        Assert.Equal(["#C00000"], set.Headings);
        Assert.Contains("#00C000", set.Fills);
        Assert.Contains("#0000C0", set.Fills);
        Assert.Contains("#FFF0C0", set.Fills);

        if (themeId != "plain") return;
        var plain = Colours((await PrintAsync(ParityBrew(), theme: theme, homebrewery: homebrewery)).Pdf);
        Assert.Equal(["#5A1414"], plain.Headings);
        Assert.Contains("#F3EEE4", plain.Fills);
        Assert.Contains("#FBF6EC", plain.Fills);
        Assert.DoesNotContain(plain.Fills, f => f.Length == 7 && f[1..3] == f[3..5] && f[3..5] == f[5..7] && f is not "#FFFFFF" and not "#000000" and not "#1F1F1F");
    }

    /// <summary>The Folio theme (63): a chapter's initial is a picture and still a letter, chapters change the border and a page can name its own,
    /// all four corners stand only where a chapter opens, and a handwritten note tilts by itself unless a rotate is written on it.</summary>
    [ChromiumFact]
    public async Task Folio_KeepsTheInitialAsText_ChangesTheBorder_AndTiltsItsNotes()
    {
        const string md = "{{chapter,#ch-one\n# One\n}}\n\nNavigation is hard, and the harbour at night is harder still for those who row it.\n\n"
            + "{{note,scrap\nThree rings.\n}}\n\n{{note,scrap,rotate:9deg\nFour rings.\n}}\n\n\\page\n\nMore of one.\n\n"
            + "\\page\n\n{{chapter,#ch-two\n# Two\n}}\n\n{{page-border,dungeon}}\n\nStones.\n\n\\page\n\nMore of two.\n\n\\page\n\n{{page-border,dungeon}}\n\n{{chapter,#ch-three\n# Three\n}}\n\nFerns.\n";
        using (var doc = PdfDocument.Open((await PrintAsync(md, theme: BookDraftThemes.Folio, css: ".page { --book-flow: pages; }")).Pdf))
        {
            // The letter itself is in the file though what is seen is a picture (Chrome writes such a font as Type 3): four ems tall, for Chrome keeps
            // 64 pixels of an em and a larger font size would print them blurred.
            Assert.Contains(doc.GetPage(1).Letters, l => l.Value == "N" && l.PointSize is > 10 and < 20 && l.Width > 25 && l.FontName == "Type3");
            // The title is in its own face, and its gold edge adds no second copy of the words.
            var title = doc.GetPage(1).Letters.Where(l => l.FontName == "Type3" && l.PointSize is > 30 and < 40).Select(l => l.Value);
            Assert.Equal("One", string.Concat(title));
        }

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.SetContentAsync(BookDraftHtml.Shell("Saltmere", "en", BookDraftThemes.Folio, "Letter", ".page { --book-flow: pages; }", true, Font).Html!);
        await page.EvaluateAsync(Script);
        var seen = await page.EvaluateAsync<string[]>(@"async md => {
            await CodexBook.layout(document, document.getElementById('brew'), md, {});
            const pages = [...document.querySelectorAll('.page')].map(p => [p.dataset.chapter, p.dataset.border, p.dataset.opens].map(x => x ?? '-').join(' '));
            const notes = [...document.querySelectorAll('.note.scrap')].map(n => getComputedStyle(n).rotate);
            return [...pages, ...notes];
        }", md);
        Assert.Equal(["1 - 1", "1 - -", "2 dungeon 1", "2 dungeon -", "3 dungeon 1"], seen[..5]);
        Assert.Matches(@"^-?[1-3]\.\d+deg$", seen[5]);
        Assert.Equal("9deg", seen[6]);
    }

    /// <summary>A Hebrew table's cells stand under their headings, whichever side the alignment row names, and in every theme.</summary>
    [ChromiumTheory]
    [InlineData("plain")]
    [InlineData("folio")]
    [InlineData("ashen-vellum")]
    public async Task AHebrewTablesCells_StandUnderTheirHeadings(string themeId)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.SetContentAsync(BookDraftHtml.Shell("Saltmere", "he", BookDraftThemes.Find(themeId), "Letter", null, true, Font).Html!);
        await page.EvaluateAsync(Script);
        var off = await page.EvaluateAsync<double[]>(@"async md => {
            await CodexBook.layout(document, document.getElementById('brew'), md, {});
            const box = e => { const r = document.createRange(); r.selectNodeContents(e); return r.getBoundingClientRect(); };
            const [head, cells] = ['th', 'td'].map(t => [...document.querySelectorAll(t)].map(box));
            const middle = b => (b.left + b.right) / 2;
            return [head[0].right - cells[0].right, middle(head[1]) - middle(cells[1]), head[2].left - cells[2].left].map(Math.abs);
        }", "| מה השאירה הגאות | כוח | זרז |\n|:---|:---:|---:|\n| תיבה | 10 (+0) | 16 (+3) |\n");
        Assert.All(off, x => Assert.InRange(x, 0, 2));
    }

    /// <summary>The cheat sheet at the head of a Folio book names every border the theme has, and prints nothing: the cover is still a cover.</summary>
    [ChromiumTheory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("he")]
    public async Task TheCheatSheet_NamesEveryBorder_AndPrintsNothing(string language)
    {
        const string cover = "{{frontCover}}\n\n# X\n\n\\page\n\nY\n";
        var sheet = BookCheatSheet.For("folio", language, true);
        var borders = System.Text.RegularExpressions.Regex.Matches(BookDraftThemes.Folio.Css(BookLayout.For(language, "Letter")), @"data-border=.?(\w+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(5, borders.Count);
        Assert.All(borders, b => Assert.Contains(b, sheet));

        using var with = PdfDocument.Open((await PrintAsync(sheet + cover, theme: BookDraftThemes.Folio, language: language)).Pdf);
        using var without = PdfDocument.Open((await PrintAsync(cover, theme: BookDraftThemes.Folio, language: language)).Pdf);
        Assert.Equal(without.GetPages().Select(p => p.Text), with.GetPages().Select(p => p.Text));
        Assert.Equal(without.GetPage(1).Letters.Select(l => l.Location), with.GetPage(1).Letters.Select(l => l.Location));
    }

    /// <summary>Russian and Hebrew chapters open with their own painted letters, which are also text.</summary>
    [ChromiumTheory]
    [InlineData("ru", "Паром", "Вера", "В")]
    [InlineData("he", "המעבורת", "שלוש", "ש")]
    public async Task Folio_HasInitialsForEveryLanguage(string language, string title, string opening, string initial)
    {
        var md = $"{{{{chapter,#ch-one\n# {title}\n}}}}\n\n{opening} {string.Join(' ', Enumerable.Repeat(opening, 40))}\n";
        using var doc = PdfDocument.Open((await PrintAsync(md, theme: BookDraftThemes.Folio, language: language)).Pdf);
        // As in English, four ems tall at a small font size.
        Assert.Contains(doc.GetPage(1).Letters, l => l.Value == initial && l.PointSize is > 10 and < 20 && l.Width > 25 && l.FontName == "Type3");
    }

    /// <summary>The Homebrewery layer writes a cover's words in white, for its picture; a theme with a white cover has to set its own colour, or the
    /// book's title is not there to read. Ashen Vellum's cover is dark, with art or without, and its words are bone.</summary>
    [ChromiumTheory]
    [InlineData("plain", true, false)]
    [InlineData("plain", false, false)]
    [InlineData("homebrewery", true, false)]
    [InlineData("ashen-vellum", true, true)]
    [InlineData("folio", true, false)]
    public async Task ACoversWords_CanBeReadOnItsPaper(string themeId, bool homebrewery, bool lightOnDark)
    {
        const string brew = "{{frontCover}}\n\n# COVERTITLE\n\n## COVERSUB\n\n{{footnote COVERFOOT}}";
        using var doc = PdfDocument.Open((await PrintAsync(brew, theme: BookDraftThemes.Find(themeId), homebrewery: homebrewery)).Pdf);

        foreach (var word in new[] { "COVERTITLE", "COVERSUB", "COVERFOOT" })
        {
            // By letter: the covers' wide letter spacing makes a word of each one.
            var letters = doc.GetPage(1).Letters;
            var at = string.Concat(letters.Select(l => l.Value)).IndexOf(word, StringComparison.OrdinalIgnoreCase);
            Assert.True(at >= 0, $"{themeId}: {word} is not on the first page: {string.Concat(letters.Select(l => l.Value))}");
            var (r, g, b) = letters[at].Color!.ToRGBValues();
            var light = 0.2126 * (double)r + 0.7152 * (double)g + 0.0722 * (double)b;
            Assert.True(lightOnDark ? light > 0.6 : light < 0.5, $"{themeId}: {word} is printed at lightness {light:0.00}");
        }
    }

    /// <summary>A theme with faces of its own prints in them alone: the layer's faces are for a brew's CSS and the layout-only theme, and an
    /// element the theme forgot would otherwise come out in Homebrewery's.</summary>
    private static void OwnFacesOnly(PdfDocument doc, string themeId, string what)
    {
        if (BookDraftThemes.Find(themeId)!.Fonts.Count == 0) return;
        var layerFaces = new[] { "Bookinsanity", "Scaly", "MrEaves", "Nodesto", "Solbera", "Overpass", "Walter" };
        var stray = doc.GetPages().SelectMany(p => p.Letters).Where(l => l.Value.Trim().Length > 0)
            .Select(l => l.FontName ?? string.Empty).Distinct().Where(f => layerFaces.Any(x => f.Contains(x, StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.True(stray.Count == 0, $"{themeId} {what}: printed in the layer's faces: {string.Join(", ", stray)}");
    }

    /// <summary>Every theme at both paper sizes on the Homebrewery layer (the default), and at Letter without it.</summary>
    public static TheoryData<string, string, bool> Themes()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var theme in BookDraftThemes.All)
        {
            data.Add(theme.Id, "Letter", true);
            data.Add(theme.Id, "A4", true);
            data.Add(theme.Id, "Letter", false);
        }

        return data;
    }

    /// <summary>A PNG of the given size, one flat colour.</summary>
    private static string Png(int width, int height, byte shade)
    {
        var raw = new byte[height * (1 + width * 3)];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width * 3; x++) raw[y * (1 + width * 3) + 1 + x] = shade;
        }

        using var zipped = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(zipped, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw);
        var o = new MemoryStream();
        o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var t = Encoding.ASCII.GetBytes(type);
            o.Write([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
            o.Write(t);
            o.Write(data);
            var crc = BookArtTests.Crc(t.Concat(data).ToArray());
            o.Write([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
        }

        Chunk("IHDR", [(byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0]);
        Chunk("IDAT", zipped.ToArray());
        Chunk("IEND", []);
        return "data:image/png;base64," + Convert.ToBase64String(o.ToArray());
    }

    /// <summary>Frames and torn edges (46): a torn, an oval and a round picture print with nothing fetched, the torn edge prints as vector at a
    /// few kilobytes a page (a dash pattern cost tens), and the running footer is still on every page.</summary>
    [ChromiumFact]
    public async Task FramesAndTornEdges_Print_AsVector_AtAFewKilobytesAPage()
    {
        const string face = "s000000000000000000000002", spot = "s000000000000000000000004", face2 = "s000000000000000000000007";
        var md = new StringBuilder("{{chapter,#ch-cast\n# Cast\n}}\n\n");
        md.Append($"## Vera\n\n{{{{portrait,torn\n![Vera](art:{face})\n}}}}\n\nVera keeps the Greywater lamp.\n\n{{{{spot,round\n![Ledger](art:{spot})\n}}}}\n\n");
        md.Append($"## Oren\n\n{{{{portrait,oval\n![Oren](art:{face2})\n}}}}\n\n");
        for (var i = 0; i < 160; i++) md.Append("PUBLIC_EDGE_").Append(i).Append(" A long chronicle runs on, page after page, to see what the edge costs a book.\n\n");
        var art = new Dictionary<string, string> { [face] = Png(30, 40, 140), [spot] = Png(40, 40, 60), [face2] = Png(30, 40, 30) };

        var plain = await PrintAsync(md.ToString(), art);
        var torn = await PrintAsync(md.ToString(), art, edge: true);
        Assert.Equal(0, torn.BlockedRequests);
        Assert.Empty(torn.Overflow);
        using var doc = PdfDocument.Open(torn.Pdf);
        Assert.True(doc.NumberOfPages >= 4, doc.NumberOfPages.ToString());
        var perPage = (torn.Pdf.Length - plain.Pdf.Length) / (double)doc.NumberOfPages;
        Assert.True(perPage < 6_000, $"the torn edge costs {perPage:0} bytes a page");
        foreach (var page in doc.GetPages())
        {
            // The edge is drawn, not pictured; and the footer is still there.
            Assert.DoesNotContain(page.GetImages(), i => i.Bounds.Width > page.Width * 0.9);
            Assert.Contains(page.GetWords(), w => string.Equals(w.Text, "Cast", StringComparison.OrdinalIgnoreCase) && w.BoundingBox.Top < page.Height * 0.08);
        }

        Assert.Contains("PUBLIC_EDGE_159", Text(torn.Pdf));
    }

    /// <summary>
    /// The block contract under every theme (section 40, finding 1): a chapter with its art, a portrait on the chapter page, text running onto
    /// the next page, a place picture there, and the boxed blocks. No printed word may sit on a portrait or a place picture. (The chapter art
    /// is a banner the title is printed over on purpose, so it is left out: it is the one picture as wide as the page's text.)
    /// </summary>
    [ChromiumTheory]
    [MemberData(nameof(Themes))]
    public async Task EveryBlock_UnderEveryTheme_KeepsPicturesOffTheText(string themeId, string pageSize, bool homebrewery)
    {
        const string banner = "s000000000000000000000001", face = "s000000000000000000000002", place = "s000000000000000000000003", spot = "s000000000000000000000004";
        var md = new StringBuilder($"{{{{chapter,#ch-cast\n# Cast\n}}}}\n\n{{{{chapter-art\n![The cast](art:{banner})\n}}}}\n\n");
        md.Append($"{{{{entry,#e-{face}}}}}\n## Vera Holloway\n\n{{{{portrait\n![Vera](art:{face})\n}}}}\n\n");
        for (var i = 0; i < 30; i++) md.Append("PUBLIC_VERA_").Append(i).Append(" keeps the Greywater lamp and a ledger of every ship that passes the reef at night.\n\n");
        // An entry's spot closes it (28.3, step 7): a small square after its text, before the next block.
        md.Append($"{{{{spot\n![The ledger](art:{spot})\n}}}}\n\n");
        md.Append("{{note\n##### A note\nThe keeper knows more than she says.\n}}\n\n{{descriptive\nThe lamp room smells of oil and salt.\n}}\n\n");
        md.Append("{{secret\nShe hid the torn page in the lamp room.\n}}\n\n| Ship | Lost |\n|---|---|\n| Gannet | 1311 |\n| Tern | 1314 |\n\n");
        // A homebrew entry's table of numbers, as the generator writes it (46).
        md.Append("{{properties,#pt-s000000000000000000000005\n| Lamp | |\n|:---|:---|\n| Weight | PUBLIC_PROP_WEIGHT 3 lb |\n\n##### Uses\n***Signal.*** Seen from the reef.\n}}\n\n");
        // And a creature's stat block, as the generator writes it from the system's fields (46).
        var gull = new Codex.Persistence.HomebrewEntryDocument
        {
            Id = "h-gull", Type = "monster", Name = "Reef Gull", Properties = { ["size"] = "Small", ["creatureType"] = "beast", ["armorClass"] = 12, ["hitPoints"] = 4,
                ["strength"] = 6, ["dexterity"] = 14, ["constitution"] = 10, ["intelligence"] = 2, ["wisdom"] = 12, ["charisma"] = 5,
                ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Beak", ["description"] = "PUBLIC_STAT_BEAK Melee attack: +4 to hit." } } }
        };
        md.Append(BookStatBlocks.For(gull, new BookTestCatalog().GetDefinition("srd5e"), "en", "s000000000000000000000006", (_, _) => null, dm: false)).Append("\n\n");
        md.Append($"{{{{entry,#e-{place}}}}}\n## The Greywater light\n\n{{{{place\n![The light](art:{place})\n}}}}\n\n");
        for (var i = 0; i < 30; i++) md.Append("PUBLIC_LIGHT_").Append(i).Append(" stands on the last rock of the reef, white by day and burning all night.\n\n");
        var art = new Dictionary<string, string> { [banner] = Png(80, 30, 90), [face] = Png(30, 40, 140), [place] = Png(80, 40, 190), [spot] = Png(40, 40, 60) };
        var printed = await PrintAsync(md.ToString(), art, theme: BookDraftThemes.Find(themeId), pageSize: pageSize, homebrewery: homebrewery);
        Assert.Empty(printed.Overflow);
        Assert.Equal(0, printed.BlockedRequests);

        using var doc = PdfDocument.Open(printed.Pdf);
        int portraits = 0, places = 0, spots = 0;
        foreach (var page in doc.GetPages())
        {
            // The chapter's title is printed over its banner and ribbon on purpose; every other word must keep off every picture.
            var words = page.GetWords().Where(w => w.Text.Trim().Length > 0 && w.Text != "Cast").ToList();
            foreach (var image in page.GetImages())
            {
                var box = image.Bounds;
                // The chapter's banner is as wide as the text or wider; the paper's textures are the page or a tile of it.
                if (box.Width > page.Width * 0.8 || box.Width < 20) continue;
                // A frame's or the paper's texture (Ashen Vellum's stat block frame is one) runs off the page; a picture never does.
                if (box.Bottom < 0 || box.Left < 0 || box.Top > page.Height || box.Right > page.Width) continue;
                // Its boxes' grain is a tile of 420 px (315 pt) behind the words, which can also lie whole inside the page.
                if (Math.Abs(box.Width - 315) < 1 && Math.Abs(box.Height - 315) < 1) continue;
                // Folio's corner ornaments: an angle along the two margins, whose empty inside lies under the words.
                if (themeId == "folio" && Math.Min(box.Left, page.Width - box.Right) < 9 && Math.Min(box.Bottom, page.Height - box.Top) < 9) continue;
                if (box.Height / box.Width is > 1.2 and < 1.45) portraits++;
                if (box.Width / box.Height is > 1.7 and < 2.3) places++;
                if (box.Width / box.Height is > 0.9 and < 1.1 && box.Width < page.Width * 0.3) spots++;
                var on = words.Where(w => w.BoundingBox.Left < box.Right - 1 && w.BoundingBox.Right > box.Left + 1
                    && w.BoundingBox.Bottom < box.Top - 1 && w.BoundingBox.Top > box.Bottom + 1).Select(w => w.Text).ToList();
                Assert.True(on.Count == 0,
                    $"{themeId} {pageSize} {(homebrewery ? "layer" : "no layer")}, page {page.Number}: words on a picture ({box.Left:0},{box.Bottom:0} {box.Width:0}x{box.Height:0} of a {page.Width:0} page): {string.Join(" ", on.Take(12))}");
            }
        }

        // The running footer: every page names its chapter at its foot, below the text, and no word of the text runs into it.
        foreach (var page in doc.GetPages())
        {
            var words = page.GetWords().Where(w => w.Text.Trim().Length > 0).ToList();
            var foot = words.Where(w => string.Equals(w.Text, "Cast", StringComparison.OrdinalIgnoreCase) && w.BoundingBox.Top < page.Height * 0.08).ToList();
            var where = $"{themeId} {pageSize} {(homebrewery ? "layer" : "no layer")}, page {page.Number}";
            var shown = string.Join(" ", words.Where(w => w.BoundingBox.Top < page.Height * 0.08).Select(w => w.Text));
            Assert.True(foot.Count == 1, $"{where}: the foot of the page reads \"{shown}\"");
            var box = foot[0].BoundingBox;
            var lowest = words.Where(w => w != foot[0] && !w.Text.All(c => char.IsDigit(c) || c == '†')).Min(w => w.BoundingBox.Bottom);
            Assert.True(lowest > box.Top, $"{where}: the text comes down to {lowest:0}, onto the footer at {box.Bottom:0}-{box.Top:0} (\"{shown}\")");
        }

        OwnFacesOnly(doc, themeId, $"{pageSize} {(homebrewery ? "layer" : "no layer")}");
        Assert.True(portraits >= 1 && places >= 1 && spots >= 1, $"{themeId} {pageSize} {(homebrewery ? "layer" : "no layer")}: the portrait ({portraits}), the place picture ({places}) and the spot ({spots}) were printed");
        var text = Text(printed.Pdf);
        Assert.Contains("PUBLIC_VERA_29", text);
        Assert.Contains("PUBLIC_LIGHT_29", text);
        Assert.Contains("Greywater", text);
        Assert.Contains("PUBLIC_PROP_WEIGHT", text);
        Assert.Contains("PUBLIC_STAT_BEAK", text);
    }

    /// <summary>
    /// A long book under every theme (section 13): the paper's textures are stored once, not once a page, and the text stays text (filters and
    /// blend modes near text can turn it into a picture, section 14). Prints the size, so a theme that grows it can be seen.
    /// </summary>
    [ChromiumTheory]
    [MemberData(nameof(Themes))]
    public async Task ALongBook_UnderEveryTheme_StaysSmall_AndItsTextStaysText(string themeId, string pageSize, bool homebrewery)
    {
        var md = new StringBuilder("{{frontCover}}\n\n# Saltmere\n\n*A coast of wrecks*\n\n\\page\n\n{{toc,wide\n# Contents\n\n- [Lore](#ch-lore)\n}}\n\n\\page\n\n{{chapter,#ch-lore\n# Lore\n}}\n\n");
        for (var i = 0; i < 1400; i++)
        {
            md.Append("PUBLIC_P").Append(i).Append(" The tide came in grey over the reef, and the keepers of the light wrote down every sail they saw.\n\n");
            if (i % 60 == 59) md.Append("{{note\n##### A note\nThe ledger has a page torn out.\n}}\n\n");
        }

        var printed = await PrintAsync(md.ToString(), theme: BookDraftThemes.Find(themeId), pageSize: pageSize, homebrewery: homebrewery);
        Assert.True(printed.Pages >= 30, $"{printed.Pages} pages");
        var perPage = printed.Pdf.Length / printed.Pages;
        if (Environment.GetEnvironmentVariable("CODEX_BOOK_DUMP") is { } dump) File.WriteAllBytes(Path.Combine(dump, $"{themeId}-{pageSize}-{homebrewery}.pdf"), printed.Pdf);
        Console.WriteLine($"{themeId} {pageSize} {(homebrewery ? "layer" : "no layer")}: {printed.Pages} pages, {printed.Pdf.Length / 1024} KB, {perPage / 1024} KB a page, {printed.Elapsed.TotalSeconds:0.0} s");
        Assert.True(perPage < 60 * 1024, $"{themeId} {pageSize} {(homebrewery ? "layer" : "no layer")}: {perPage / 1024} KB a page over {printed.Pages} pages");
        using (var printedDoc = PdfDocument.Open(printed.Pdf)) OwnFacesOnly(printedDoc, themeId, $"{pageSize} {(homebrewery ? "layer" : "no layer")}");
        var text = Text(printed.Pdf);
        // Each word once: a shadow or an under-stroke is another copy of the text in the PDF ("SSSaaalll..." when searched or read aloud).
        // (Spaces aside: a letter-spaced line is read back as letters with gaps between them, which is the reader's guess, not a copy.)
        // (Case aside too: Homebrewery's layout sets a cover's title in capitals, and a theme may.)
        Assert.StartsWith("SaltmereAcoastofwrecks", text.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\nLore ", text);
        // From the second paragraph: the first one's initial is a drop cap, set apart from its word.
        for (var i = 1; i < 1400; i += 37) Assert.Contains("PUBLIC_P" + i + " ", text);
        Assert.Contains("PUBLIC_P1399", text);
    }

    /// <summary>
    /// Short chapters share a page and level their columns (56), under every theme; one with a picture across its top starts a page; the GM's
    /// stylesheet turns it off; and a brew with no chapter blocks keeps the pages it was written with.
    /// </summary>
    [ChromiumTheory]
    [InlineData("plain")]
    [InlineData("ashen-vellum")]
    [InlineData("folio")]
    [InlineData("homebrewery")]
    public async Task ShortChapters_ShareAPage_UnlessTheyHaveAPictureOrTheGmSaysNo(string themeId)
    {
        const string banner = "s000000000000000000000001";
        static string Chapter(string id, string art = "") => $"{{{{chapter,#ch-{id}\n# {id}\n}}}}\n\n{art}{{{{entry,#e-{id}}}}}\n## PUBLIC_HEAD_{id}\n\n"
            + string.Concat(Enumerable.Range(0, 3).Select(i => $"PUBLIC_{id}_{i} keeps the Greywater lamp and a ledger of every ship that passes the reef at night, white by day.\n\n"));
        var theme = BookDraftThemes.Find(themeId);
        var art = new Dictionary<string, string> { [banner] = Png(80, 30, 90) };
        var book = string.Join("\\page\n\n", Chapter("lore"), Chapter("coast"), Chapter("cast", $"{{{{chapter-art\n![The cast](art:{banner})\n}}}}\n\n"));

        var packed = await PrintAsync(book, art, theme: theme, homebrewery: false);
        Assert.Empty(packed.Overflow);
        using (var doc = PdfDocument.Open(packed.Pdf))
        {
            Assert.Equal(2, doc.NumberOfPages);
            var page = doc.GetPage(1);
            var lore = page.GetWords().Where(w => w.Text.StartsWith("PUBLIC_lore_", StringComparison.Ordinal)).ToList();
            Assert.Equal(3, lore.Count);
            Assert.Contains(lore, w => w.BoundingBox.Left > page.Width / 2);
            Assert.Contains("PUBLIC_coast_2", string.Join(' ', page.GetWords().Select(w => w.Text)));
            Assert.Contains("PUBLIC_cast_2", string.Join(' ', doc.GetPage(2).GetWords().Select(w => w.Text)));
        }

        var off = await PrintAsync(book, art, css: ".page { --book-flow: pages; }", theme: theme, homebrewery: false);
        using (var doc = PdfDocument.Open(off.Pdf)) Assert.Equal(3, doc.NumberOfPages);

        var brew = await PrintAsync("# One\n\nPUBLIC_ONE\n\n\\page\n\n# Two\n\nPUBLIC_TWO\n", theme: theme);
        using (var doc = PdfDocument.Open(brew.Pdf)) Assert.Equal(2, doc.NumberOfPages);
    }

    // An entry with a portrait is held together on a levelled page (56), which moves lines: on a page with nothing to spare they went over its edge.
    [Fact]
    public async Task APortraitOnAFullPage_CutsNothingOff()
    {
        const string face = "s000000000000000000000002";
        var art = new Dictionary<string, string> { [face] = Png(60, 80, 90) };
        // A short chapter with a portrait, then one that grows until it no longer fits under it. The middle of the first falls on the
        // portrait, so held together it takes more room, which the last chapters that fit do not leave.
        static string Lines(string id, int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"PUBLIC_{id}_{i} by day.\n\n"));
        static string Entry(string id) => $"{{{{entry,#e-{id}}}}}\n### PUBLIC_{id}\n\n";
        var chapters = Enumerable.Range(0, 40).SelectMany(n => new[]
        {
            $"{{{{chapter,#ch-a{n}\n# A{n}\n}}}}\n\n" + Entry("p" + n) + Lines("p" + n, 4 + n % 5) + Entry("q" + n) + $"{{{{portrait\n![Face](art:{face})\n}}}}\n\nShort.\n\n" + Lines("q" + n, n % 12) + Entry("r" + n) + Lines("r" + n, n % 7),
            $"{{{{chapter,#ch-b{n}\n# B{n}\n}}}}\n\n" + Lines("b" + n, 8 + n % 30)
        });

        var printed = await PrintAsync(string.Join("\\page\n\n", chapters), art, theme: BookDraftThemes.Find("ashen-vellum"), homebrewery: false);

        Assert.True(printed.Overflow.Count == 0, string.Join(" ", printed.Overflow));
    }
}
