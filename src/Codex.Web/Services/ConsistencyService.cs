using Codex.Core.Consistency;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>The checker's verdict on a campaign: the issues still open, and the ones the DM set aside.</summary>
public sealed record ConsistencyReport(IReadOnlyList<Issue> Open, IReadOnlyList<Issue> Dismissed);

/// <summary>
/// Runs the consistency checks over a campaign (docs/WORLD_BUILDER.md). Loads the documents with the DM's access, takes one snapshot, and
/// hands it to the pure checker (<see cref="ConsistencyChecker"/>): no model is asked whether anything is broken. DM only. The results are
/// derived each time and never stored; the only state is the DM's dismissals.
/// </summary>
public sealed class ConsistencyService(ISystemCatalog catalog, CampaignLibrary library, IWikiRepository wiki, IActorRepository actors,
    IRegionRepository regions, IFactRepository facts, IConsistencyDismissalRepository dismissals, IHomebrewRepository? homebrew = null,
    CampaignConditionsService? conditions = null)
{
    /// <summary>The conditions service this reads the merged definition from; null: the catalog's. For the wiring check.</summary>
    internal CampaignConditionsService? Conditions => conditions;

    /// <summary>Every issue in the campaign, <see cref="Issue.Order"/>ed, split by whether the DM dismissed it. The noisy checks (orphan pages and
    /// the like) run only with <paramref name="noise"/>, so by default they are never in the list, the count or the DM's issue panel. The one load the
    /// v2 checks add is the campaign's homebrew list (one query, beside the several the Library's resolver already makes for the sheet's types); the
    /// rest (members, packs, the system's changes and load problems) is in memory. It is always read, so an issue is the same issue whatever scope asked for it.</summary>
    public async Task<ConsistencyReport> CheckAsync(CampaignDocument campaign, CampaignAccess access, bool noise = false, CancellationToken cancel = default)
    {
        DmOnly(access);
        var all = await RunAsync(campaign, access, noise, cancel);
        var dismissed = (await dismissals.ListAsync(access).WaitAsync(cancel)).Select(d => d.IssueId).ToHashSet(StringComparer.Ordinal);
        var (open, set) = IssueDismissals.Split(all, dismissed);
        return new ConsistencyReport(open, set);
    }

    /// <summary>The open issues <paramref name="filter"/> asks for: what the world builder's <c>list_issues</c> tool reads.</summary>
    public async Task<IReadOnlyList<Issue>> ListAsync(CampaignDocument campaign, CampaignAccess access, IssueFilter filter) =>
        filter.Apply((await CheckAsync(campaign, access, filter.WantsNoise)).Open);

    /// <summary>Sets an issue aside. Only an issue that is open right now can be: an id made up, or one already fixed, is refused. "Open" here
    /// includes the noisy checks' issues (the panel's "show minor findings" lists them, and they can be dismissed from it); that never puts them into
    /// the default list, the count note or a <c>resolves</c> claim, which read <see cref="CheckAsync"/> without noise. Only the DM does this; no model
    /// call ever reaches it.</summary>
    public async Task<bool> DismissAsync(CampaignDocument campaign, CampaignAccess access, string issueId, string? note)
    {
        DmOnly(access);
        var report = await CheckAsync(campaign, access, noise: true);
        return report.Open.Any(i => i.Id == issueId) && await dismissals.DismissAsync(access, issueId, note);
    }

    /// <summary>What the DM set aside, in the order they did it, including dismissals whose problem is gone (they stay, and apply again if it comes back).
    /// DM only.</summary>
    public Task<IReadOnlyList<IssueDismissal>> DismissalsAsync(CampaignAccess access)
    {
        DmOnly(access);
        return dismissals.ListAsync(access);
    }

    public Task<bool> RestoreAsync(CampaignAccess access, string issueId)
    {
        DmOnly(access);
        return dismissals.RestoreAsync(access, issueId);
    }

    private async Task<IReadOnlyList<Issue>> RunAsync(CampaignDocument campaign, CampaignAccess access, bool noise, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        // With the campaign's own conditions merged in (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.7).
        var system = conditions != null ? await conditions.MergedAsync(campaign) : catalog.GetDefinition(campaign.SystemId);
        // The repositories take no token: each load is awaited under it (WaitAsync), so a run over its budget stops waiting at once and the read
        // that is still under way finishes on its own, unread. Nothing is written here, so an abandoned read changes nothing.
        var brews = homebrew != null ? (await homebrew.GetVisibleForCampaignAsync(access).WaitAsync(cancel)).ToList() : null;
        // A system that is not installed has no Library to read: the checks that need one are left out, the rest still run.
        // The sheet's own types are loaded as the sheet needs them; the other entries a check names (a hazard, a creature) are looked up one by one.
        IEntryResolver resolver = system == null
            ? NullEntryResolver.Instance
            : new LookupResolver(await CachedEntryResolver.LoadAsync(library, campaign, access, system).WaitAsync(cancel), campaign.SystemId, library, brews);
        var context = new SnapshotContext(system != null,
            system != null && campaign.SystemStamp != null ? SnapshotContext.Describe(campaign.SystemStamp.ChangesTo(campaign.SystemId, catalog.GetFingerprint(campaign.SystemId))) : Array.Empty<string>(),
            (catalog as PluginLoader)?.LoadProblems.Where(p => string.Equals(p.SystemId, campaign.SystemId, StringComparison.OrdinalIgnoreCase)).Select(p => p.Text).ToList() ?? new List<string>(),
            system == null ? Array.Empty<string>() : library.PackIds(campaign));

        var snapshot = ConsistencySnapshots.From(
            await wiki.GetVisibleForCampaignAsync(access).WaitAsync(cancel),
            await actors.GetVisibleForCampaignAsync(access).WaitAsync(cancel),
            await regions.GetVisibleForCampaignAsync(access).WaitAsync(cancel),
            await facts.GetVisibleForCampaignAsync(access, new HashSet<string>()).WaitAsync(cancel),
            campaign, system, resolver, brews, context);
        cancel.ThrowIfCancellationRequested();
        return ConsistencyChecker.Run(snapshot, noise ? ConsistencyChecker.Default.Concat(ConsistencyChecker.Noisy).ToList() : null, cancel);
    }

    /// <summary>The sheet's resolver, and for any other entry a check names (a creature, a hazard, a field of a homebrew entry) the pack's entry or the
    /// campaign's homebrew one: found by id, never by loading a whole type.</summary>
    private sealed class LookupResolver(IEntryResolver inner, string systemId, CampaignLibrary library, IReadOnlyList<HomebrewEntryDocument>? brews) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) =>
            inner.Resolve(type, id) ?? library.PackEntry(systemId, type, id)
            ?? brews?.FirstOrDefault(h => string.Equals(h.Type, type, StringComparison.OrdinalIgnoreCase) && string.Equals(h.EntryId, id, StringComparison.Ordinal))?.ToEntry();

        public IEnumerable<ContentEntry> Candidates(string type) => inner.Candidates(type);

        public IReadOnlySet<string> RulesOff => inner.RulesOff;
    }

    private static void DmOnly(CampaignAccess access)
    {
        if (!access.IsDm) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
    }
}
