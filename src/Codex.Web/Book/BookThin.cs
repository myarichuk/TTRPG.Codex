using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Codex.Core.Book;
using Codex.Localization;
using Codex.Persistence;

namespace Codex.Web.Book;

/// <summary>Something the draft could say more about (docs/BOOK_EXPORT.md 58).</summary>
/// <param name="Key">What is remembered when the GM says it is fine: the entry or part, and its text now, so a changed text is looked at again.</param>
/// <param name="Kind">An entry that says little (<c>place</c>, <c>person</c>, <c>quest</c>, <c>faction</c>), or a part a published adventure has and this
/// book lacks (<c>background</c>, <c>hooks</c>, <c>opening</c>). It is also the ask the AI is sent (<see cref="BookEditPrompts.Writes"/>).</param>
/// <param name="From">Where the text it is about starts in the chapter; <paramref name="To"/>: where it ends.</param>
/// <param name="Words">How many words it has now.</param>
/// <param name="Insert">What "Write it myself" puts at the end of that text: the part's heading; empty for an entry, which has one.</param>
public sealed record BookThinMark(string Key, string Kind, string Section, string Label, int From, int To, int Words, string Insert)
{
    public bool IsPart => Kind is "background" or "hooks" or "opening";
}

/// <summary>
/// What in a draft seems too thin beside a published adventure: entries the rest of the book leans on that say next to nothing, and the connecting
/// parts nobody wrote. Read from the draft's own text, so what the GM or the AI wrote into the book counts. A person or place nothing else names is
/// left alone, however short: it is a name on a signpost, not a gap.
/// </summary>
public static partial class BookThin
{
    /// <summary>Fewer words than this is thin, by the kind of entry.</summary>
    private static readonly IReadOnlyDictionary<string, int> Enough = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["place"] = 40, ["person"] = 25, ["quest"] = 30, ["faction"] = 25
    };

    private const string Overview = "overview";

    [GeneratedRegex(@"\]\(#(?<id>e-[A-Za-z0-9_-]{1,120})\)", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Link();

    [GeneratedRegex(@"!\[[^\]\n]*\]\([^)\n]*\)|\]\([^)\n]*\)|\{\{[^\s{}]*(?:\}\})?", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex NotWords();

    [GeneratedRegex(@"\p{L}[\p{L}\p{Mn}\p{Nd}'’״׳""-]*", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Word();

    /// <summary>The marks of a draft, the parts first, then the entries, the one most of the book leans on first.</summary>
    /// <param name="entries">The entries of the edition as the campaign makes them now: what each marker is about.</param>
    /// <param name="fine">The keys the GM said are fine.</param>
    public static IReadOnlyList<BookThinMark> Find(IReadOnlyList<BookDraftChapterView> chapters, IReadOnlyList<BookEntryPosition> entries, BookSource source, string language,
        IReadOnlyCollection<string> fine)
    {
        var kinds = new Dictionary<string, (string Kind, int Level)>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (KindOf(entry, source) is { } kind) kinds.TryAdd("e-" + entry.SlotKey, (kind, entry.Level));
        }

        var units = new List<(BookDraftChapterView Chapter, BookDraftUnit Unit, int From)>();
        foreach (var chapter in chapters.Where(c => c.Section != BookDraftWriter.Front && !c.Gone))
        {
            var at = 0;
            foreach (var unit in BookDraftMerge.Split(chapter.Markdown) ?? [])
            {
                units.Add((chapter, unit, at));
                at += unit.Text.Length;
            }
        }

        var named = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, unit, _) in units)
        {
            foreach (var id in Link().Matches(unit.Text).Select(m => m.Groups["id"].Value).Distinct().Where(id => id != unit.Id)) named[id] = named.GetValueOrDefault(id) + 1;
        }

        var parts = new List<BookThinMark>();
        var thin = new List<(BookThinMark Mark, int Leans)>();
        for (var i = 0; i < units.Count; i++)
        {
            var (chapter, unit, from) = units[i];
            if (unit.Id.Length == 0)
            {
                parts.AddRange(Parts(chapter, unit.Text, source.Audience == BookAudience.Dm, language));
                continue;
            }

            if (!kinds.TryGetValue(unit.Id, out var about)) continue;
            // What stands inside a place leans on it as much as what names it.
            var holds = i + 1 < units.Count && units[i + 1].Chapter == chapter && Level(units[i + 1].Unit.Text) > Level(unit.Text) ? 1 : 0;
            var leans = named.GetValueOrDefault(unit.Id) + holds + (about.Kind == "quest" ? 1 : 0);
            var words = Count(unit.Text);
            if (leans == 0 || words >= Enough[about.Kind]) continue;
            thin.Add((new BookThinMark(KeyOf(unit.Id, unit.Text), about.Kind, chapter.Section, HeadingOf(unit.Text) ?? chapter.Title, from, from + unit.Text.Length, words, string.Empty), leans));
        }

        return [.. parts.Concat(thin.OrderByDescending(t => t.Leans).ThenBy(t => t.Mark.Words).Select(t => t.Mark)).Where(m => !fine.Contains(m.Key))];
    }

    // The introduction's missing parts, and a region's chapter that opens straight on its first heading.
    private static IEnumerable<BookThinMark> Parts(BookDraftChapterView chapter, string opening, bool dm, string language)
    {
        if (chapter.Section.StartsWith(BookSlots.RegionSectionPrefix, StringComparison.Ordinal))
        {
            if (Count(opening) == 0) yield return new BookThinMark(KeyOf("opening/" + chapter.Section, string.Empty), "opening", chapter.Section, chapter.Title, 0, opening.Length, 0, string.Empty);
            yield break;
        }

        if (chapter.Section != Overview) yield break;
        var words = Localizer.For(language);
        // Hooks are what the GM draws the players in with: the players' own book has none.
        foreach (var part in dm ? new[] { "background", "hooks" } : ["background"])
        {
            string label = words["Campaign.Book.Part." + part];
            var there = Under(chapter.Markdown, label);
            if (there is { Words: > 0 }) continue;
            // Written at the end of the introduction's own text, or under its heading when that is there with nothing under it.
            yield return there is { } heading
                ? new BookThinMark(KeyOf(part, string.Empty), part, chapter.Section, label, heading.From, heading.To, 0, string.Empty)
                : new BookThinMark(KeyOf(part, string.Empty), part, chapter.Section, label, 0, opening.Length, 0, "## " + label + "\n\n");
        }
    }

    // The heading's line and how many words stand under it, those under smaller headings of its own too; null when there is no such heading.
    private static (int From, int To, int Words)? Under(string markdown, string heading)
    {
        var lines = markdown.Split('\n');
        var at = Array.FindIndex(lines, l => l.StartsWith('#') && string.Equals(l.TrimStart('#').Trim(), heading, StringComparison.CurrentCultureIgnoreCase));
        if (at < 0) return null;
        var from = lines.Take(at).Sum(l => l.Length + 1);
        var level = Level(lines[at]);
        var under = lines.Skip(at + 1).TakeWhile(l => !l.StartsWith('#') || Level(l) > level);
        return (from, Math.Min(markdown.Length, from + lines[at].Length + 1), Count(string.Join('\n', under)));
    }

    /// <summary>The words of a draft text: not its headings, its blocks' names, its pictures or where its links lead.</summary>
    public static int Count(string markdown) =>
        Word().Count(NotWords().Replace(string.Join('\n', markdown.Split('\n').Where(l => !l.TrimStart().StartsWith('#'))), " "));

    private static string? KindOf(BookEntryPosition entry, BookSource source) => entry.Kind switch
    {
        "location" => "place",
        "portrait" => source.Actors.FirstOrDefault(a => a.Id == entry.Owner) is { Kind: Codex.Runtime.ActorKind.NonPlayerCharacter } ? "person" : null,
        "wiki" => source.Wiki.FirstOrDefault(p => p.Id == entry.Owner)?.Kind switch
        {
            WikiPageKind.Quest => "quest", WikiPageKind.Faction => "faction", WikiPageKind.Person => "person",
            WikiPageKind.Place => "place", _ => null
        },
        _ => null
    };

    // The heading right under its marker. An entry that opens its chapter has none: the chapter's title is its name.
    private static string? HeadingOf(string unit) =>
        unit.Split('\n').Skip(1).FirstOrDefault(l => l.Trim().Length > 0)?.StartsWith('#') == true ? BookChecks.Headings(BookDraftEdits.Bare(unit)).FirstOrDefault() : null;

    private static int Level(string unit) => unit.StartsWith("{{entry", StringComparison.Ordinal) && HeadingOf(unit) == null ? 1
        : unit.Split('\n').FirstOrDefault(l => l.StartsWith('#'))?.TakeWhile(c => c == '#').Count() ?? 0;

    private static string KeyOf(string about, string text) =>
        about + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(BookDraftMerge.Normal(text))), 0, 6).ToLowerInvariant();

    /// <summary>What the model reads to write more of a mark: the entries that name it and the ones it names, or for a missing part the whole book from its
    /// start, each with every secret, picture and marker left out (<see cref="BookDraftEdits.Bare"/>) and never longer than <see cref="MaxContext"/>.</summary>
    public static string Context(IReadOnlyList<BookDraftChapterView> chapters, string section, int from, int to, string kind)
    {
        var units = chapters.Where(c => c.Section != BookDraftWriter.Front && !c.Gone)
            .SelectMany(c => (BookDraftMerge.Split(c.Markdown) ?? []).Select(u => (c.Section, Unit: u))).ToList();
        var mine = chapters.First(c => c.Section == section).Markdown[from..to];
        var id = BookDraftMerge.EntryId(mine.Split('\n')[0]);
        var links = Link().Matches(mine).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
        var about = kind == "opening" ? units.Where(u => u.Section == section)
            : id == null ? units
            : units.Where(u => u.Unit.Id != id && (links.Contains(u.Unit.Id) || u.Unit.Text.Contains("](#" + id + ")", StringComparison.Ordinal) || u.Unit.Id.Length == 0 && u.Section == Overview));
        var sb = new StringBuilder();
        foreach (var (_, unit) in about)
        {
            if (unit.Text == mine) continue;
            // Its links are plain words here: the model may write none of them.
            var text = Regex.Replace(BookDraftEdits.Bare(unit.Text), @"\[([^\]\n]*)\]\(#[^)\n]*\)", "$1", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Trim();
            if (text.Length == 0) continue;
            if (sb.Length + text.Length > MaxContext) break;
            sb.Append(text).Append("\n\n");
        }

        return sb.ToString().TrimEnd();
    }

    public const int MaxContext = 12_000;
}
