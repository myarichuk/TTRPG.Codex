using System.Text;
using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Codex.ContentImport.Bfrd;

/// <summary>Letters of one font without a space between them. <see cref="Spaced"/>: a space stands before them.</summary>
public sealed record TextWord(string Text, string Font, double Size, double Left, double Right, bool Spaced)
{
    /// <summary>How it is set, as its Markdown marks. Bold italics are labels, which plain bold says as well.</summary>
    public string Marks =>
        Font.Contains("bold", StringComparison.OrdinalIgnoreCase) || Font.EndsWith("-Bd", StringComparison.Ordinal) || Font.EndsWith("-BdIt", StringComparison.Ordinal) ? "**"
        : Font.EndsWith("It", StringComparison.Ordinal) || Font.EndsWith("Italic", StringComparison.Ordinal) ? "*"
        : string.Empty;
}

/// <summary>One printed line of one column. <see cref="Indent"/> is how far it starts from the column's left edge.</summary>
public sealed record TextLine(int Page, int Column, double Y, double Indent, List<TextWord> Words)
{
    /// <summary>The font of the first word says what the line is: headings, tables and body text each have their own.</summary>
    public string Font => Words[0].Font;

    public string Text { get; } = string.Concat(Words.Select((w, i) => w.Spaced && i > 0 ? " " + w.Text : w.Text));

    public bool Is(string font, double size) => Font.EndsWith(font, StringComparison.Ordinal) && HasSize(size);

    public bool IsTableHeader => Is("SegoeUI-Bold", 7.4) || Is("SegoeUI-Bold", 8) || Is("Verdana-Bold", 8);

    public bool IsTable => BfrdText.IsTableFont(Font, Words[0].Size);

    public bool IsSidebar => HasSize(8.4) && Font.StartsWith("SegoeUI", StringComparison.Ordinal);

    public bool IsBody => Font.StartsWith("Verdigris", StringComparison.Ordinal) || Font == "MyriadPro-Regular" || ((HasSize(8.6) || HasSize(8.5)) && Font.StartsWith("SegoeUI", StringComparison.Ordinal));

    public bool IsBullet => Text.StartsWith('•');

    private bool HasSize(double size) => Math.Abs(Words[0].Size - size) < 0.05;
}

/// <summary>
/// Reads the lines of the BFRD, whose pages are two columns with mirrored margins, and turns stretches of them into Markdown. It works from the
/// letters rather than from guessed words, since the document has its spaces as letters.
/// </summary>
public sealed class BfrdText(PdfDocument document)
{
    private const double FooterTop = 40;
    private const double PageMiddle = 400;
    private const double SidebarSize = 8.4;

    /// <summary>The wide tables whose columns happen to end where the page's do, so that no row shows how wide they are.</summary>
    private static readonly string[] GapAtTheGutter = ["LEVERS ON THE APPARATUS", "ANIMATED OBJECT STATISTICS", "DESTINATION ACCURACY", "DRAGON ANCESTOR DAMAGE TYPE AND SPELLS DRACONIC ORIGIN SPELLS BY SORCERER LEVEL"];

    /// <summary>Letters further apart than this share of the font size have a space between them, where the document has none.</summary>
    private const double SpaceShare = 0.18;

    /// <summary>An empty stretch this wide in every row of a table is the edge of a column; a space is half of it.</summary>
    private const double ColumnGap = 4;

    /// <summary>The rows of a table are further apart than this, and the lines of one row are closer.</summary>
    private const double RowStep = 12;

    /// <summary>One table is set tighter: its rows are this far apart, and none of them wraps.</summary>
    private const double TightRowStep = 10.4;

    private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal) { "a", "an", "and", "by", "for", "from", "in", "into", "of", "on", "or", "the", "to", "with" };

    /// <summary>The columns of two tables whose own header is missing, or runs over several columns.</summary>
    private static readonly Dictionary<string, string[]> Headers = new(StringComparer.Ordinal)
    {
        ["EXPERIENCE POINTS BY CHALLENGE RATING"] = ["CR", "XP", "CR", "XP", "CR", "XP"],
        ["TRAVEL PACE"] = ["PACE", "PER MINUTE", "PER HOUR", "PER DAY", "EFFECT"],
    };

    private readonly Dictionary<int, List<TextLine>> pages = new();

    /// <summary>Where the left and the right column start: the wide margin changes sides from page to page.</summary>
    private static (double Left, double Right) Columns(int page) => page % 2 == 0 ? (72, 324) : (59, 311);

    /// <summary>The lines of the pages in reading order, without the footers.</summary>
    public List<TextLine> Lines(int from, int to) => Enumerable.Range(from, to - from + 1).SelectMany(Page).ToList();

    /// <summary>The lines of the pages set in three columns, which are the spell lists.</summary>
    public List<TextLine> ListLines(int from, int to) => Enumerable.Range(from, to - from + 1).SelectMany(page =>
    {
        var left = Columns(page).Left;
        return Letters(page).GroupBy(l => (int)((l.StartBaseLine.X - left + 6) / 166)).OrderBy(c => c.Key).SelectMany(c => Lines(c, page, c.Key, left + (166 * c.Key)));
    }).ToList();

    private List<TextLine> Page(int number)
    {
        if (pages.TryGetValue(number, out var known)) return known;

        var (left, right) = Columns(number);
        var gutter = right - 6;

        // A table as wide as the page stands under both columns, and belongs to the text that ends the second one; or above them, and goes on with the page before.
        // The progression table of a class stands wherever it fits, often before the class's title, so it is only read by name: see Progression.
        var tables = Tables(number).ToLookup(IsProgression);
        var wide = tables[false].Where(t => GapAtTheGutter.Contains(t[0].Text) || t.Any(l => l.Words.Any(w => w.Left < gutter && w.Right > right))).SelectMany(t => t).ToList();
        var taken = wide.Concat(tables[true].SelectMany(t => t)).ToList();
        var letters = Letters(number);
        var columns = letters.Where(l => !(IsTableFont(l) && taken.Any(w => Math.Abs(w.Y - l.StartBaseLine.Y) < 2))).ToList();
        if (OtherProgression(letters, number) is { } other) columns = columns.Except(other).ToList();

        var sides = columns.ToLookup(l => l.StartBaseLine.X >= gutter);
        return pages[number] = [.. wide.Where(l => l.Y > PageMiddle), .. Prose(Lines(sides[false], number, 0, left)), .. Prose(Lines(sides[true], number, 1, right)), .. wide.Where(l => l.Y <= PageMiddle).Select(l => l with { Column = 1 })];
    }

    /// <summary>Rows without a header above them are no table: part of a sidebar is set in the font of tables.</summary>
    private static IEnumerable<TextLine> Prose(List<TextLine> lines)
    {
        var table = false;
        foreach (var line in lines)
        {
            table = line.IsTableHeader || (table && line.IsTable);
            yield return line.IsTable && !table ? line with { Words = line.Words.Select(w => w with { Size = SidebarSize }).ToList() } : line;
        }
    }

    /// <summary>The lines in the fonts of tables, read across both columns and cut where another title or a gap comes.</summary>
    private List<List<TextLine>> Tables(int page)
    {
        var tables = new List<List<TextLine>>();
        foreach (var line in Lines(Letters(page).Where(IsTableFont), page, 0, Columns(page).Left))
        {
            if (tables.Count == 0 || tables[^1][^1].Y - line.Y > 20 || (line.IsTableHeader && !tables[^1][^1].IsTableHeader)) tables.Add([]);
            tables[^1].Add(line);
        }

        return tables;
    }

    /// <summary>The table with this title, as wide as it is.</summary>
    public List<TextLine> TableLines(int page, string title) =>
        Tables(page).SingleOrDefault(t => t[0].Text.StartsWith(title, StringComparison.Ordinal)) ?? throw new PdfImportException($"Page {page} has no table \"{title}\".");

    /// <summary>The progression table of a class, on one of these pages.</summary>
    public List<TextLine> Progression(string title, int from, int to)
    {
        foreach (var page in Enumerable.Range(from, to - from + 1))
        {
            var found = Tables(page).FirstOrDefault(t => IsProgression(t) && t[0].Text.StartsWith(title, StringComparison.Ordinal));
            if (found == null && OtherProgression(Letters(page), page) is { } other)
            {
                // As the other tables are set: a bold header in capitals, then the rows.
                found = Lines(other, page, 0, Columns(page).Left).Select(l => new TextLine(l.Page, l.Column, l.Y, l.Indent,
                    l.Words.Select(w => IsRow(w.Font, w.Size) ? w with { Size = 8 } : w with { Text = w.Text.ToUpperInvariant(), Font = "SegoeUI-Bold", Size = 7.4 }).ToList())).ToList();
            }

            if (found?[0].Text.StartsWith(title, StringComparison.Ordinal) == true) return found;
        }

        throw new PdfImportException($"Pages {from}-{to} have no table \"{title}\".");
    }

    /// <summary>Two classes have their table in other fonts, with the rows in that of the sidebars: everything in them from its title down to its 20th row.</summary>
    private static List<Letter>? OtherProgression(List<Letter> all, int page)
    {
        var letters = all.Where(l => IsOther(FontRoles.Family(l.FontName), Math.Round(l.PointSize, 1))).ToList();
        var lines = Lines(letters, page, 0, Columns(page).Left);
        if (lines.Find(l => l.Is("SegoeUI-Semibold", 7.4) && l.Text.EndsWith(" Progression", StringComparison.Ordinal)) is not { } title) return null;

        var last = lines.First(l => l.Y < title.Y && l.Text.StartsWith("20th +6 ", StringComparison.Ordinal));
        return letters.Where(l => l.StartBaseLine.Y < title.Y + 2 && l.StartBaseLine.Y > last.Y - 2).ToList();
    }

    private static bool IsOther(string font, double size) => IsRow(font, size) || (font == "SegoeUIBlack" && Math.Abs(size - 8) < 0.05) || (font == "SegoeUI-Semibold" && Math.Abs(size - 7.4) < 0.05);

    private static bool IsRow(string font, double size) => font == "SegoeUI-Semilight" && Math.Abs(size - SidebarSize) < 0.05;

    private static bool IsProgression(List<TextLine> table) => table[0].Text.Contains(" PROGRESSION", StringComparison.Ordinal) && table.Any(l => l.Text.StartsWith("1st +2 ", StringComparison.Ordinal));

    private static bool IsTableFont(Letter letter) => IsTableFont(FontRoles.Family(letter.FontName), letter.PointSize);

    public static bool IsTableFont(string font, double size) =>
        (font.StartsWith("SegoeUI", StringComparison.Ordinal) && (Math.Abs(size - 8) < 0.05 || (font == "SegoeUI-Bold" && Math.Abs(size - 7.4) < 0.05))) || (font is "Verdana-Bold" or "VerdigrisMVBProText-Bd" && Math.Abs(size - 8) < 0.05);

    /// <summary>Some pages still hold, outside their edges, what was laid out on the page beside them.</summary>
    private List<Letter> Letters(int number)
    {
        var page = document.GetPage(number);
        return page.Letters.Where(l => l.StartBaseLine.Y > FooterTop && l.StartBaseLine.X >= 0 && l.StartBaseLine.X < page.Width).ToList();
    }

    private static List<TextLine> Lines(IEnumerable<Letter> letters, int page, int column, double origin)
    {
        var lines = new List<List<Letter>>();
        foreach (var letter in letters.Where(l => !string.IsNullOrEmpty(l.Value)).OrderByDescending(l => l.StartBaseLine.Y))
        {
            if (lines.Count == 0 || lines[^1][0].StartBaseLine.Y - letter.StartBaseLine.Y > 2) lines.Add([]);
            lines[^1].Add(letter);
        }

        return lines
            .Select(l => (l[0].StartBaseLine.Y, Words: Words(l.OrderBy(x => x.StartBaseLine.X))))
            .Where(l => l.Words.Count > 0)
            .Select(l => new TextLine(page, column, l.Y, l.Words[0].Left - origin, l.Words))
            .ToList();
    }

    private static List<TextWord> Words(IEnumerable<Letter> letters)
    {
        var words = new List<TextWord>();
        var space = false;
        foreach (var letter in letters)
        {
            if (string.IsNullOrWhiteSpace(letter.Value))
            {
                space = true;
                continue;
            }

            var font = FontRoles.Family(letter.FontName);
            var size = Math.Round(letter.PointSize, 1);
            var (left, right) = (letter.StartBaseLine.X, letter.EndBaseLine.X);
            space |= words.Count > 0 && left - words[^1].Right > size * SpaceShare;
            if (!space && words.Count > 0 && words[^1] is var last && last.Font == font && Math.Abs(last.Size - size) < 0.05)
            {
                words[^1] = last with { Text = last.Text + letter.Value, Right = right };
            }
            else
            {
                words.Add(new TextWord(letter.Value, font, size, left, right, space));
            }

            space = false;
        }

        return words;
    }

    // ---- Paragraphs ----

    /// <summary>Paragraphs, with the bullets of one list together.</summary>
    public static string Join(IReadOnlyList<string> parts)
    {
        var text = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) text.Append(parts[i].StartsWith("- ", StringComparison.Ordinal) && parts[i - 1].StartsWith("- ", StringComparison.Ordinal) ? "\n" : "\n\n");
            text.Append(parts[i]);
        }

        return text.ToString();
    }

    /// <summary>The Markdown of some lines, one item for each paragraph, bullet, sub-heading and table. Sidebars go to the end, since they interrupt what they stand beside.</summary>
    /// <param name="lines">The lines, in reading order.</param>
    /// <param name="hanging">The text has hanging indents (a creature's traits): an indented line goes on with a paragraph instead of starting one.</param>
    public static List<string> Blocks(IReadOnlyList<TextLine> lines, bool hanging = false)
    {
        var sidebar = lines.Where((l, i) => l.IsSidebar || IsSidebarHeading(lines, i)).ToList();
        var parts = Paragraphs(lines.Except(sidebar), hanging);

        // It is also set further in than the column it starts in.
        var insets = sidebar.GroupBy(l => (l.Page, l.Column)).ToDictionary(g => g.Key, g => g.Min(l => l.Indent));
        parts.AddRange(Paragraphs(sidebar.Select(l => l with { Indent = l.Indent - insets[(l.Page, l.Column)] }), hanging: false));
        return parts;
    }

    private static List<string> Paragraphs(IEnumerable<TextLine> source, bool hanging)
    {
        var lines = source.ToList();
        var result = new List<string>();
        var tables = new List<string>();
        var open = new List<TextLine>();
        void Close()
        {
            if (open.Count > 0) result.Add(Inline(open));
            open.Clear();
            result.AddRange(tables);
            tables.Clear();
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.IsTable)
            {
                // A table may stand in the middle of a paragraph that goes on under it, so it waits for the paragraph's end.
                var rows = lines.Skip(i).TakeWhile((l, n) => l.IsTable && l.Page == line.Page && l.Column == line.Column && !(l.IsTableHeader && n > 0 && !lines[i + n - 1].IsTableHeader)).ToList();
                tables.Add(MarkdownTable(rows));
                i += rows.Count - 1;
            }
            else if (!line.IsBody && !line.IsSidebar)
            {
                Close();
                result.Add($"**{(line.Text == line.Text.ToUpperInvariant() ? TitleCase(line.Text) : line.Text)}**");
            }
            else
            {
                if (open.Count > 0 && Starts(open, line, hanging)) Close();
                open.Add(line);
            }
        }

        Close();
        return result;
    }

    /// <summary>A sidebar's heading has the font of a feature's, so what follows it tells the two apart.</summary>
    public static bool IsSidebarHeading(IReadOnlyList<TextLine> lines, int index) => (lines[index].Is("SegoeUI-Semibold", 9) || lines[index].Is("ModestoCondensed-Bold", 12)) && index + 1 < lines.Count && lines[index + 1].IsSidebar;

    private static bool IsItalic(TextLine line) => line.Words.All(w => w.Marks == "*");

    private static bool IsBoldHeading(TextLine line) => line.Words.All(w => w.Marks == "**") && line.Text[^1] is not ('.' or ':');

    /// <summary>Whether a line starts a new paragraph rather than going on with the open one.</summary>
    private static bool Starts(List<TextLine> open, TextLine line, bool hanging)
    {
        var first = open[0];
        if (line.IsBullet) return true;
        if (first.IsBullet) return line.Indent < first.Indent + 6;

        // "Requires a Heavy Melee Weapon" is a paragraph of its own, which may wrap.
        if (!hanging && open.All(IsItalic)) return !IsItalic(line);

        // "Pact of the Blade" is a heading in the font of the text, and one "Action" has lost its italics.
        if (!hanging && open.Count == 1 && (IsBoldHeading(first) || first.Text == "Action")) return true;
        if (!hanging && IsBoldHeading(line) && open[^1].Text.EndsWith('.')) return true;

        if (hanging)
        {
            // Of a creature's text, only the introduction of its legendary actions has no name in front, and does not hang.
            if (first.Indent < 2.5 && first.Words[0].Marks.Length == 0) return line.Words[0].Marks.Length > 0;

            // Further in than that is a line of the trait's list of spells.
            return line.Indent < first.Indent + 2.5 || line.Indent > first.Indent + 8;
        }

        // "Skills:" and what follows it hang too. "Trigger:" starts like a paragraph, and goes on at the column's edge.
        if (first.Words.TakeWhile(w => w.Marks == "**").LastOrDefault()?.Text.EndsWith(':') == true) return Math.Abs(line.Indent - first.Indent) < 2.5;

        // Text starts at the column's edge, or 10 points in when it is boxed. A paragraph's first line starts 4 or 5 points further.
        return Math.Abs(line.Indent - (Math.Round(line.Indent / 10) * 10)) > 2.5;
    }

    /// <summary>The lines as one line of Markdown.</summary>
    public static string Inline(IEnumerable<TextLine> lines)
    {
        var words = new List<TextWord>();
        foreach (var line in lines)
        {
            // A line may end inside a compound word ("1st-" "circle") or at a dash.
            var joined = words.Count > 0 && words[^1].Text is { Length: > 1 } last && last[^1] is '-' or '—' or '–' or '/';
            words.AddRange(line.Words.Select((w, i) => i == 0 ? w with { Spaced = !(words.Count > 0 && joined) } : w));
        }

        return Inline(words);
    }

    private static string Inline(IReadOnlyList<TextWord> words)
    {
        var bullet = words[0].Text[0] == '•';
        var text = new StringBuilder(bullet ? "- " : string.Empty);
        var marks = string.Empty;
        for (var i = 0; i < words.Count; i++)
        {
            var value = i == 0 && bullet ? words[0].Text[1..] : words[i].Text;
            if (value.Length == 0) continue;

            var next = words[i].Marks;
            if (next != marks) text.Append(marks);
            if (words[i].Spaced && text.Length > 0 && text[^1] != ' ') text.Append(' ');
            if (next != marks) text.Append(next);
            text.Append(value.Replace("*", "\\*"));
            marks = next;
        }

        return text.Append(marks).ToString();
    }

    // ---- Tables ----

    /// <summary>The cells of a table, its header first, and its printed title, which a small table may not have.</summary>
    public static (string Title, List<List<string>> Rows) Table(IReadOnlyList<TextLine> lines)
    {
        var header = lines.TakeWhile(l => l.IsTableHeader).ToList();
        var body = lines.Skip(header.Count).ToList();
        var columns = Headers.GetValueOrDefault(header[0].Text);
        var titled = header.Count > 1 || columns != null;
        var rows = new List<List<string>> { columns?.ToList() ?? Cells(header.Skip(titled ? 1 : 0).Select(Labels), ColumnEdges(body)) };
        rows.AddRange(Rows(body).Select(r => r.Cells));
        return (titled ? header[0].Text : string.Empty, rows);
    }

    /// <summary>The rows under a table's header, and how far in each starts: the rows of a group stand further in than its name.</summary>
    public static List<(double Indent, List<string> Cells)> Rows(IReadOnlyList<TextLine> body)
    {
        var edges = ColumnEdges(body);
        return PrintedRows(body).Select(r => (r[0].Indent, IsOneCell(r) ? OneCell(r[0]) : Cells(r, edges))).ToList();

        // It may be longer than its column is wide, so where it starts tells which column that is.
        List<string> OneCell(TextLine line) => Enumerable.Range(0, edges.Count + 1).Select(c => c == edges.Count(e => line.Words[0].Left > e) ? line.Text.Trim() : string.Empty).ToList();
    }

    /// <summary>The lines of each row: a long cell goes on in the next line.</summary>
    private static List<List<TextLine>> PrintedRows(IReadOnlyList<TextLine> body)
    {
        var rows = new List<List<TextLine>>();
        foreach (var line in body)
        {
            if (rows.Count == 0 || rows[^1][^1].Y - line.Y is var step && (step > RowStep || (step > TightRowStep && Math.Abs(line.Indent - body[0].Indent) < 1))) rows.Add([]);
            rows[^1].Add(line);
        }

        return rows;
    }

    /// <summary>The edges, without the names of groups: those may be longer than the first column is wide.</summary>
    private static List<double> ColumnEdges(IReadOnlyList<TextLine> body) => Edges(PrintedRows(body).Where(r => !IsOneCell(r)).SelectMany(r => r));

    private static bool IsOneCell(List<TextLine> row) => row.Count == 1 && Labels(row[0]).Words.Count == 1;

    private static List<string> Cells(IEnumerable<TextLine> of, List<double> edges)
    {
        var words = of.SelectMany(l => l.Words.Select((w, i) => i == 0 ? w with { Spaced = true } : w)).ToLookup(w => edges.Count(e => (w.Left + w.Right) / 2 > e));
        return Enumerable.Range(0, edges.Count + 1).Select(c => words[c].Any() ? string.Concat(words[c].Select(w => w.Spaced ? " " + w.Text : w.Text)).Trim() : string.Empty).ToList();
    }

    /// <summary>A line of a header with the words of one label together: "PALADIN LEVEL" is wider than the column of levels under it.</summary>
    private static TextLine Labels(TextLine line)
    {
        var labels = new List<TextWord>();
        foreach (var word in line.Words)
        {
            if (labels.Count > 0 && word.Left - labels[^1].Right < ColumnGap) labels[^1] = labels[^1] with { Text = $"{labels[^1].Text}{(word.Spaced ? " " : "")}{word.Text}", Right = word.Right };
            else labels.Add(word);
        }

        return line with { Words = labels };
    }

    /// <summary>Where one column of a table ends and the next one starts: the middle of every wide stretch that no row has a word in.</summary>
    private static List<double> Edges(IEnumerable<TextLine> lines)
    {
        var edges = new List<double>();
        double? right = null;
        foreach (var word in lines.SelectMany(l => l.Words).OrderBy(w => w.Left))
        {
            if (right is { } r && word.Left - r > ColumnGap) edges.Add((word.Left + r) / 2);
            right = Math.Max(right ?? word.Right, word.Right);
        }

        return edges;
    }

    private static string MarkdownTable(List<TextLine> lines)
    {
        if (!lines[0].IsTableHeader || lines.All(l => l.IsTableHeader))
        {
            throw new PdfImportException($"Page {lines[0].Page}: the lines at \"{lines[0].Text}\" are no table with a header and rows.");
        }

        var (title, rows) = Table(lines);

        // A long and narrow table is printed as two or three parts beside each other.
        var count = rows[0].Count;
        var width = Enumerable.Range(2, count).First(n => n >= count || (count % n == 0 && rows[0].Chunk(n).All(c => c.SequenceEqual(rows[0].Take(n)))));
        if (width < count)
        {
            rows = [rows[0][..width], .. Enumerable.Range(0, count / width).SelectMany(part => rows.Skip(1).Select(r => r.GetRange(part * width, width))).Where(r => r.Any(c => c.Length > 0))];
        }

        rows[0] = rows[0].Select(TitleCase).ToList();
        rows.Insert(1, rows[0].Select(_ => "---").ToList());
        return $"{(title.Length > 0 ? $"**{TitleCase(title)}**\n\n" : string.Empty)}{string.Join('\n', rows.Select(r => $"| {string.Join(" | ", r)} |"))}".Replace("| --- |", "|---|").Replace(" --- |", "---|");
    }

    /// <summary>A heading printed in capitals, as a title: "SPEAK WITH DEAD" is "Speak with Dead". The rules' abbreviations stay.</summary>
    public static string TitleCase(string text) => Regex.Replace(text, @"[A-Z][A-Z’']*", m =>
        m.Index > 0 && char.IsDigit(text[m.Index - 1]) ? m.Value.ToLowerInvariant()
        : m.Value is "HP" or "DC" or "AC" or "CR" or "PB" or "STR" or "DEX" or "XP" or "PC" or "NPC" or "CP" or "SP" or "GP" or "PP" ? m.Value
        : m.Value == "DCS" ? "DCs"
        : m.Index > 0 && SmallWords.Contains(m.Value.ToLowerInvariant()) ? m.Value.ToLowerInvariant()
        : m.Value[0] + m.Value[1..].ToLowerInvariant());
}
