using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

public static partial class EntriesStage
{
    /// <summary>A language as a section's table lists it: the name, the rarity its table's caption says, and the table's second cell (who speaks it), as printed.</summary>
    public sealed record LanguageRow(string Name, string Rarity, string Label, string Text, int Page);

    private static readonly Regex LanguageCaption = new(@"^(?<rarity>Common|Uncommon|Rare|Secret)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The rarities a table's caption may say: the options of the <c>language</c> type's <c>rarity</c> field (the take-list check requires them). A caption with another rarity word fails the run.</summary>
    public static readonly IReadOnlyList<string> LanguageRarities = new[] { "common", "uncommon" };

    /// <summary>
    /// Reads the tables of a languages section (the blocks a <c>rules</c> row reads past at the end of its section): each table is a caption in the block-header font that begins with a rarity word, then a body
    /// block whose first line holds the two column labels and whose other lines hold a name and the second column's text (a line that has only the second column's cell goes on from the line before). The labels
    /// of every table must be those of the first, so a table that goes on in another block without repeating them fails instead of taking its first language for labels. A single line that follows a table is
    /// a note (it opens with an asterisk: counted and read past) or the end of the last row's second cell that wrapped into a block of its own (it starts where the second column does: joined to that row, and
    /// counted). Anything of another shape fails the run with positions only.
    /// </summary>
    public static (List<LanguageRow> Rows, int Notes, int Continuations) ScanLanguages(IReadOnlyList<Block> tail)
    {
        var rows = new List<LanguageRow>();
        var notes = 0;
        var continuations = 0;
        double? secondLeft = null;
        string? rarity = null;
        (string Name, string Text)? known = null;
        for (var b = 0; b < tail.Count; b++)
        {
            var block = tail[b];
            if (block.Role == "block-header")
            {
                var m = LanguageCaption.Match(BlockText(block));
                rarity = m.Success ? m.Groups["rarity"].Value.ToLowerInvariant() : throw new DegreesException($"A languages table's caption (block {b} of the tail, page {block.Page}) does not begin with a rarity word.");
                if (!LanguageRarities.Contains(rarity))
                {
                    throw new DegreesException($"A languages table's caption (block {b} of the tail, page {block.Page}) names a rarity the language type's rarity field does not list.");
                }

                continue;
            }

            if (block.Role != "body" || rarity == null || block.Info is not { } info || info.Count != block.Lines.Count)
            {
                throw new DegreesException($"The tail of a languages section holds a {block.Role} block (block {b}, page {block.Page}) where a table's caption or lines should be.");
            }

            if (block.Lines.Count == 1 && info[0].Cells is not { Count: 2 })
            {
                // A single line may follow a table in one of two shapes the run knows: a note, which opens with an asterisk (read past and counted), or the
                // end of the last row's second cell that wrapped into a block of its own, which starts where the second column does (joined to that row).
                // Any other single line is text the run does not know.
                var single = BlockText(block);
                var left = info[0].Cells is { Count: 1 } only ? only[0].Left : info[0].Left;
                if (single.StartsWith('*')) notes++;
                else if (rows.Count > 0 && secondLeft != null && info[0].Cells is not { Count: 2 } && Math.Abs(left - secondLeft.Value) < 3)
                {
                    rows[^1] = rows[^1] with { Text = (rows[^1].Text + " " + single).Trim() };
                    continuations++;
                }
                else throw new DegreesException($"A single line in the tail of a languages section (block {b}, page {block.Page}) is neither a note (it opens with an asterisk) nor the end of the last row's second column.");
                continue;
            }

            if (info[0].Cells is not { Count: 2 } head)
            {
                throw new DegreesException($"A languages table (block {b}, page {block.Page}) does not open with a line of two column labels.");
            }

            var nameLabel = SpanText.Normalize(head[0].Text).Trim();
            var textLabel = SpanText.Normalize(head[1].Text).Trim();
            known ??= (nameLabel, textLabel);
            if (!string.Equals(known.Value.Name, nameLabel, StringComparison.Ordinal) || !string.Equals(known.Value.Text, textLabel, StringComparison.Ordinal))
            {
                throw new DegreesException($"A languages table (block {b}, page {block.Page}) opens with column labels that are not the first table's: a table that goes on in another block must repeat them.");
            }

            var colLeft = head[1].Left;
            secondLeft = colLeft;
            LanguageRow? open = null;
            for (var i = 1; i < block.Lines.Count; i++)
            {
                var cells = info[i].Cells;
                if (cells is { Count: 2 })
                {
                    open = new LanguageRow(SpanText.Normalize(cells[0].Text).Trim(), rarity, textLabel, SpanText.Normalize(cells[1].Text).Trim(), block.Page);
                    rows.Add(open);
                }
                else if (open != null && cells == null && Math.Abs(info[i].Left - colLeft) < 3)
                {
                    // A second column's text that ran onto another line.
                    rows[^1] = open = open with { Text = (open.Text + " " + SpanText.Normalize(block.Lines[i]).Trim()).Trim() };
                }
                else if (open != null && cells is { Count: 1 } one && Math.Abs(one[0].Left - colLeft) < 3)
                {
                    rows[^1] = open = open with { Text = (open.Text + " " + SpanText.Normalize(one[0].Text).Trim()).Trim() };
                }
                else
                {
                    throw new DegreesException($"A languages table (block {b}, page {block.Page}, line {i}) has a line of {(cells?.Count ?? 0)} cell(s) that is not a row or the second column's continuation (the label cell reads {nameLabel.Length} letters).");
                }
            }
        }

        return (rows, notes, continuations);
    }

    /// <summary>
    /// The <c>language</c> entries of a <c>rules</c> row that says <c>tailLanguages</c>: one for each row of the tables its range reads past. The description is the table's second column as printed, under the
    /// column's own label; the rarity is the word of the table's caption. A redaction row drops a language (a name that is a place's or a person's, or a coined one) or rewords what the book says of it.
    /// </summary>
    private static List<ParsedEntry> ParseLanguages(TakenRange range, BlocksResult blocks, string book, HashSet<string> compounds)
    {
        var tail = blocks.Blocks.Skip(range.End).Take(range.TailEnd - range.End).ToList();
        var (rows, _, _) = ScanLanguages(tail); // the note and label counts are reported by the command (languages: ...)
        var result = new List<ParsedEntry>();
        foreach (var row in rows)
        {
            var entry = NewEntry(range, book, row.Name, compounds, "language", "languages", null, null);
            entry.Raw.Add(new LabelledText("rarity", "\"" + row.Rarity + "\""));
            if (row.Text.Length > 0)
            {
                entry.Parts.Add(new LabelledText(row.Label, row.Text));
            }

            result.Add(entry);
        }

        return result;
    }
}
