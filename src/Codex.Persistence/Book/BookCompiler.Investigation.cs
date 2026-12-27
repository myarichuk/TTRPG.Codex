using System.Text;
using Codex.Core.Book;

namespace Codex.Persistence;

/// <summary>
/// The Investigation (docs/BOOK_EXPORT.md 62): the World book with the campaign's mysteries in front. A mystery is a quest with clues
/// (<see cref="WikiMystery"/>); its chapter says what really happened, then what the party must work out and by which clues, then who is suspected.
/// <para>The tables and the clues beside the place they are in come with the quest in every template. They are the GM's plan: no reader but the GM
/// is ever given any, so to the party a mystery is a quest like the others.</para>
/// </summary>
public static partial class BookCompiler
{
    private static bool IsMystery(BookSource source, WikiPageDocument page) => source.Audience == BookAudience.Dm && page is { Kind: WikiPageKind.Quest, Mystery: not null };

    private static List<WikiPageDocument> Mysteries(Draft book)
    {
        // A page about a place or a character is printed as part of them, wherever they stand.
        var told = book.About.Values.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return [.. book.Source.Wiki.Where(p => IsMystery(book.Source, p) && !told.Contains(p.Id)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void Investigation(Draft book, WorldPlan world)
    {
        foreach (var page in world.Mysteries)
        {
            book.Add(BookSlots.ChapterSection(page.Id), () => page.Title, sb => PageAndLore(book, world, sb, 0, page));
        }
    }

    // A page's text. A mystery's tables, and a faction's, stand after the first secret, which is where a page says what is really going on; without one, after
    // the opening paragraph.
    private static void PageText(Draft book, StringBuilder sb, WikiPageDocument page)
    {
        Action? tables = IsMystery(book.Source, page) ? () => MysteryTables(book, sb, page.Mystery!) : HasPlans(book.Source, page) ? () => FactionTables(book, sb, page) : null;
        if (tables == null)
        {
            foreach (var text in Texts(page.Title, page.Body)) book.Text(sb, text);
        }
        else
        {
            var text = string.Join("\n\n", Texts(page.Title, page.Body));
            var at = AfterFirstSecret(text) ?? Lead(text);
            book.Text(sb, text[..at]);
            tables();
            book.Text(sb, text[at..]);
        }

        Stands(book, sb, [WikiChapter.Page(page.Id)]);
        CluesHere(book, sb, [WikiChapter.Page(page.Id)]);
    }

    private static int? AfterFirstSecret(string text)
    {
        var (at, inside) = (0, false);
        foreach (var line in text.Split('\n'))
        {
            at += line.Length + 1;
            if (line.Trim() == ":::dm") inside = true;
            else if (inside && line.Trim() == ":::") return Math.Min(at, text.Length);
        }

        return null;
    }

    private static void MysteryTables(Draft book, StringBuilder sb, WikiMystery mystery)
    {
        var labels = book.Labels;
        Table(book, sb, labels.Conclusions, [labels.Conclusion, labels.Clue, labels.Where, labels.LeadsTo], mystery.Conclusions.SelectMany(c =>
            // The conclusion is said once, beside its first clue; one nothing points to yet still has its row.
            c.Clues.DefaultIfEmpty(new MysteryClue()).Select((clue, i) => new[]
            {
                i == 0 && c.Text.Length > 0 ? "**" + Escape(c.Text) + "**" : string.Empty, Escape(clue.Text), Subject(book, clue.Where), i == 0 ? Subject(book, c.LeadsTo) : string.Empty
            })));
        Table(book, sb, labels.Suspects, [labels.Who, labels.Says, labels.InTruth],
            mystery.Suspects.Select(s => new[] { Subject(book, s.Who), Escape(s.Says), Escape(s.Truth) }).Where(r => r[0].Length > 0));
    }

    // A column nothing is written in is left out, and so is a table with no row.
    private static void Table(Draft book, StringBuilder sb, string title, string[] heads, IEnumerable<string[]> all)
    {
        var rows = all.ToList();
        if (rows.Count == 0) return;
        var columns = Enumerable.Range(0, heads.Length).Where(i => i == 0 || rows.Any(r => r[i].Length > 0)).ToList();
        string Line(IEnumerable<string> cells) => "| " + string.Join(" | ", cells) + " |";
        book.Text(sb, "{{glance,clues,wide\n**" + Escape(title) + "**\n\n" + string.Join('\n', rows.Select(r => Line(columns.Select(i => r[i])))
            .Prepend(Line(columns.Select(_ => ":---"))).Prepend(Line(columns.Select(i => Escape(heads[i]))))) + "\n}}");
    }

    // The clues to be found at an entry, in it, each with what it points to: whoever runs the place need not turn back to the table.
    private static void CluesHere(Draft book, StringBuilder sb, IEnumerable<string> keys)
    {
        var clues = keys.SelectMany(k => book.Clues[k]).ToList();
        if (clues.Count == 0) return;
        book.Text(sb, "{{note\n**" + Escape(book.Labels.CluesHere) + "**\n\n" + string.Join('\n', clues.Select(c => "- " + Escape(c.Clue.Text) + " ("
            + Link(c.Conclusion.Text.Length > 0 ? c.Conclusion.Text : c.Page.Title, BookSlots.WikiSubject(c.Page.Id)) + ")")) + "\n}}");
    }

    // What a key of a mystery is about, as a link to its entry; nothing for one that is gone.
    private static string Subject(Draft book, string key)
    {
        var source = book.Source;
        var id = key[(key.IndexOf(':') + 1)..];
        if (key == WikiMystery.Person(id)) return source.Actors.Any(a => a.Id == id) ? "[[actor:" + id + "]]" : string.Empty;
        if (key == WikiChapter.Place(id)) return source.Regions.Any(r => r.Id == id || r.Locations.Any(l => l.Id == id)) ? "[[place:" + id + "]]" : string.Empty;
        if (key == WikiChapter.Page(id)) return source.Wiki.FirstOrDefault(p => p.Id == id) is { } page ? Link(page.Title, BookSlots.WikiSubject(id)) : string.Empty;
        return key == WikiChapter.Encounter(id) && source.Prepared.FirstOrDefault(p => p.Id == id) is { } plan ? Link(plan.Name, BookSlots.EncounterSubject(id)) : string.Empty;
    }
}
