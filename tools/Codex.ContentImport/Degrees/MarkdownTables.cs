namespace Codex.ContentImport.Degrees;

/// <summary>The shape of a table a take-list row writes as markdown (see <see cref="TakeRow.TableHeaders"/>): how many lines its header has, and how many of them come before the first line that has two or more cells.</summary>
public sealed class TableSpec
{
    public int Lines { get; set; } = 1;

    public int Before { get; set; }
}

/// <summary>
/// Writes a table that the extraction could not rebuild as a markdown table (a header row, a separator and one row to a line). The columns come from the data rows: the cells
/// of the lines that have two or more cells start at a few places, and each such place is a column. The header, set in one line or stacked in several, is fitted to those columns by where its words sit.
/// A line with one cell is a band (a heading of the rows under it) or, when it is only a parenthesis, the end of the first cell of the row above. Anything that does not fit fails the run.
/// </summary>
public static class MarkdownTables
{
    /// <summary>Cells of one column start within this many points of each other.</summary>
    private const double Tolerance = 4.5;

    /// <summary>Whether a data cell starting at a point belongs to a column: the same tolerance either side of the column's starts.</summary>
    private const double Slack = 4.5;

    /// <summary>A band heading (a row with one cell) is at most this many words.</summary>
    private const int MaxBandWords = 5;

    /// <param name="Segment">The block the line came from: a table that goes on in the next column or page sits at other places on the page, so each block is moved to where the first one is.</param>
    public sealed record TableLine(string Text, LineInfo Info, int Segment = 0);

    /// <summary>Each later block's lines moved sideways so that the first cells of its rows start where the first block's do.</summary>
    private static List<TableLine> Aligned(string id, IReadOnlyList<TableLine> lines, int headerLines)
    {
        double? Start(IEnumerable<TableLine> of) => of.Where(l => l.Info.Cells != null).Select(l => (double?)l.Info.Cells![0].Left).Min();
        var reference = Start(lines.Skip(headerLines).Where(l => l.Segment == lines[0].Segment)) ?? throw new DegreesException($"The first block of the table of entry {id} has no row with two cells.");
        var result = new List<TableLine>();
        foreach (var line in lines)
        {
            var shift = line.Segment == lines[0].Segment ? 0 : reference - (Start(lines.Skip(headerLines).Where(l => l.Segment == line.Segment)) ?? reference);
            var info = line.Info;
            result.Add(shift == 0 ? line : line with
            {
                Info = info with
                {
                    Left = info.Left + shift,
                    Right = info.Right + shift,
                    Cells = info.Cells?.Select(c => c with { Left = c.Left + shift, Right = c.Right + shift }).ToList(),
                    Words = info.Words?.Select(c => c with { Left = c.Left + shift, Right = c.Right + shift }).ToList(),
                },
            });
        }

        return result;
    }

    private sealed class Column
    {
        public double MinLeft = double.MaxValue;
        public double MaxLeft = double.MinValue;
        public double MaxRight = double.MinValue;
        public int Cells;
    }

    /// <summary>The markdown lines of a table whose first <paramref name="headerLines"/> lines are its header. <paramref name="id"/> names the entry in the errors.</summary>
    public static List<string> Build(string id, IReadOnlyList<TableLine> lines, int headerLines)
    {
        if (headerLines < 1 || lines.Count <= headerLines)
        {
            throw new DegreesException($"The table of entry {id} has {lines.Count} lines for {headerLines} header lines.");
        }

        if (lines.Take(headerLines).All(l => l.Info.Cells == null))
        {
            return FromWords(id, lines.Take(headerLines).ToList(), lines.Skip(headerLines).ToList());
        }

        lines = Aligned(id, lines, headerLines);

        var header = lines.Take(headerLines).ToList();
        var data = lines.Skip(headerLines).ToList();
        var columns = FindColumns(id, data);

        // The header: each cell goes to the column or columns it sits over; a cell over several is split into its words, one to a column.
        var head = Enumerable.Repeat(string.Empty, columns.Count).ToList();
        foreach (var line in header)
        {
            var cells = line.Info.Cells ?? new List<LineCell> { new(line.Info.Left, line.Text, line.Info.Right) };
            foreach (var cell in cells)
            {
                var covered = Enumerable.Range(0, columns.Count).Where(c => cell.Left < columns[c].MaxRight && cell.Right > columns[c].MinLeft).ToList();
                if (covered.Count == 0)
                {
                    var centre = (cell.Left + cell.Right) / 2;
                    covered.Add(Enumerable.Range(0, columns.Count).OrderBy(c => Math.Abs((columns[c].MinLeft + columns[c].MaxRight) / 2 - centre)).First());
                }

                var words = cell.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (covered.Count > 1 && words.Length < covered.Count)
                {
                    // Fewer words than columns: the cell is one heading that sits over the column its centre is nearest to (a right-aligned column's header overlaps its neighbour by a few points).
                    var centre = (cell.Left + cell.Right) / 2;
                    covered = new List<int> { covered.OrderBy(c => Math.Abs((columns[c].MinLeft + columns[c].MaxRight) / 2 - centre)).First() };
                }

                if (covered.Count == 1)
                {
                    head[covered[0]] = Join(head[covered[0]], cell.Text);
                    continue;
                }

                if (words.Length != covered.Count)
                {
                    throw new DegreesException($"The table of entry {id} has a header cell that sits over {covered.Count} columns and has {words.Length} words, so it cannot be split.");
                }

                for (var i = 0; i < words.Length; i++)
                {
                    head[covered[i]] = Join(head[covered[i]], words[i]);
                }
            }
        }

        if (head.Any(h => h.Length == 0))
        {
            throw new DegreesException($"The table of entry {id} has a column with no header cell (column {head.FindIndex(h => h.Length == 0)} of {columns.Count}; columns start at {string.Join(", ", columns.Select(c => $"{c.MinLeft:0.#}-{c.MaxLeft:0.#}..{c.MaxRight:0.#}"))}; header cells at {string.Join(", ", header.SelectMany(l => l.Info.Cells ?? new List<LineCell> { new(l.Info.Left, l.Text, l.Info.Right) }).Select(c => $"{c.Left:0.#}..{c.Right:0.#}"))}).");
        }

        var rows = new List<List<string>>();
        foreach (var line in data)
        {
            if (line.Info.Cells is not { } cells)
            {
                var text = line.Text.Trim();
                var under = ColumnOf(columns, line.Info.Left, line.Info.Right);
                if (text.StartsWith('(') && text.EndsWith(')') && rows.Count > 0 && rows[^1].Skip(1).Any(c => c.Length > 0))
                {
                    rows[^1][0] = Join(rows[^1][0], text);
                }
                else if (under > 0 && rows.Count > 0 && rows[^1][under].Length > 0)
                {
                    // A cell that wraps: the line starts in a column after the first, under a cell the row above has.
                    rows[^1][under] = Join(rows[^1][under], text);
                }
                else
                {
                    // A band is a short heading of the rows under it; a longer line, or a sentence, is prose that strayed into the table, so the run stops rather than make it a row.
                    if (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxBandWords || text.TrimEnd().EndsWith('.') || text.TrimEnd().EndsWith(':'))
                    {
                        throw new DegreesException($"The table of entry {id} has a line of {text.Length} characters with one cell that is no band heading (more than {MaxBandWords} words, or a sentence).");
                    }

                    var band = Enumerable.Repeat(string.Empty, columns.Count).ToList();
                    band[0] = text;
                    rows.Add(band);
                }

                continue;
            }

            var row = Enumerable.Repeat(string.Empty, columns.Count).ToList();
            foreach (var cell in cells)
            {
                var overlapped = Enumerable.Range(0, columns.Count).Where(c => cell.Left < columns[c].MaxRight && cell.Right > columns[c].MinLeft).ToList();
                if (overlapped.Count > 1 && line.Info.Words is { } words)
                {
                    // The gap between two cells was too small to cut them: the words of the cell go to the columns they sit in.
                    foreach (var word in words.Where(w => w.Left >= cell.Left - 0.01 && w.Right <= cell.Right + 0.01))
                    {
                        var at = ColumnOf(columns, word.Left, word.Right);
                        if (at < 0)
                        {
                            throw new DegreesException($"A word of a row of the table of entry {id} (data row {rows.Count + 1}) fits no column (word {word.Left:0.#}..{word.Right:0.#} against columns {string.Join(", ", columns.Select(c => $"{c.MinLeft:0.#}..{c.MaxRight:0.#}"))}).");
                        }

                        row[at] = Join(row[at], word.Text);
                    }

                    continue;
                }

                var column = ColumnOf(columns, cell.Left, cell.Right);
                if (column < 0 || row[column].Length > 0)
                {
                    throw new DegreesException($"A row of the table of entry {id} (data row {rows.Count + 1}) has a cell that fits no column, or two cells in one column (cell {cell.Left:0.#}..{cell.Right:0.#} against columns {string.Join(", ", columns.Select(c => $"{c.MinLeft:0.#}..{c.MaxRight:0.#}"))}).");
                }

                row[column] = cell.Text.Trim();
            }

            rows.Add(row);
        }

        var result = new List<string> { Line(head), Line(Enumerable.Repeat("---", columns.Count).ToList()) };
        foreach (var row in rows)
        {
            result.Add(Line(row));
        }

        return result;
    }

    /// <summary>
    /// A table whose gaps are too small to cut cells by (a header line that is one cell): each word of the one header line is a column, each word of a row goes to the column whose heading it sits nearest
    /// to, and a line that starts in a column after the first is the rest of a cell that wraps, so it goes to the row above.
    /// </summary>
    private static List<string> FromWords(string id, List<TableLine> header, List<TableLine> data)
    {
        if (header.Count != 1 || header[0].Info.Words is not { Count: > 1 } heading)
        {
            throw new DegreesException($"The table of entry {id} has a header with no cells that is not one line of words.");
        }

        var centres = heading.Select(w => (w.Left + w.Right) / 2).ToList();
        int ColumnOfWord(LineCell w) => Enumerable.Range(0, centres.Count).OrderBy(c => Math.Abs(centres[c] - (w.Left + w.Right) / 2)).First();
        var rows = new List<List<string>>();
        foreach (var line in data)
        {
            if (line.Info.Words is not { Count: > 0 } words)
            {
                throw new DegreesException($"A row of the table of entry {id} has no words to place.");
            }

            var cells = Enumerable.Repeat(string.Empty, centres.Count).ToList();
            foreach (var word in words)
            {
                var c = ColumnOfWord(word);
                cells[c] = Join(cells[c], word.Text);
            }

            if (cells[0].Length == 0)
            {
                if (rows.Count == 0)
                {
                    throw new DegreesException($"The first row of the table of entry {id} does not start in its first column.");
                }

                for (var c = 0; c < cells.Count; c++)
                {
                    if (cells[c].Length > 0)
                    {
                        rows[^1][c] = Join(rows[^1][c], cells[c]);
                    }
                }
            }
            else
            {
                rows.Add(cells);
            }
        }

        var result = new List<string> { Line(heading.Select(w => w.Text).ToList()), Line(Enumerable.Repeat("---", centres.Count).ToList()) };
        result.AddRange(rows.Select(Line));
        return result;
    }

    /// <summary>
    /// The columns: the lines with the most cells (a full row) give one cell to each column, in order, and the column is the span those cells cover (a column of right-aligned numbers starts
    /// at different places, so the starts alone say nothing).
    /// </summary>
    private static List<Column> FindColumns(string id, List<TableLine> data)
    {
        var rows = data.Where(l => l.Info.Cells != null).Select(l => l.Info.Cells!).ToList();
        if (rows.Count == 0)
        {
            throw new DegreesException($"The table of entry {id} has no row with two cells.");
        }

        var width = rows.Max(r => r.Count);
        var columns = Enumerable.Range(0, width).Select(_ => new Column()).ToList();
        foreach (var row in rows.Where(r => r.Count == width))
        {
            for (var c = 0; c < width; c++)
            {
                columns[c].MinLeft = Math.Min(columns[c].MinLeft, row[c].Left);
                columns[c].MaxLeft = Math.Max(columns[c].MaxLeft, row[c].Left);
                columns[c].MaxRight = Math.Max(columns[c].MaxRight, row[c].Right);
                columns[c].Cells++;
            }
        }

        return columns;
    }

    /// <summary>The column a span sits in or nearest to (zero distance inside its span), or -1 when none is within a few points.</summary>
    private static int ColumnOf(List<Column> columns, double left, double right)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var c = 0; c < columns.Count; c++)
        {
            var centre = (left + right) / 2;
            var distance = centre >= columns[c].MinLeft && centre <= columns[c].MaxRight ? 0 : Math.Min(Math.Abs(centre - columns[c].MinLeft), Math.Abs(centre - columns[c].MaxRight));
            if (distance < bestDistance)
            {
                best = c;
                bestDistance = distance;
            }
        }

        return bestDistance <= Slack ? best : -1;
    }

    private static string Join(string a, string b) => a.Length == 0 ? b.Trim() : a + " " + b.Trim();

    private static string Line(List<string> cells)
    {
        if (cells.Any(c => c.Contains('|', StringComparison.Ordinal)))
        {
            throw new DegreesException("A table cell holds a vertical bar.");
        }

        // An empty cell is a space between its bars, so the renderer, which trims the bars at the ends of a row, keeps it.
        return "| " + string.Join(" | ", cells.Select(c => c.Length == 0 ? " " : c)) + " |";
    }
}
