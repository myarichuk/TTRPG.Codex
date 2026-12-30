using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Persistence;

/// <summary>
/// A creature's traits and actions in the reader's language, read off its translated text (docs/ENTRY_CHANGES_DESIGN.md). A translation pack writes them only there: a heading for
/// each group, and under it every one with its name in bold. The groups come in the book's order; within one the rows are matched to the book's by the numbers they print, because a
/// translation may put them in another order.
/// </summary>
internal static partial class TranslatedRows
{
    /// <summary>The groups found, by the property the book keeps them in. A group that cannot be matched to the book's for certain is left out. One with another number of rows is
    /// given as the translation has it.</summary>
    /// <param name="book">The book's entry, whose text repeats the rows of <paramref name="groups"/>.</param>
    public static Dictionary<string, List<object>> Read(ContentEntry book, string? translated, IReadOnlyDictionary<string, List<IDictionary<string, object>>> groups)
    {
        var found = new Dictionary<string, List<object>>();
        if (string.IsNullOrEmpty(translated) || translated == book.Description) return found;
        var sections = Sections(translated);
        if (sections.Count != groups.Count) return found;

        var inOrder = groups.OrderBy(g => book.Description!.IndexOf("**" + Text(g.Value[0], "name"), StringComparison.Ordinal)).ToList();
        foreach (var ((key, rows), section) in inOrder.Zip(sections))
        {
            if (rows.Count != section.Count) found[key] = section.Select(s => (object)new Dictionary<string, object> { ["name"] = s.Name, ["description"] = s.Text }).ToList();
            else if (Match(rows, section) is { } order)
            {
                found[key] = rows.Select((row, i) => (object)new Dictionary<string, object>(row) { ["name"] = section[order[i]].Name, ["description"] = section[order[i]].Text }).ToList();
            }
        }

        return found;
    }

    private static List<List<(string Name, string Text)>> Sections(string text)
    {
        var sections = new List<List<(string Name, string Text)>>();
        // Where the names are bold and italic, what is only bold is a line inside a row (a spell list's "At will").
        var italic = ItalicName().IsMatch(text);
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (Heading().IsMatch(line)) sections.Add([]);
            else if (sections.Count == 0) continue;
            else if (RowStart().Match(line) is { Success: true } start && (!italic || start.Groups["open"].Value != "**")) sections[^1].Add((start.Groups["name"].Value.Trim(), start.Groups["text"].Value));
            else if (sections[^1].Count > 0) sections[^1][^1] = (sections[^1][^1].Name, sections[^1][^1].Text + "\n" + (line.StartsWith("- ", StringComparison.Ordinal) ? line[2..] : line));
        }

        return sections.Where(s => s.Count > 0).Select(s => s.Select(r => (r.Name, r.Text.Trim())).ToList()).ToList();
    }

    /// <summary>For each of the book's rows, which of the translation's it is: the one in its place when both print the same numbers, else the only other one that does, else the one
    /// left over. Null when more than one is left.</summary>
    private static int[]? Match(List<IDictionary<string, object>> rows, List<(string Name, string Text)> section)
    {
        var book = rows.Select(r => Numbers(Text(r, "description"))).ToList();
        var shown = section.Select(s => Numbers(s.Text)).ToList();
        var order = Enumerable.Range(0, rows.Count).Select(i => book[i] == shown[i] ? i : -1).ToArray();
        for (var i = 0; i < order.Length; i++)
        {
            if (order[i] >= 0) continue;
            var same = Free().Where(j => shown[j] == book[i]).Take(2).ToList();
            if (same.Count == 1) order[i] = same[0];
        }

        if (order.Count(o => o < 0) == 1) order[Array.IndexOf(order, -1)] = Free().Single();
        return order.Contains(-1) ? null : order;

        List<int> Free() => Enumerable.Range(0, order.Length).Except(order).ToList();
    }

    private static string Numbers(string text) => string.Join(' ', Digits().Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal));

    private static string Text(IDictionary<string, object> row, string key) => row.TryGetValue(key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;

    [GeneratedRegex(@"^#{2,5}\s+\S")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*(?<open>\*\*\*|\*\*_|\*\*)(?=\S)(?<name>.+?)\.?\s*(?:\*\*\*|_\*\*|\*\*)\s*(?<text>.*)$")]
    private static partial Regex RowStart();

    [GeneratedRegex(@"^\s*(?:\*\*_|\*\*\*)", RegexOptions.Multiline)]
    private static partial Regex ItalicName();

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();
}
