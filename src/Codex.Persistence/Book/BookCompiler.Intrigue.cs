using System.Text;
using Codex.Core.Book;

namespace Codex.Persistence;

/// <summary>
/// The Intrigue (docs/BOOK_EXPORT.md 64): the World book with the factions in front, in one chapter. It opens with what each of them wants and hides
/// and whom it holds something over; then comes each faction with its people, who are listed by name at the place they are found.
/// <para>The aims, the people and the ties (<see cref="WikiFaction"/>) are the GM's plan and are printed with the faction in every template, never for
/// another reader: the party's Intrigue has the pages of the factions they know, and everyone stands where they are found.</para>
/// </summary>
public static partial class BookCompiler
{
    private static bool HasPlans(BookSource source, WikiPageDocument page) => source.Audience == BookAudience.Dm && page is { Kind: WikiPageKind.Faction, Faction: not null };

    private static List<WikiPageDocument> Factions(Draft book)
    {
        // A page about a place or a character is printed as part of them, wherever they stand.
        var told = book.About.Values.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return [.. book.Source.Wiki.Where(p => p.Kind == WikiPageKind.Faction && !told.Contains(p.Id)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void Intrigue(Draft book, WorldPlan world)
    {
        var labels = book.Labels;
        book.Add("factions", () => labels.Factions, sb =>
        {
            var rows = world.Factions.Where(p => HasPlans(book.Source, p)).Select(p => new[]
            {
                Subject(book, WikiChapter.Page(p.Id)), Escape(p.Faction!.Wants), Escape(p.Faction.Hides),
                string.Join(", ", p.Faction.Ties.Where(t => t.Holds.Length > 0).Select(t => Subject(book, t.With)).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal))
            }).Where(r => r.Skip(1).Any(cell => cell.Length > 0)).ToList();
            // One faction is no table: its own entry says it.
            book.FactionsTold = rows.Count > 1;
            if (book.FactionsTold) Table(book, sb, labels.WhoWants, [labels.Who, labels.Wants, labels.Hides, labels.HoldsOver], rows);
            foreach (var faction in world.Factions)
            {
                PageAndLore(book, world, sb, 2, faction);
                foreach (var (person, page) in world.MembersOf(faction))
                {
                    if (person is { } one) PersonAndLore(book, world, sb, 3, one);
                    else PageAndLore(book, world, sb, 3, page!);
                }
            }
        });
    }

    // The faction itself and its people, then how it stands with the others.
    private static void FactionTables(Draft book, StringBuilder sb, WikiPageDocument page)
    {
        var (labels, faction) = (book.Labels, page.Faction!);
        var rows = faction.People.Select(m => new[] { Subject(book, m.Who), Escape(m.Role), Escape(m.Wants), Escape(m.Hides), book.World?.FoundAt(m.Who) is { Length: > 0 } at ? "[[place:" + at + "]]" : string.Empty })
            .Where(r => r[0].Length > 0);
        // On its own it is a line of the table the chapter opens with, once more.
        if (faction.Wants.Length + faction.Hides.Length > 0 && !(book.FactionsTold && faction.People.Count == 0)) rows = rows.Prepend(["**" + Escape(page.Title) + "**", string.Empty, Escape(faction.Wants), Escape(faction.Hides), string.Empty]);
        Table(book, sb, labels.WhoWants, [labels.Who, labels.Role, labels.Wants, labels.Hides, labels.Where], rows);
        Table(book, sb, labels.Ties, [labels.Who, labels.Stands, labels.HoldsOver], faction.Ties.Select(t => new[] { Subject(book, t.With), Escape(t.Stands), Escape(t.Holds) }).Where(r => r[0].Length > 0));
    }

    // What the factions' plans say of someone, at their own entry: whoever plays them need not turn back to the tables. Their part in the faction they
    // are printed with is in the table just above.
    private static void Stands(Draft book, StringBuilder sb, IEnumerable<string> keys)
    {
        var labels = book.Labels;
        var lines = keys.SelectMany(k => book.Stands[k].Where(s => s.Member == null || book.World?.FactionOf(k) != s.Page.Id)).Select(s =>
        {
            var said = s.Member is { } member
                ? new[] { Escape(member.Role), Named(labels.Wants, member.Wants), Named(labels.Hides, member.Hides) }
                : [Named(labels.HoldsOver, s.Holds)];
            return string.Join(" · ", said.Where(p => p.Length > 0).Prepend("- " + Link(s.Page.Title, BookSlots.WikiSubject(s.Page.Id))));
        }).ToList();
        if (lines.Count > 0) book.Text(sb, "{{note\n**" + Escape(labels.Ties) + "**\n\n" + string.Join('\n', lines) + "\n}}");

        static string Named(string label, string text) => text.Length == 0 ? string.Empty : "**" + Escape(label) + ":** " + Escape(text);
    }

    private static void FoundHere(Draft book, StringBuilder sb, WorldPlan world, string home)
    {
        var found = world.ElsewhereFrom(home).Select(k => Subject(book, k)).Where(s => s.Length > 0).ToList();
        if (found.Count > 0) book.Text(sb, "**" + Escape(book.Labels.FoundHere) + ":** " + string.Join(", ", found));
    }
}
