using System.Text.RegularExpressions;

namespace Codex.ContentImport.Pdf;

/// <summary>Where one line of a block sits, and the bold run it starts with (a field label such as a degree name), or empty.</summary>
/// <param name="Bold">The bold runs of the line after its leading label, in order (a field label in the middle of a line, such as the second label of a line of the shape "Label value; Label value"). Null when there are none.</param>
/// <param name="Words">The words of a line that has more than one cell, or of any line in the body font, each with where it starts and ends (the header of a table that the gap rule cuts too coarsely is fitted to its columns by them). Null for any other line.</param>
/// <param name="AllBold">The whole line is set in the bold face of the text (a term of several names that fills its line, which <see cref="Label"/> leaves out when it is long).</param>
public sealed record LineInfo(double Left, double Right, string Label, List<LineCell>? Cells = null, List<string>? Bold = null, List<LineCell>? Words = null, bool AllBold = false);

/// <summary>One cell of a line that has more than one (the words between two gaps wider than a word space, and where the cell starts and ends), or one word of such a line.</summary>
public sealed record LineCell(double Left, string Text, double Right = 0);

/// <summary>
/// A run of lines of one role inside one column of one page. A <c>table</c> block has <see cref="Rows"/> (the first row is the header) and its
/// <see cref="Lines"/> are the rows joined with " | ".
/// </summary>
public sealed record Block(int Page, int Column, string Role, double Left, double Bottom, double Right, double Top, List<string> Lines, List<LineInfo>? Info = null, List<List<string>>? Rows = null);

/// <summary>
/// Turns the words of a page into blocks by where they sit: finds the gutters, puts each word in a column, cuts a column into lines by baseline and into blocks by role, and rebuilds
/// tables from word boxes. It knows the roles by name (<c>section</c>, <c>display</c>, <c>block-header</c>, <c>rules</c>, <c>body</c>, <c>tag</c>, <c>icon</c>), so a book's font rules give those names to
/// its fonts; which pages to read, and what a sidebar is, are the importer's own business.
/// </summary>
public static class BlockReader
{
    private const double GutterMin = 8;
    private const double LineTolerance = 2.5;
    private const double BlockGap = 6;
    private const int SubGutterWords = 40;

    /// <summary>Two words on one line further apart than this belong to different table cells; the word gap inside a cell is a space.</summary>
    private const double CellGap = 10;

    /// <summary>Two heading words across a gutter are one heading when no more than a word space apart.</summary>
    private const double SpanGap = 7;

    /// <summary>A table row line may sit at most this far (in points) below the line above it.</summary>
    private const double TableRowGap = 14;

    /// <summary>A word belongs to the last column whose header starts at or before the word's left edge, give or take this much.</summary>
    private const double CellSlack = 4;

    private static readonly HashSet<string> TableRoles = new(StringComparer.Ordinal) { "body", "rules", "tag", "icon", "block-header" };

    /// <summary>
    /// The blocks of a page that is one column with strips of two (each given as its top, bottom and gutter x): the words are cut by the height of their middle into the strips and the stretches between them, and each
    /// part gives its own blocks, from the top of the page down. A stretch between strips is one column; a strip is two, cut at the strip's gutter.
    /// </summary>
    public static List<Block> BandBlocks(int page, List<LayoutWord> words, IReadOnlyList<IReadOnlyList<double>> bands, int[] rejected, Regex? entryHeaderCell = null)
    {
        var strips = bands.OrderByDescending(b => b[0]).ToList();
        var parts = new List<(List<LayoutWord> Words, double? Gutter)>();
        var rest = words.ToList();
        foreach (var strip in strips)
        {
            var inside = rest.Where(w => Middle(w) <= strip[0] && Middle(w) >= strip[1]).ToList();
            var above = rest.Where(w => Middle(w) > strip[0]).ToList();
            parts.Add((above, null));
            parts.Add((inside, strip[2]));
            rest = rest.Where(w => Middle(w) < strip[1]).ToList();
        }

        parts.Add((rest, null));
        var result = new List<Block>();
        foreach (var (part, gutter) in parts.Where(p => p.Words.Count > 0))
        {
            if (gutter is not { } x)
            {
                result.AddRange(ColumnBlocks(page, 0, part, rejected, entryHeaderCell));
                continue;
            }

            var which = AssignColumns(part, new List<double> { x });
            for (var c = 0; c < 2; c++)
            {
                result.AddRange(ColumnBlocks(page, c, part.Where((_, i) => which[i] == c).ToList(), rejected, entryHeaderCell));
            }
        }

        return result;
    }

    private static double Middle(LayoutWord w) => (w.Top + w.Bottom) / 2;

    /// <summary>
    /// The column of each word: how many gutters lie left of its centre. A heading in the section or display font that runs across a gutter (a title
    /// centred over both columns) is one line, so all of it goes to the first column it touches.
    /// </summary>
    public static int[] AssignColumns(List<LayoutWord> words, List<double> gutters)
    {
        var which = words.Select(w => gutters.Count(g => Centre(w) >= g)).ToArray();
        var headings = Enumerable.Range(0, words.Count).Where(i => words[i].Role is "section" or "display").OrderByDescending(i => words[i].Bottom).ToList();
        var line = new List<int>();
        void Flush()
        {
            if (line.Count > 1 && line.Select(i => which[i]).Distinct().Count() > 1)
            {
                var ordered = line.OrderBy(i => words[i].Left).ToList();
                if (Enumerable.Range(1, ordered.Count - 1).All(k => words[ordered[k]].Left - words[ordered[k - 1]].Right <= SpanGap))
                {
                    var first = ordered.Min(i => which[i]);
                    foreach (var i in ordered)
                    {
                        which[i] = first;
                    }
                }
            }

            line.Clear();
        }

        foreach (var i in headings)
        {
            if (line.Count > 0 && Math.Abs(words[line[0]].Bottom - words[i].Bottom) > LineTolerance)
            {
                Flush();
            }

            line.Add(i);
        }

        Flush();
        return which;
    }

    /// <summary>The x of the middle of the widest empty vertical band near the centre of the page, or null when the page has one column.</summary>
    public static double? FindGutter(IReadOnlyList<LayoutWord> words, double pageWidth)
    {
        var gap = BestGap(words, pageWidth, pageWidth * 0.3, pageWidth * 0.7);
        return gap?.X;
    }

    /// <summary>
    /// The x of every gutter on a page, left to right. The first is the central one (<see cref="FindGutter"/>). While the page may have more columns,
    /// the widest empty band in the middle of any one column is a further gutter.
    /// </summary>
    public static List<double> FindGutters(IReadOnlyList<LayoutWord> words, double pageWidth, int maxColumns)
    {
        var gutters = new List<double>();
        if (maxColumns < 2 || FindGutter(words, pageWidth) is not { } first)
        {
            return gutters;
        }

        gutters.Add(first);
        while (gutters.Count + 1 < maxColumns)
        {
            (double X, double Width)? best = null;
            for (var c = 0; c <= gutters.Count; c++)
            {
                var column = words.Where(w => gutters.Count(g => Centre(w) >= g) == c).ToList();
                if (column.Count < SubGutterWords)
                {
                    continue;
                }

                var left = column.Min(w => w.Left);
                var right = column.Max(w => w.Right);
                var gap = BestGap(column, pageWidth, left + (right - left) * 0.2, right - (right - left) * 0.2);
                if (gap != null && (best == null || gap.Value.Width > best.Value.Width))
                {
                    best = gap;
                }
            }

            if (best == null)
            {
                break;
            }

            gutters.Add(best.Value.X);
            gutters.Sort();
        }

        return gutters;
    }

    private static (double X, double Width)? BestGap(IReadOnlyList<LayoutWord> words, double pageWidth, double loX, double hiX)
    {
        const double Bin = 2;
        var bins = (int)Math.Ceiling(pageWidth / Bin) + 1;
        var cover = new int[bins];
        foreach (var w in words)
        {
            var from = Math.Max(0, (int)(w.Left / Bin));
            var to = Math.Min(bins - 1, (int)(w.Right / Bin));
            for (var b = from; b <= to; b++)
            {
                cover[b]++;
            }
        }

        var allowed = Math.Max(1, words.Count / 100);
        var lo = Math.Max(0, (int)(loX / Bin));
        var hi = Math.Min(bins - 1, (int)(hiX / Bin));
        (int Start, int Length) best = (0, 0);
        for (var b = lo; b <= hi;)
        {
            if (cover[b] > allowed)
            {
                b++;
                continue;
            }

            var start = b;
            while (b <= hi && cover[b] <= allowed)
            {
                b++;
            }

            if (b - start > best.Length)
            {
                best = (start, b - start);
            }
        }

        return best.Length * Bin >= GutterMin ? ((best.Start + best.Length / 2.0) * Bin, best.Length * Bin) : null;
    }

    public static double Centre(LayoutWord w) => (w.Left + w.Right) / 2;

    private sealed record Line(List<LayoutWord> Words, string Role, double Top, double Bottom, double Left, double Right, string Text, string Label, List<string>? Bold = null);

    private static List<Line> Lines(List<LayoutWord> words)
    {
        var rows = new List<List<LayoutWord>>();
        // The extractor yields each space as a word of its own. A line is its real words: the spaces would hide the gaps between table cells.
        foreach (var w in words.Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderByDescending(w => w.Bottom))
        {
            var row = rows.Count > 0 && Math.Abs(rows[^1][0].Bottom - w.Bottom) <= LineTolerance ? rows[^1] : null;
            if (row == null)
            {
                rows.Add(row = new List<LayoutWord>());
            }

            row.Add(w);
        }

        return rows.Select(row =>
        {
            var ordered = row.OrderBy(w => w.Left).ToList();
            return new Line(ordered, LineRole(ordered), ordered.Max(w => w.Top), ordered.Min(w => w.Bottom), ordered[0].Left, ordered.Max(w => w.Right),
                string.Join(' ', ordered.Select(w => w.Text)), LeadingLabel(ordered), BoldRuns(ordered));
        }).ToList();
    }

    /// <summary>The blocks of one column, from the top down: its lines, joined while the role stays the same and the gap is small, with the tables rebuilt.</summary>
    /// <param name="rejected">Its one element counts the two-cell heading lines that were no table's header.</param>
    /// <param name="entryHeaderCell">Matches the last cell of a book's entry headers (a kind word and a rank set apart from the name): such a line never starts a table. Null when the book has none.</param>
    public static IEnumerable<Block> ColumnBlocks(int page, int column, List<LayoutWord> words, int[] rejected, Regex? entryHeaderCell = null)
    {
        var lines = Lines(words);
        Block? open = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            // An entry's header (a name and icon, then the kind word and rank in a cell of their own) is never a table's header row, whatever sits under it: a header over a stat line
            // that has two cells (a range and a target set apart) would otherwise be read as a table and the entry lost.
            if (line.Role == "block-header" && Cells(line.Words) is { Count: >= 2 } headerCells && entryHeaderCell?.IsMatch(headerCells[^1].Text) != true)
            {
                var end = TableEnd(lines, i);
                if (end > 0)
                {
                    if (open != null)
                    {
                        yield return open;
                        open = null;
                    }

                    yield return BuildTable(page, column, lines.GetRange(i, end - i));
                    i = end - 1;
                    continue;
                }

                rejected[0]++;
            }

            var lineCells = Cells(line.Words);
            var info = new LineInfo(line.Left, line.Right, line.Label, lineCells.Count >= 2 ? lineCells.Select(c => new LineCell(c.Left, c.Text, c.Right)).ToList() : null, line.Bold,
                lineCells.Count >= 2 || line.Role == "body" ? line.Words.Select(w => new LineCell(w.Left, w.Text, w.Right)).ToList() : null,
                AllBold: line.Words.Count > 0 && line.Words.All(w => w.Role is "rules" or "body" && w.Font.Contains("Bold", StringComparison.OrdinalIgnoreCase)));
            if (open != null && open.Role == line.Role && open.Bottom - line.Top <= BlockGap)
            {
                open.Lines.Add(line.Text);
                open.Info!.Add(info);
                open = open with { Left = Math.Min(open.Left, line.Left), Right = Math.Max(open.Right, line.Right), Bottom = line.Bottom };
                continue;
            }

            if (open != null)
            {
                yield return open;
            }

            open = new Block(page, column, line.Role, line.Left, line.Bottom, line.Right, line.Top, new List<string> { line.Text }, new List<LineInfo> { info });
        }

        if (open != null)
        {
            yield return open;
        }
    }

    /// <summary>
    /// Where the table that starts at the header line <paramref name="start"/> ends (exclusive), or -1 when it is not a table. A line is a row when it is close
    /// below the line before, is a body line (or a multi-cell header), and its cells line up with the header's: each sits under exactly one header cell
    /// (so prose that runs across the columns ends the table). A table needs at least one row with two or more cells; a
    /// stat-block header (a name and a badge) with prose under it is therefore not one, and is counted as rejected.
    /// </summary>
    private static int TableEnd(List<Line> lines, int start)
    {
        var starts = Cells(lines[start].Words);
        var end = start + 1;
        var multi = false;
        while (end < lines.Count
            && lines[end - 1].Bottom - lines[end].Top <= TableRowGap
            && TableRoles.Contains(lines[end].Role)
            && (lines[end].Role != "block-header" || Cells(lines[end].Words).Count >= 2)
            && Aligned(lines[end], starts))
        {
            // The row with two cells must be a body line: another header line with two cells (a stat-block header under a stat-block header) is no proof of a table.
            multi |= lines[end].Role != "block-header" && Cells(lines[end].Words).Count >= 2;
            end++;
        }

        return multi ? end : -1;
    }

    private static bool Aligned(Line line, List<(double Left, double Right, string Text)> header)
    {
        // A row cell lines up when it sits under exactly one header cell (centred, left or right aligned alike). Prose that runs across two of them does not.
        foreach (var cell in Cells(line.Words))
        {
            var under = header.Count(h => cell.Left <= h.Right + CellSlack && cell.Right >= h.Left - CellSlack);
            if (under != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The cells of a line: its words cut wherever two words are more than <see cref="CellGap"/> apart.</summary>
    private static List<(double Left, double Right, string Text)> Cells(List<LayoutWord> ordered)
    {
        var cells = new List<(double Left, double Right, List<string> Words)>();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (i == 0 || ordered[i].Left - ordered[i - 1].Right > CellGap)
            {
                cells.Add((ordered[i].Left, ordered[i].Right, new List<string>()));
            }

            var last = cells[^1];
            cells[^1] = (last.Left, ordered[i].Right, last.Words);
            last.Words.Add(ordered[i].Text);
        }

        return cells.Select(c => (c.Left, c.Right, string.Join(' ', c.Words))).ToList();
    }

    /// <summary>
    /// A table from its lines. The first line is the header row: its cells give the column starts. Every later line's words go to the column
    /// they start in; a line that has a word in the first column starts a row, any other line continues the row above it (a wrapped cell).
    /// </summary>
    private static Block BuildTable(int page, int column, List<Line> lines)
    {
        var starts = Cells(lines[0].Words).Select(c => c.Left).ToList();
        var rows = new List<List<string>> { Cells(lines[0].Words).Select(c => c.Text).ToList() };
        foreach (var line in lines.Skip(1))
        {
            var cells = Enumerable.Repeat(string.Empty, starts.Count).ToList();
            foreach (var w in line.Words)
            {
                var col = 0;
                for (var s = 0; s < starts.Count; s++)
                {
                    if (w.Left >= starts[s] - CellSlack)
                    {
                        col = s;
                    }
                }

                cells[col] = cells[col].Length == 0 ? w.Text : cells[col] + " " + w.Text;
            }

            if (cells[0].Length == 0 && rows.Count > 1)
            {
                var previous = rows[^1];
                for (var c = 0; c < cells.Count; c++)
                {
                    if (cells[c].Length > 0)
                    {
                        previous[c] = previous[c].Length == 0 ? cells[c] : previous[c] + " " + cells[c];
                    }
                }
            }
            else
            {
                rows.Add(cells);
            }
        }

        return new Block(page, column, "table", lines.Min(l => l.Left), lines.Min(l => l.Bottom), lines.Max(l => l.Right), lines.Max(l => l.Top),
            rows.Select(r => string.Join(" | ", r)).ToList(), null, rows);
    }

    /// <summary>The bold words a line starts with when it is a labelled paragraph start, such as a degree name. A line that is bold throughout counts only when it is short.</summary>
    private static string LeadingLabel(List<LayoutWord> ordered)
    {
        bool Plain(LayoutWord w) => w.Role is "rules" or "body";

        // A list item's bullet is set in a plain face before the bold heading that runs in: the bullet is part of the label.
        var bullet = ordered.Count > 1 && ordered[0].Text == "•" && Plain(ordered[0]) && !ordered[0].Font.Contains("Bold", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var run = ordered.Skip(bullet).TakeWhile(w => Plain(w) && w.Font.Contains("Bold", StringComparison.OrdinalIgnoreCase)).ToList();
        if (run.Count == 0 || (run.Count == ordered.Count - bullet && run.Count > 3))
        {
            return string.Empty;
        }

        return (bullet == 1 ? "• " : string.Empty) + string.Join(' ', run.Select(w => w.Text));
    }

    /// <summary>The bold runs that follow plain words on a line (a field label in the middle of it), or null when there are none. The line's leading bold run is its label and not listed.</summary>
    private static List<string>? BoldRuns(List<LayoutWord> ordered)
    {
        bool Bold(LayoutWord w) => w.Role is "rules" or "body" && w.Font.Contains("Bold", StringComparison.OrdinalIgnoreCase);

        var runs = new List<string>();
        var seenPlain = false;
        var i = 0;
        while (i < ordered.Count)
        {
            if (!Bold(ordered[i]))
            {
                seenPlain = true;
                i++;
                continue;
            }

            var j = i;
            while (j < ordered.Count && Bold(ordered[j]))
            {
                j++;
            }

            if (seenPlain)
            {
                runs.Add(string.Join(' ', ordered.Skip(i).Take(j - i).Select(w => w.Text)));
            }

            i = j;
        }

        return runs.Count == 0 ? null : runs;
    }

    /// <summary>The role most of the line's letters have. Icons are ignored unless the line has nothing else.</summary>
    private static string LineRole(List<LayoutWord> line)
    {
        var groups = line.Where(w => w.Role != "icon").GroupBy(w => w.Role).ToList();
        if (groups.Count == 0)
        {
            return "icon";
        }

        return groups.OrderByDescending(g => g.Sum(w => w.Text.Length)).First().Key;
    }
}
