using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Book;

namespace Codex.Tests;

/// <summary>
/// The generator's fifth version (docs/BOOK_EXPORT.md 56): each thing is said once, in the entry it is about, and an entry with nothing to say
/// is a name in a line. What is put together must not tell the party who is behind a mask, or lose a picture.
/// </summary>
public partial class BookSourceTests
{
    private async Task<(IReadOnlyList<BookDraftGenerated> Party, IReadOnlyList<BookDraftGenerated> Gm)> BothAsync(CampaignAccess dm) =>
        (BookDraftWriter.Generate((await _reader.ReadAsync(dm, BookAudience.Party))!, "en", null), BookDraftWriter.Generate((await _reader.ReadAsync(dm, BookAudience.Dm))!, "en", null));

    private Task PageAsync(string campaignId, string id, string title, string body, string? place = null, string? actor = null) => _wiki.SaveAsync(new WikiPageDocument
    {
        Id = id, CampaignId = campaignId, Slug = id, Title = title, Body = body, PlaceId = place, ActorId = actor, Kind = place != null ? WikiPageKind.Place : WikiPageKind.Person,
        Visibility = WikiVisibility.Party, AuthorUserId = DmUser
    });

    [Fact]
    public async Task APlacesPage_IsPrintedInThePlace_Once_AndLinksToThePageLeadThere()
    {
        var (dm, id) = await SeedAsync();
        await PageAsync(id, "w-saltmere", "PUBLIC_Saltmere", "# PUBLIC_Saltmere\n\nPUBLIC_PAGE_TEXT", place: "l-known");
        await _actors.UpdateAsync("a-known", a => a.Biography = "From [[PUBLIC_Saltmere]].");

        var (party, gm) = await BothAsync(dm);

        var place = Key(BookSlots.LocationSubject("r-coast", "l-known"));
        foreach (var draft in new[] { party, gm })
        {
            Assert.Contains("PUBLIC_PAGE_TEXT", ChapterOf(draft, "gazetteer"));
            Assert.DoesNotContain("PUBLIC_PAGE_TEXT", ChapterOf(draft, "pages"));
            // The page's own title over its text would be the entry's heading a second time.
            Assert.Single(ChapterOf(draft, "gazetteer").Split('\n'), l => l.StartsWith('#') && l.Contains("Saltmere", StringComparison.Ordinal));
            Assert.Contains("From [PUBLIC\\_Saltmere](#e-" + place + ").", ChapterOf(draft, "cast"));
        }

        // A page that was started from the place's description repeats it: it is printed once.
        await PageAsync(id, "w-saltmere", "PUBLIC_Saltmere", "PUBLIC_SALTMERE_DESC\n\nPUBLIC_MORE", place: "l-known");
        var again = ChapterOf((await BothAsync(dm)).Party, "gazetteer");
        Assert.Equal(2, again.Split("PUBLIC_SALTMERE_DESC").Length);
        Assert.Contains("PUBLIC_MORE", again);
    }

    [Fact]
    public async Task APageAboutSomeoneInAMask_StaysAPageInThePartysBook()
    {
        var (dm, id) = await SeedAsync();
        await PageAsync(id, "w-count", "PUBLIC_The Count", "PUBLIC_COUNT_TEXT", actor: "a-unknown");
        await PageAsync(id, "w-vera", "PUBLIC_On Vera", "PUBLIC_VERA_TEXT", actor: "a-known");

        var (party, gm) = await BothAsync(dm);

        // Printed under the stranger, the page would say whose mask it is.
        Assert.Contains("PUBLIC_COUNT_TEXT", ChapterOf(party, "pages"));
        Assert.DoesNotContain("PUBLIC_COUNT_TEXT", ChapterOf(party, "cast"));
        Assert.Contains("PUBLIC_COUNT_TEXT", ChapterOf(gm, "cast"));
        Assert.Contains("PUBLIC_VERA_TEXT", ChapterOf(party, "cast"));
        Assert.DoesNotContain("PUBLIC_VERA_TEXT", ChapterOf(party, "pages"));
    }

    [Fact]
    public async Task CopiesOfACreature_AreOneEntry_AndNamesWithNothingToSayAreALine()
    {
        var (dm, id) = await SeedAsync();
        for (var i = 1; i <= 3; i++)
        {
            await _actors.SaveAsync(new ActorDocument { Id = "a-wolf-" + i, CampaignId = id, Name = "PUBLIC_Wolf " + i, Kind = ActorKind.Monster, Visibility = ActorVisibility.Known, Biography = "PUBLIC_HOWLS" });
            await _actors.SaveAsync(new ActorDocument { Id = "a-rat-" + i, CampaignId = id, Name = "PUBLIC_Rat " + i, Kind = ActorKind.Monster, Visibility = ActorVisibility.Known });
        }

        await _actors.SaveAsync(new ActorDocument { Id = "a-wolf-4", CampaignId = id, Name = "PUBLIC_Wolf 4", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known, Biography = "PUBLIC_LIMPS" });
        await _actors.UpdateAsync("a-known", a => a.Biography = "Saw [[actor:a-wolf-3]] and [[actor:a-rat-2]].");

        var (party, _) = await BothAsync(dm);
        var cast = ChapterOf(party, "cast");

        Assert.Equal(2, cast.Split("PUBLIC_HOWLS").Length);
        Assert.Contains("\n## PUBLIC\\_Wolf\n", cast);
        // One with words of its own is not a copy.
        Assert.Contains("\n## PUBLIC\\_Wolf 4\n\nPUBLIC_LIMPS", cast);
        // The rats have nothing to say: no heading, no marker, no line in the contents, no link; their name in the closing line, once.
        Assert.Contains("\n## Also mentioned\n\n", cast);
        Assert.Equal("PUBLIC\\_Rat", cast.TrimEnd().Split('\n')[^1].Split(" · ")[0]);
        Assert.DoesNotContain(Key("actor:a-rat-1"), All(party));
        Assert.Contains("Saw [PUBLIC\\_Wolf 3](#e-" + Key("actor:a-wolf-1") + ") and PUBLIC\\_Rat 2.", cast);
        Assert.Subset(Markers(party), System.Text.RegularExpressions.Regex.Matches(All(party), @"\(#e-([a-z0-9]+)\)").Select(m => m.Groups[1].Value).ToHashSet());

        // A picture put in a rat's place in the book, or in a copy's, still prints: the rat gets its heading back.
        var source = (await _reader.ReadAsync(dm, BookAudience.Party))!;
        BookArtPicture Drawn(string actor) => new() { Slot = Key("actor:" + actor), BuiltFrom = BookArtDocument.Party, Attachment = actor };
        var stored = new BookArtDocument { CampaignId = id, Pictures = [Drawn("a-rat-1"), Drawn("a-wolf-2")] };
        var pictured = ChapterOf(BookDraftWriter.Generate(source, "en", stored), "cast");
        Assert.Contains("\n## PUBLIC\\_Rat\n\n{{portrait\n", pictured);
        Assert.Contains("\n## PUBLIC\\_Wolf\n\n{{portrait\n![PUBLIC\\_Wolf](art:" + Key("actor:a-wolf-1") + ")", pictured);
    }

    [Fact]
    public async Task WhatThePlayersAreTold_IsTheGmsTextToReadAloud_AndPlainTextToTheParty()
    {
        var (dm, _) = await SeedAsync();
        await _actors.UpdateAsync("a-known", a =>
        {
            a.PublicDescription = "PUBLIC_LOOK";
            a.Biography = "PUBLIC_BIO\n\n:::dm\nCANARY_TRUTH\n:::\n\n:::players\nPUBLIC_TOLD\n:::";
        });

        var (party, gm) = await BothAsync(dm);

        Assert.Contains("{{descriptive\nPUBLIC_LOOK\n}}", ChapterOf(gm, "cast"));
        Assert.Contains("{{descriptive\nPUBLIC_TOLD\n}}", ChapterOf(gm, "cast"));
        Assert.Contains("PUBLIC_TOLD", ChapterOf(party, "cast"));
        Assert.DoesNotContain("{{descriptive", All(party));
        Assert.DoesNotContain("CANARY", All(party));
        // The tagline is the cover's; the introduction does not say it again.
        Assert.DoesNotContain("PUBLIC\\_TAGLINE", ChapterOf(party, "overview"));
    }
}
