using Codex.Runtime;
using System.Text.Json;

namespace Codex.Persistence;

/// <summary>
/// A whole campaign as one versioned JSON document (4.4): every aggregate scoped to the
/// campaign, so export-then-import restores the table exactly. <see cref="Format"/> is the
/// compatibility gate - import rejects anything it doesn't recognize by name.
/// </summary>
public class CampaignBundle
{
    public const string CurrentFormat = "codex-campaign/1";

    public string Format { get; set; } = CurrentFormat;
    public DateTime ExportedAt { get; set; } = DateTime.UtcNow;
    public CampaignDocument? Campaign { get; set; }
    public List<ActorDocument> Actors { get; set; } = new();
    public List<SessionDocument> Sessions { get; set; } = new();
    public List<EncounterDocument> Encounters { get; set; } = new();
    public List<FactDocument> Facts { get; set; } = new();
    public List<NoteDocument> Notes { get; set; } = new();
    public List<RegionDocument> Regions { get; set; } = new();
    public List<HomebrewEntryDocument> Homebrew { get; set; } = new();

    /// <summary>What the campaign changed in its books' entries; null in bundles from before there were any, and for a campaign that changed nothing.</summary>
    public EntryChangesDocument? EntryChanges { get; set; }

    /// <summary>The maps of places and regions, with their grids and markers (MAPS_DESIGN.md 9.8); empty in bundles from before they were kept.
    /// Their pictures are attachments and stay out, as every other picture does: a restored map has none until the GM uploads it again.</summary>
    public List<MapDocument> Maps { get; set; } = new();

    /// <summary>World wiki pages. Player journals are deliberately absent: they are private to each player.</summary>
    public List<WikiPageDocument> Wiki { get; set; } = new();

    /// <summary>The DM's templates and their versions of the built-in ones; null in bundles from before there were any.</summary>
    public CampaignTemplatesDocument? Templates { get; set; }

    /// <summary>The campaign's clocks and tables; null in bundles from before there were any.</summary>
    public CampaignObjectsDocument? Objects { get; set; }

    /// <summary>The issues the DM set aside in the consistency checker, with their notes; null in bundles from before there were any, and for a campaign whose DM
    /// never dismissed one. An id whose problem is gone is kept (it applies again if the problem comes back); ids of documents follow when the bundle is
    /// imported as a new campaign, because they are written with the documents' own ids.</summary>
    public ConsistencyDismissalsDocument? Dismissals { get; set; }

    /// <summary>The GM's prepared encounters (GM prep, like the bestiary shortlist); empty in bundles from before there were any. Never in the book. Their ids,
    /// and the region and actor ids in them, follow when the bundle is imported as a new campaign.</summary>
    public List<PreparedEncounterDocument> PreparedEncounters { get; set; } = new();
}

/// <summary>
/// Campaign export/import (4.4). Export is DM-only and returns null for anyone else - a bundle
/// contains DM secrets by design. Import restores every document under its stored id (upsert),
/// so it doubles as the restore path for a deleted campaign; the caller must be the campaign's
/// owner or a DM member of the stored campaign (the bundle's own membership counts only when no
/// such campaign exists), every document must belong to the bundled campaign, and one whose id is another campaign's or
/// another kind's document is left out (<see cref="ImportGuard"/>).
/// </summary>
public class CampaignExportService(
    ICampaignRepository campaigns,
    IActorRepository actors,
    ISessionRepository sessions,
    IEncounterRepository encounters,
    IFactRepository facts,
    INoteRepository notes,
    IRegionRepository regions,
    IHomebrewRepository homebrew,
    IWikiRepository? wiki = null,
    ITemplateRepository? templates = null,
    ICampaignObjectsRepository? objects = null,
    IConsistencyDismissalRepository? dismissals = null,
    IPreparedEncounterRepository? preparedEncounters = null,
    IMapRepository? maps = null)
{
    /// <summary>The most documents one file brings in, all kinds together: each is a write of its own, so a file of tiny ones could keep the server
    /// busy for hours. Far more than any campaign has.</summary>
    public const int MaxDocuments = 20_000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // Reading only: a value declared as object comes back as a plain value wherever it is (a clock, a roll's inputs, a carried item), never as a JsonElement.
    internal static readonly JsonSerializerOptions ReadOptions = new() { Converters = { new PlainValues() } };

    private sealed class PlainValues : System.Text.Json.Serialization.JsonConverter<object>
    {
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return ToClr(document.RootElement);
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    public async Task<CampaignBundle?> ExportAsync(CampaignAccess access)
    {
        if (!access.IsDm)
        {
            return null;
        }

        // The role as the campaign stores it now, not as the page that asked loaded it: a GM made a player since gets nothing (D15).
        var campaign = await campaigns.GetAsync(access.CampaignId);
        if (campaign == null || CampaignAccessResolver.RoleOf(campaign, access.UserId) != CampaignRole.DM)
        {
            return null;
        }

        // Whoever holds the file must not be able to join the table with it (D13).
        campaign.InviteCode = string.Empty;
        campaign.InviteExpiresAt = null;
        campaign.InviteSingleUse = false;
        campaign.InviteUsedBy = null;

        return new CampaignBundle
        {
            ExportedAt = DateTime.UtcNow,
            Campaign = campaign,
            Actors = (await actors.GetVisibleForCampaignAsync(access)).ToList(),
            Sessions = (await sessions.GetAllForCampaignAsync(access.CampaignId)).ToList(),
            Encounters = (await encounters.GetAllForCampaignAsync(access.CampaignId)).ToList(),
            Facts = (await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).ToList(),
            Notes = (await notes.GetAllForCampaignAsync(access.CampaignId)).ToList(),
            Regions = (await regions.GetVisibleForCampaignAsync(access)).ToList(),
            Homebrew = (await homebrew.GetAllForCampaignAsync(access.CampaignId)).ToList(),
            EntryChanges = await homebrew.GetEntryChangesAsync(access.CampaignId),
            Maps = maps == null ? new List<MapDocument>() : (await maps.ListForCampaignAsync(access)).ToList(),
            Wiki = wiki == null ? new List<WikiPageDocument>() : (await wiki.GetAllForCampaignAsync(access.CampaignId)).ToList(),
            Templates = templates == null ? null : await templates.GetDocumentAsync(access.CampaignId),
            Objects = objects == null ? null : await objects.GetDocumentAsync(access.CampaignId),
            Dismissals = dismissals == null ? null : await dismissals.GetDocumentAsync(access.CampaignId),
            PreparedEncounters = preparedEncounters == null ? new List<PreparedEncounterDocument>() : (await preparedEncounters.GetAllForCampaignAsync(access.CampaignId)).ToList()
        };
    }

    /// <summary>The bundle of any campaign, as its owner would export it: for the server's own backups (D11) only.</summary>
    internal Task<CampaignBundle?> ExportForBackupAsync(CampaignDocument campaign) =>
        ExportAsync(new CampaignAccess(campaign.Id, campaign.OwnerId, CampaignRole.DM));

    /// <summary>
    /// Restores the bundle as a campaign of its own (D13): every document gets a new id and every reference to one (ids in
    /// other documents, mentions in text) follows, so it can never land on a campaign that exists, whatever the file holds.
    /// The caller must be a DM in the file and becomes the new campaign's owner; the invite link is new. Returns the new
    /// campaign's id, or null when refused.
    /// </summary>
    public async Task<string?> ImportAsNewAsync(CampaignBundle? bundle, string requestingUserId)
    {
        if (bundle?.Campaign == null || bundle.Format != CampaignBundle.CurrentFormat || TooLarge(bundle) || !IsDm(bundle.Campaign, requestingUserId))
        {
            return null;
        }

        var copy = Deserialize(WithNewIds(Serialize(bundle), IdsIn(bundle)));
        if (copy?.Campaign is not { } campaign)
        {
            return null;
        }

        // The world builder chat a plan came from is not in the bundle, so the copy points at nothing.
        foreach (var plan in copy.PreparedEncounters) plan.FromChatId = null;
        campaign.OwnerId = requestingUserId;
        campaign.Members.RemoveAll(m => m.UserId == requestingUserId);
        campaign.InviteCode = string.Empty;
        campaign.InviteExpiresAt = null;
        campaign.InviteSingleUse = false;
        campaign.InviteUsedBy = null;
        return await ImportAsync(copy, requestingUserId) ? campaign.Id : null;
    }

    private static bool TooLarge(CampaignBundle bundle) =>
        bundle.Actors.Count + bundle.Sessions.Count + bundle.Encounters.Count + bundle.Facts.Count + bundle.Notes.Count + bundle.Regions.Count
        + bundle.Homebrew.Count + bundle.Maps.Count + bundle.Wiki.Count + bundle.PreparedEncounters.Count > MaxDocuments;

    internal static IEnumerable<string> IdsIn(CampaignBundle bundle) =>
        new[] { bundle.Campaign!.Id }
            .Concat(bundle.Actors.Select(d => d.Id))
            .Concat(bundle.Sessions.Select(d => d.Id))
            .Concat(bundle.Encounters.Select(d => d.Id))
            .Concat(bundle.Facts.Select(d => d.Id))
            .Concat(bundle.Notes.Select(d => d.Id))
            .Concat(bundle.Regions.Select(d => d.Id))
            .Concat(bundle.Homebrew.Select(d => d.Id))
            .Concat(bundle.Maps.Select(d => d.Id))
            .Concat(bundle.Wiki.Select(d => d.Id))
            .Concat(bundle.PreparedEncounters.Select(d => d.Id))
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal);

    /// <summary>Replaces each id wherever it appears whole in <paramref name="json"/>: as a value, inside another id
    /// (<c>CampaignTemplates/{campaignId}</c>), in a target (<c>session:{id}</c>) or a mention (<c>[[actor:{id}|Name]]</c>).
    /// "Whole" means not inside a longer run of id characters, so <c>Notes/1-A</c> does not touch <c>Notes/11-A</c>.</summary>
    internal static string WithNewIds(string json, IEnumerable<string> ids) =>
        WithIds(json, ids.ToDictionary(id => id, _ => Guid.NewGuid().ToString(), StringComparer.Ordinal));

    /// <summary><see cref="WithNewIds"/> with the new ids chosen by the caller, for a campaign kept in several files.</summary>
    internal static string WithIds(string json, IReadOnlyDictionary<string, string> map)
    {
        // The few ids the database made ("Notes/1-A") by name. The rest are single runs of id characters, so each such run is looked up once: naming
        // thousands of them in one pattern took nine seconds on a long campaign.
        var numbered = map.Keys.Where(id => !IsRun(id)).OrderByDescending(k => k.Length).Select(System.Text.RegularExpressions.Regex.Escape).ToList();
        if (numbered.Count > 0)
        {
            json = System.Text.RegularExpressions.Regex.Replace(json, "(?<![A-Za-z0-9_-])(?:" + string.Join("|", numbered) + ")(?![A-Za-z0-9_-])", m => map[m.Value]);
        }

        if (numbered.Count == map.Count) return json;
        var shortest = map.Keys.Where(IsRun).Min(id => id.Length);
        return System.Text.RegularExpressions.Regex.Replace(json, "(?<![A-Za-z0-9_-])[A-Za-z0-9_-]{" + shortest + ",}", m => map.GetValueOrDefault(m.Value, m.Value));

        static bool IsRun(string id) => id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    }

    /// <summary>
    /// Merges the bundle into the campaign it came from (or, when that campaign no longer exists, restores it under its own
    /// ids): every document in the file is written over the stored one, and documents the file does not have stay.
    /// </summary>
    public async Task<bool> ImportAsync(CampaignBundle? bundle, string requestingUserId)
    {
        if (bundle?.Campaign == null || bundle.Format != CampaignBundle.CurrentFormat || TooLarge(bundle))
        {
            return false;
        }

        NormalizeMaps(bundle);
        var campaign = bundle.Campaign;

        // The ids are the file's claim as well: what is stored at them is read first, and an entry whose id is not this campaign's to write is left out.
        var guard = await ImportGuard.ForAsync(campaigns, campaign.Id, IdsIn(bundle));
        if (!guard.MayWriteCampaign())
        {
            return false;
        }

        // Authorise against what is stored, never against what the file claims: otherwise a DM of
        // any campaign could craft a bundle naming someone else's campaign id and make themselves
        // its owner. Only when no such campaign exists (restoring a deleted one) is there nothing
        // to resolve against, and then the bundle's own owner/DM list is the best evidence there is.
        var stored = await campaigns.GetAsync(campaign.Id);
        if (stored != null)
        {
            if (!IsDm(stored, requestingUserId))
            {
                return false;
            }

            // Content comes from the file; who may touch the campaign, and the live pointers the
            // runtime and invite flow own, stay as stored.
            campaign.OwnerId = stored.OwnerId;
            campaign.Members = stored.Members;
            campaign.InviteCode = stored.InviteCode;
            campaign.InviteExpiresAt = stored.InviteExpiresAt;
            campaign.InviteSingleUse = stored.InviteSingleUse;
            campaign.InviteUsedBy = stored.InviteUsedBy;
            campaign.CurrentSessionId = stored.CurrentSessionId;
        }
        else if (!IsDm(campaign, requestingUserId))
        {
            return false;
        }

        // Mint the DM access the guarded saves require from the verified check above.
        var dmAccess = new CampaignAccess(campaign.Id, requestingUserId, CampaignRole.DM);

        // Images are attachments and don't travel in the bundle. A document that is stored keeps the ones it has, so its flags and versions stay as
        // stored; on a new one, flags claiming them would only show broken images.
        var campaignArt = guard.Stored(campaign.Id);
        campaign.HasCover = campaignArt?.HasCover == true;
        campaign.CoverVersion = campaignArt?.CoverVersion ?? campaign.CoverVersion;
        campaign.PackArt = campaignArt?.PackArt ?? new Dictionary<string, int>();
        await campaigns.SaveAsync(campaign);
        foreach (var actor in bundle.Actors.Where(a => a.CampaignId == campaign.Id && guard.MayWrite<ActorDocument>(a.Id)))
        {
            var art = guard.Stored(actor.Id);
            actor.HasPortrait = art?.HasPortrait == true;
            actor.PortraitVersion = art?.PortraitVersion ?? actor.PortraitVersion;
            await actors.SaveAsync(actor);
        }

        foreach (var session in bundle.Sessions.Where(s => s.CampaignId == campaign.Id && guard.MayWrite<SessionDocument>(s.Id)))
        {
            await sessions.SaveAsync(session);
        }

        foreach (var encounter in bundle.Encounters.Where(e => e.CampaignId == campaign.Id && guard.MayWrite<EncounterDocument>(e.Id)))
        {
            await encounters.SaveAsync(encounter);
        }

        foreach (var fact in bundle.Facts.Where(f => f.CampaignId == campaign.Id && guard.MayWrite<FactDocument>(f.Id)))
        {
            await facts.RestoreAsync(fact);
        }

        foreach (var note in bundle.Notes.Where(n => n.CampaignId == campaign.Id && guard.MayWrite<NoteDocument>(n.Id)))
        {
            await notes.RestoreAsync(note);
        }

        foreach (var region in bundle.Regions.Where(r => r.CampaignId == campaign.Id && guard.MayWrite<RegionDocument>(r.Id)))
        {
            KeepStoredArt(region, guard.Stored(region.Id));
            await regions.SaveAsync(region, dmAccess);
        }

        // After the regions, which their places are in.
        if (maps != null)
        {
            foreach (var map in bundle.Maps.Where(m => m.CampaignId == campaign.Id && guard.MayWrite<MapDocument>(m.Id)))
            {
                await maps.RestoreAsync(map, dmAccess);
            }
        }

        foreach (var entry in bundle.Homebrew.Where(h => h.CampaignId == campaign.Id && guard.MayWrite<HomebrewEntryDocument>(h.Id)))
        {
            var art = guard.Stored(entry.Id);
            entry.HasArt = art?.HasArt == true;
            entry.ArtVersion = art?.ArtVersion ?? entry.ArtVersion;
            await homebrew.SaveAsync(entry);
        }

        // A bundle with none (an older one) leaves the stored changes as they are.
        if (bundle.EntryChanges is { } changes && changes.CampaignId == campaign.Id)
        {
            await homebrew.SaveEntryChangesAsync(EntryChanges.Sanitized(changes, campaign.Id));
        }

        if (wiki != null)
        {
            foreach (var page in bundle.Wiki.Where(p => p.CampaignId == campaign.Id && guard.MayWrite<WikiPageDocument>(p.Id)))
            {
                var art = guard.Stored(page.Id);
                page.HasArt = art?.HasArt == true;
                page.ArtVersion = art?.ArtVersion ?? page.ArtVersion;
                await wiki.SaveAsync(page);
            }
        }

        if (templates != null && bundle.Templates is { } bundled && bundled.CampaignId == campaign.Id)
        {
            await templates.SaveDocumentAsync(bundled);
        }

        if (objects != null && bundle.Objects is { } kept && kept.CampaignId == campaign.Id)
        {
            kept.Shown = null; // held up at a table that is over, and its picture may not be in the file
            await objects.SaveDocumentAsync(kept);
        }

        // The plans in the file are written over the stored ones; plans the file does not have stay (a bundle from before there were any holds none).
        if (preparedEncounters != null)
        {
            foreach (var plan in bundle.PreparedEncounters.Where(p => p.CampaignId == campaign.Id))
            {
                await preparedEncounters.RestoreAsync(plan);
            }
        }

        // A bundle with none (an older one) leaves the stored dismissals as they are; one with a document replaces them, as every document of the file does.
        if (dismissals != null && bundle.Dismissals is { } dismissed && dismissed.CampaignId == campaign.Id)
        {
            await dismissals.SaveDocumentAsync(dismissed.Sanitized(campaign.Id));
        }

        return true;
    }

    /// <summary>The places of <paramref name="region"/> keep the pictures the stored region has for them; it has none when the region is new. A picture
    /// left without its place by the merge is swept as a deleted place's is (<see cref="RegionDocument.RemovedArt"/>), and one whose place comes back stays.</summary>
    private static void KeepStoredArt(RegionDocument region, StoredDocument? stored)
    {
        var places = (stored?.Places ?? new List<StoredPlaceArt>()).Where(p => p.Id != null).GroupBy(p => p.Id!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var removed = stored?.RemovedArt ?? new Dictionary<string, DateTime>();
        foreach (var location in region.Locations)
        {
            if (places.Remove(location.Id, out var art)) (location.HasArt, location.ArtVersion) = (art.HasArt, art.ArtVersion);
            else location.HasArt = removed.Remove(location.Id);
        }

        foreach (var left in places.Values.Where(p => p.HasArt)) removed[left.Id!] = DateTime.UtcNow;
        region.RemovedArt = removed;
    }

    private static bool IsDm(CampaignDocument campaign, string userId) =>
        campaign.OwnerId == userId
        || campaign.Members.Any(m => m.UserId == userId && m.Role == CampaignRole.DM);

    public static string Serialize(CampaignBundle bundle) =>
        JsonSerializer.Serialize(bundle, JsonOptions);

    public static CampaignBundle? Deserialize(string json)
    {
        try
        {
            var bundle = JsonSerializer.Deserialize<CampaignBundle>(json, ReadOptions);
            if (bundle == null)
            {
                return null;
            }

            NormalizeMaps(bundle);
            return bundle;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// System.Text.Json deserializes <c>Dictionary&lt;string, object&gt;</c> values as
    /// <see cref="JsonElement"/>; RavenDB would persist those as garbage, so convert back to
    /// plain CLR values (string, long, double, bool, lists, nested dictionaries) on the way in. Every
    /// such map in a bundle, not only the sheets (D13): a pack place's <c>Metadata["blueprintId"]</c>
    /// stored as garbage never matched its blueprint again.
    /// </summary>
    internal static void NormalizeMaps(CampaignBundle bundle)
    {
        if (bundle.Campaign != null)
        {
            bundle.Campaign.WorldState = NormalizeMap(bundle.Campaign.WorldState);
        }

        foreach (var actor in bundle.Actors)
        {
            actor.State = NormalizeMap(actor.State);
            actor.Sheet = NormalizeMap(actor.Sheet);
        }

        foreach (var encounter in bundle.Encounters)
        {
            encounter.ActiveEffects = NormalizeMap(encounter.ActiveEffects);
        }

        foreach (var fact in bundle.Facts)
        {
            fact.Metadata = NormalizeMap(fact.Metadata);
        }

        foreach (var location in bundle.Regions.SelectMany(r => r.Locations))
        {
            location.Metadata = NormalizeMap(location.Metadata);
        }

        foreach (var entry in bundle.Homebrew)
        {
            entry.Properties = NormalizeMap(entry.Properties);
        }
    }

    internal static Dictionary<string, object> NormalizeMap(Dictionary<string, object>? map)
    {
        map ??= new Dictionary<string, object>();
        foreach (var key in map.Keys.ToList())
        {
            if (map[key] is JsonElement element)
            {
                map[key] = ToClr(element);
            }
        }

        return map;
    }

    private static object ToClr(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        // NB: the (object) cast pins the ternary's type to object - without it, long and
        // double unify to double and every whole number comes back as e.g. 10.0.
        JsonValueKind.Number => element.TryGetInt64(out var l) ? (object)l : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => element.EnumerateArray().Select(ToClr).ToList(),
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => ToClr(p.Value)),
        _ => ""
    };
}
