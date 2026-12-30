using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Raven.Client.Documents;

namespace Codex.Persistence;

/// <param name="catalog">Tells which content type of the campaign's system holds its campaign conditions (<see cref="CampaignConditions.TypeOf"/>), so a new entry of
/// that type gets an id of its own. None: no type is checked.</param>
public class RavenHomebrewRepository(RavenDbService dbService, ISystemCatalog? catalog = null) : IHomebrewRepository
{
    public event Action<string, string>? HomebrewChanged;

    /// <summary>Raises <see cref="HomebrewChanged"/>. Public for a write that stores homebrew inside a larger save of its own (the vault's accept) and so cannot go through here.</summary>
    public void RaiseChanged(string campaignId, string type) => HomebrewChanged?.Invoke(campaignId, type);


    public async Task<IEnumerable<HomebrewEntryDocument>> GetVisibleForCampaignAsync(CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var query = session.Query<HomebrewEntryDocument, HomebrewByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(h => h.CampaignId == access.CampaignId);

        if (!access.IsDm)
        {
            query = query.Where(h => h.IsPublished);
        }

        var entries = Normalized(await query.OrderBy(h => h.Name).ToListAsync());
        return access.IsDm ? entries : entries.Select(ForPlayers).ToList();
    }

    public async Task<HomebrewEntryDocument?> GetVisibleAsync(string id, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var entry = await session.LoadAsync<HomebrewEntryDocument>(id);
        if (entry == null || entry.CampaignId != access.CampaignId)
        {
            return null;
        }

        if (!access.IsDm && !entry.IsPublished) return null;
        var normalized = Normalized(new[] { entry })[0];
        return access.IsDm ? normalized : ForPlayers(normalized);
    }

    public async Task<bool> TrySaveAsync(HomebrewEntryDocument entry, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Type))
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var existing = string.IsNullOrEmpty(entry.Id) ? null : await session.LoadAsync<HomebrewEntryDocument>(entry.Id);
        if (existing != null && existing.CampaignId != access.CampaignId)
        {
            return false;
        }

        entry.CampaignId = access.CampaignId;
        if (string.IsNullOrEmpty(entry.Id))
        {
            entry.Id = Guid.NewGuid().ToString();
            entry.CreatedAt = DateTime.UtcNow;
        }

        if (string.IsNullOrWhiteSpace(entry.EntryId))
        {
            entry.EntryId = Slugify(entry.Name);
        }

        // A campaign condition may not repeat the id of another the campaign has (CampaignConditions.Merge leaves a repeated id out and does not repair it):
        // "curse" saved twice is "curse" and "curse-2". Whenever the stored (type, id) is new or changes (a new entry, a type changed into the condition type, an edit
        // that changes the id), and only for the type the system flags; other types keep their ids as written. The entry's own document is not "another".
        var identityChanged = existing == null || !string.Equals(existing.Type, entry.Type, StringComparison.OrdinalIgnoreCase) || !string.Equals(existing.EntryId, entry.EntryId, StringComparison.Ordinal);
        if (identityChanged && await IsConditionTypeAsync(session, access.CampaignId, entry.Type))
        {
            entry.EntryId = await UnusedConditionIdAsync(session, access.CampaignId, entry.Type, entry.EntryId, entry.Id);
        }

        entry.UpdatedAt = DateTime.UtcNow;

        var oldType = existing?.Type;
        if (existing == null)
        {
            await session.StoreAsync(entry);
        }
        else
        {
            existing.EarlierScripts = ScriptCopy.Keep(existing.EarlierScripts, existing.ToEntry(), entry.ToEntry(), entry.UpdatedAt);
            existing.Type = entry.Type;
            existing.EntryId = entry.EntryId;
            existing.Name = entry.Name;
            existing.Description = entry.Description;
            existing.Tags = entry.Tags;
            existing.Properties = entry.Properties;
            existing.IsPublished = entry.IsPublished;
            existing.ImportedFrom = entry.ImportedFrom;
            existing.UpdatedAt = entry.UpdatedAt;
        }

        await session.SaveChangesAsync();
        RaiseChanged(access.CampaignId, entry.Type);
        if (oldType != null && !string.Equals(oldType, entry.Type, StringComparison.OrdinalIgnoreCase)) RaiseChanged(access.CampaignId, oldType);
        return true;
    }

    private async Task<bool> IsConditionTypeAsync(Raven.Client.Documents.Session.IAsyncDocumentSession session, string campaignId, string type)
    {
        if (catalog == null) return false;
        var campaign = await session.LoadAsync<CampaignDocument>(campaignId);
        return campaign != null && IsConditionType(campaign.SystemId, type);
    }

    /// <summary>Whether <paramref name="type"/> is the type <paramref name="systemId"/> flags for its campaign conditions. False with no catalog.</summary>
    public bool IsConditionType(string systemId, string type) =>
        catalog?.GetDefinition(systemId) is { } system && CampaignConditions.TypeOf(system) is { } flagged && string.Equals(flagged.Type, type, StringComparison.OrdinalIgnoreCase);

    // Ids are taken by their value key (CampaignConditions.KeyOf), as the engine tells them apart: "My-Hex" and "my_hex" are one.
    private static async Task<string> UnusedConditionIdAsync(Raven.Client.Documents.Session.IAsyncDocumentSession session, string campaignId, string type, string id, string ownDocumentId)
    {
        var taken = (await session.Query<HomebrewEntryDocument, HomebrewByCampaignIndex>()
                .Customize(x => x.WaitForNonStaleResults())
                .Where(h => h.CampaignId == campaignId && h.Type == type)
                .ToListAsync())
            .Where(h => h.Id != ownDocumentId)
            .Select(h => CampaignConditions.KeyOf(h.EntryId))
            .ToHashSet(StringComparer.Ordinal);
        // An id a place or a prepared encounter still lists is taken too, though no entry has it now: a list item outliving its entry (a form that was open during the delete and saved after it,
        // an undone delete of a place, a sweep that stopped half way) must not come back to life as a new condition that happens to have the same name.
        var listed = (await session.Query<RegionDocument, RegionsByCampaignIndex>().Customize(x => x.WaitForNonStaleResults()).Where(r => r.CampaignId == campaignId).ToListAsync())
            .SelectMany(r => r.Locations).SelectMany(l => l.Conditions ?? new List<string>())
            .Concat((await session.Query<PreparedEncounterDocument, PreparedEncountersByCampaignIndex>().Customize(x => x.WaitForNonStaleResults()).Where(p => p.CampaignId == campaignId).ToListAsync())
                .SelectMany(p => p.Conditions ?? new List<string>()));
        foreach (var item in listed)
        {
            if (CampaignConditions.ListEntryId(item) is { } listedId) taken.Add(CampaignConditions.KeyOf(listedId));
        }

        if (!taken.Contains(CampaignConditions.KeyOf(id))) return id;
        var number = 2;
        while (taken.Contains(CampaignConditions.KeyOf($"{id}-{number}"))) number++;
        return $"{id}-{number}";
    }

    public async Task<IEnumerable<HomebrewEntryDocument>> GetOfTypeForCampaignAsync(string campaignId, string type)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return Normalized(await session.Query<HomebrewEntryDocument, HomebrewByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(h => h.CampaignId == campaignId && h.Type == type)
            .ToListAsync());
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
        var entry = await session.LoadAsync<HomebrewEntryDocument>(id);
        if (entry == null || entry.CampaignId != access.CampaignId)
        {
            return false;
        }

        entry.HasArt = hasArt;
        entry.ArtVersion++;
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
        var entry = await session.LoadAsync<HomebrewEntryDocument>(id);
        if (entry == null || entry.CampaignId != access.CampaignId)
        {
            return false;
        }

        session.Delete(entry);
        await session.SaveChangesAsync();
        RaiseChanged(access.CampaignId, entry.Type);
        return true;
    }

    public async Task<IEnumerable<HomebrewEntryDocument>> GetAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return Normalized(await session.Query<HomebrewEntryDocument, HomebrewByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(h => h.CampaignId == campaignId)
            .ToListAsync());
    }

    /// <summary>A published entry as a player is handed it: the GM's blocks (<see cref="SecretText"/>) are gone from its
    /// description and from every text in its properties (a feature's description), so they never reach a player's browser.
    /// The entry was loaded for this read alone, so it is changed in place.</summary>
    internal static HomebrewEntryDocument ForPlayers(HomebrewEntryDocument entry)
    {
        entry.Description = SecretText.ForPlayers(entry.Description);
        entry.Properties = (Dictionary<string, object>)Redacted(entry.Properties)!;
        entry.EarlierScripts = new();
        return entry;
    }

    /// <summary>The same for an entry a character carries: what a player wrote or was given never holds a GM's block.</summary>
    internal static CarriedEntry ForPlayers(CarriedEntry entry) => new()
    {
        Type = entry.Type,
        EntryId = entry.EntryId,
        Name = entry.Name,
        Description = SecretText.ForPlayers(entry.Description),
        Tags = new List<string>(entry.Tags),
        Properties = (Dictionary<string, object>)Redacted(YamlValues.NormalizeMap(entry.Properties))!
    };

    private static object? Redacted(object? value) => value switch
    {
        string text => SecretText.ForPlayers(text),
        IDictionary<string, object> map => map.ToDictionary(p => p.Key, p => Redacted(p.Value)!),
        System.Collections.IEnumerable list => list.Cast<object?>().Select(Redacted).ToList<object>()!,
        _ => value
    };

    /// <summary>RavenDB reads numbers inside an <c>object</c> back as its own lazy type ("18.0");
    /// the editor, the stat block and the exporter all want plain longs and doubles.</summary>
    private static IList<HomebrewEntryDocument> Normalized(IList<HomebrewEntryDocument> entries)
    {
        foreach (var entry in entries)
        {
            entry.Properties = YamlValues.NormalizeMap(entry.Properties);
        }

        return entries;
    }

    public async Task SaveAsync(HomebrewEntryDocument entry)
    {
        using var session = dbService.Store.OpenAsyncSession();
        await session.StoreAsync(entry);
        await session.SaveChangesAsync();
        RaiseChanged(entry.CampaignId, entry.Type);
    }

    public async Task DeleteAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var toDelete = await session.Query<HomebrewEntryDocument, HomebrewByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(h => h.CampaignId == campaignId)
            .ToListAsync();

        foreach (var doc in toDelete)
        {
            session.Delete(doc.Id);
        }

        session.Delete(EntryChangesDocument.IdFor(campaignId));
        await session.SaveChangesAsync();
        // A campaign with no entries is still told (an empty type: any cache of the campaign goes), so a deleted campaign's merge is not kept.
        var types = toDelete.Select(d => d.Type).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var type in types.Count == 0 ? new List<string> { string.Empty } : types) RaiseChanged(campaignId, type);
    }

    public async Task<EntryChangesDocument?> GetEntryChangesAsync(string campaignId)
    {
        if (string.IsNullOrEmpty(campaignId)) return null;
        using var session = dbService.Store.OpenAsyncSession();
        return await session.LoadAsync<EntryChangesDocument>(EntryChangesDocument.IdFor(campaignId));
    }

    public async Task<bool> TryChangeEntryAsync(CampaignAccess access, string type, string entryId, string name, Func<IReadOnlyList<EntryChange>, IReadOnlyList<EntryChange>?> change)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { IsDm: true } current) return false;
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;
            var id = EntryChangesDocument.IdFor(current.CampaignId);
            var stored = await session.LoadAsync<EntryChangesDocument>(id);
            var document = stored ?? new EntryChangesDocument { Id = id, CampaignId = current.CampaignId };
            var entry = document.Find(type, entryId);
            if (change(entry?.Changes ?? []) is not { } changes) return false;

            if (entry != null) document.Entries.Remove(entry);
            if (changes.Count > 0)
            {
                foreach (var made in changes.Where(c => c.By.Length == 0)) (made.By, made.At) = (current.UserId, DateTime.UtcNow);
                document.Entries.Add(new ChangedEntry { Type = type, EntryId = entryId, Name = name, Changes = changes.ToList() });
            }

            if (stored == null) await session.StoreAsync(document, string.Empty, id);
            try
            {
                await session.SaveChangesAsync();
                RaiseChanged(current.CampaignId, type);
                return true;
            }
            catch (Raven.Client.Exceptions.ConcurrencyException) when (attempt < 8)
            {
                // Saved by someone else between the load and the save: go again.
            }
        }
    }

    public async Task SaveEntryChangesAsync(EntryChangesDocument document)
    {
        using var session = dbService.Store.OpenAsyncSession();
        await session.StoreAsync(document, EntryChangesDocument.IdFor(document.CampaignId));
        await session.SaveChangesAsync();
        foreach (var type in document.Entries.Select(e => e.Type).Distinct(StringComparer.OrdinalIgnoreCase)) RaiseChanged(document.CampaignId, type);
    }

    /// <summary>A changed entry as a player reads it: the GM's blocks are gone from what the GM wrote into it.</summary>
    public static ContentEntry ForPlayers(ContentEntry entry)
    {
        var copy = entry.Clone();
        copy.Description = SecretText.ForPlayers(entry.Description);
        copy.Properties = (Dictionary<string, object>)Redacted(entry.Properties)!;
        // What is shown in another language later is cleaned the same way.
        if (entry.Relaid is { } relaid) copy.Relaid = shown => ForPlayers(relaid(shown));
        return copy;
    }

    public static string Slugify(string name)
    {
        var chars = name.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars);
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        return string.IsNullOrEmpty(slug) ? Guid.NewGuid().ToString("N")[..8] : slug;
    }
}
