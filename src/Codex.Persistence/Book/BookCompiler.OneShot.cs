using System.Text;
using Codex.Core.Book;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// The one-shot (docs/BOOK_EXPORT.md 60): a short book to run one evening from. The introduction says what is going on and has every scene in one
/// table; then come the scenes, each place with its people, its fights and, in the GM's edition, the numbers of what is fought there. Nothing is
/// sent to an appendix. What stands where is <see cref="WorldPlan"/>'s, as in the World book, so the party's edition gives away no more than it does there.
/// </summary>
public static partial class BookCompiler
{
    private static void OneShot(Draft book)
    {
        var (source, labels) = (book.Source, book.Labels);
        var world = book.World = new WorldPlan(book);
        var regions = source.Regions.Where(r => Size(book, sb => Region(book, world, sb, 2, r, goingOn: false)) > 0).ToList();
        var told = book.About.Values.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var afoot = source.Wiki.Where(p => p.Kind is WikiPageKind.Quest or WikiPageKind.Faction && !told.Contains(p.Id))
            .OrderBy(p => p.Kind == WikiPageKind.Quest ? 0 : 1).ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        var lore = world.FactsOf(WorldPlan.Nowhere);
        var longLore = Size(book, sb => Lore(book, sb, lore)) >= Slight;
        var longStory = Size(book, sb => Sessions(book, sb)) >= Slight;

        book.Add("overview", () => labels.Overview, sb =>
        {
            Opening(book, sb);
            Introduction(book, sb, regions);
            if (afoot.Count > 0) Titled(sb, labels.GoingOn, "afoot");
            foreach (var page in afoot) PageAndLore(book, world, sb, 3, page);
            Glance(book, world, sb, regions);
            if (!longLore && lore.Count > 0)
            {
                Titled(sb, labels.Lore, "lore");
                Lore(book, sb, lore);
            }

            if (!longStory && source.Sessions.Count > 0)
            {
                Titled(sb, labels.Chronicle, "chronicle");
                Sessions(book, sb, 3);
            }
        });

        // Everything there is to run, in the order the places have in the campaign. One region gives the chapter its name.
        var one = world.Scene;
        book.Add(one != null ? BookSlots.RegionSection(one.Id) : "gazetteer", () => one?.Name ?? labels.Scenes, sb =>
        {
            foreach (var region in regions)
            {
                if (one == null) book.Group(sb, 2, region.Name, BookEntryPosition.Region, region.Id, BookSlots.RegionSubject(region.Id));
                Region(book, world, sb, one == null ? 3 : 2, region, goingOn: false);
            }

            Encounters(book, sb, 2, "gazetteer", world.EncountersAt(WorldPlan.Nowhere));
            var people = world.PeopleAt(WorldPlan.Nowhere);
            if (people.Count > 0) book.Group(sb, 2, labels.People, BookEntryPosition.Group, "gazetteer/people", BookSlots.GroupSubject("gazetteer", "people"));
            foreach (var person in people) PersonAndLore(book, world, sb, 3, person);

            // Under the numbers they are for: a chapter of its own would be a page of small print at the end of a short book.
            if (source.Credits?.Invoke(book.Language) is not { Count: > 0 } credits) return;
            book.Group(sb, 2, labels.Credits, BookEntryPosition.Group, "gazetteer/credits", BookSlots.GroupSubject("gazetteer", "credits"));
            book.Text(sb, "{{small-print\n" + string.Join("\n\n", credits.Select(Escape)) + "\n}}");
        });

        book.Add("pages", () => labels.Pages, sb => Pages(book, sb, 2, "pages", source.Wiki.Where(p => world.HomeOf(p) == null && !afoot.Contains(p)),
            page => Lore(book, sb, world.FactsOf(WorldPlan.Key(page)))));
        if (longLore) book.Add("lore", () => labels.Lore, sb => Lore(book, sb, lore));
        if (longStory) book.Add("chronicle", () => labels.Chronicle, sb => Sessions(book, sb));
        book.Add("homebrew", () => labels.Homebrew, sb => Homebrew(book, sb));

        void Titled(StringBuilder sb, string label, string group) => book.Group(sb, 2, label, BookEntryPosition.Group, "overview/" + group, BookSlots.GroupSubject("overview", group));
    }

    // The scenes in one table, in the order they are in the book: where, who is met there, and what is prepared for it. Not in a player's own copy,
    // for the reason the introduction's paragraph is not.
    private static void Glance(Draft book, WorldPlan world, StringBuilder sb, IReadOnlyList<RegionDocument> regions)
    {
        var labels = book.Labels;
        if (book.Source.OwnedActorIds.Count > 0) return;
        var rows = new List<(string Where, string Who, string Fights)>();
        foreach (var region in regions)
        {
            foreach (var place in world.PlacesUnder(region, null)) Under(region, place);
            Row("[[place:" + region.Id + "]]", region.Id);
        }

        Row(Escape(labels.Elsewhere), WorldPlan.Nowhere);
        // One scene is no table: the book is that scene.
        if (rows.Count < 2) return;
        var fights = rows.Any(r => r.Fights.Length > 0);
        book.Group(sb, 2, labels.Glance, BookEntryPosition.Group, "overview/glance", BookSlots.GroupSubject("overview", "glance"));
        string Line(string where, string who, string what) => "| " + where + " | " + who + (fights ? " | " + what : string.Empty) + " |";
        book.Text(sb, string.Join('\n', rows.Select(r => Line(r.Where, r.Who, r.Fights))
            .Prepend(fights ? "|:---|:---|:---|" : "|:---|:---|").Prepend(Line(Escape(labels.Where), Escape(labels.Who), Escape(labels.Encounters)))));

        void Under(RegionDocument region, LocationDocument place)
        {
            Row("[[place:" + place.Id + "]]", place.Id);
            foreach (var child in world.PlacesUnder(region, place)) Under(region, child);
        }

        void Row(string where, string home)
        {
            var who = world.PeopleAt(home).Select(p => p.Name == p.Actor.Name ? "[[actor:" + p.Actor.Id + "]]" : Escape(p.Name));
            var plans = world.EncountersAt(home).Select(p => Link(p.Name, BookSlots.EncounterSubject(p.Id)));
            var row = (where, string.Join(", ", who), string.Join(", ", plans));
            if (row.Item2.Length + row.Item3.Length > 0) rows.Add(row);
        }
    }

    // What is fought in an encounter, each once in the book: beside the first encounter that has it, and linked from the others.
    private static void Numbers(Draft book, StringBuilder sb, int level, PreparedEncounterDocument plan)
    {
        foreach (var line in plan.Lines.Where(l => string.IsNullOrEmpty(l.ActorId)))
        {
            if (Brewed(book.Source, line) is { } own)
            {
                if (book.Printed.Add(BookSlots.HomebrewSubject(own.Id))) Homebrew(book, sb, level, own);
            }
            else if (Packed(book.Source, line) is { } pack && BookSlots.CreatureSubject(pack.Type, pack.Id) is var subject && book.Printed.Add(subject))
            {
                // Its numbers only (the draft's writer puts them here): a pack's description of a creature is often the same stat block again, as prose.
                book.Head(sb, level, pack.In(book.Language).Name, BookEntryPosition.Creature, pack.Id, pack.Type, subject: subject);
            }
        }
    }
}
