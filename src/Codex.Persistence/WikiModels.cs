using Codex.Core;
using Codex.Rules;
using Codex.Runtime;
using Raven.Client.Documents;
using Raven.Client.Documents.Indexes;
using Raven.Client.Documents.Linq;

namespace Codex.Persistence;

public enum WikiVisibility
{
    /// <summary>Only the DM can open the page, and the players of the characters in <see cref="WikiPageDocument.KnownTo"/>. Links to it from party pages render as plain text for players.</summary>
    DmOnly,

    /// <summary>Every campaign member can read it.</summary>
    Party
}

/// <summary>What a page is about. A person can be promoted to the cast and a place to the world map; the page then links to
/// what it became (<see cref="WikiPageDocument.ActorId"/>, <see cref="WikiPageDocument.PlaceId"/>).</summary>
public enum WikiPageKind
{
    General,
    Person,
    Place,
    Faction,
    Quest,

    /// <summary>A chapter of the adventure: what it holds and where it leads is in <see cref="WikiPageDocument.Chapter"/>.</summary>
    Chapter
}

/// <summary>
/// What a page of kind <see cref="WikiPageKind.Chapter"/> has beside its text. A chapter is a container with an order, not a step in a script: it
/// says what belongs to it, and which chapters the party may come to from it. The GM's plan: a player is given none of what it names.
/// </summary>
public class WikiChapter
{
    /// <summary>Where it stands among the chapters. Any number: a chapter put between two others takes one between theirs, so moving one changes no other page.</summary>
    public double Order { get; set; }

    /// <summary>The levels the party has from its start to its end; null where the GM named none.</summary>
    public int? LevelFrom { get; set; }
    public int? LevelTo { get; set; }

    /// <summary>What belongs to it, in the GM's order, as the keys below: places and whole regions, prepared encounters, wiki pages. One whose
    /// subject is gone means nothing.</summary>
    public List<string> Contents { get; set; } = new();

    /// <summary>The ids of the chapters it leads to.</summary>
    public List<string> LeadsTo { get; set; } = new();

    private const string PlacePrefix = "place:";
    private const string EncounterPrefix = "encounter:";
    private const string PagePrefix = "page:";

    /// <summary>The key of a place, or of a whole region.</summary>
    public static string Place(string id) => PlacePrefix + id;

    public static string Encounter(string id) => EncounterPrefix + id;

    public static string Page(string id) => PagePrefix + id;

    /// <summary>"3–5", "3", or null when no level is named.</summary>
    public string? Levels => LevelFrom is { } from && LevelTo is { } to && from != to ? Math.Min(from, to) + "–" + Math.Max(from, to)
        : (LevelFrom ?? LevelTo)?.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The chapters among <paramref name="pages"/>, in their order.</summary>
    public static IReadOnlyList<WikiPageDocument> InOrder(IEnumerable<WikiPageDocument> pages) =>
        [.. pages.Where(p => p.Kind == WikiPageKind.Chapter).OrderBy(p => p.Chapter?.Order ?? double.MaxValue).ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id, StringComparer.Ordinal)];

    public WikiChapter Copy() => new() { Order = Order, LevelFrom = LevelFrom, LevelTo = LevelTo, Contents = [.. Contents], LeadsTo = [.. LeadsTo] };
}

/// <summary>
/// What a quest that is a mystery has beside its text: what the party must work out, the clues to each part of it, and who is suspected. The GM's
/// plan, as <see cref="WikiChapter"/> is: a player is given none of it.
/// </summary>
public class WikiMystery
{
    /// <summary>With fewer clues than this a conclusion is easily missed: the party overlooks one, misreads another and still has one left.</summary>
    public const int EnoughClues = 3;

    public List<MysteryConclusion> Conclusions { get; set; } = new();
    public List<MysterySuspect> Suspects { get; set; } = new();

    /// <summary>The key of a member of the cast; the rest are <see cref="WikiChapter"/>'s.</summary>
    public static string Person(string actorId) => "actor:" + actorId;

    public WikiMystery Copy() => new()
    {
        Conclusions = [.. Conclusions.Select(c => new MysteryConclusion { Text = c.Text, LeadsTo = c.LeadsTo, Clues = [.. c.Clues.Select(k => new MysteryClue { Text = k.Text, Where = k.Where })] })],
        Suspects = [.. Suspects.Select(s => new MysterySuspect { Who = s.Who, Says = s.Says, Truth = s.Truth })]
    };

    /// <summary>A copy without the lines nothing was written in, or null when nothing is left.</summary>
    public WikiMystery? Tidied()
    {
        var kept = Copy();
        foreach (var conclusion in kept.Conclusions)
        {
            conclusion.Text = conclusion.Text.Trim();
            conclusion.Clues.ForEach(c => c.Text = c.Text.Trim());
            conclusion.Clues.RemoveAll(c => c.Text.Length == 0);
        }

        kept.Suspects.ForEach(s => (s.Says, s.Truth) = (s.Says.Trim(), s.Truth.Trim()));
        kept.Conclusions.RemoveAll(c => c.Text.Length == 0 && c.Clues.Count == 0);
        kept.Suspects.RemoveAll(s => s.Who.Length == 0);
        return kept.Conclusions.Count + kept.Suspects.Count == 0 ? null : kept;
    }
}

/// <summary>Something the party must work out. <see cref="LeadsTo"/>: where knowing it sends them, a key as <see cref="MysteryClue.Where"/>; or empty.</summary>
public class MysteryConclusion
{
    public string Text { get; set; } = string.Empty;
    public string LeadsTo { get; set; } = string.Empty;
    public List<MysteryClue> Clues { get; set; } = new();
}

/// <summary>A clue, and where it is found: the key of a place, a character, an encounter or a page; empty when it can turn up anywhere.</summary>
public class MysteryClue
{
    public string Text { get; set; } = string.Empty;
    public string Where { get; set; } = string.Empty;
}

/// <summary>Someone suspected: the key of a character or a page, what they say, and what is true of them.</summary>
public class MysterySuspect
{
    public string Who { get; set; } = string.Empty;
    public string Says { get; set; } = string.Empty;
    public string Truth { get; set; } = string.Empty;
}

/// <summary>
/// What a faction has beside its text: what it is after and hides, who is in it, and how it stands with the others. The GM's plan, as
/// <see cref="WikiMystery"/> is: a player is given none of it.
/// </summary>
public class WikiFaction
{
    public string Wants { get; set; } = string.Empty;
    public string Hides { get; set; } = string.Empty;
    public List<FactionMember> People { get; set; } = new();
    public List<FactionTie> Ties { get; set; } = new();

    public WikiFaction Copy() => new()
    {
        Wants = Wants, Hides = Hides,
        People = [.. People.Select(p => new FactionMember { Who = p.Who, Role = p.Role, Wants = p.Wants, Hides = p.Hides })],
        Ties = [.. Ties.Select(t => new FactionTie { With = t.With, Stands = t.Stands, Holds = t.Holds })]
    };

    /// <summary>A copy without the lines that name nobody, or null when nothing is left.</summary>
    public WikiFaction? Tidied()
    {
        var kept = Copy();
        (kept.Wants, kept.Hides) = (kept.Wants.Trim(), kept.Hides.Trim());
        kept.People.ForEach(p => (p.Role, p.Wants, p.Hides) = (p.Role.Trim(), p.Wants.Trim(), p.Hides.Trim()));
        kept.Ties.ForEach(t => (t.Stands, t.Holds) = (t.Stands.Trim(), t.Holds.Trim()));
        kept.People.RemoveAll(p => p.Who.Length == 0);
        kept.Ties.RemoveAll(t => t.With.Length == 0);
        return kept.Wants.Length + kept.Hides.Length + kept.People.Count + kept.Ties.Count == 0 ? null : kept;
    }
}

/// <summary>Someone in a faction: the key of a character or a page (<see cref="WikiMystery.Person"/>), what they are in it, and what they want and hide themselves.</summary>
public class FactionMember
{
    public string Who { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Wants { get; set; } = string.Empty;
    public string Hides { get; set; } = string.Empty;
}

/// <summary>How a faction stands with another or with a person, and what it holds over them.</summary>
public class FactionTie
{
    public string With { get; set; } = string.Empty;
    public string Stands { get; set; } = string.Empty;
    public string Holds { get; set; } = string.Empty;
}

/// <summary>
/// One page of a campaign's world wiki. Pages link to each other with <c>[[Page title]]</c>;
/// <see cref="Links"/> is the normalised list of slugs the body points at, kept up to date on
/// save so backlinks are one query. The DM writes pages; players comment with notes
/// (<see cref="NoteDocument"/> with target <c>wiki:{slug}</c>).
/// </summary>
public class WikiPageDocument
{
    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;

    /// <summary>URL-safe, unique within the campaign; derived from the title on first save.</summary>
    public string Slug { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    private Tuple<string, string>? titleSlug;

    /// <summary>The slug of <see cref="Title"/>, which a link may name the page by. Kept, because telling which page a link reaches asks it of
    /// every page of the wiki, for every link.</summary>
    internal string TitleSlug
    {
        get
        {
            if (titleSlug?.Item1 != Title) titleSlug = Tuple.Create(Title, WikiText.Slugify(Title));
            return titleSlug!.Item2;
        }
    }

    public string Body { get; set; } = string.Empty;
    public WikiVisibility Visibility { get; set; } = WikiVisibility.DmOnly;

    /// <summary>The characters (<see cref="ActorDocument.Id"/>) whose players may read a page that is not shared with the party: one made from an idea of theirs
    /// (<see cref="WorldIdea"/>). Means nothing on a <see cref="WikiVisibility.Party"/> page.</summary>
    public List<string> KnownTo { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public WikiPageKind Kind { get; set; } = WikiPageKind.General;

    /// <summary>The cast member this page is about (<see cref="ActorDocument.Id"/>), or empty. Set when the page is promoted to
    /// the cast; the texts are copied once, not kept in step.</summary>
    public string? ActorId { get; set; }

    /// <summary>The place on the world map this page is about (<see cref="LocationDocument.Id"/>), or empty. The page shows the
    /// place's picture, and sharing the page reveals the place.</summary>
    public string? PlaceId { get; set; }

    /// <summary>On a page of kind <see cref="WikiPageKind.Chapter"/>, its order, levels, contents and what it leads to; null on every other.</summary>
    public WikiChapter? Chapter { get; set; }

    /// <summary>On a page of kind <see cref="WikiPageKind.Quest"/> that is a mystery, its conclusions, clues and suspects; null on every other.</summary>
    public WikiMystery? Mystery { get; set; }

    /// <summary>On a page of kind <see cref="WikiPageKind.Quest"/>, whether the party is through with it: it leaves the overview's list. False on every other.</summary>
    public bool QuestDone { get; set; }

    /// <summary>On a page of kind <see cref="WikiPageKind.Faction"/>, its aims, people and ties, once any are written; null on every other.</summary>
    public WikiFaction? Faction { get; set; }

    /// <summary>The slugs of this page's <c>[[Title]]</c> links, as written; <see cref="WikiLinks"/> says which page each reaches.</summary>
    public List<string> Links { get; set; } = new();

    /// <summary>True once the page's illustration is stored as its "art" attachment; <see cref="ArtVersion"/> busts caches. A page
    /// about a place shows the place's picture instead, so a place never has two.</summary>
    public bool HasArt { get; set; }
    public int ArtVersion { get; set; }

    public string AuthorUserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public interface IWikiRepository
{
    /// <summary>Pages the caller may read: all of them for the DM; for everyone else, Party ones and those known to a character of theirs.</summary>
    Task<IEnumerable<WikiPageDocument>> GetVisibleForCampaignAsync(CampaignAccess access);

    Task<WikiPageDocument?> GetVisibleBySlugAsync(string slug, CampaignAccess access);

    /// <summary>One page by its id, under the same rules, without reading the rest of the wiki. So a player's copy comes with no
    /// <see cref="WikiPageDocument.Links"/>: which of those they may open is told by the other pages.</summary>
    Task<WikiPageDocument?> GetVisibleByIdAsync(string id, CampaignAccess access);

    /// <summary>Creates or updates a page. DM only. Assigns the slug on first save and refreshes <see cref="WikiPageDocument.Links"/>.</summary>
    /// <remarks>A page this repository handed out is saved only over the version it was handed out at (see <see cref="DocumentVersions"/>).</remarks>
    Task<SaveOutcome> TrySaveAsync(WikiPageDocument page, CampaignAccess access);

    Task<bool> TryDeleteAsync(string id, CampaignAccess access);

    /// <summary>Reveals block <paramref name="block"/> of a page's body to the party (<see cref="SecretAudience.Party"/>), to the
    /// characters <paramref name="knowers"/> (<see cref="SecretAudience.Some"/>), or hides it again (<see cref="SecretAudience.Dm"/>);
    /// see <see cref="SecretText.SetAudience"/>. <paramref name="expectedInner"/> is the block's text as the DM saw it. DM only.</summary>
    Task<SecretChange> TrySetSecretAsync(string pageId, int block, string expectedInner, SecretAudience to, IReadOnlyList<string>? knowers, CampaignAccess access);

    /// <summary>Puts <paramref name="version"/> beside DM block <paramref name="block"/> as what the players are told
    /// (a <c>:::players</c> block right after it, replacing the one there); see <see cref="SecretText.SetPlayersVersion"/>.
    /// <paramref name="expectedInner"/> is the block's text as the DM saw it. DM only.</summary>
    Task<SecretChange> TrySetPlayersVersionAsync(string pageId, int block, string expectedInner, string version, CampaignAccess access);

    /// <summary>Makes the page the page of cast member <paramref name="actorId"/>: sets its kind and its <see cref="WikiPageDocument.ActorId"/>
    /// and nothing else, on the page as stored, so an edit or a reveal made meanwhile is kept. A page already linked to another
    /// character keeps that link unless it is <paramref name="replacing"/> (one the caller found gone). Returns the character the
    /// page is linked to afterwards, or null when there is no such page or the caller is not the DM. DM only.</summary>
    Task<string?> TryLinkActorAsync(string pageId, string actorId, WikiPageKind kind, string? replacing, CampaignAccess access);

    /// <summary>Records that the page's illustration was stored (or removed) and bumps its version. DM only.</summary>
    Task<bool> SetArtAsync(string id, bool hasArt, CampaignAccess access);

    /// <summary>Every page regardless of visibility - export only.</summary>
    Task<IEnumerable<WikiPageDocument>> GetAllForCampaignAsync(string campaignId);

    Task SaveAsync(WikiPageDocument page);
    Task DeleteAllForCampaignAsync(string campaignId);
}

/// <summary>How asking to reveal or hide a block of a page went.</summary>
public enum SecretChange
{
    Done,

    /// <summary>The block is not what the DM saw: the page was edited since, or the block is gone. Nothing changed.</summary>
    Stale,

    /// <summary>Not the DM's, no such page, or a block that cannot be changed that way. Nothing changed.</summary>
    Refused
}

public class WikiByCampaignIndex : AbstractIndexCreationTask<WikiPageDocument>
{
    public WikiByCampaignIndex()
    {
        Map = pages => from page in pages
                       select new
                       {
                           page.CampaignId,
                           page.Slug,
                           page.Visibility,
                           page.KnownTo,
                           page.Links,
                           page.UpdatedAt
                       };
    }
}

public class RavenWikiRepository(RavenDbService dbService) : IWikiRepository
{
    public async Task<IEnumerable<WikiPageDocument>> GetVisibleForCampaignAsync(CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var query = session.Query<WikiPageDocument, WikiByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(p => p.CampaignId == access.CampaignId);
        var owned = access.IsDm ? null : await OwnedActors.OfAsync(session, access);
        if (owned != null)
        {
            query = OpenTo(query, owned);
        }

        var pages = (await query.ToListAsync()).OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();
        if (owned == null)
        {
            pages.ForEach(p => DocumentVersions.Track(session, p));
        }
        else
        {
            var visible = pages.ToList();
            foreach (var page in pages)
            {
                RedactForPlayer(page, visible, owned);
            }
        }

        return pages;
    }

    /// <summary>The pages a player owning <paramref name="ownedActorIds"/> may open.</summary>
    private static IRavenQueryable<WikiPageDocument> OpenTo(IRavenQueryable<WikiPageDocument> pages, IReadOnlySet<string> ownedActorIds) =>
        ownedActorIds.Count == 0 ? pages.Where(p => p.Visibility == WikiVisibility.Party)
            : pages.Where(p => p.Visibility == WikiVisibility.Party || p.KnownTo.ContainsAny(ownedActorIds));

    // Pages handed to a player with their secret blocks taken out. A page in here is never saved, which would write the
    // player's copy over the DM's text; only the DM saves, and the DM is never given one, so this only guards the future.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WikiPageDocument, object> Redacted = new();

    /// <summary>The page as a player owning <paramref name="ownedActorIds"/> reads it: the body without the blocks they may not
    /// read (revealed blocks keep their markers and time, so the page can show them as new), and links only to what that body
    /// links to (and, when <paramref name="visiblePages"/> is given, only to pages the player may open, by slug or title as
    /// <see cref="WikiLinks"/> reads them), so neither the link count nor "pages linking here" points at a secret.</summary>
    private static void RedactForPlayer(WikiPageDocument page, IReadOnlyList<WikiPageDocument>? visiblePages, IReadOnlySet<string> ownedActorIds)
    {
        page.Body = SecretText.ForPlayersMarked(page.Body, ownedActorIds);
        page.Links = WikiText.ExtractLinks(page.Body).Select(WikiText.Slugify).Distinct()
            .Where(slug => visiblePages == null || visiblePages.Any(p => WikiLinks.Reaches(slug, p)))
            .ToList();
        // What a chapter holds and leads to names places, fights and chapters the players may not know of; its place among them they may see.
        if (page.Chapter is { } chapter) page.Chapter = new WikiChapter { Order = chapter.Order, LevelFrom = chapter.LevelFrom, LevelTo = chapter.LevelTo };
        // Not even that it is a mystery: a player who knows there are clues looks for them.
        page.Mystery = null;
        page.Faction = null;
        Redacted.AddOrUpdate(page, page);
    }

    public async Task<WikiPageDocument?> GetVisibleBySlugAsync(string slug, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var page = await session.Query<WikiPageDocument, WikiByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .FirstOrDefaultAsync(p => p.CampaignId == access.CampaignId && p.Slug == slug);
        if (page == null)
        {
            return null;
        }

        if (access.IsDm)
        {
            return DocumentVersions.Track(session, page);
        }

        var owned = await OwnedActors.OfAsync(session, access);
        if (page.Visibility != WikiVisibility.Party && !page.KnownTo.Any(owned.Contains))
        {
            return null;
        }

        // Links are kept only to pages the player may open, as in the list fetch (F27).
        var visible = await OpenTo(session.Query<WikiPageDocument, WikiByCampaignIndex>().Where(p => p.CampaignId == access.CampaignId), owned)
            .ToListAsync();
        RedactForPlayer(page, visible, owned);
        return page;
    }

    public async Task<WikiPageDocument?> GetVisibleByIdAsync(string id, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var page = await session.LoadAsync<WikiPageDocument>(id);
        if (page == null || page.CampaignId != access.CampaignId) return null;
        if (access.IsDm) return DocumentVersions.Track(session, page);

        var owned = await OwnedActors.OfAsync(session, access);
        if (page.Visibility != WikiVisibility.Party && !page.KnownTo.Any(owned.Contains)) return null;
        RedactForPlayer(page, Array.Empty<WikiPageDocument>(), owned);
        return page;
    }

    public async Task<SaveOutcome> TrySaveAsync(WikiPageDocument page, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return SaveOutcome.Refused;
        access = current;

        if (!access.IsDm || string.IsNullOrWhiteSpace(page.Title) || Redacted.TryGetValue(page, out _))
        {
            return SaveOutcome.Refused;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var existing = string.IsNullOrEmpty(page.Id) ? null : await session.LoadAsync<WikiPageDocument>(page.Id);
        if (existing != null && existing.CampaignId != access.CampaignId)
        {
            return SaveOutcome.Refused;
        }

        // A page handed out and deleted since is not brought back by saving the copy.
        if (existing == null && DocumentVersions.Of(page) != null)
        {
            return SaveOutcome.Changed;
        }

        page.CampaignId = access.CampaignId;
        page.Title = page.Title.Trim();
        page.Links = WikiText.ExtractLinks(page.Body).Select(WikiText.Slugify).Distinct().ToList();
        page.UpdatedAt = DateTime.UtcNow;
        page.Chapter = page.Kind == WikiPageKind.Chapter ? page.Chapter ?? new WikiChapter() : null;
        page.Mystery = page.Kind == WikiPageKind.Quest ? page.Mystery?.Tidied() : null;
        page.QuestDone &= page.Kind == WikiPageKind.Quest;
        page.Faction = page.Kind == WikiPageKind.Faction ? page.Faction?.Tidied() : null;

        if (existing == null)
        {
            page.Id = string.IsNullOrEmpty(page.Id) ? Guid.NewGuid().ToString() : page.Id;
            page.CreatedAt = DateTime.UtcNow;
            page.AuthorUserId = string.IsNullOrEmpty(page.AuthorUserId) ? access.UserId : page.AuthorUserId;
            if (string.IsNullOrWhiteSpace(page.Slug))
            {
                page.Slug = await UniqueSlugAsync(session, access.CampaignId, WikiText.Slugify(page.Title));
            }

            await session.StoreAsync(page);
        }
        else
        {
            existing.Title = page.Title;
            existing.Body = page.Body;
            existing.Visibility = page.Visibility;
            existing.KnownTo = page.KnownTo;
            existing.Tags = page.Tags;
            existing.Kind = page.Kind;
            existing.ActorId = page.ActorId;
            existing.PlaceId = page.PlaceId;
            existing.Chapter = page.Chapter;
            existing.Mystery = page.Mystery;
            existing.QuestDone = page.QuestDone;
            existing.Faction = page.Faction;
            existing.Links = page.Links;
            existing.UpdatedAt = page.UpdatedAt;
            page.Slug = existing.Slug;
        }

        // Whole fields replace what is stored, so only over the version the page was handed out at: a reveal, a hide or an
        // edit made since is never undone by a copy that did not see it.
        return await DocumentVersions.SaveIfUnchangedAsync(session, existing ?? page, page);
    }

    public async Task<SecretChange> TrySetSecretAsync(string pageId, int block, string expectedInner, SecretAudience to, IReadOnlyList<string>? knowers, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return SecretChange.Refused;
        access = current;

        if (!access.IsDm || to is not (SecretAudience.Party or SecretAudience.Some or SecretAudience.Dm))
        {
            return SecretChange.Refused;
        }

        var result = SecretChange.Refused;
        // Under optimistic concurrency, against a fresh load each attempt: a save of the page in between is either seen here
        // (and the block checked against it) or makes this go again, so a reveal never writes over an edit.
        await RavenUpdate.RunAsync<WikiPageDocument>(dbService, pageId, page =>
        {
            result = SecretChange.Refused;
            if (page.CampaignId != access.CampaignId)
            {
                return;
            }

            var found = SecretText.Blocks(page.Body).FirstOrDefault(b => b.Block == block);
            if (found == null || found.Inner != expectedInner)
            {
                result = SecretChange.Stale;
                return;
            }

            if (SecretText.SetAudience(page.Body, block, expectedInner, to, knowers, DateTime.UtcNow) is not { } body)
            {
                return;
            }

            page.Body = body;
            page.Links = WikiText.ExtractLinks(page.Body).Select(WikiText.Slugify).Distinct().ToList();
            page.UpdatedAt = DateTime.UtcNow;
            result = SecretChange.Done;
        });
        return result;
    }

    public async Task<string?> TryLinkActorAsync(string pageId, string actorId, WikiPageKind kind, string? replacing, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return null;
        access = current;

        if (!access.IsDm || string.IsNullOrEmpty(actorId))
        {
            return null;
        }

        string? linked = null;
        await RavenUpdate.RunAsync<WikiPageDocument>(dbService, pageId, page =>
        {
            linked = null;
            if (page.CampaignId != access.CampaignId)
            {
                return;
            }

            if (!string.IsNullOrEmpty(page.ActorId) && page.ActorId != replacing)
            {
                linked = page.ActorId;
                return;
            }

            page.Kind = kind;
            page.ActorId = actorId;
            page.UpdatedAt = DateTime.UtcNow;
            linked = actorId;
        });
        return linked;
    }

    public async Task<SecretChange> TrySetPlayersVersionAsync(string pageId, int block, string expectedInner, string version, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return SecretChange.Refused;
        access = current;

        if (!access.IsDm || string.IsNullOrWhiteSpace(version))
        {
            return SecretChange.Refused;
        }

        var result = SecretChange.Refused;
        // As TrySetSecretAsync: against a fresh load each attempt, so the version never lands beside a block edited since.
        await RavenUpdate.RunAsync<WikiPageDocument>(dbService, pageId, page =>
        {
            result = SecretChange.Refused;
            if (page.CampaignId != access.CampaignId)
            {
                return;
            }

            var found = SecretText.Blocks(page.Body).FirstOrDefault(b => b.Block == block);
            if (found == null || found.Inner != expectedInner)
            {
                result = SecretChange.Stale;
                return;
            }

            if (found.Marked != SecretAudience.Dm || SecretText.SetPlayersVersion(page.Body, block, expectedInner, version) is not { } body)
            {
                return;
            }

            page.Body = body;
            page.Links = WikiText.ExtractLinks(page.Body).Select(WikiText.Slugify).Distinct().ToList();
            page.UpdatedAt = DateTime.UtcNow;
            result = SecretChange.Done;
        });
        return result;
    }

    private static async Task<string> UniqueSlugAsync(Raven.Client.Documents.Session.IAsyncDocumentSession session, string campaignId, string slug)
    {
        var taken = await session.Query<WikiPageDocument, WikiByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(p => p.CampaignId == campaignId)
            .Select(p => p.Slug)
            .ToListAsync();
        var set = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(slug))
        {
            return slug;
        }

        for (var i = 2; ; i++)
        {
            var candidate = $"{slug}-{i}";
            if (!set.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    public async Task<bool> SetArtAsync(string id, bool hasArt, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var page = await session.LoadAsync<WikiPageDocument>(id);
        if (page == null || page.CampaignId != access.CampaignId)
        {
            return false;
        }

        page.HasArt = hasArt;
        page.ArtVersion++;
        await session.SaveChangesAsync();
        return true;
    }

    public async Task<bool> TryDeleteAsync(string id, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var page = await session.LoadAsync<WikiPageDocument>(id);
        if (page == null || page.CampaignId != access.CampaignId)
        {
            return false;
        }

        session.Delete(page);
        await session.SaveChangesAsync();
        return true;
    }

    public async Task<IEnumerable<WikiPageDocument>> GetAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.Query<WikiPageDocument, WikiByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(p => p.CampaignId == campaignId)
            .ToListAsync();
    }

    public async Task SaveAsync(WikiPageDocument page)
    {
        using var session = dbService.Store.OpenAsyncSession();
        await session.StoreAsync(page);
        await session.SaveChangesAsync();
    }

    public async Task DeleteAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var toDelete = await session.Query<WikiPageDocument, WikiByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(p => p.CampaignId == campaignId)
            .ToListAsync();
        foreach (var doc in toDelete)
        {
            session.Delete(doc.Id);
        }

        await session.SaveChangesAsync();
    }
}
