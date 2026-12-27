using System;
using System.Collections.Generic;
using System.Linq;
using Codex.Core;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Book;
using Newtonsoft.Json;
using Xunit;

namespace Codex.Tests;

/// <summary>The Intrigue (docs/BOOK_EXPORT.md 64): the factions first, each with its people, and their aims and ties nowhere in the party's book.</summary>
public class BookIntrigueTests
{
    private static WikiPageDocument Page(string id, string title, WikiPageKind kind, string body, WikiFaction? faction = null) => new() { Id = id, Title = title, Slug = id, Kind = kind, Body = body, Faction = faction };

    private static ActorDocument Actor(string id, string name, string biography) =>
        new() { Id = id, Name = name, Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Biography = biography };

    private static WikiFaction Guild() => new()
    {
        Wants = "The tolls | all of them", Hides = "Sank the ferry",
        People =
        [
            new FactionMember { Who = "actor:a1", Role = "Treasurer", Wants = "Out", Hides = "Skims the tolls" }, new FactionMember { Who = "page:w3", Role = "Chaplain" }, new FactionMember { Who = "actor:gone", Role = "Left" }
        ],
        Ties = [new FactionTie { With = "page:w2", Stands = "Rivals", Holds = "The forged ledger" }, new FactionTie { With = "actor:a2", Holds = "His debts" }, new FactionTie { With = "page:gone", Stands = "Lost" }]
    };

    private static BookSource Bay(string template = BookTemplates.Intrigue, BookAudience audience = BookAudience.Dm, bool plans = true) => new(
        audience, new BookCampaign("c1", "Saltmere", "srd5e", "", "A drowned coast.", ["srd5e"]),
        [Actor("a1", "Maud", "Keeps the ledger."), Actor("a2", "Hob", "Pours the ale.")], [], [],
        [
            new RegionDocument { Id = "r1", Name = "The Bay", Locations = [
                new LocationDocument { Id = "l1", Name = "Sunken Quay", Description = "Green steps go down. [[actor:a1]] waits there." },
                new LocationDocument { Id = "l2", Name = "Nine Houses", Description = "One inn, kept by [[actor:a2]]." }] }
        ],
        [
            Page("w1", "Harbour Guild", WikiPageKind.Faction, "Runs the docks.\n\n:::dm\nBroke since spring.\n:::\n\n## History\n\nOld.", plans ? Guild() : null),
            // Maud is in both: she is printed with the first, and her part in the second is said at her entry.
            Page("w2", "The Watch", WikiPageKind.Faction, "Keeps the peace.", plans ? new WikiFaction { Wants = "Quiet", People = [new FactionMember { Who = "actor:a1", Role = "Informer" }] } : null),
            Page("w3", "Brother Pike", WikiPageKind.Person, "Prays a lot."), Page("w4", "The Tide", WikiPageKind.Faction, "Nobody has met them.", plans ? new WikiFaction { Wants = "The coast" } : null)
        ],
        [], [], [])
    {
        Template = template
    };

    private static IReadOnlyList<BookDraftGenerated> Book(BookSource source) => BookDraftWriter.Generate(source, "en", null);

    private static string All(IReadOnlyList<BookDraftGenerated> book) => string.Join('\n', book.Select(c => c.Markdown));

    private static string Entry(string subject) => "(#e-" + BookSlots.KeyFor(subject) + ")";

    private static void InOrder(string text, params string[] parts)
    {
        var at = 0;
        foreach (var part in parts)
        {
            var next = text.IndexOf(part, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"\"{part}\" is missing, or before what should come first, in:\n{text}");
            at = next + part.Length;
        }
    }

    [Fact]
    public void TheFactions_AreAChapterBeforeTheWorld_EachWithItsPeople()
    {
        var book = Book(Bay());
        Assert.Equal(["front", "overview", "factions", BookSlots.RegionSection("r1")], book.Select(c => c.Section).Take(4));
        var chapter = book.Single(c => c.Section == "factions").Markdown;
        InOrder(chapter, "Who wants what", "| Who | Wants | Hides | Holds over them |", "[Harbour Guild]", "The tolls \\| all of them | Sank the ferry | [The Watch]" + Entry(BookSlots.WikiSubject("w2")) + ", [Hob]", "[The Watch]", "| Quiet |  |  |",
            "## Harbour Guild", "Runs the docks.", "Broke since spring.",
            "| Who | Role | Wants | Hides | Where |", "| **Harbour Guild** |  | The tolls", "[Maud]", "| Treasurer | Out | Skims the tolls | [Sunken Quay]", "[Brother Pike]", "| Chaplain |  |  |",
            "Ties and leverage", "| Who | How they stand | Holds over them |", "| Rivals | The forged ledger |", "[Hob]", "|  | His debts |", "## History",
            "### Maud", "Keeps the ledger.", "### Brother Pike", "Prays a lot.", "## The Tide", "Nobody has met them.", "## The Watch", "Keeps the peace.");
        // With no people it is a line of the first table, and not said again.
        Assert.Single(chapter.Split("| The coast |").Skip(1));
        foreach (var gone in new[] { "gone", "Left", "Lost" }) Assert.DoesNotContain(gone, chapter);

        // Each is printed once, and the place says who is met there.
        var region = book.Single(c => c.Section == BookSlots.RegionSection("r1")).Markdown;
        InOrder(region, "Green steps go down.", "**Found here:** [Maud]", "One inn", "### Hob");
        foreach (var once in new[] { "Keeps the ledger.", "Prays a lot.", "Runs the docks.", "Keeps the peace." }) Assert.Single(All(book).Split(once).Skip(1));
    }

    [Fact]
    public void AnEntry_SaysWhatTheTableAboveItDoesNot()
    {
        var chapter = Book(Bay()).Single(c => c.Section == "factions").Markdown;
        InOrder(chapter, "### Maud", "{{note", "- [The Watch]" + Entry(BookSlots.WikiSubject("w2")) + " · Informer\n}}", "### Brother Pike", "## The Watch", "{{note", "- [Harbour Guild]" + Entry(BookSlots.WikiSubject("w1")) + " · **Holds over them:** The forged ledger");
    }

    [Theory]
    [InlineData(BookTemplates.World)]
    [InlineData(BookTemplates.OneShot)]
    [InlineData(BookTemplates.Classic)]
    public void EveryLayout_HasTheTables_AndWhatIsSaidOfEachPerson(string template)
    {
        var text = All(Book(Bay(template)));
        Assert.Contains("| Who | How they stand | Holds over them |", text);
        InOrder(text, "Keeps the ledger.", "{{note", "- [Harbour Guild]", " · Treasurer · **Wants:** Out · **Hides:** Skims the tolls\n- [The Watch]");
        InOrder(text, "Pours the ale.", "{{note", "**Holds over them:** His debts");
        Assert.DoesNotContain("Found here", text);
    }

    [Fact]
    public void ThePartysBook_HasTheFactions_AndNothingOfTheirPlans()
    {
        foreach (var template in new[] { BookTemplates.Intrigue, BookTemplates.World })
        {
            var book = Book(Bay(template, BookAudience.Party));
            var text = All(book);
            foreach (var secret in new[] { "glance", "{{note", "Found here", "tolls", "ferry", "Treasurer", "Informer", "Rivals", "forged", "debts", "Broke" }) Assert.DoesNotContain(secret, text);
            if (template == BookTemplates.Intrigue) InOrder(book.Single(c => c.Section == "factions").Markdown, "## Harbour Guild", "## The Watch");
            // Whose people they are is the GM's to know: they stand where they are found.
            InOrder(book.Single(c => c.Section == BookSlots.RegionSection("r1")).Markdown, "Green steps go down.", "Keeps the ledger.");
        }
    }

    [Fact]
    public void WithNothingWritten_ThePagesOfTheFactionsAreTheChapter()
    {
        var chapter = Book(Bay(plans: false)).Single(c => c.Section == "factions").Markdown;
        InOrder(chapter, "## Harbour Guild", "Runs the docks.", "## The Watch");
        Assert.DoesNotContain("glance", chapter);
    }

    [Fact]
    public void Tidied_DropsTheRowsThatNameNobody()
    {
        Assert.Null(new WikiFaction { Wants = " ", People = [new FactionMember { Role = "Clerk" }], Ties = [new FactionTie { Holds = "Debts" }] }.Tidied());
        var kept = new WikiFaction { Hides = " Broke ", Ties = [new FactionTie { With = "page:w2" }, new FactionTie()] }.Tidied()!;
        Assert.Equal(("Broke", "page:w2"), (kept.Hides, Assert.Single(kept.Ties).With));
    }

    [Fact]
    public void ACopyOfTheCampaign_KeepsWhoIsInTheFaction()
    {
        var (page, actor) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var guild = Page("w1", "Guild", WikiPageKind.Faction, "", new WikiFaction { People = [new FactionMember { Who = WikiMystery.Person(actor) }], Ties = [new FactionTie { With = WikiChapter.Page(page) }] });
        var copy = JsonConvert.DeserializeObject<WikiPageDocument>(CampaignExportService.WithIds(JsonConvert.SerializeObject(guild), new Dictionary<string, string> { [page] = "p-new", [actor] = "a-new" }))!.Faction!;
        Assert.Equal(("actor:a-new", "page:p-new"), (copy.People[0].Who, copy.Ties[0].With));
    }
}
