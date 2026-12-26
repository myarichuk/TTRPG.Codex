using System.Text;
using System.Text.RegularExpressions;
using Codex.Core.Book;

namespace Codex.Persistence;

/// <summary>What of an edited chapter has no place in the new template: a chapter of the GM's own, after what followed <paramref name="From"/>.</summary>
public sealed record BookDraftKept(string From, string Title, string Text);

/// <summary>The chapters of a new template with the GM's edits in them, by section, and what found no place there.</summary>
public sealed record BookDraftCarried(IReadOnlyDictionary<string, string> Texts, IReadOnlyList<BookDraftKept> Kept);

/// <summary>
/// Another template for a book the GM has edited (docs/BOOK_EXPORT.md 57): the same entries stand in other chapters, so the edits go after them. An
/// entry is known by its key, which no template changes. An entry the GM rewrote replaces the generated one wherever that is now, its headings moved
/// to the level it has there; one the GM deleted is deleted there; a chapter's own opening goes to the chapter of the same name. Whatever has no
/// place (an entry the campaign no longer has, the opening of a chapter the template lacks) is handed back to be kept in a chapter of its own.
/// Nothing the GM wrote is dropped.
/// </summary>
public static class BookDraftCarry
{
    private static readonly Regex ChapterBlock = new(@"\A\s*\{\{chapter,[^\n]*\n(?<inside>.*?)\n\}\}[ \t]*(\n|\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex ArtBlock = new(@"\{\{chapter-art\n.*?\n\}\}", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    private static readonly Regex Contents = new(@"\{\{toc[^\n]*\n.*?\n\}\}", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    public static BookDraftCarried Into(IEnumerable<BookDraftChapter> edited, IReadOnlyList<BookDraftGenerated> now)
    {
        var units = now.ToDictionary(g => g.Section, g => (BookDraftMerge.Split(g.Markdown) ?? [new BookDraftUnit(string.Empty, g.Markdown)]).ToList(), StringComparer.Ordinal);
        var kept = new List<BookDraftKept>();
        var changed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var chapter in edited)
        {
            var mine = BookDraftMerge.Split(chapter.Markdown);
            var was = BookDraftMerge.Split(chapter.Base);
            if (mine == null || was == null)
            {
                // An entry is there twice: which one is meant cannot be told, so the chapter is kept as it is.
                kept.Add(new BookDraftKept(chapter.Section, chapter.Title, Opened(chapter.Markdown)));
                continue;
            }

            var before = was.ToDictionary(u => u.Id, u => u.Text, StringComparer.Ordinal);
            var left = new StringBuilder();
            foreach (var unit in mine)
            {
                if (before.TryGetValue(unit.Id, out var old) && BookDraftMerge.Normal(old) == BookDraftMerge.Normal(unit.Text)) continue;
                if (unit.Id.Length == 0)
                {
                    // A region is a chapter of its own in one template and an entry in another: its opening is the same text in both.
                    if (RegionKey(chapter.Section) is { } region && !units.ContainsKey(chapter.Section) && Find(units, "e-" + region) is { } entry)
                    {
                        var list = units[entry.Section];
                        list[entry.Index] = new BookDraftUnit("e-" + region, string.Join('\n', list[entry.Index].Text.Split('\n').Take(2)) + "\n\n" + Ended(Opened(unit.Text).Trim('\n')));
                        changed.Add(entry.Section);
                    }
                    else if (units.TryGetValue(chapter.Section, out var same) && same[0].Id.Length == 0)
                    {
                        same[0] = new BookDraftUnit(string.Empty, Ended(Listed(unit.Text, same[0].Text)));
                        changed.Add(chapter.Section);
                    }
                    else if (BookDraftMerge.Normal(Opened(unit.Text)) is { Length: > 0 } text && text != BookDraftMerge.Normal(Opened(old ?? string.Empty)))
                    {
                        left.Append(Opened(unit.Text).Trim('\n')).Append("\n\n");
                    }

                    continue;
                }

                if (Find(units, unit.Id) is { } at)
                {
                    var list = units[at.Section];
                    list[at.Index] = new BookDraftUnit(unit.Id, Ended(Leveled(unit.Text, Level(list[at.Index].Text))));
                    changed.Add(at.Section);
                }
                else if (unit.Id.StartsWith("e-", StringComparison.Ordinal) && units.TryGetValue(BookSlots.RegionSectionPrefix + unit.Id[2..], out var chapterOf) && chapterOf[0].Id.Length == 0)
                {
                    var words = string.Join('\n', unit.Text.Split('\n').Skip(1).SkipWhile(l => string.IsNullOrWhiteSpace(l) || l.StartsWith('#'))).Trim('\n');
                    if (words.Length == 0) continue;
                    chapterOf[0] = new BookDraftUnit(string.Empty, Ended(chapterOf[0].Text) + words + "\n\n");
                    changed.Add(BookSlots.RegionSectionPrefix + unit.Id[2..]);
                }
                else
                {
                    // Without its marker: the entry is not the campaign's any more, and what links to it would find it twice if it came back.
                    left.Append(unit.Text[(unit.Text.IndexOf('\n') + 1)..].Trim('\n')).Append("\n\n");
                }
            }

            // Deleted by the GM: not brought back by moving house.
            foreach (var gone in was.Where(u => u.Id.Length > 0 && mine.All(m => m.Id != u.Id)))
            {
                if (Find(units, gone.Id) is not { } at) continue;
                units[at.Section].RemoveAt(at.Index);
                changed.Add(at.Section);
            }

            if (left.Length > 0) kept.Add(new BookDraftKept(chapter.Section, chapter.Title, left.ToString()));
        }

        return new BookDraftCarried(changed.ToDictionary(s => s, s => BookDraftMerge.Join(units[s].Select(u => u.Text)), StringComparer.Ordinal), kept);
    }

    private static (string Section, int Index)? Find(Dictionary<string, List<BookDraftUnit>> units, string id)
    {
        foreach (var (section, list) in units)
        {
            var index = list.FindIndex(u => u.Id == id);
            if (index >= 0) return (section, index);
        }

        return null;
    }

    private static string? RegionKey(string section) =>
        section.StartsWith(BookSlots.RegionSectionPrefix, StringComparison.Ordinal) ? section[BookSlots.RegionSectionPrefix.Length..] : null;

    // The front pages as the GM has them, around the contents of the book as it is now: the old contents lead to chapters that are gone.
    private static string Listed(string mine, string now) =>
        Contents.Match(now) is { Success: true } list && Contents.IsMatch(mine) ? Contents.Replace(mine, _ => list.Value, 1) : mine;

    private static string Ended(string text) => text.TrimEnd('\n') + "\n\n";

    // A chapter's text without the block its title is in and its picture: what is kept gets a chapter block of its own.
    private static string Opened(string text) => ArtBlock.Replace(ChapterBlock.Replace(text.ReplaceLineEndings("\n"), string.Empty, 1), string.Empty);

    private static int Level(string unit)
    {
        var heading = unit.Split('\n').FirstOrDefault(l => l.StartsWith('#'));
        return heading == null ? 0 : heading.TakeWhile(c => c == '#').Count();
    }

    // The entry's headings moved together, so its own is at the level the entry has now.
    private static string Leveled(string text, int level)
    {
        var by = Level(text) is var was && was > 0 && level > 0 ? level - was : 0;
        if (by == 0) return text;
        var lines = text.Split('\n');
        var fenced = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart();
            if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) fenced = !fenced;
            if (fenced || !lines[i].StartsWith('#')) continue;
            var marks = lines[i].TakeWhile(c => c == '#').Count();
            if (marks > 6 || marks < lines[i].Length && lines[i][marks] is not (' ' or '\t')) continue;
            lines[i] = new string('#', Math.Clamp(marks + by, 1, 6)) + lines[i][marks..];
        }

        return string.Join('\n', lines);
    }
}
