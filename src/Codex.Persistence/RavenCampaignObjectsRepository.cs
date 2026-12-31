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

    public async Task<ShownThing?> GetShownAsync(CampaignAccess access) => (await GetDocumentAsync(access.CampaignId))?.Shown;

    public async Task<bool> ShowAsync(CampaignAccess access, ShownThing? thing)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { IsDm: true } current) return false;
        if (thing != null)
        {
            if (thing.PictureOn != null && !await IsOfCampaignAsync(thing.PictureOn, current.CampaignId)) return false;
            thing.Version = DateTime.UtcNow.Ticks;
        }

        await ChangeDocumentAsync(current.CampaignId, document =>
        {
            document.Shown = thing;
            return true;
        });
        dbService.RequestsChanged.Raise(handler => handler(current.CampaignId));
        return true;
    }

    private async Task<bool> IsOfCampaignAsync(string documentId, string campaignId)
    {
        if (documentId == campaignId) return true;
        using var session = dbService.Store.OpenAsyncSession();
        return campaignId == await session.LoadAsync<object>(documentId) switch
        {
            ActorDocument actor => actor.CampaignId,
            RegionDocument region => region.CampaignId,
            WikiPageDocument page => page.CampaignId,
            MapDocument map => map.CampaignId,
            _ => null
        };
    }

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
    private async Task<Dictionary<string, object>> ChangeAsync(string campaignId, Func<Dictionary<string, object>, bool> change) =>
        (await ChangeDocumentAsync(campaignId, document => change(document.State))).State;

    private async Task<CampaignObjectsDocument> ChangeDocumentAsync(string campaignId, Func<CampaignObjectsDocument, bool> change)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;
            var id = CampaignObjectsDocument.IdFor(campaignId);
            var document = await session.LoadAsync<CampaignObjectsDocument>(id);
            var isNew = document == null;
            document ??= new CampaignObjectsDocument { Id = id, CampaignId = campaignId };
            if (!change(document)) return document;
            document.UpdatedAt = DateTime.UtcNow;
            if (isNew) await session.StoreAsync(document, string.Empty, id);
            try
            {
                await session.SaveChangesAsync();
                return document;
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
