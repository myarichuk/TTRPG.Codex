using Codex.Runtime;
namespace Codex.Persistence;

/// <summary>The RavenDB half of <see cref="CampaignAccessResolver"/>: the access check every RavenDB repository write starts with.
/// Split from it so that the resolver and <see cref="CampaignAccessResolver.RoleOf"/> build without RavenDB (Codex.Runtime).</summary>
public static class RavenCampaignAccess
{
    /// <summary>The caller with their role as the campaign stores it now, or null when they are no longer in it. Every repository
    /// write starts with this, so a co-DM demoted after their page resolved its access writes as a player from then on, and
    /// someone removed from the campaign writes nothing (F13). A preview's access (no user) comes back null too, and so does
    /// one for a campaign whose system is missing (<see cref="CampaignAccess.SystemMissing"/>) when it is for a write: pass
    /// <paramref name="write"/> false for the rare read that rechecks the role.</summary>
    public static async Task<CampaignAccess?> NowAsync(Raven.Client.Documents.IDocumentStore store, CampaignAccess access, bool write = true)
    {
        if (string.IsNullOrEmpty(access.CampaignId)) return null;
        if (write && access.SystemMissing) return null;

        using var session = store.OpenAsyncSession();
        var campaign = await session.LoadAsync<CampaignDocument>(access.CampaignId);
        return campaign == null || CampaignAccessResolver.RoleOf(campaign, access.UserId) is not { } role ? null
            : role == access.Role ? access : new CampaignAccess(access.CampaignId, access.UserId, role, access.SystemMissing);
    }
}
