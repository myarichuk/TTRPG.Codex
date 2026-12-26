using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Book;
using Xunit;

namespace Codex.Tests;

/// <summary>The World book (docs/BOOK_EXPORT.md 57): what stands where, what the party's edition gives away by where it puts things, and the GM's
/// edits when a book changes from one template to another.</summary>
public class BookWorldTests
{
    private static readonly string Long = string.Join(' ', Enumerable.Repeat("The tide comes in over the causeway twice a day.", 12));

    private static BookSource Source(BookAudience audience = BookAudience.Dm, string template = BookTemplates.World, IReadOnlyList<ActorDocument>? actors = null,
        IReadOnlyList<FactDocument>? facts = null, IReadOnlyList<RegionDocument>? regions = null, IReadOnlyList<WikiPageDocument>? wiki = null,
        IReadOnlyList<PreparedEncounterDocument>? prepared = null, IReadOnlyList<MapDocument>? maps = null, IReadOnlyList<SessionDocument>? sessions = null, string description = "") =>
        new(audience, new BookCampaign("c1", "Saltmere", "srd5e", "", description, ["srd5e"]), actors ?? [], sessions ?? [], facts ?? [], regions ?? [], wiki ?? [], [], [], [])
        {
            Template = template, Prepared = prepared ?? [], Maps = maps ?? []
        };

    private static RegionDocument Coast(params LocationDocument[] places) => new() { Id = "r1", Name = "Saltmere Coast", Locations = [.. places] };

    private static ActorDocument Npc(string id, string name, string biography) =>
        new() { Id = id, Name = name, Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Biography = biography };

    private static string Entry(string subject) => "{{entry,#e-" + BookSlots.KeyFor(subject) + "}}";

    private static string Chapter(IReadOnlyList<BookDraftGenerated> book, string section) => book.Single(c => c.Section == section).Markdown;

    private static string Region(string id) => BookSlots.RegionSection(id);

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
    public void ARegionIsAChapter_WithItsQuests_AndEachPlaceWithItsLoreItsPeopleAndItsFights()
    {
        var source = Source(
            regions: [Coast(
                new LocationDocument { Id = "l1", Name = "The Drowned Bell", Description = Long + " [[actor:a1]] pours the ale." },
                new LocationDocument { Id = "l2", Name = "The Cellar", ParentId = "l1", Description = "Barrels, and a trapdoor." },
                new LocationDocument { Id = "l3", Name = "The Lighthouse", Description = "Dark for a year. [[actor:a2]] kept it, and drinks at the Bell." })],
            actors: [Npc("a1", "Mara Venn", "Runs the inn."), Npc("a2", "Old Tobb", "Kept the light."), Npc("a3", "The Queen", "Rules from far away.")],
            wiki: [new WikiPageDocument { Id = "w1", Slug = "silence-the-bell", Title = "Silence the Bell", Kind = WikiPageKind.Quest, Body = "Something rings under [[place:l2]]." }],
            facts:
            [
                new FactDocument { Id = "f1", Summary = "The bell rings on its own", Details = "Under [[place:l1]], at every new moon." },
                new FactDocument { Id = "f2", Summary = "Tobb is blind", Details = "[[actor:a2]] hides it well." },
                new FactDocument { Id = "f3", Summary = "The old gods sleep", Details = Long }
            ],
            prepared: [new PreparedEncounterDocument { Id = "preparedencounters/1", Name = "Ambush below", RegionId = "r1", PlaceId = "l2", Notes = "They wait in the dark.",
                Lines = { new PreparedLine { Name = "Drowned Sailor", Count = 3 } } }]);

        var book = BookDraftWriter.Generate(source, "en", null);
        var coast = Chapter(book, Region("r1"));

        InOrder(coast, "# Saltmere Coast", "## What is going on", "### Silence the Bell", "## The Drowned Bell", "**The bell rings on its own**", "### Mara Venn", "### The Cellar",
            "#### Ambush below", "- 3 × Drowned Sailor", "They wait in the dark.", "## The Lighthouse", "### Old Tobb", "**Tobb is blind**");
        Assert.Contains("The old gods sleep", Chapter(book, "lore"));
        // Nobody says where the Queen is: she is at the back, and nobody is there twice.
        var cast = Chapter(book, "cast");
        Assert.Contains("## The Queen", cast);
        Assert.DoesNotContain("Mara", cast);
        // Every entry is in the book once.
        var ids = book.SelectMany(c => c.Markdown.Split('\n')).Select(BookDraftMerge.EntryId).OfType<string>().ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // The contents: the chapter, its places under it, and who is at a place under the place. No fights and no maps.
        InOrder(book[0].Markdown, "\n- [Saltmere Coast](#ch-" + Region("r1") + ")", "\n  - [Silence the Bell]", "\n  - [The Drowned Bell]", "\n    - [Mara Venn]", "\n    - [The Cellar]");
        Assert.DoesNotContain("Ambush", book[0].Markdown);
    }

    [Fact]
    public void SomeoneMetInSeveralPlacesOfARegion_IsWithTheRegion_AndInSeveralRegions_AtTheBack()
    {
        RegionDocument Land(string id, string text) => new() { Id = id, Name = "Land " + id, Locations = [
            new LocationDocument { Id = id + "a", Name = "Inn " + id, Description = Long + text }, new LocationDocument { Id = id + "b", Name = "Mill " + id, Description = Long + text }] };
        var source = Source(regions: [Land("r1", " [[actor:near]] [[actor:far]]"), Land("r2", " [[actor:far]]")],
            // A life story names places its owner is not in: what a place says comes first.
            actors: [Npc("near", "Neighbour", "Born in [[place:r2a]]."), Npc("far", "Pedlar", "Walks."), Npc("told", "Hermit", "Lives at [[place:r2b]].")]);

        var book = BookDraftWriter.Generate(source, "en", null);

        InOrder(Chapter(book, Region("r1")), "## Mill r1", "## People", "### Neighbour");
        InOrder(Chapter(book, Region("r2")), "## Mill r2", "### Hermit");
        Assert.Contains("## Pedlar", Chapter(book, "cast"));
        // A mention of a region leads to its chapter.
        Assert.Contains("[Land r1](#ch-" + Region("r1") + ")", Chapter(book, "overview"));
    }

    [Fact]
    public void SlightRegionsShareAChapter_AndASentenceOfLoreGetsNoBanner()
    {
        var source = Source(
            regions: [Coast(new LocationDocument { Id = "l1", Name = "The Bell", Description = Long }), new RegionDocument { Id = "r2", Name = "The Fens", Locations = [new LocationDocument { Id = "l2", Name = "A Hut", Description = "Empty." }] },
                new RegionDocument { Id = "r3", Name = "Nothing yet" }],
            facts: [new FactDocument { Id = "f1", Summary = "The moon is red" }], description: "A coast.");

        var book = BookDraftWriter.Generate(source, "en", null);

        Assert.Equal(["front", "overview", Region("r1"), "gazetteer"], book.Select(c => c.Section));
        InOrder(Chapter(book, "gazetteer"), "# Elsewhere", "## The Fens", "### A Hut");
        InOrder(Chapter(book, "overview"), "A coast.", "## Lore", "The moon is red");
        Assert.DoesNotContain(book, c => c.Markdown.Contains("Nothing yet", StringComparison.Ordinal));

        // The only region there is has the chapter, however little is written of it.
        var small = BookDraftWriter.Generate(Source(regions: [source.Regions[1]]), "en", null);
        Assert.Contains(small, c => c.Section == Region("r2"));
    }

    private static IReadOnlyList<BookThinMark> Thin(BookSource source, string language = "en", Func<string, string>? edit = null, params string[] fine)
    {
        BookComposer.Compose(source, language, out var entries);
        var chapters = BookDraftWriter.Generate(source, language, null)
            .Select(c => new BookDraftChapterView(c.Section, c.Title, edit?.Invoke(c.Markdown) ?? c.Markdown, 1, false, false, false, false, [])).ToList();
        var marks = BookThin.Find(chapters, entries, source, language, fine);
        // Where a mark points is the text it is about.
        Assert.All(marks.Where(m => !m.IsPart), m => Assert.Contains(m.Label, chapters.Single(c => c.Section == m.Section).Markdown[m.From..m.To]));
        return marks;
    }

    [Fact]
    public void WhatTheBookLeansOn_AndSaysLittleAbout_SeemsThin_AndASignpostDoesNot()
    {
        var source = Source(
            regions: [Coast(
                new LocationDocument { Id = "l1", Name = "The Bell", Description = Long + " [[actor:a1]] serves, and [[place:l2]] is below." },
                new LocationDocument { Id = "l2", Name = "The Cellar", Description = "Barrels, and a trapdoor." },
                new LocationDocument { Id = "l3", Name = "A Signpost", Description = "Points north." })],
            actors: [Npc("a1", "Mara", "Runs the inn."), Npc("a2", "A Passer-by", "Walks past.")],
            wiki: [new WikiPageDocument { Id = "w1", Slug = "q", Title = "Silence it", Kind = WikiPageKind.Quest, Body = "Find the ringer." }]);

        var marks = Thin(source);

        Assert.Equal(["Adventure background", "Adventure hooks", "Saltmere Coast"], marks.Where(m => m.IsPart).Select(m => m.Label).Order(StringComparer.Ordinal));
        Assert.Equal(["Mara", "Silence it", "The Cellar"], marks.Where(m => !m.IsPart).Select(m => m.Label).Order(StringComparer.Ordinal));
        Assert.Equal((4, "place"), marks.Where(m => m.Label == "The Cellar").Select(m => (m.Words, m.Kind)).Single());

        // Fine is remembered for the text as it is now, and forgotten when it changes.
        var cellar = marks.Single(m => m.Label == "The Cellar").Key;
        Assert.DoesNotContain(Thin(source, fine: cellar), m => m.Label == "The Cellar");
        Assert.Contains(Thin(source, "en", text => text.Replace("a trapdoor", "one trapdoor"), cellar), m => m.Label == "The Cellar");
        // Written in the book, it is enough.
        Assert.DoesNotContain(Thin(source, edit: text => text.Replace("Barrels, and a trapdoor.", Long)), m => m.Label == "The Cellar");
        // A heading with nothing under it is still missing its text, and is not put in twice.
        string Hooks(string text, string under) => text.StartsWith("{{chapter,#ch-overview", StringComparison.Ordinal) ? text + "\n## Adventure hooks\n\n" + under : text;
        var empty = Thin(source, edit: text => Hooks(text, string.Empty)).Single(m => m.Kind == "hooks");
        Assert.Equal((string.Empty, "## Adventure hooks\n".Length), (empty.Insert, empty.To - empty.From));
        Assert.DoesNotContain(Thin(source, edit: text => Hooks(text, "### A letter\n\nIt smells of the sea.\n")), m => m.Kind == "hooks");
    }

    [Theory]
    [InlineData("One two.\n", 2)]
    [InlineData("{{secret\nThree words here\n}}\n", 3)]
    [InlineData("## Not this\n![nor this](art:x)\n[only this](#e-abc)\n", 2)]
    [InlineData("{{entry,#e-abc}}\nבית־קפה ישן ומוזר\n", 4)]
    [InlineData("Кто-то звонит в колокол.\n", 4)]
    public void WordsAreCounted_WithoutHeadingsPicturesOrMarkers(string text, int words) => Assert.Equal(words, BookThin.Count(text));

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AQuestWithNoPlace_IsGoingOnInTheOnlyRegion_ButNotInOneOfSeveral(int count, bool there)
    {
        var regions = Enumerable.Range(1, count).Select(i => new RegionDocument { Id = "r" + i, Name = "Land " + i, Locations = [new LocationDocument { Id = "l" + i, Name = "Town " + i, Description = Long }] }).ToList();
        var quest = new WikiPageDocument { Id = "w1", Slug = "find-the-heir", Title = "Find the heir", Kind = WikiPageKind.Quest, Body = "Nobody knows where to look." };

        var book = BookDraftWriter.Generate(Source(regions: regions, wiki: [quest]), "en", null);

        Assert.Equal(there, Chapter(book, Region("r1")).Contains("### Find the heir", StringComparison.Ordinal));
        Assert.Single(book, c => c.Markdown.Contains(Entry(BookSlots.WikiSubject("w1")), StringComparison.Ordinal));
    }

    private static readonly string Large = Long + "\n\n" + Long + "\n\n" + Long;

    private static RegionDocument Town(string bell = "") => Coast(
        new LocationDocument { Id = "l1", Name = "The Bell", Description = Large + " [[actor:a1]] pours." + bell },
        new LocationDocument { Id = "l2", Name = "The Cellar", ParentId = "l1", Description = "Barrels, under [[place:l1]]." },
        new LocationDocument { Id = "l3", Name = "The Light", Description = Large },
        new LocationDocument { Id = "l4", Name = "A Hut", Description = "Empty since spring." });

    private static BookSource OneRegion(params RegionDocument[] more) => Source(regions: [Town(), .. more], actors: [Npc("a1", "Mara", "Runs the inn.\n\n# Habits\n\nSleeps late.")],
        wiki: [new WikiPageDocument { Id = "w1", Slug = "q", Title = "Silence it", Kind = WikiPageKind.Quest, Body = "Something rings at [[place:l1]]." },
            new WikiPageDocument { Id = "w2", Slug = "p", Title = "Pay the guild", Kind = WikiPageKind.Quest, Body = "By spring." }]);

    private static string Place(string id) => BookSlots.PlaceSection("r1", id);

    [Fact]
    public void WithOneRegion_ItsLargePlacesAreTheChapters_AndTheRegionKeepsItsQuestsAndSmallPlaces()
    {
        var source = OneRegion();
        var book = BookDraftWriter.Generate(source, "en", null);

        Assert.Equal(["front", "overview", Region("r1"), Place("l1"), Place("l3")], book.Select(c => c.Section));
        InOrder(Chapter(book, Region("r1")), "# Saltmere Coast", "### Silence it", "[The Bell](#e-" + BookSlots.KeyFor(BookSlots.LocationSubject("r1", "l1")) + ")", "## A Hut");
        var bell = Chapter(book, Place("l1"));
        InOrder(bell, "{{chapter,#ch-" + Place("l1"), "# The Bell\n}}\n\n" + Entry(BookSlots.LocationSubject("r1", "l1")) + "\n\nThe tide", "## Mara", "### Habits", "## The Cellar");
        Assert.DoesNotContain("## The Bell", bell);
        // Its name is in the contents once, as the chapter.
        Assert.Single(Chapter(book, "front").Split('\n'), l => l.Contains("[The Bell]", StringComparison.Ordinal));

        // Several regions: each is one chapter, however large its places are.
        Assert.DoesNotContain(BookDraftWriter.Generate(OneRegion(new RegionDocument { Id = "r2", Name = "The Fens", Locations = [new LocationDocument { Id = "l9", Name = "Mire", Description = Long }] }), "en", null),
            c => c.Section.StartsWith(BookSlots.PlaceSectionPrefix, StringComparison.Ordinal));
        // A region with nothing in it yet is no second one: nothing moves, the quests neither.
        Assert.Equal(book.Select(c => c.Markdown), BookDraftWriter.Generate(OneRegion(new RegionDocument { Id = "r2", Name = "The Fens" }), "en", null).Select(c => c.Markdown));
        // Nor is one with a name or two: it is under Elsewhere, and the chapters stay.
        Assert.Equal([.. book.Select(c => c.Section), "gazetteer"],
            BookDraftWriter.Generate(OneRegion(new RegionDocument { Id = "r2", Name = "The Fens", Locations = [new LocationDocument { Id = "l9", Name = "Mire", Description = "Wet." }] }), "en", null).Select(c => c.Section));
        // One large place alone would only split a chapter in two.
        var one = Town();
        one.Locations.RemoveAll(l => l.Id == "l3");
        Assert.Equal(["front", "overview", Region("r1")], BookDraftWriter.Generate(Source(regions: [one]), "en", null).Select(c => c.Section));
    }

    [Fact]
    public void ASecondRegion_TakesTheEditsOfAPlacesChapterAlong_AndBack()
    {
        var apart = BookDraftWriter.Generate(OneRegion(), "en", null);
        var together = BookDraftWriter.Generate(OneRegion(new RegionDocument { Id = "r2", Name = "The Fens", Locations = [new LocationDocument { Id = "l9", Name = "Mire", Description = Long }] }), "en", null);
        var book = Stored(apart);
        var bell = book.Single(c => c.Section == Place("l1"));
        bell.Markdown = bell.Markdown.Replace("\n\nThe tide", "\n\nGM_BELL\n\n## Rumours\n\nThe tide", StringComparison.Ordinal);
        Edit(book, Place("l1"), "Runs the inn.", "GM_MARA");

        var carried = Carry(book, together);
        Assert.Empty(carried.Kept);
        // Links lead elsewhere now, which is no change of the campaign's.
        Assert.Empty(carried.Bases);
        InOrder(carried.Texts[Region("r1")], Entry(BookSlots.LocationSubject("r1", "l1")) + "\n## The Bell\n\nGM_BELL", "### Rumours", "### Mara", "GM_MARA", "#### Habits", "### The Cellar", "## The Light");

        var there = Stored(together);
        there.Single(c => c.Section == Region("r1")).Markdown = carried.Texts[Region("r1")];
        var back = Carry(there, apart);
        Assert.Empty(back.Kept);
        Assert.Equal(BookDraftMerge.Normal(bell.Markdown), BookDraftMerge.Normal(back.Texts[Place("l1")]));
    }

    [Fact]
    public void ACampaignOfManyRegions_StillFitsADraft()
    {
        var regions = Enumerable.Range(0, 120).Select(i => new RegionDocument { Id = "r" + i, Name = "Land " + i, Locations = [new LocationDocument { Id = "l" + i, Name = "Town " + i, Description = Long }] }).ToList();

        var book = BookDraftWriter.Generate(Source(regions: regions), "en", null);

        Assert.True(book.Count <= BookDraftDocument.MaxChapters / 2);
        var all = string.Join('\n', book.Skip(1).Select(c => c.Markdown));
        Assert.All(regions, r => Assert.Contains(Entry(BookSlots.LocationSubject(r.Id, r.Locations[0].Id)), all));
    }

    [Fact]
    public void PlacesInsideEachOtherInACircle_AreAllPrinted()
    {
        var source = Source(regions: [Coast(
            new LocationDocument { Id = "a", Name = "One", ParentId = "b", Description = Long }, new LocationDocument { Id = "b", Name = "Two", ParentId = "a", Description = Long },
            new LocationDocument { Id = "c", Name = "Three", ParentId = "a", Description = Long }, new LocationDocument { Id = "d", Name = "Four", ParentId = "gone", Description = Long })]);

        var coast = Chapter(BookDraftWriter.Generate(source, "en", null), Region("r1"));

        Assert.All(new[] { "One", "Two", "Three", "Four" }, name => Assert.Contains("# " + name + "\n", coast));
    }

    [Fact]
    public void APlaceWithNothingSaidOfIt_KeepsItsHeadingOverWhoIsThere_AndNamesWithNothingToSayStayAtTheirPlace()
    {
        var source = Source(
            regions: [Coast(new LocationDocument { Id = "l1", Name = "The Bell" }, new LocationDocument { Id = "l2", Name = "The Mill", Description = Long })],
            actors: [Npc("a1", "Mara", "Lives in [[place:l1]]."), Npc("a2", "Silent Sam", "")],
            facts: [new FactDocument { Id = "f1", Summary = "Sam owes money", Details = "[[actor:a2]] at [[place:l1]]." }]);
        var silent = Source(regions: source.Regions, actors: source.Actors, prepared: [new PreparedEncounterDocument { Id = "p1", Name = "Brawl", PlaceId = "l1", RegionId = "r1", Lines = { new PreparedLine { Kind = PreparedLineKind.CastMember, ActorId = "a2", Name = "Silent Sam" } } }]);

        InOrder(Chapter(BookDraftWriter.Generate(source, "en", null), Region("r1")), "## The Bell", "Sam owes money", "### Mara", "### Also mentioned", "Silent Sam", "## The Mill");
        InOrder(Chapter(BookDraftWriter.Generate(silent, "en", null), Region("r1")), "## The Bell", "### Mara", "### Brawl", "### Also mentioned", "Silent Sam", "## The Mill");
    }

    [Fact]
    public void AMapIsShownWhole_AndIsNoPlaceForAnotherPicture()
    {
        var source = Source(regions: [Coast(new LocationDocument { Id = "l1", Name = "The Bell", Description = Long })],
            maps: [new MapDocument { Id = "maps/1", RegionId = "r1", Name = "The coast in winter", Image = new MapImage() }]);
        var compiled = BookComposer.Compose(source, "en", out var entries);
        var key = BookSlots.KeyFor(BookSlots.MapSubject("maps/1"));

        Assert.Contains("{{place,map\n![Map\\: The coast in winter](art:" + key + ")\n}}", Chapter(BookDraftWriter.Generate(source, "en", null), Region("r1")));
        Assert.DoesNotContain(BookSlots.For(source, compiled, entries), s => s.Key == key);
    }

    [Theory]
    [InlineData("en", "This book covers [Saltmere Coast]", "2 places and one person to meet", "The quest to follow is [Silence the Bell]")]
    [InlineData("ru", "следующие края: [Saltmere Coast]", "2 места и 1 персонаж", "Задание: [Silence the Bell]")]
    [InlineData("he", "הספר הזה מתאר את [Saltmere Coast]", "שני מקומות ודמות אחת", "המשימה: [Silence the Bell]")]
    public void TheIntroductionSaysWhatTheBookHolds(string language, params string[] parts)
    {
        var source = Source(regions: [Coast(new LocationDocument { Id = "l1", Name = "A", Description = Long }, new LocationDocument { Id = "l2", Name = "B", Description = Long })],
            actors: [Npc("a1", "Mara", "Runs the inn."), new ActorDocument { Id = "a2", Name = "Eel", Kind = ActorKind.Monster, Biography = "Bites." }],
            wiki: [new WikiPageDocument { Id = "w1", Slug = "silence-the-bell", Title = "Silence the Bell", Kind = WikiPageKind.Quest, Body = "Ring." }]);

        InOrder(Chapter(BookDraftWriter.Generate(source, language, null), "overview"), parts);
    }

    [Fact]
    public void AnEmptyCampaign_IsPromisedNothing() =>
        Assert.Equal(["front"], BookDraftWriter.Generate(Source(), "en", null).Select(c => c.Section));

    // The ids stored beside a fact come from its whole text, secret blocks included. The party's text has none of them, so where a thing stands may
    // only be read from that text.
    [Fact]
    public void ThePartysBook_NeverPlacesAThingByWhatOnlyASecretSays()
    {
        var region = Coast(new LocationDocument { Id = "l1", Name = "The Bell", Description = Long }, new LocationDocument { Id = "l2", Name = "The Mill", Description = Long });
        var source = Source(BookAudience.Party, regions: [region],
            actors: [new ActorDocument { Id = "a1", Name = "A hooded figure", Visibility = ActorVisibility.Unknown, PublicDescription = "Tall." }],
            facts: [new FactDocument { Id = "f1", Summary = "A murder was done", Details = Long, RelatedEntityIds = ["place:l2", "actor:a1"] }],
            wiki: [new WikiPageDocument { Id = "w1", Slug = "vos", Title = "Captain Vos", Kind = WikiPageKind.Person, ActorId = "a1", Body = "Often seen at [[place:l1]].", Links = ["the-mill"] }]);

        var book = BookDraftWriter.Generate(source, "en", null);

        Assert.DoesNotContain("murder", Chapter(book, Region("r1")));
        Assert.Contains("murder", Chapter(book, "lore"));
        Assert.Contains("hooded", Chapter(book, "cast"));
        // A page that tells who the stranger is does not stand where the stranger might: it is with the pages.
        Assert.Contains("Captain Vos", Chapter(book, "pages"));
    }

    // ---- From one template to another ----

    private static BookSource Same(string template) => Source(template: template,
        regions: [Coast(new LocationDocument { Id = "l1", Name = "The Bell", Description = Long + " [[actor:a1]] is here." })],
        actors: [Npc("a1", "Mara", "Runs the inn.\n\n# Habits\n\nCounts coins."), Npc("a2", "Tobb", "Kept the light.")], description: "A coast.");

    private static List<BookDraftChapter> Stored(IEnumerable<BookDraftGenerated> book) =>
        [.. book.Select(g => new BookDraftChapter { Section = g.Section, Title = g.Title, Markdown = g.Markdown, Base = g.Markdown, BaseKey = g.Key })];

    private static void Edit(List<BookDraftChapter> book, string section, string from, string to)
    {
        var chapter = book.Single(c => c.Section == section);
        Assert.Contains(from, chapter.Markdown);
        chapter.Markdown = chapter.Markdown.Replace(from, to, StringComparison.Ordinal);
    }

    private static BookDraftCarried Carry(List<BookDraftChapter> stored, IReadOnlyList<BookDraftGenerated> now) =>
        BookDraftCarry.Into(stored.Where(c => !RavenBookDraftRepository.Untouched(c)), now);

    [Fact]
    public void EditsGoWithTheirEntries_ToWhereTheyAreNow_AndBack()
    {
        var (classic, world) = (BookDraftWriter.Generate(Same(BookTemplates.Classic), "en", null), BookDraftWriter.Generate(Same(BookTemplates.World), "en", null));
        var book = Stored(classic);
        Edit(book, "cast", "Runs the inn.", "GM_WORDS about Mara.");
        // Tobb is deleted, and the opening rewritten.
        var tobb = book.Single(c => c.Section == "cast");
        tobb.Markdown = tobb.Markdown[..tobb.Markdown.IndexOf(Entry("actor:a2"), StringComparison.Ordinal)];
        Edit(book, "overview", "A coast.", "GM_OPENING");

        var carried = Carry(book, world);

        Assert.Empty(carried.Kept);
        InOrder(carried.Texts[Region("r1")], "## The Bell", Entry("actor:a1"), "### Mara", "GM_WORDS", "#### Habits");
        Assert.Contains("GM_OPENING", carried.Texts["overview"]);
        Assert.DoesNotContain("Tobb", carried.Texts["cast"]);

        // And back: the same words, at the level they had.
        var there = Stored(world);
        foreach (var (section, text) in carried.Texts) there.Single(c => c.Section == section).Markdown = text;
        var back = Carry(there, classic);
        Assert.Empty(back.Kept);
        InOrder(back.Texts["cast"], "## Mara", "GM_WORDS", "### Habits");
        Assert.DoesNotContain("Tobb", back.Texts["cast"]);
    }

    [Fact]
    public void WhatHasNoPlaceInTheNewTemplate_IsKeptInAChapterOfItsOwn_AndTheContentsAreTheNewBooks()
    {
        var (classic, world) = (BookDraftWriter.Generate(Same(BookTemplates.Classic), "en", null), BookDraftWriter.Generate(Same(BookTemplates.World), "en", null));
        var book = Stored(classic);
        Edit(book, "gazetteer", "# Gazetteer\n}}\n", "# Gazetteer\n}}\n\nGM_BEFORE_THE_REGIONS\n");
        Edit(book, "front", "# Saltmere\n", "# Saltmere\n\nGM_ON_THE_COVER\n");

        var carried = Carry(book, world);

        var kept = Assert.Single(carried.Kept);
        Assert.Equal(("gazetteer", "Gazetteer"), (kept.From, kept.Title));
        Assert.Equal("GM_BEFORE_THE_REGIONS", kept.Text.Trim());
        Assert.Contains("GM_ON_THE_COVER", carried.Texts["front"]);
        Assert.Contains("(#ch-" + Region("r1") + ")", carried.Texts["front"]);
        Assert.DoesNotContain("#ch-gazetteer", carried.Texts["front"]);
    }

    [Fact]
    public void WordsUnderARegion_StayUnderIt_WhetherItIsAnEntryOrAChapter()
    {
        var (classic, world) = (BookDraftWriter.Generate(Same(BookTemplates.Classic), "en", null), BookDraftWriter.Generate(Same(BookTemplates.World), "en", null));
        var book = Stored(classic);
        Edit(book, "gazetteer", "## Saltmere Coast\n", "## Saltmere Coast\n\nGM_ON_THE_COAST\n");

        var carried = Carry(book, world);

        Assert.Empty(carried.Kept);
        InOrder(carried.Texts[Region("r1")], "# Saltmere Coast", "GM_ON_THE_COAST", "## The Bell");
        var there = Stored(world);
        there.Single(c => c.Section == Region("r1")).Markdown = carried.Texts[Region("r1")];
        InOrder(Carry(there, classic).Texts["gazetteer"], "# Gazetteer", "## Saltmere Coast", "GM_ON_THE_COAST", "### The Bell");
    }

    [Fact]
    public void AnEntryCopiedTwice_KeepsTheWholeChapter()
    {
        var (classic, world) = (BookDraftWriter.Generate(Same(BookTemplates.Classic), "en", null), BookDraftWriter.Generate(Same(BookTemplates.World), "en", null));
        var book = Stored(classic);
        var cast = book.Single(c => c.Section == "cast");
        cast.Markdown += "\n" + Entry("actor:a1") + "\n## Mara\n\nGM_COPY\n";

        var carried = Carry(book, world);

        Assert.Contains("GM_COPY", Assert.Single(carried.Kept).Text);
        Assert.Empty(carried.Texts);
    }
}

/// <summary>The template as it is stored: the campaign's, an edition's own, and a book from before there were any.</summary>
public class BookTemplateStoreTests : IClassFixture<RavenDbFixture>
{
    private const string Gm = "gm";
    private readonly CampaignRepository _campaigns;
    private readonly ActorRepository _actors;
    private readonly RavenBookDraftRepository _store;
    private readonly BookDrafts _drafts;
    private readonly RavenDbService _db;
    private readonly RegionRepository _regions;

    public BookTemplateStoreTests(RavenDbFixture fixture)
    {
        var db = _db = fixture.Open(fixture.DbName);
        _actors = new ActorRepository(db);
        var (sessions, notes, regions, facts, encounters, homebrew, wiki) = (new RavenSessionRepository(db), new RavenNoteRepository(db), new RegionRepository(db), new FactRepository(db),
            new RavenEncounterRepository(db), new RavenHomebrewRepository(db), new RavenWikiRepository(db));
        _store = new RavenBookDraftRepository(db);
        _regions = regions;
        _campaigns = new CampaignRepository(db, new NoOpSystemCatalog(), _actors, sessions, notes, regions, facts, homebrew, encounters, wiki, bookDraftRepository: _store);
        var reader = new BookSourceReader(_campaigns, _actors, sessions, encounters, facts, notes, regions, homebrew, wiki);
        _drafts = new BookDrafts(reader, _store, new RavenBookArtRepository(db), new BookArtReader(new RavenMediaStore(db)), new CampaignAccessResolver(_campaigns), campaigns: _campaigns);
    }

    private async Task<CampaignAccess> SeedAsync(string? template = null)
    {
        var id = "world-" + Guid.NewGuid().ToString("N");
        await _campaigns.SaveAsync(new CampaignDocument
        {
            Id = id, Name = "Saltmere", SystemId = "srd5e", OwnerId = Gm, Description = "A coast.", BookTemplate = template, ActivePacks = { "srd5e" },
            Members = { new CampaignMember { UserId = Gm, Role = CampaignRole.DM }, new CampaignMember { UserId = "player", Role = CampaignRole.Player } }
        });
        await _actors.SaveAsync(new ActorDocument { Id = "a-" + id, CampaignId = id, Name = "Vera", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Biography = "Keeps the ledgers." });
        return new CampaignAccess(id, Gm, CampaignRole.DM);
    }

    private Task ChooseAsync(CampaignAccess dm, string? template) => _campaigns.UpdateAsDmAsync(dm, c => c.BookTemplate = template);

    private async Task<string?> TemplateOf(CampaignAccess dm, string edition) => (await _store.GetAsync(dm, edition, "en"))!.Document.Template;

    // A draft as it was stored before there were templates.
    private async Task ForgetTemplateAsync(CampaignAccess dm, string edition, string language)
    {
        using var session = _db.Store.OpenAsyncSession();
        (await session.LoadAsync<BookDraftDocument>((await _store.GetAsync(dm, edition, language))!.Document.Id)).Template = null;
        await session.SaveChangesAsync();
    }

    [Fact]
    public async Task AnEditedBook_GoesToAnotherLayout_AndBackToTheCampaigns()
    {
        var dm = await SeedAsync();
        var cast = (await _drafts.OpenAsync(dm, "party", "en"))!.Chapters.Single(c => c.Markdown.Contains("ledgers", StringComparison.Ordinal));
        await _drafts.SaveChapterAsync(dm, "party", "en", cast.Section, cast.Markdown.Replace("ledgers", "GM_WORDS"), cast.Version);

        foreach (var (own, laidOut) in new[] { (BookTemplates.Classic, BookTemplates.Classic), (null, BookTemplates.World) })
        {
            Assert.True(await _drafts.SetTemplateAsync(dm, "party", own));
            var view = (await _drafts.OpenAsync(dm, "party", "en"))!;
            Assert.True(view.Followed!.Switched);
            Assert.Equal((own, laidOut), (view.Template!.Own, await TemplateOf(dm, "party")));
            Assert.Contains(view.Chapters, c => c.Markdown.Contains("GM_WORDS", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ASecondRegion_MovesTheChapters_TheEditsGoAlong_AndTheCampaignsOwnChangeStillGetsItsNotice()
    {
        var dm = await SeedAsync();
        var large = string.Join("\n\n", Enumerable.Repeat("The tide comes in over the causeway twice a day, and nobody crosses it after dark.", 25));
        var region = new RegionDocument
        {
            Id = "r-" + dm.CampaignId, CampaignId = dm.CampaignId, Name = "The Coast",
            Locations = [new LocationDocument { Id = "l1", Name = "The Bell", Description = "An inn.\n\n" + large }, new LocationDocument { Id = "l2", Name = "The Light", Description = "A tower.\n\n" + large }]
        };
        await _regions.SaveAsync(region, dm);
        var view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        async Task EditAsync(string words, string with)
        {
            var chapter = view.Chapters.Single(c => c.Markdown.Contains(words, StringComparison.Ordinal) && c.Section != "front");
            Assert.Equal(BookDraftSave.Saved, (await _drafts.SaveChapterAsync(dm, "dm", "en", chapter.Section, chapter.Markdown.Replace(words, with), chapter.Version)).Result);
        }

        Assert.Equal(2, view.Chapters.Count(c => c.Section.StartsWith(BookSlots.PlaceSectionPrefix, StringComparison.Ordinal)));
        await EditAsync("An inn.", "GM_INN");
        await EditAsync("A tower.", "GM_TOWER");
        await EditAsync("ledgers", "GM_LEDGERS");

        // The campaign gets a second region, and says something new of the place the GM rewrote.
        region.Locations[1].Description = "A tower, burnt.\n\n" + large;
        await _regions.SaveAsync(region, dm);
        await _regions.SaveAsync(new RegionDocument { Id = "s-" + dm.CampaignId, CampaignId = dm.CampaignId, Name = "The Fens", Locations = [new LocationDocument { Id = "l9", Name = "Mire", Description = large }] }, dm);
        view = (await _drafts.OpenAsync(dm, "dm", "en"))!;

        Assert.True(view.Followed!.Reshaped);
        Assert.Equal(0, view.Followed.Kept);
        var coast = view.Chapters.Single(c => c.Section == BookSlots.RegionSection(region.Id));
        Assert.Contains("GM_INN", coast.Markdown);
        Assert.Contains("GM_TOWER", coast.Markdown);
        Assert.True(coast.Edited && coast.Stale);
        Assert.Equal(["The Light"], coast.Changed);
        // Nothing moved in or out of this one: it is as the GM left it.
        var cast = view.Chapters.Single(c => c.Section == "cast");
        Assert.True(cast is { Edited: true, Stale: false } && cast.Markdown.Contains("GM_LEDGERS", StringComparison.Ordinal));

        // Once is enough, and with the region gone the places are chapters again.
        Assert.False((await _drafts.OpenAsync(dm, "dm", "en"))!.Followed!.Reshaped);
        await _regions.DeleteAsync("s-" + dm.CampaignId, dm);
        view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        Assert.True(view.Followed!.Reshaped);
        Assert.Contains("GM_INN", view.Chapters.Single(c => c.Section == BookSlots.PlaceSection(region.Id, "l1")).Markdown);
        Assert.True(view.Chapters.Single(c => c.Section == BookSlots.PlaceSection(region.Id, "l2")).Stale);
    }

    [Fact]
    public async Task AnEditionFollowsTheCampaign_UntilItChoosesItsOwn()
    {
        var dm = await SeedAsync();
        var view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        Assert.Equal(new BookTemplateChoice(null, BookTemplates.World), view.Template);
        await _drafts.OpenAsync(dm, "party", "en");

        Assert.True(await _drafts.SetTemplateAsync(dm, "party", BookTemplates.World));
        await ChooseAsync(dm, BookTemplates.Classic);
        Assert.True((await _drafts.OpenAsync(dm, "dm", "en"))!.Followed!.Switched);
        await _drafts.OpenAsync(dm, "party", "en");
        Assert.Equal((BookTemplates.Classic, BookTemplates.World), (await TemplateOf(dm, "dm"), await TemplateOf(dm, "party")));

        Assert.True(await _drafts.SetTemplateAsync(dm, "party", null));
        await _drafts.OpenAsync(dm, "party", "en");
        Assert.Equal(BookTemplates.Classic, await TemplateOf(dm, "party"));

        // Not a template, and not the GM.
        Assert.False(await _drafts.SetTemplateAsync(dm, "party", "nonsense"));
        Assert.False(await _drafts.SetTemplateAsync(new CampaignAccess(dm.CampaignId, "player", CampaignRole.Player), "party", BookTemplates.Classic));
    }

    [Fact]
    public async Task ABookEditedBeforeThereWereTemplates_KeepsItsShape_AndAnUntouchedOneDoesNot()
    {
        foreach (var edited in new[] { true, false })
        {
            // As it was before: classic, with nothing said about templates anywhere.
            var dm = await SeedAsync(BookTemplates.Classic);
            var cast = (await _drafts.OpenAsync(dm, "party", "en"))!.Chapters.Single(c => c.Section == "cast");
            if (edited) Assert.Equal(BookDraftSave.Saved, (await _drafts.SaveChapterAsync(dm, "party", "en", "cast", cast.Markdown.Replace("ledgers", "GM_WORDS"), cast.Version)).Result);
            await ForgetTemplateAsync(dm, "party", "en");
            await ChooseAsync(dm, null);

            // Opened in another language first: the edition's books share one choice, and the edited one decides.
            var hebrew = (await _drafts.OpenAsync(dm, "party", "he"))!;
            Assert.Equal(edited ? BookTemplates.Classic : null, hebrew.Template!.Own);
            var view = (await _drafts.OpenAsync(dm, "party", "en"))!;
            Assert.Equal(edited ? BookTemplates.Classic : BookTemplates.World, await TemplateOf(dm, "party"));
            Assert.Equal(!edited, view.Followed!.Switched);
            if (!edited) continue;

            // Until they choose: then the words go along, and the chapter counts as edited, not as behind the campaign. Same as campaign is a
            // choice too, also in a language that was not opened since.
            Assert.True(await _drafts.SetTemplateAsync(dm, "party", null));
            var now = (await _drafts.OpenAsync(dm, "party", "en"))!;
            var chapter = now.Chapters.Single(c => c.Markdown.Contains("GM_WORDS", StringComparison.Ordinal));
            Assert.True(chapter.Edited);
            Assert.False(chapter.Stale);
            Assert.False((await _drafts.OpenAsync(dm, "party", "en"))!.Followed!.Switched);
        }
    }

    [Fact]
    public async Task TheGmsOwnChapters_ComeAlong_AndTheContentsListWhatWasKept()
    {
        var dm = await SeedAsync(BookTemplates.Classic);
        var book = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        await _drafts.AddChapterAsync(dm, "dm", "en", "House rules", "overview");
        var cast = book.Chapters.Single(c => c.Section == "cast");
        var twice = cast.Markdown + "\n" + cast.Markdown[cast.Markdown.IndexOf("{{entry,", StringComparison.Ordinal)..];
        Assert.Equal(BookDraftSave.Saved, (await _drafts.SaveChapterAsync(dm, "dm", "en", "cast", twice, cast.Version)).Result);

        await _drafts.SetTemplateAsync(dm, "dm", BookTemplates.World);
        var now = (await _drafts.OpenAsync(dm, "dm", "en"))!;

        Assert.Equal(1, now.Followed!.Kept);
        var own = now.Chapters.Where(c => c.Own).Select(c => c.Title).ToList();
        Assert.Contains("House rules", own);
        Assert.Equal(2, own.Count);
        Assert.All(now.Chapters.Where(c => c.Own), c => Assert.Contains("(#ch-" + c.Section + ")", now.Chapters[0].Markdown));
        Assert.Equal("overview", now.Chapters[now.Chapters.ToList().FindIndex(c => c.Title == "House rules") - 1].Section);
    }
}
