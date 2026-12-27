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

/// <summary>The Investigation (docs/BOOK_EXPORT.md 62): the mysteries first, each clue in the table and beside the place it is in, and none of it in the party's book.</summary>
public class BookInvestigationTests
{
    private const string Body = "Four divers are missing.\n\n:::dm\nMaud sold the clapper.\n:::\n\n## Complications\n\nThe bell rings again.";

    private static WikiMystery Clapper() => new()
    {
        Conclusions =
        [
            new MysteryConclusion
            {
                Text = "There was a fifth diver", LeadsTo = "place:l2",
                Clues = [new MysteryClue { Text = "Five hooks, four coats", Where = "place:l1" }, new MysteryClue { Text = "A boy | counted them" }, new MysteryClue { Text = "She pays five", Where = "actor:a1" }]
            },
            new MysteryConclusion { Text = "The bell wants it back", Clues = [new MysteryClue { Text = "Wet footprints", Where = "encounter:preparedencounters/1" }, new MysteryClue { Text = "Torn page", Where = "place:gone" }] }
        ],
        Suspects = [new MysterySuspect { Who = "actor:a1", Says = "Asleep by nine", Truth = "Was on the quay" }, new MysterySuspect { Who = "page:w3", Says = "Nothing" }, new MysterySuspect { Who = "actor:gone", Says = "Left" }]
    };

    private static WikiPageDocument Page(string id, string title, WikiPageKind kind, string body, WikiMystery? mystery = null) => new() { Id = id, Title = title, Slug = id, Kind = kind, Body = body, Mystery = mystery };

    private static BookSource Bay(string template = BookTemplates.Investigation, BookAudience audience = BookAudience.Dm, WikiMystery? mystery = null, string body = Body) => new(
        audience, new BookCampaign("c1", "Saltmere", "srd5e", "", "A drowned coast.", ["srd5e"]),
        [new ActorDocument { Id = "a1", Name = "Maud", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Biography = "Keeps the ledger." }], [], [],
        [
            new RegionDocument { Id = "r1", Name = "The Bay", Locations = [
                new LocationDocument { Id = "l1", Name = "Sunken Quay", Description = "Green steps go down. [[actor:a1]] waits there." },
                new LocationDocument { Id = "l2", Name = "Hob's Rest", Description = "Nine houses and one inn." }] }
        ],
        [Page("w1", "The Fifth Diver", WikiPageKind.Quest, body, mystery ?? Clapper()), Page("w2", "Mend the nets", WikiPageKind.Quest, "Two silver."), Page("w3", "Brother Pike", WikiPageKind.Person, "Prays a lot.")],
        [], [], [])
    {
        Template = template,
        Prepared = audience == BookAudience.Dm ? [new PreparedEncounterDocument { Id = "preparedencounters/1", Name = "Up the steps", RegionId = "r1", PlaceId = "l1", Notes = "They come at night." }] : []
    };

    private static IReadOnlyList<BookDraftGenerated> Book(BookSource source) => BookDraftWriter.Generate(source, "en", null);

    private static string All(IReadOnlyList<BookDraftGenerated> book) => string.Join('\n', book.Select(c => c.Markdown));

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
    public void AMystery_IsAChapterBeforeTheWorld_WithTheTruth_TheClues_AndTheSuspects()
    {
        var book = Book(Bay());
        Assert.Equal(["front", "overview", BookSlots.ChapterSection("w1"), BookSlots.RegionSection("r1")], book.Select(c => c.Section).Take(4));
        var chapter = book.Single(c => c.Section == BookSlots.ChapterSection("w1"));
        Assert.Equal("The Fifth Diver", chapter.Title);
        InOrder(chapter.Markdown, "Four divers are missing.", "Maud sold the clapper.", "{{glance,clues,wide", "What the party must work out", "| Conclusion | Clue | Where | Leads to |",
            "**There was a fifth diver** | Five hooks, four coats | [Sunken Quay]", "[Hob\\'s Rest]", "|  | A boy \\| counted them |  |", "|  | She pays five | [Maud]", "**The bell wants it back** | Wet footprints | [Up the steps]",
            "|  | Torn page |  |", "}}", "{{glance,clues,wide", "Suspects", "| Who | Says | In truth |", "[Maud]", "| Asleep by nine | Was on the quay |", "[Brother Pike]", "| Nothing |  |", "}}", "Complications");
        Assert.DoesNotContain("gone", chapter.Markdown);
        Assert.DoesNotContain("| Left |", chapter.Markdown);

        // A quest without clues is where the World book has it, and the mystery is printed once.
        Assert.Contains("Two silver.", book.Single(c => c.Section == BookSlots.RegionSection("r1")).Markdown);
        Assert.Single(All(book).Split("Four divers are missing.").Skip(1));
    }

    [Theory]
    [InlineData(BookTemplates.Investigation)]
    [InlineData(BookTemplates.World)]
    [InlineData(BookTemplates.OneShot)]
    [InlineData(BookTemplates.Classic)]
    public void EveryLayout_HasTheTables_AndTheCluesWhereTheyAreFound(string template)
    {
        var text = All(Book(Bay(template)));
        Assert.Contains("What the party must work out", text);
        InOrder(text, "Green steps go down", "{{note", "Clues here", "- Five hooks, four coats ([There was a fifth diver](#e-" + BookSlots.KeyFor(BookSlots.WikiSubject("w1")) + "))");
        InOrder(text, "Keeps the ledger.", "Clues here", "- She pays five");
        if (template != BookTemplates.Classic) InOrder(text, "They come at night.", "Clues here", "- Wet footprints");
    }

    [Theory]
    [InlineData(BookTemplates.Investigation)]
    [InlineData(BookTemplates.World)]
    public void ThePartysBook_SaysNothingOfAnyMystery(string template)
    {
        var book = Book(Bay(template, BookAudience.Party));
        Assert.DoesNotContain(book, c => c.Section.StartsWith(BookSlots.ChapterSectionPrefix, StringComparison.Ordinal));
        var text = All(book);
        Assert.Contains("Four divers are missing.", text);
        foreach (var secret in new[] { "glance", "Clues here", "fifth diver", "Five hooks", "Asleep by nine", "Was on the quay" }) Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void WithNoMystery_ItIsTheWorldBook()
    {
        static BookSource Plain(string template)
        {
            var source = Bay(template);
            source.Wiki[0].Mystery = null;
            return source;
        }

        Assert.Equal(Book(Plain(BookTemplates.World)).Select(c => (c.Section, c.Markdown)), Book(Plain(BookTemplates.Investigation)).Select(c => (c.Section, c.Markdown)));
    }

    [Fact]
    public void WithNoSecret_TheTablesFollowTheOpening_AndAnEmptyColumnIsLeftOut()
    {
        var mystery = new WikiMystery { Conclusions = [new MysteryConclusion { Text = "It was the tide", Clues = [new MysteryClue { Text = "Salt" }] }, new MysteryConclusion { Text = "Nobody knows" }] };
        var chapter = Book(Bay(mystery: mystery, body: "They are gone.\n\nAsk around.")).Single(c => c.Section == BookSlots.ChapterSection("w1")).Markdown;
        InOrder(chapter, "They are gone.", "| Conclusion | Clue |\n", "**It was the tide** | Salt |", "**Nobody knows** |  |", "Ask around.");
        Assert.DoesNotContain("Suspects", chapter);
        Assert.DoesNotContain("Clues here", chapter);
    }

    [Fact]
    public void Tidied_DropsWhatNothingWasWrittenIn()
    {
        Assert.Null(new WikiMystery { Conclusions = [new MysteryConclusion { Text = " ", Clues = [new MysteryClue { Where = "place:l1" }] }], Suspects = [new MysterySuspect { Says = "Hm" }] }.Tidied());
        var kept = new WikiMystery { Conclusions = [new MysteryConclusion { Clues = [new MysteryClue { Text = " Salt " }, new MysteryClue()] }] }.Tidied()!;
        Assert.Equal("Salt", Assert.Single(Assert.Single(kept.Conclusions).Clues).Text);
    }

    [Fact]
    public void ACopyOfTheCampaign_KeepsWhereEachClueIs()
    {
        var (place, actor) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var page = Page("w1", "One", WikiPageKind.Quest, "", new WikiMystery
        {
            Conclusions = [new MysteryConclusion { Text = "It was Maud", LeadsTo = WikiChapter.Place(place), Clues = [new MysteryClue { Text = "Salt", Where = WikiMystery.Person(actor) }] }],
            Suspects = [new MysterySuspect { Who = WikiMystery.Person(actor) }]
        });
        var copy = JsonConvert.DeserializeObject<WikiPageDocument>(CampaignExportService.WithIds(JsonConvert.SerializeObject(page), new Dictionary<string, string> { [place] = "p-new", [actor] = "a-new" }))!.Mystery!;
        Assert.Equal(("place:p-new", "actor:a-new", "actor:a-new"), (copy.Conclusions[0].LeadsTo, copy.Conclusions[0].Clues[0].Where, copy.Suspects[0].Who));
    }
}
