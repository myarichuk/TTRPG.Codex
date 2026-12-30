using Codex.Core.Book;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// Reads a campaign for a book. Redaction lives in the repositories (<c>RavenActorRepository.Redact</c>, the session, region, fact,
/// note and wiki repositories, <c>SessionEventRedactor</c>), and a second filter written here would drift from them the first time
/// a field is added. So the party edition is not a filtered DM bundle: every collection is read through the same access-scoped
/// call a player's page makes, as a player who owns no character. Its user id is made up for each read and equals no stored owner
/// (not even an empty one), so no "my own comes whole" carve-out in a repository can apply to it.
/// <para>The GM edition's prepared encounters come from a repository that refuses anyone but the GM. The only unscoped reads are the DM edition's encounters, and the session ids, which are enumerated here and then each
/// session is read through <see cref="ISessionRepository.GetVisibleAsync"/>; the list itself never leaves
/// <see cref="SessionIdsAsync"/>. Journals and world chats are private and never read.</para>
/// <para>The repositories hand some fields to players untouched (a fact's open-ended <c>Metadata</c>, the account ids that author
/// pages, notes and homebrew and own characters), and a book has no use for them, so the party edition clears them: it holds no
/// account id at all.</para>
/// <para>On top of the repositories, the party edition takes secret-block markers out of every text (a revealed block keeps its
/// <c>:::party</c> marker for the app to show as new) and then refuses to continue if a marker line is still there.</para>
/// </summary>
public sealed class BookSourceReader(
    ICampaignRepository campaigns,
    IActorRepository actors,
    ISessionRepository sessions,
    IEncounterRepository encounters,
    IFactRepository facts,
    INoteRepository notes,
    IRegionRepository regions,
    IHomebrewRepository homebrew,
    IWikiRepository wiki,
    Codex.Plugin.Abstractions.ISystemCatalog? systems = null,
    IPreparedEncounterRepository? prepared = null,
    IMapRepository? maps = null,
    Codex.Plugin.Abstractions.IContentRegistry? library = null)
{
    /// <summary>The campaign's book source for <paramref name="audience"/>, or null when the caller is not the campaign's DM
    /// (a player has nothing to print that they cannot already open) or the campaign is gone.</summary>
    public Task<BookSource?> ReadAsync(CampaignAccess dm, BookAudience audience) => ReadAsync(dm, audience, null);

    /// <summary>
    /// The party edition as one player of the campaign reads it (docs/BOOK_EXPORT.md 45): every collection through that player's own access, so
    /// what the repositories show them (their characters, lore revealed to those characters) is what is read, and every text cleaned of the
    /// blocks their characters may not read. Null for a DM who asks for someone who is not a player of the campaign now (a co-GM, a stranger,
    /// someone who left) or who owns no character in it: such a person has no book of their own. The source's owner ids are cleared as the
    /// party's are; <see cref="BookSource.OwnedActorIds"/> says whose book it is.
    /// </summary>
    public Task<BookSource?> ReadForPlayerAsync(CampaignAccess dm, string playerUserId) =>
        string.IsNullOrWhiteSpace(playerUserId) ? Task.FromResult<BookSource?>(null) : ReadAsync(dm, BookAudience.Party, playerUserId);

    /// <summary>The players who have a book of their own (<see cref="ReadForPlayerAsync"/>): each Player member of the campaign now who owns a
    /// character in it, with those characters' names, for the GM to choose by. Empty for anyone but the campaign's DM.</summary>
    public async Task<IReadOnlyList<BookPlayer>> PlayersAsync(CampaignAccess dm)
    {
        if (!dm.IsDm || await campaigns.GetAsync(dm.CampaignId) is not { } campaign)
        {
            return [];
        }

        var cast = (await actors.GetVisibleForCampaignAsync(dm)).Where(a => !a.Retired && !string.IsNullOrEmpty(a.OwnerUserId)).ToList();
        return campaign.Members
            .Where(m => CampaignAccessResolver.RoleOf(campaign, m.UserId) == CampaignRole.Player)
            .Select(m => new BookPlayer(m.UserId, cast.Where(a => a.OwnerUserId == m.UserId).Select(a => a.Name).Order(StringComparer.CurrentCulture).ToList()))
            .Where(p => p.Characters.Count > 0)
            .DistinctBy(p => p.UserId)
            .OrderBy(p => p.Characters[0], StringComparer.CurrentCulture)
            .ToList();
    }

    private async Task<BookSource?> ReadAsync(CampaignAccess dm, BookAudience audience, string? player)
    {
        // A number cast to the enum is neither edition, and it would read as a stranger without being cleaned like one.
        if (!Enum.IsDefined(audience))
        {
            throw new ArgumentOutOfRangeException(nameof(audience));
        }

        if (!dm.IsDm)
        {
            return null;
        }

        if (await campaigns.GetAsync(dm.CampaignId) is not { } campaign)
        {
            return null;
        }

        // A player's own book is read as that player, and only for someone the campaign has as a player now.
        if (player != null && (audience != BookAudience.Party || CampaignAccessResolver.RoleOf(campaign, player) != CampaignRole.Player))
        {
            return null;
        }

        var reader = audience == BookAudience.Dm ? dm : player != null ? new CampaignAccess(dm.CampaignId, player, CampaignRole.Player) : Stranger(dm.CampaignId);
        var party = audience == BookAudience.Party;
        var cast = (await actors.GetVisibleForCampaignAsync(reader)).Where(a => !a.Retired && a.Hazard == null).ToList();
        IReadOnlySet<string> owned = player == null ? new HashSet<string>()
            : cast.Where(a => a.OwnerUserId == player).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        if (player != null && owned.Count == 0)
        {
            return null;
        }

        var clean = party ? (Func<string?, string?>)(text => Clean(text, owned)) : text => text;
        foreach (var actor in cast)
        {
            // The player's own character comes with the blocks revealed to it apart (the repository keeps them out of the text they edit); in
            // their book they are part of its history, after the rest.
            if (player != null && actor.RevealedToReader is { Length: > 0 } toThem)
            {
                actor.Biography = (actor.Biography ?? string.Empty).TrimEnd() + "\n\n" + toThem;
            }

            actor.RevealedToReader = null;
            actor.Biography = clean(actor.Biography);
            actor.PublicDescription = clean(actor.PublicDescription);
            if (party)
            {
                actor.OwnerUserId = null;
            }
        }

        var readSessions = new List<SessionDocument>();
        foreach (var id in await SessionIdsAsync(dm.CampaignId))
        {
            if (await sessions.GetVisibleAsync(id, reader) is not { } session || (party && session.Status != SessionStatus.Completed))
            {
                continue;
            }

            session.Recap = clean(session.Recap) ?? string.Empty;
            foreach (var note in session.Notes)
            {
                note.Text = clean(note.Text) ?? string.Empty;
                if (party)
                {
                    note.AuthorId = string.Empty;
                }
            }

            if (party)
            {
                session.EncounterIds = new List<string>();
                session.RollLog.ForEach(roll => (roll.RollerUserId, roll.Note) = (string.Empty, null));
            }

            readSessions.Add(session);
        }

        var lore = (await facts.GetVisibleForCampaignAsync(reader, owned)).ToList();
        foreach (var fact in lore)
        {
            fact.Details = clean(fact.Details);
            fact.Summary = clean(fact.Summary) ?? string.Empty;
            if (party)
            {
                // Open-ended, and the fact repository hands it to players as it is: nothing says what is in it.
                fact.Metadata = new Dictionary<string, object>();
            }
        }

        var map = (await regions.GetVisibleForCampaignAsync(reader)).ToList();
        foreach (var location in map.SelectMany(r => r.Locations))
        {
            location.Description = clean(location.Description);
            if (party)
            {
                // The repository documents Feature as DM only; this keeps the book from depending on that being true forever.
                location.Feature = null;
                location.Conditions = new List<string>();
                location.Metadata = new Dictionary<string, object>();
            }
        }

        var pages = (await wiki.GetVisibleForCampaignAsync(reader)).ToList();
        foreach (var page in pages)
        {
            page.Body = clean(page.Body) ?? string.Empty;
            if (party)
            {
                page.AuthorUserId = string.Empty;
            }
        }

        var tableNotes = (await notes.GetVisibleForCampaignAsync(reader)).Where(n => n.Visibility == CommentVisibility.Public).ToList();
        foreach (var note in tableNotes)
        {
            note.Content = clean(note.Content) ?? string.Empty;
            if (party)
            {
                note.AuthorId = string.Empty;
            }
        }

        var entries = (await homebrew.GetVisibleForCampaignAsync(reader)).ToList();
        if (party)
        {
            // What players may open of the campaign's homebrew (CampaignLibrary.CanRead): a type the system does not mark playerFacing (its
            // creatures, say) stays the GM's even when published. A type the system does not describe is read as the Library reads it.
            var hidden = systems?.GetDefinition(campaign.SystemId)?.EntityTypes.Where(t => !t.PlayerFacing).Select(t => t.Type)
                .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            entries = entries.Where(e => !hidden.Contains(e.Type)).ToList();
        }

        foreach (var entry in entries)
        {
            entry.Description = clean(entry.Description);
            if (party)
            {
                entry.AuthorUserId = string.Empty;
            }
        }

        var fights = audience == BookAudience.Dm
            ? (await encounters.GetAllForCampaignAsync(dm.CampaignId)).ToList()
            : new List<EncounterDocument>();

        // The GM's preparation: the repository gives it to nobody else, and the party's reader is not asked.
        var plans = audience == BookAudience.Dm && prepared != null ? await prepared.ListAsync(reader) : [];
        foreach (var plan in plans) plan.CreatedBy = string.Empty;

        // One map for each place: the first of its versions this reader may see, which is the one its pin opens.
        var charts = maps == null ? [] : (await maps.ListForCampaignAsync(reader)).Where(m => m.Image != null)
            .GroupBy(m => (m.RegionId, m.LocationId)).Select(g => g.First()).ToList();

        // Counted among this reader's own pages: the party's book must not be laid out by chapters nobody showed them.
        var chapters = pages.Any(p => p.Kind == WikiPageKind.Chapter);
        var campaignTemplate = BookTemplates.Resolve(campaign.BookTemplate, chapters);
        var own = BookTemplates.Known(party ? campaign.BookTemplateParty : campaign.BookTemplateGm);
        var template = own == null ? campaignTemplate : BookTemplates.Resolve(own, chapters);
        // Only the one-shot prints the Library's numbers, and only for the GM, whose encounters they are.
        (IReadOnlyList<BookCreature> creatures, Func<string, IReadOnlyList<string>>? credits) = library != null && audience == BookAudience.Dm && template == BookTemplates.OneShot
            ? Creatures(library, campaign.SystemId, plans, cast, await homebrew.GetEntryChangesAsync(dm.CampaignId)) : ([], null);
        return new BookSource(
            audience,
            new BookCampaign(campaign.Id, campaign.Name, campaign.SystemId, clean(campaign.Tagline) ?? string.Empty,
                clean(campaign.Description) ?? string.Empty, campaign.ActivePacks.ToList(), campaign.HasCover),
            cast,
            readSessions.OrderBy(s => s.Date).ToList(),
            lore,
            map,
            pages,
            tableNotes,
            entries,
            fights)
        {
            OwnedActorIds = owned.Order(StringComparer.Ordinal).ToList(), Prepared = plans, Maps = charts,
            Creatures = creatures, Credits = credits, CreatureIn = library == null ? null : (own, from, language) => EntryChanges.InLanguage(library, own, from, language), Template = template, TemplateOverride = own, CampaignTemplate = campaignTemplate
        };
    }

    // What the prepared encounters take from the Library, and whom to credit for it. A cast member made from a pack's creature has its numbers too.
    private (IReadOnlyList<BookCreature> Creatures, Func<string, IReadOnlyList<string>> Credits) Creatures(Codex.Plugin.Abstractions.IContentRegistry registry, string systemId,
        IEnumerable<PreparedEncounterDocument> plans, IEnumerable<ActorDocument> cast, EntryChangesDocument? changes)
    {
        var used = plans.SelectMany(p => p.Lines).Where(l => !l.IsHomebrew && string.IsNullOrEmpty(l.ActorId) && l.EntryId.Length > 0)
            .Select(l => registry.GetEntry(systemId, l.EntryType, l.EntryId)).OfType<Codex.Plugin.Abstractions.ContentEntry>().DistinctBy(e => e.FullId).ToList();
        var creature = systems?.GetDefinition(systemId)?.EntityTypes.FirstOrDefault(t => t.ActorBlueprint)?.Type;
        var copied = creature == null ? [] : cast.Where(a => !string.IsNullOrEmpty(a.BlueprintId))
            .Select(a => registry.GetEntry(systemId, creature, a.BlueprintId![(a.BlueprintId!.LastIndexOf(':') + 1)..])).OfType<Codex.Plugin.Abstractions.ContentEntry>();
        var credited = used.Concat(copied).ToList();
        IReadOnlyList<string> Credits(string language) =>
        [
            .. credited.SelectMany(e => (registry.Localize(e, language).Properties.GetValueOrDefault(Codex.Plugin.Abstractions.ContentEntry.TranslationSourceKey)?.ToString() ?? string.Empty)
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Prepend(e.PackId))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(registry.GetPack).Where(p => p?.License != null)
                .Select(p => string.Join(' ', new[] { p!.Name + " (" + p.License!.Name + ").", p.License.Attribution }.Concat(p.License.Notices).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim())))
        ];
        // As the campaign has them, changes and all: the encounter is run with these numbers.
        var system = systems?.GetDefinition(systemId);
        return ([.. used.Select(e => new BookCreature(e.Type, e.Id, language => EntryChanges.Apply(e, registry.Localize(e, language), changes?.Find(e.Type, e.Id), EntryChanges.IsCreature(system, e.Type))))], Credits);
    }

    /// <summary>A player of the campaign who is nobody: no account has this id and no character names it as owner.</summary>
    internal static CampaignAccess Stranger(string campaignId) => CampaignAccess.Nobody(campaignId);

    // The one unscoped read: ids and nothing else. Each session is then read through GetVisibleAsync.
    private async Task<IReadOnlyList<string>> SessionIdsAsync(string campaignId) =>
        (await sessions.ListForCampaignAsync(campaignId)).Select(s => s.Id).ToList();

    /// <summary>What a player who owns no character reads of <paramref name="text"/>, with no marker lines. Throws when one is
    /// left, which would mean the secret-block grammar and this check disagree: a book is not made from that text.</summary>
    internal static string? Clean(string? text) => Clean(text, null);

    /// <summary>What a player owning <paramref name="owned"/> reads of <paramref name="text"/>, with no marker lines (see above).</summary>
    internal static string? Clean(string? text, IReadOnlySet<string>? owned)
    {
        if (text == null)
        {
            return null;
        }

        var result = SecretText.ForPlayers(text, owned);
        if (result.Split('\n').Any(line => SecretText.IsMarkerLine(line.TrimEnd('\r'))))
        {
            throw new InvalidOperationException("A secret-block marker survived reading a text for the party edition; the book is not built.");
        }

        return result;
    }
}
