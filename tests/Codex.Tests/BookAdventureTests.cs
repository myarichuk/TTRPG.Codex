using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Codex.Core;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Book;
using Newtonsoft.Json;
using Xunit;

namespace Codex.Tests;

/// <summary>The Adventure path (docs/BOOK_EXPORT.md 61): the campaign's own chapters in their order, each with what it lists, and nothing lost beside them.</summary>
public class BookAdventureTests
{
    private static WikiPageDocument Chapter(string id, string title, double order, string body, string[] contents, params string[] leadsTo) => new()
    {
        Id = id, Title = title, Slug = id, Kind = WikiPageKind.Chapter, Body = body,
        Chapter = new WikiChapter { Order = order, Contents = [.. contents], LeadsTo = [.. leadsTo] }
    };

    private static WikiPageDocument Page(string id, string title, WikiPageKind kind, string body) => new() { Id = id, Title = title, Slug = id, Kind = kind, Body = body };

    private static PreparedEncounterDocument Fight(string id, string name, string? place) => new() { Id = "preparedencounters/" + id, Name = name, RegionId = "r1", PlaceId = place, Notes = "Notes of " + name };

    private static BookSource Coast(WikiPageDocument[] chapters, string template = BookTemplates.Adventure, BookAudience audience = BookAudience.Dm) => new(
        audience, new BookCampaign("c1", "Saltmere", "srd5e", "", "A drowned coast.", ["srd5e"]),
        [new ActorDocument { Id = "a1", Name = "Maud", Kind = ActorKind.NonPlayerCharacter, Visibility = ActorVisibility.Known, Biography = "Sold the clapper." }], [], [],
        [
            new RegionDocument { Id = "r1", Name = "The Bay", Locations = [
                new LocationDocument { Id = "l1", Name = "Sunken Quay", Description = "Green steps go down. [[actor:a1]] waits there." },
                new LocationDocument { Id = "l2", Name = "Bell Wreck", ParentId = "l1", Description = "It still rings." },
                new LocationDocument { Id = "l3", Name = "Fish Market", Description = "Nobody lists the market." }] },
            new RegionDocument { Id = "r2", Name = "The Fens", Locations = [new LocationDocument { Id = "l4", Name = "Toll House", Description = "One coin, or one true name." }] }
        ],
        [.. chapters, Page("w1", "Silence the Bell", WikiPageKind.Quest, "Find who rings it."), Page("w2", "House rules", WikiPageKind.General, "No singing.")],
        [], [], [])
    {
        Template = template,
        Prepared = audience == BookAudience.Dm ? [Fight("1", "Up the steps", "l1"), Fight("2", "In the reeds", null)] : []
    };

    private static readonly WikiPageDocument[] Two =
    [
        Chapter("c-low", "Low Water", 2, "The tide goes out.", ["place:l1", "place:r2", "place:gone"]),
        Chapter("c-bell", "The Bell Below", 1, "The bell has rung three nights running.\n\nThe party can go anywhere.", ["place:l1", "place:l2", "encounter:preparedencounters/2", "encounter:preparedencounters/1", "page:w1"], "c-low")
    ];

    private static IReadOnlyList<BookDraftGenerated> Book(BookSource source, string language = "en") => BookDraftWriter.Generate(source, language, null);

    private static string Text(IReadOnlyList<BookDraftGenerated> book, string section) => book.Single(c => c.Section == section).Markdown;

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
    public void TheCampaignsChapters_AreTheBooks_InTheirOrder_WithWhatEachListsInIt()
    {
        var book = Book(Coast(Two));
        Assert.Equal(["front", "overview", BookSlots.ChapterSection("c-bell"), BookSlots.ChapterSection("c-low"), "gazetteer", "pages"], book.Select(c => c.Section));
        Assert.Equal(["Chapter 1: The Bell Below", "Chapter 2: Low Water"], book.Skip(2).Take(2).Select(c => c.Title));

        // The opening paragraph, what the GM needs at a glance, the rest of the text, the places with who and what is there, the quest and the loose fight.
        var bell = Text(book, BookSlots.ChapterSection("c-bell"));
        InOrder(bell, "The bell has rung", "{{glance,wide", "Places**", "Sunken Quay", "Bell Wreck", "Quests**", "Silence the Bell", "Encounters**", "In the reeds", "Up the steps", "Leads to**", "Chapter 2", "}}",
            "The party can go anywhere.", "## Sunken Quay", "### Maud", "### Up the steps", "### Bell Wreck", "## Silence the Bell", "## Encounters", "### In the reeds");

        // Printed once, and linked from the second chapter that lists it; a whole region comes with its places; what is gone is not mentioned.
        var low = Text(book, BookSlots.ChapterSection("c-low"));
        InOrder(low, "Comes after**", "Chapter 1", "Places**", "](#e-" + BookSlots.KeyFor(BookSlots.LocationSubject("r1", "l1")) + ")", "The Fens", "## The Fens", "### Toll House");
        Assert.DoesNotContain("Green steps", low);
        Assert.DoesNotContain("gone", low);
    }

    [Fact]
    public void WhatNoChapterLists_IsStillInTheBook_AndNothingIsInItTwice()
    {
        var book = Book(Coast(Two));
        Assert.Contains("Nobody lists the market.", Text(book, "gazetteer"));
        Assert.Contains("No singing.", Text(book, "pages"));
        foreach (var said in new[] { "Green steps", "It still rings", "Nobody lists", "One coin", "Find who rings", "No singing", "Sold the clapper", "Notes of Up", "Notes of In", "The tide goes out" })
        {
            Assert.Equal(1, book.Sum(c => c.Markdown.Split(said).Length - 1));
        }
    }

    [Theory]
    [InlineData(BookTemplates.World)]
    [InlineData(BookTemplates.OneShot)]
    [InlineData(BookTemplates.Classic)]
    public void InAnotherLayout_TheChaptersAreAmongThePages_InTheirOrder(string template) =>
        InOrder(Text(Book(Coast(Two, template)), "pages"), "## Chapters", "### The Bell Below", "The bell has rung", "### Low Water", "The tide goes out.");

    [Fact]
    public void AChapterWithNothingToSayAtAGlance_HasNoPanel_AndOneThatSaysItsNumberIsNotNumberedTwice()
    {
        var book = Book(Coast([Chapter("c1", "Chapter One. Arrival", 1, "## Notes\n\nThey arrive.", [])]));
        var chapter = book.Single(c => c.Section == BookSlots.ChapterSection("c1"));
        Assert.Equal("Chapter One. Arrival", chapter.Title);
        Assert.DoesNotContain("glance", chapter.Markdown);
        Assert.Contains("They arrive.", chapter.Markdown);
        // A chapter that is only a title is one, not a name in a line.
        Assert.DoesNotContain("Also mentioned", Text(Book(Coast([Chapter("c1", "Arrival", 1, "", [])])), BookSlots.ChapterSection("c1")));
    }

    [Fact]
    public void ThePartysBook_HasASharedChaptersText_AndNoPanel()
    {
        var book = Book(Coast([Chapter("c1", "The Bell Below", 1, "The bell has rung.", [])], audience: BookAudience.Party));
        var chapter = Text(book, BookSlots.ChapterSection("c1"));
        Assert.Contains("The bell has rung.", chapter);
        Assert.DoesNotContain("glance", chapter);
        Assert.Contains("Green steps", Text(book, "gazetteer"));
    }

    [Theory]
    [InlineData(null, true, BookTemplates.Adventure)]
    [InlineData(null, false, BookTemplates.World)]
    [InlineData(BookTemplates.Adventure, false, BookTemplates.World)]
    [InlineData(BookTemplates.World, true, BookTemplates.World)]
    [InlineData(BookTemplates.OneShot, true, BookTemplates.OneShot)]
    [InlineData("of a newer version", true, BookTemplates.Adventure)]
    public void Automatic_FollowsTheChapters(string? setting, bool chapters, string expected) => Assert.Equal(expected, BookTemplates.Resolve(setting, chapters));

    [Fact]
    public void Levels_AreSaidAsTheyWereNamed()
    {
        Assert.Equal("3–5", new WikiChapter { LevelFrom = 5, LevelTo = 3 }.Levels);
        Assert.Equal("4", new WikiChapter { LevelTo = 4 }.Levels);
        Assert.Equal("4", new WikiChapter { LevelFrom = 4, LevelTo = 4 }.Levels);
        Assert.Null(new WikiChapter().Levels);
    }

    [Fact]
    public void ACopyOfTheCampaign_KeepsWhatAChapterListsAndLeadsTo()
    {
        var (place, plan, next) = (Guid.NewGuid().ToString(), "preparedencounters/" + Guid.NewGuid(), Guid.NewGuid().ToString());
        var json = JsonConvert.SerializeObject(Chapter("c1", "One", 1, "", [WikiChapter.Place(place), WikiChapter.Encounter(plan)], next));
        var copy = JsonConvert.DeserializeObject<WikiPageDocument>(CampaignExportService.WithIds(json, new Dictionary<string, string> { [place] = "p-new", [plan] = "e-new", [next] = "n-new" }))!;
        Assert.Equal(["place:p-new", "encounter:e-new"], copy.Chapter!.Contents);
        Assert.Equal(["n-new"], copy.Chapter.LeadsTo);
    }
}

/// <summary>Chapters as they are stored, and what of them reaches a player and the draft of a book.</summary>
public class BookAdventureStoreTests : IClassFixture<RavenDbFixture>
{
    private const string Gm = "gm";
    private readonly CampaignRepository _campaigns;
    private readonly RavenWikiRepository _wiki;
    private readonly RegionRepository _regions;
    private readonly BookSourceReader _reader;
    private readonly BookDrafts _drafts;

    public BookAdventureStoreTests(RavenDbFixture fixture)
    {
        var db = fixture.Open(fixture.DbName);
        var actors = new ActorRepository(db);
        var (sessions, notes, facts, encounters, homebrew) = (new RavenSessionRepository(db), new RavenNoteRepository(db), new FactRepository(db), new RavenEncounterRepository(db), new RavenHomebrewRepository(db));
        (_wiki, _regions) = (new RavenWikiRepository(db), new RegionRepository(db));
        var store = new RavenBookDraftRepository(db);
        _campaigns = new CampaignRepository(db, new NoOpSystemCatalog(), actors, sessions, notes, _regions, facts, homebrew, encounters, _wiki, bookDraftRepository: store);
        _reader = new BookSourceReader(_campaigns, actors, sessions, encounters, facts, notes, _regions, homebrew, _wiki);
        _drafts = new BookDrafts(_reader, store, new RavenBookArtRepository(db), new BookArtReader(new RavenMediaStore(db)), new CampaignAccessResolver(_campaigns), campaigns: _campaigns);
    }

    private async Task<(CampaignAccess Dm, RegionDocument Region)> SeedAsync()
    {
        var id = "path-" + Guid.NewGuid().ToString("N");
        await _campaigns.SaveAsync(new CampaignDocument
        {
            Id = id, Name = "Saltmere", SystemId = "srd5e", OwnerId = Gm, Description = "A coast.", ActivePacks = { "srd5e" },
            Members = { new CampaignMember { UserId = Gm, Role = CampaignRole.DM }, new CampaignMember { UserId = "player", Role = CampaignRole.Player } }
        });
        var dm = new CampaignAccess(id, Gm, CampaignRole.DM);
        var region = new RegionDocument
        {
            Id = "r-" + id, CampaignId = id, Name = "The Coast",
            Locations = [new LocationDocument { Id = "l1", Name = "The Bell", Description = "An inn.", Visibility = ActorVisibility.Known }, new LocationDocument { Id = "l2", Name = "The Light", Description = "A tower.", Visibility = ActorVisibility.Known }]
        };
        await _regions.SaveAsync(region, dm);
        return (dm, region);
    }

    private async Task<WikiPageDocument> SaveAsync(CampaignAccess dm, string title, WikiChapter chapter, WikiVisibility visibility = WikiVisibility.DmOnly)
    {
        var page = new WikiPageDocument { Title = title, Body = "Text of " + title, Kind = WikiPageKind.Chapter, Chapter = chapter, Visibility = visibility };
        Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(page, dm));
        return (await _wiki.GetVisibleByIdAsync(page.Id, dm))!;
    }

    [Fact]
    public async Task APlayer_IsGivenASharedChapter_WithoutWhatItHoldsOrLeadsTo()
    {
        var (dm, _) = await SeedAsync();
        var page = await SaveAsync(dm, "The Bell Below", new WikiChapter { Order = 1.5, LevelFrom = 3, LevelTo = 4, Contents = ["place:l1"], LeadsTo = ["next"] }, WikiVisibility.Party);
        Assert.Equal((1.5, 3, 4), (page.Chapter!.Order, page.Chapter.LevelFrom, page.Chapter.LevelTo));
        Assert.Equal(["place:l1"], page.Chapter.Contents);
        Assert.Equal(["next"], page.Chapter.LeadsTo);

        var player = new CampaignAccess(dm.CampaignId, "player", CampaignRole.Player);
        foreach (var seen in new[] { (await _wiki.GetVisibleForCampaignAsync(player)).Single(), await _wiki.GetVisibleBySlugAsync(page.Slug, player), await _wiki.GetVisibleByIdAsync(page.Id, player) })
        {
            Assert.Empty(seen!.Chapter!.Contents);
            Assert.Empty(seen.Chapter.LeadsTo);
        }

        // An edit is kept, and a page that stops being a chapter keeps nothing of one.
        page.Chapter.Contents.Add("place:l2");
        Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(page, dm));
        page = (await _wiki.GetVisibleByIdAsync(page.Id, dm))!;
        Assert.Equal(["place:l1", "place:l2"], page.Chapter!.Contents);
        page.Kind = WikiPageKind.General;
        await _wiki.TrySaveAsync(page, dm);
        Assert.Null((await _wiki.GetVisibleByIdAsync(page.Id, dm))!.Chapter);
    }

    [Fact]
    public async Task APlayer_IsNotGivenAQuestsClues_NorToldThatThereAreAny()
    {
        var (dm, _) = await SeedAsync();
        var page = new WikiPageDocument
        {
            Title = "The Fifth Diver", Body = "Four divers are missing.", Kind = WikiPageKind.Quest, Visibility = WikiVisibility.Party,
            Mystery = new WikiMystery { Conclusions = [new MysteryConclusion { Text = "Maud did it", Clues = [new MysteryClue { Text = "Salt", Where = "place:l1" }, new MysteryClue()] }] }
        };
        Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(page, dm));
        page = (await _wiki.GetVisibleByIdAsync(page.Id, dm))!;
        // What nothing was written in is not stored.
        Assert.Equal("place:l1", Assert.Single(Assert.Single(page.Mystery!.Conclusions).Clues).Where);

        var player = new CampaignAccess(dm.CampaignId, "player", CampaignRole.Player);
        foreach (var seen in new[] { (await _wiki.GetVisibleForCampaignAsync(player)).Single(), await _wiki.GetVisibleBySlugAsync(page.Slug, player), await _wiki.GetVisibleByIdAsync(page.Id, player) }) Assert.Null(seen!.Mystery);
        Assert.Null((await _reader.ReadAsync(dm, BookAudience.Party))!.Wiki.Single().Mystery);

        page.Kind = WikiPageKind.General;
        await _wiki.TrySaveAsync(page, dm);
        Assert.Null((await _wiki.GetVisibleByIdAsync(page.Id, dm))!.Mystery);
    }

    [Fact]
    public async Task APlayer_IsNotGivenAFactionsPlans_AndTheyGoWithTheKind()
    {
        var (dm, _) = await SeedAsync();
        var page = new WikiPageDocument
        {
            Title = "Harbour Guild", Body = "Runs the docks.", Kind = WikiPageKind.Faction, Visibility = WikiVisibility.Party,
            Faction = new WikiFaction { Hides = "Sank the ferry", People = [new FactionMember { Who = "actor:a1", Role = "Treasurer" }, new FactionMember { Wants = "Nobody" }] }
        };
        Assert.Equal(SaveOutcome.Saved, await _wiki.TrySaveAsync(page, dm));
        page = (await _wiki.GetVisibleByIdAsync(page.Id, dm))!;
        // A row that names nobody is not stored.
        Assert.Equal("Treasurer", Assert.Single(page.Faction!.People).Role);

        var player = new CampaignAccess(dm.CampaignId, "player", CampaignRole.Player);
        foreach (var seen in new[] { (await _wiki.GetVisibleForCampaignAsync(player)).Single(), await _wiki.GetVisibleBySlugAsync(page.Slug, player), await _wiki.GetVisibleByIdAsync(page.Id, player) }) Assert.Null(seen!.Faction);
        Assert.Null((await _reader.ReadAsync(dm, BookAudience.Party))!.Wiki.Single().Faction);

        page.Kind = WikiPageKind.General;
        await _wiki.TrySaveAsync(page, dm);
        Assert.Null((await _wiki.GetVisibleByIdAsync(page.Id, dm))!.Faction);
    }

    [Fact]
    public async Task AQuestThatBecomesAMystery_TakesTheGmsEditsToItsChapter()
    {
        var (dm, region) = await SeedAsync();
        var page = new WikiPageDocument { Title = "The Fifth Diver", Body = "Four divers are missing.", Kind = WikiPageKind.Quest };
        await _wiki.TrySaveAsync(page, dm);
        Assert.True(await _drafts.SetTemplateAsync(dm, "dm", BookTemplates.Investigation));
        var view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        var chapter = view.Chapters.Single(c => c.Section == BookSlots.RegionSection(region.Id));
        Assert.Equal(BookDraftSave.Saved, (await _drafts.SaveChapterAsync(dm, "dm", "en", chapter.Section, chapter.Markdown.Replace("Four divers are missing.", "GM_DIVERS"), chapter.Version)).Result);

        page = (await _wiki.GetVisibleByIdAsync(page.Id, dm))!;
        page.Mystery = new WikiMystery { Conclusions = [new MysteryConclusion { Text = "Maud did it" }] };
        await _wiki.TrySaveAsync(page, dm);
        view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        Assert.Equal(BookSlots.ChapterSection(page.Id), Assert.Single(view.Chapters, c => c.Markdown.Contains("GM_DIVERS", StringComparison.Ordinal)).Section);
    }

    [Fact]
    public async Task ThePartysBook_IsLaidOutByTheChaptersTheyMayRead()
    {
        var (dm, _) = await SeedAsync();
        await SaveAsync(dm, "Hidden", new WikiChapter { Order = 1, Contents = ["place:l1"] });
        Assert.Equal(BookTemplates.Adventure, (await _reader.ReadAsync(dm, BookAudience.Dm))!.Template);
        var party = (await _reader.ReadAsync(dm, BookAudience.Party))!;
        Assert.Equal((BookTemplates.World, BookTemplates.World), (party.Template, party.CampaignTemplate));
        Assert.DoesNotContain(BookDraftWriter.Generate(party, "en", null), c => c.Markdown.Contains("Hidden", StringComparison.Ordinal));

        // Choosing it does not say that there are chapters either.
        await _drafts.SetTemplateAsync(dm, "party", BookTemplates.Adventure);
        Assert.Equal(BookTemplates.World, (await _reader.ReadAsync(dm, BookAudience.Party))!.Template);

        await SaveAsync(dm, "Shared", new WikiChapter { Order = 2, Contents = ["place:l1"] }, WikiVisibility.Party);
        var book = BookDraftWriter.Generate((await _reader.ReadAsync(dm, BookAudience.Party))!, "en", null);
        var chapter = Assert.Single(book, c => c.Section.StartsWith(BookSlots.ChapterSectionPrefix, StringComparison.Ordinal));
        Assert.Equal("Chapter 1: Shared", chapter.Title);
        Assert.DoesNotContain("An inn.", chapter.Markdown);
    }

    [Fact]
    public async Task WhereAChapterTakesAPlace_TheGmsEditsGoAlong()
    {
        var (dm, region) = await SeedAsync();
        var view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
        async Task EditAsync(string words, string with)
        {
            var chapter = view.Chapters.Single(c => c.Markdown.Contains(words, StringComparison.Ordinal) && c.Section != "front");
            Assert.Equal(BookDraftSave.Saved, (await _drafts.SaveChapterAsync(dm, "dm", "en", chapter.Section, chapter.Markdown.Replace(words, with), chapter.Version)).Result);
        }

        async Task<string> OpenAsync(string words, bool moved)
        {
            view = (await _drafts.OpenAsync(dm, "dm", "en"))!;
            Assert.Equal((moved, 0), (view.Followed!.Switched || view.Followed.Reshaped, view.Followed.Kept));
            return Assert.Single(view.Chapters, c => c.Markdown.Contains(words, StringComparison.Ordinal)).Section;
        }

        await EditAsync("An inn.", "GM_INN");

        // The first chapter makes it an Adventure path, a second takes the place over, and a change of a list moves it with no chapter coming or going.
        var one = await SaveAsync(dm, "One", new WikiChapter { Order = 2, Contents = ["place:l1"] });
        Assert.Equal(BookSlots.ChapterSection(one.Id), await OpenAsync("GM_INN", moved: true));
        var two = await SaveAsync(dm, "Two", new WikiChapter { Order = 1, Contents = ["place:l1"] });
        Assert.Equal(BookSlots.ChapterSection(two.Id), await OpenAsync("GM_INN", moved: true));
        Assert.Equal(BookSlots.ChapterSection(two.Id), await OpenAsync("GM_INN", moved: false));
        two.Chapter!.Contents.Clear();
        await _wiki.TrySaveAsync(two, dm);
        Assert.Equal(BookSlots.ChapterSection(one.Id), await OpenAsync("GM_INN", moved: true));

        // With the last chapter gone it is the World book again.
        await _wiki.TryDeleteAsync(one.Id, dm);
        await _wiki.TryDeleteAsync(two.Id, dm);
        Assert.Equal(BookSlots.RegionSection(region.Id), await OpenAsync("GM_INN", moved: true));
        Assert.Equal(BookTemplates.World, view.Template!.Campaign);
    }
}
