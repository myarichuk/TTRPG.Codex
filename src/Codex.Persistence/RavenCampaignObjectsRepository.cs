using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Raven.Client.Exceptions;

namespace Codex.Persistence;

public sealed class RavenCampaignObjectsRepository(RavenDbService dbService) : ICampaignObjectsRepository
{
    private const int MaxAttempts = 8;

    public async Task<Dictionary<string, object>> GetVisibleAsync(CampaignAccess access, SystemDefinition system)
    {
        var stored = await GetDocumentAsync(access.CampaignId);
        return CampaignObjects.Visible(system, stored?.State, access.IsDm);
    }

    public async Task<Dictionary<string, object>> GetStashAsync(CampaignAccess access) => (await GetDocumentAsync(access.CampaignId))?.Stash ?? new();

    public async Task<Dictionary<string, object>?> TryChangeAsync(CampaignAccess access, Func<Dictionary<string, object>, bool> change)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { IsDm: true, SystemMissing: false } current) return null;
        return await ChangeAsync(current.CampaignId, state => change(state));
    }

    public Task WriteKeysAsync(string campaignId, IReadOnlyDictionary<string, object> state, IEnumerable<string> keys)
    {
        var written = keys.ToList();
        return ChangeAsync(campaignId, stored =>
        {
            foreach (var key in written)
            {
                if (state.TryGetValue(key, out var value)) stored[key] = value;
                else stored.Remove(key);
            }

            return written.Count > 0;
        });
    }

    /// <summary>Load (or start) the document, change it, save under optimistic concurrency; again from a fresh load when
    /// another writer got in between.</summary>
    private async Task<Dictionary<string, object>> ChangeAsync(string campaignId, Func<Dictionary<string, object>, bool> change)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;
            var id = CampaignObjectsDocument.IdFor(campaignId);
            var document = await session.LoadAsync<CampaignObjectsDocument>(id);
            var isNew = document == null;
            document ??= new CampaignObjectsDocument { Id = id, CampaignId = campaignId };
            if (!change(document.State)) return document.State;
            document.UpdatedAt = DateTime.UtcNow;
            if (isNew) await session.StoreAsync(document, string.Empty, id);
            try
            {
                await session.SaveChangesAsync();
                return document.State;
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                // Saved by someone else between the load and the save (or started by them): go again.
            }
        }
    }

    public async Task<CampaignObjectsDocument?> GetDocumentAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.LoadAsync<CampaignObjectsDocument>(CampaignObjectsDocument.IdFor(campaignId));
    }

    public async Task SaveDocumentAsync(CampaignObjectsDocument document)
    {
        using var session = dbService.Store.OpenAsyncSession();
        document.Id = CampaignObjectsDocument.IdFor(document.CampaignId);
        await session.StoreAsync(document, document.Id);
        await session.SaveChangesAsync();
    }

    public async Task DeleteAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        session.Delete(CampaignObjectsDocument.IdFor(campaignId));
        await session.SaveChangesAsync();
    }
}
