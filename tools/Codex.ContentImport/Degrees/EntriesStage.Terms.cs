using System.Text.RegularExpressions;
using Codex.ContentImport.Pdf;

namespace Codex.ContentImport.Degrees;

public static partial class EntriesStage
{
    /// <summary>What the <c>terms</c> parser read in one range: the definitions (each opened by a bold term at a line start), the bold labels at line starts it did not take for a term (a degree, a
    /// requirements line), and the blocks before the first term or in another font, which are read past (a heading's lead sentence).</summary>
    public sealed record TermsScan(List<(string Term, List<Block> Blocks)> Definitions, int KnownLabels, int ReadPast, int ArtLabels = 0);

    private static readonly Regex TermActionIcon = new(@"^\[(?<icon>one-action|two-actions|three-actions|reaction|free-action)\]\s*", RegexOptions.CultureInvariant);

    private static readonly Regex TermTraits = new(@"^\((?<traits>[a-z][a-z ,'-]*)\)\s*", RegexOptions.CultureInvariant);

    /// <summary>
    /// The term a line opens with, or null: the bold run the line starts with (the layout's label, or a line that is bold throughout, which the label test leaves out when it is long), when it is not one of
    /// the labels an ability's own text has (a degree of success, a requirements, trigger or effect line).
    /// </summary>
    internal static string? TermAt(string line, LineInfo info)
    {
        // A line that is bold throughout (a term of several names that fills its line) may come as several bold runs, cut at its commas.
        var raw = info.Label.Length > 0 ? info.Label : info.AllBold ? SpanText.Normalize(line).Trim() : string.Empty;
        var label = SpanText.Normalize(raw).Trim().TrimEnd(':', '.').Trim();
        if (label.Length == 0 || raw.StartsWith("• ", StringComparison.Ordinal) || !SpanText.Normalize(line).TrimStart().StartsWith(SpanText.Normalize(raw).Trim(), StringComparison.Ordinal))
        {
            return null;
        }

        return KnownLabels.Contains(label.ToLowerInvariant()) ? string.Empty : label;
    }

    /// <summary>
    /// The independent count of a <c>terms</c> range: the body lines at their block's left edge that open with a bold run that is no label of an ability's text. Every definition opens with one, and no
    /// wrapped line of a definition does (they are set in), so the count must equal the definitions the scan found: a term the label test missed (one that fills its line, say) fails the run here.
    /// </summary>
    public static int BoldLineStarts(IReadOnlyList<Block> slice, bool artLabels)
    {
        // Every block of the range is looked at. A heading is read past by the scan and is bold by its font, so it is no term. A body block whose line details do not match its lines cannot be counted,
        // and a block of another role that the scan reads past (a lead in the rules font) must hold no bold line start: either would let a term go unseen by both counts, so it fails the run.
        var count = 0;
        foreach (var block in slice.Where(b => !(artLabels && IsArtLabel(b)) && b.Role is not ("section" or "entry-header" or "block-header")))
        {
            if (block.Info == null)
            {
                continue; // no bold run is known in it, so it opens no term for the scan either
            }

            if (block.Info.Count != block.Lines.Count)
            {
                throw new DegreesException($"Terms: a {block.Role} block on page {block.Page} has line details that do not match its lines, so its bold line starts cannot be counted.");
            }

            var starts = 0;
            for (var i = 0; i < block.Lines.Count; i++)
            {
                var info = block.Info[i];
                var first = SpanText.Normalize(info.AllBold ? block.Lines[i] : info.Label).Trim().TrimEnd('.', ':');
                if (info.Left - block.Left <= Indent && first.Length > 0 && !first.StartsWith('•') && !KnownLabels.Contains(first.ToLowerInvariant()))
                {
                    starts++;
                }
            }

            if (starts > 0 && block.Role != "body")
            {
                throw new DegreesException($"Terms: a {block.Role} block on page {block.Page} that the scan reads past opens {starts} line(s) with a bold run, which may be a term.");
            }

            count += starts;
        }

        return count;
    }

    /// <summary>
    /// Splits a range of the <c>terms</c> parser into its definitions. A definition opens at a body line whose bold run starts it (see <see cref="TermAt"/>) and runs to the next one, across blocks and columns;
    /// a block in another font (a heading, its lead sentence) ends the definition before it and is read past, as is body text before the first term. Each definition keeps its own lines as blocks, so the
    /// body reader can cut its paragraphs.
    /// </summary>
    public static TermsScan ScanTerms(IReadOnlyList<Block> slice, bool artLabels = false)
    {
        var definitions = new List<(string Term, List<Block> Blocks)>();
        var known = 0;
        var readPast = 0;
        var art = 0;
        var open = false;
        foreach (var block in slice)
        {
            if (artLabels && IsArtLabel(block))
            {
                art++; // a picture's caption between two columns of definitions: skipped, and the definition goes on after it
                continue;
            }

            if (block.Role != "body" || block.Info is not { } info || info.Count != block.Lines.Count)
            {
                readPast++;
                open = false;
                continue;
            }

            var from = 0;
            for (var i = 0; i < block.Lines.Count; i++)
            {
                var term = TermAt(block.Lines[i], info[i]);
                if (term == string.Empty)
                {
                    known++;
                }

                if (string.IsNullOrEmpty(term))
                {
                    continue;
                }

                if (i > from)
                {
                    AddLines(from, i);
                }

                definitions.Add((term, new List<Block>()));
                open = true;
                from = i;
            }

            if (from < block.Lines.Count)
            {
                AddLines(from, block.Lines.Count);
            }

            void AddLines(int start, int end)
            {
                var part = block with { Lines = block.Lines.Skip(start).Take(end - start).ToList(), Info = info.Skip(start).Take(end - start).ToList() };
                if (open)
                {
                    definitions[^1].Blocks.Add(part);
                }
                else
                {
                    readPast++; // body text before the first term
                }
            }
        }

        return new TermsScan(definitions, known, readPast, art);
    }

    /// <summary>
    /// The <c>terms</c> parser: one entry of the row's target type for each definition (see <see cref="ScanTerms"/>). The term is the name, its first letter in capitals. For a <c>creature-ability</c>, the
    /// action icon right after the term is its action cost and the parenthesis after that its traits, as a stat block prints them; the rest is the text, read as an action's is (a degree of success or a
    /// labelled line at a line start opens a part of its own).
    /// </summary>
    private static List<ParsedEntry> ParseTerms(TakenRange range, List<Block> slice, string book, HashSet<string> compounds)
    {
        var result = new List<ParsedEntry>();
        var ability = range.Row.Target == "creature-ability";
        foreach (var (term, blocks) in ScanTerms(slice, range.Row.ArtLabels).Definitions)
        {
            var name = Clean(term);
            name = char.ToUpperInvariant(name[0]) + name[1..];
            var entry = NewEntry(range, book, name, compounds);
            var first = blocks[0];
            var info = first.Info!;
            var rest = SpanText.Normalize(first.Lines[0]).TrimStart()[SpanText.Normalize(term).Length..].TrimStart().TrimStart('.', ':').TrimStart();
            var lines = first.Lines.ToList();
            var infos = info.ToList();
            if (ability)
            {
                // The icon and the traits may sit on the line under a term that fills its own line.
                if (rest.Length == 0 && lines.Count > 1)
                {
                    lines.RemoveAt(0);
                    infos.RemoveAt(0);
                    rest = SpanText.Normalize(lines[0]).Trim();
                }

                if (TermActionIcon.Match(rest) is { Success: true } icon)
                {
                    entry.Actions = Icons["[" + icon.Groups["icon"].Value + "]"].Actions;
                    rest = rest[icon.Length..];
                }

                if (TermTraits.Match(rest) is { Success: true } traits)
                {
                    entry.Traits.AddRange(traits.Groups["traits"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => t.ToLowerInvariant()));
                    rest = rest[traits.Length..];
                }
            }

            lines[0] = rest;
            infos[0] = infos[0] with { Label = string.Empty };
            ReadTermText(entry, blocks.Skip(1).Prepend(first with { Lines = lines, Info = infos }), compounds);
            if (entry.Parts.Count == 0)
            {
                throw new DegreesException($"Chapter {range.Row.Chapter}: definition number {result.Count + 1} (page {first.Page}) has no text after its term.");
            }

            result.Add(entry);
        }

        return result;
    }

    /// <summary>
    /// The text of one definition. The lines are set ragged with a hanging indent (a definition's wrapped lines are set in from the term's edge), so a short line ends no paragraph: a new one starts only at a
    /// line back at the edge, in capitals, after a line that ended a sentence. A degree of success or a
    /// labelled line (requirements, trigger, effect) opens a part of its own, at a line start or after a semicolon in the line, as an action's text does.
    /// </summary>
    private static void ReadTermText(ParsedEntry entry, IEnumerable<Block> blocks, HashSet<string> compounds)
    {
        var parts = new List<(string Label, System.Text.StringBuilder Text)>();
        void Start(string label) => parts.Add((label, new System.Text.StringBuilder()));
        foreach (var block in blocks)
        {
            for (var i = 0; i < block.Lines.Count; i++)
            {
                var info = block.Info![i];
                var text = SpanText.Normalize(block.Lines[i]).Trim();
                var label = SpanText.Normalize(info.Label).Trim().TrimEnd('.', ':').Trim();
                if (label.Length > 0 && KnownLabels.Contains(label.ToLowerInvariant()) && text.StartsWith(label, StringComparison.Ordinal))
                {
                    Start(label);
                    text = text[label.Length..].TrimStart('.', ':', ' ');
                }
                else if (parts.Count == 0 && info.Bold?.Select(b => SpanText.Normalize(b).Trim()).FirstOrDefault(b => KnownLabels.Contains(b.ToLowerInvariant()) && text.StartsWith(b + " ", StringComparison.Ordinal)) is { } lead)
                {
                    Start(lead); // a labelled line right after the term and its icon ("Requirements ...")
                    text = text[lead.Length..].TrimStart();
                }
                else if (parts.Count == 0 || (info.Left - block.Left <= Indent && text.Length > 0 && char.IsUpper(text[0]) && parts[^1].Text.ToString().TrimEnd() is { Length: > 0 } before && ".!?:".Contains(before[^1])))
                {
                    Start(string.Empty);
                }

                // A second label in the line, after a semicolon ("...; Effect ..."): the part is cut there.
                foreach (var run in (info.Bold ?? new List<string>()).Select(b => SpanText.Normalize(b).Trim()).Where(b => KnownLabels.Contains(b.ToLowerInvariant())).Distinct())
                {
                    // The label may end the line, its text going on in the next.
                    var marker = "; " + run;
                    var at = text.IndexOf(marker + " ", StringComparison.Ordinal);
                    if (at < 0 && text.EndsWith(marker, StringComparison.Ordinal))
                    {
                        at = text.Length - marker.Length;
                    }

                    if (at < 0)
                    {
                        continue;
                    }

                    JoinLine(parts[^1].Text, text[..(at + 1)], compounds);
                    Start(run);
                    text = text[Math.Min(text.Length, at + marker.Length)..].TrimStart();
                }

                JoinLine(parts[^1].Text, text, compounds);
            }
        }

        foreach (var (label, sb) in parts)
        {
            var text = Clean(sb.ToString()).TrimEnd(';', ' ');
            if (text.Length == 0)
            {
                continue;
            }

            var part = new LabelledText(label, text);
            if (label.Length == 0)
            {
                entry.Paragraphs.Add(text);
            }
            else
            {
                (DegreeNames.Contains(label.ToLowerInvariant()) ? entry.Degrees : entry.Fields).Add(part);
            }

            entry.Parts.Add(part);
        }
    }
}
