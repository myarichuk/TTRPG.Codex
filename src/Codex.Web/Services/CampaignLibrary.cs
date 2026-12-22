using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>One row of the Library: a pack entry or a homebrew entry, plus where it came from.</summary>
public sealed record LibraryItem(ContentEntry Entry, PackManifest? Pack, HomebrewEntryDocument? Homebrew)
{
    public bool IsHomebrew => Homebrew != null;
    public string SourceName => Homebrew != null ? "Homebrew" : Pack?.Name ?? Entry.PackId;
    public LicenseInfo? License => Pack?.License;
}

/// <summary>
/// The campaign's view of reference content: the registry's entries for the campaign's system,
/// narrowed to the packs the campaign has switched on, merged with the campaign's own homebrew.
/// Visibility is already decided by the repositories (a player only receives published homebrew);
/// this class only merges and ranks.
/// </summary>
public sealed class CampaignLibrary(IContentRegistry registry, IHomebrewRepository homebrew, ISystemCatalog catalog, CampaignConditionsService? conditions = null)
{
    /// <summary>The conditions service this library reads the merged definition from; null where none was given (the catalog's is read). For the wiring check.</summary>
    internal CampaignConditionsService? Conditions => conditions;

    /// <summary>The entry ids of the campaign's stored condition entries (see <see cref="CampaignConditionsService.StoredEntryIdsAsync"/>); null where they cannot be read, and the caller keeps every ref.</summary>
    public async Task<IReadOnlyList<string>?> StoredConditionIdsAsync(CampaignDocument campaign) =>
        conditions == null ? null : await conditions.StoredEntryIdsAsync(campaign);

    public SystemDefinition? Definition(CampaignDocument campaign) => catalog.GetDefinition(campaign.SystemId);

    /// <summary>Content types available for this campaign: the system's declared types first (in
    /// declaration order), then any extra types packs or homebrew introduced.</summary>
    public async Task<IReadOnlyList<ContentTypeDefinition>> TypesAsync(CampaignDocument campaign, CampaignAccess access)
    {
        // Merged with the campaign's own conditions (so a condition's card can say its effects in words); the types are the system's either way.
        var definition = conditions != null ? await conditions.LocalizedAsync(campaign) : catalog.GetLocalizedDefinition(campaign.SystemId);
        var declared = definition?.EntityTypes.ToList() ?? new List<ContentTypeDefinition>();
        var known = declared.Select(t => t.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var extra = registry.GetEntryTypes(campaign.SystemId)
            .Concat((await homebrew.GetVisibleForCampaignAsync(access)).Select(h => h.Type))
            .Where(t => !known.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => new ContentTypeDefinition { Type = t, Label = Humanize(t), PluralLabel = Humanize(t) });

        return declared.Concat(extra).ToList();
    }

    /// <summary>A pack's entry by type and id, whether or not the campaign has its pack on; null when no loaded pack has it. In memory.</summary>
    public ContentEntry? PackEntry(string systemId, string type, string id) => registry.GetEntry(systemId, type, id);

    /// <summary>The ids of the packs the campaign's system has (translation packs are not toggles and are left out).</summary>
    public IReadOnlyList<string> PackIds(CampaignDocument campaign) =>
        registry.GetPacks(campaign.SystemId).Where(p => !p.IsTranslation).Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal).ToList();

    /// <summary>A homebrew entry as the Library shows it: whatever lore a flavor pack registered for its type and
    /// id fills in what the entry does not say itself.</summary>
    private ContentEntry ToEntry(HomebrewEntryDocument brew)
    {
        var entry = brew.ToEntry();
        entry.AddFlavor(registry.GetFlavor(entry.SystemId, entry.Type, entry.Id), overwrite: false);
        return entry;
    }

    /// <summary>The packs pickers, search and the Library list are narrowed to; null when nothing is narrowed. The rule lives in
    /// <see cref="PackSelection"/>. A reference the campaign already holds does not go through this (see <see cref="GetAsync(CampaignDocument, CampaignAccess, string, string, string?)"/>).</summary>
    public IReadOnlySet<string>? ActivePacks(CampaignDocument campaign) => registry.Active(campaign);

    /// <param name="culture">The language to show pack entries in ("ru", "he-IL"); null returns the entries exactly as the packs
    /// define them, which is what rules code must use, since translated names would no longer match the data that refers to them.</param>
    /// <param name="onlyActivePacks">True (the default) narrows pack entries to the campaign's active packs, as every picker and list does.
    /// False returns every pack's entries: for resolving something the campaign already holds.</param>
    public async Task<IReadOnlyList<LibraryItem>> SearchAsync(CampaignDocument campaign, CampaignAccess access, string query, string? type, int limit = 200, string? culture = null, bool onlyActivePacks = true)
    {
        // A player never gets an entry of a type they may not open (CanRead). Left out before the limit is applied, so hidden entries do not take
        // the places of ones the player can see.
        var packItems = registry.Search(campaign.SystemId, query, type, onlyActivePacks ? ActivePacks(campaign) : null, access.IsDm ? limit : int.MaxValue, culture)
            .Where(e => CanRead(campaign, access, e.Type))
            .Take(limit)
            .Select(e => new LibraryItem(e, registry.GetPack(e.PackId), null));

        var brews = (await homebrew.GetVisibleForCampaignAsync(access))
            .Where(h => type == null || string.Equals(h.Type, type, StringComparison.OrdinalIgnoreCase))
            .Where(h => CanRead(campaign, access, h.Type))
            .ToList();
        var brewEntries = ContentRegistry.Rank(brews.Select(ToEntry), query).ToList();
        var brewItems = brewEntries.Select(e => new LibraryItem(e, null, brews.First(b => b.EntryId == e.Id && b.Type == e.Type)));

        // Pack entries came back already ranked on their translated and original names. Ranking them again on the
        // translated name alone would drop an English-name match, so the table's own homebrew simply goes first.
        if (registry.IsLocalized(culture))
        {
            return brewItems.Concat(packItems).Take(limit).ToList();
        }

        // Homebrew first when the query is empty (it's the table's own material), otherwise by rank
        // which Search/Rank already applied within each source; interleave by name match quality.
        var merged = ContentRegistry.Rank(brewItems.Concat(packItems).Select(i => i.Entry), query).ToList();
        var byKey = brewItems.Concat(packItems).ToDictionary(i => (i.Entry.Type, i.Entry.Id, i.IsHomebrew));
        var result = new List<LibraryItem>();
        var seen = new HashSet<(string, string, bool)>();
        foreach (var entry in merged)
        {
            foreach (var isHomebrew in new[] { true, false })
            {
                var key = (entry.Type, entry.Id, isHomebrew);
                if (byKey.TryGetValue(key, out var item) && seen.Add(key))
                {
                    result.Add(item);
                }
            }
        }

        return result.Take(limit).ToList();
    }

    /// <summary>
    /// Players may only open types the system marks <c>playerFacing</c>; the monster manual and
    /// its kin stay DM-only. Search and the detail path (a typed-in or shared URL) both ask here, so
    /// a list never offers an entry that will not open.
    /// </summary>
    public bool CanRead(CampaignDocument campaign, CampaignAccess access, string type) =>
        access.IsDm
        || Definition(campaign)?.EntityTypes.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase))?.PlayerFacing != false;

    public async Task<LibraryItem?> GetAsync(CampaignDocument campaign, CampaignAccess access, string type, string id, string? culture = null)
    {
        if (!CanRead(campaign, access, type))
        {
            return null;
        }

        var entry = registry.GetEntry(campaign.SystemId, type, id);
        // Resolves whatever the campaign's packs say: a character's ancestry or a creature in an encounter must still open when
        // its pack has been switched off. Only SearchAsync (pickers, the Library list) narrows to the active packs.
        if (entry != null)
        {
            return new LibraryItem(registry.Localize(entry, culture), registry.GetPack(entry.PackId), null);
        }

        var brew = (await homebrew.GetVisibleForCampaignAsync(access))
            .FirstOrDefault(h => string.Equals(h.Type, type, StringComparison.OrdinalIgnoreCase) && h.EntryId == id);
        return brew == null ? null : new LibraryItem(ToEntry(brew), null, brew);
    }

    /// <summary>One entry from the source the caller recorded: a homebrew entry and a pack entry may share a type and id, and
    /// <see cref="GetAsync"/> would return the pack's.</summary>
    public async Task<LibraryItem?> GetAsync(CampaignDocument campaign, CampaignAccess access, string type, string id, bool isHomebrew, string? culture = null)
    {
        if (!isHomebrew)
        {
            var item = await GetAsync(campaign, access, type, id, culture);
            return item?.IsHomebrew == false ? item : null;
        }

        if (!CanRead(campaign, access, type))
        {
            return null;
        }

        var brew = (await homebrew.GetVisibleForCampaignAsync(access))
            .FirstOrDefault(h => string.Equals(h.Type, type, StringComparison.OrdinalIgnoreCase) && h.EntryId == id);
        return brew == null ? null : new LibraryItem(ToEntry(brew), null, brew);
    }

    /// <summary>A lookup that reads the homebrew once, for a caller that resolves many entries (a plan's lines): the same answers as
    /// <see cref="GetAsync(CampaignDocument, CampaignAccess, string, string, bool, string?)"/>, one entry at a time, with no further read of the store.</summary>
    public async Task<Func<string, string, bool, LibraryItem?>> LookupAsync(CampaignDocument campaign, CampaignAccess access, string? culture = null)
    {
        var brews = (await homebrew.GetVisibleForCampaignAsync(access)).ToList();
        return (type, id, isHomebrew) =>
        {
            if (!CanRead(campaign, access, type)) return null;
            if (!isHomebrew)
            {
                var entry = registry.GetEntry(campaign.SystemId, type, id);
                return entry == null ? null : new LibraryItem(registry.Localize(entry, culture), registry.GetPack(entry.PackId), null);
            }

            var brew = brews.FirstOrDefault(h => string.Equals(h.Type, type, StringComparison.OrdinalIgnoreCase) && h.EntryId == id);
            return brew == null ? null : new LibraryItem(ToEntry(brew), null, brew);
        };
    }

    /// <summary>Options for an EntityReference picker: every entry of the target type, homebrew included.</summary>
    public async Task<IReadOnlyList<LibraryItem>> OptionsAsync(CampaignDocument campaign, CampaignAccess access, string type, string? culture = null, bool onlyActivePacks = true) =>
        await SearchAsync(campaign, access, string.Empty, type, limit: 2000, culture, onlyActivePacks);

    /// <summary>Whether this item is one a picker offers: homebrew always, a pack entry when its pack is on for the campaign.</summary>
    public bool IsOffered(CampaignDocument campaign, LibraryItem item) => item.IsHomebrew || ActivePacks(campaign).IsOffered(item.Entry);

    /// <summary>Whether a resolved entry may be proposed as a new pick: see <see cref="CampaignPacks.IsOffered"/>.</summary>
    public bool IsOffered(CampaignDocument campaign, ContentEntry entry) => ActivePacks(campaign).IsOffered(entry);

    /// <summary>An entry an AI tool may read or propose as a NEW pick: <see cref="GetAsync(CampaignDocument, CampaignAccess, string, string, string?)"/>
    /// but only from a pack that is on. A tool checking something the campaign already holds uses GetAsync, which resolves whatever the packs say.</summary>
    public async Task<LibraryItem?> GetOfferedAsync(CampaignDocument campaign, CampaignAccess access, string type, string id, string? culture = null)
    {
        var item = await GetAsync(campaign, access, type, id, culture);
        return item != null && IsOffered(campaign, item) ? item : null;
    }

    /// <summary>The options for a reference picker with what the sheet already holds added: a held entry whose pack is off stays listed
    /// under its own name instead of reading as missing.</summary>
    public async Task<IReadOnlyList<(string Id, string Name)>> WithHeldAsync(CampaignDocument campaign, CampaignAccess access, string type,
        IReadOnlyList<(string Id, string Name)> options, IEnumerable<string?> heldIds, string? culture = null)
    {
        var result = options.ToList();
        foreach (var held in heldIds.Where(h => !string.IsNullOrEmpty(h)).Distinct())
        {
            // Already offered, by id or name in any case of letters (a list field may hold an old typed name): nothing to add.
            if (ReferenceValues.Match(held!, result) != null) continue;
            if (await GetAsync(campaign, access, type, held!, culture) is { } item) result.Add((item.Entry.Id, item.Entry.Name));
        }

        return result;
    }

    public static string Humanize(string type) =>
        string.Join(' ', type.Split('-', '_').Select(part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
}
