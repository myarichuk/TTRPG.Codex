using System.Collections.Concurrent;
using System.Globalization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>
/// The system as one campaign reads it: the catalog's definition with the campaign's own conditions merged in
/// (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.3 and 3.5). The entries are loaded with the GM's access, published and unpublished alike, so a player's page works out the
/// same numbers as the table even for a condition the GM has not published to the Library. GM secret blocks are taken out of the descriptions first: what the merged
/// definition says reaches every reader of a chip. One merged definition is cached per campaign and system, and dropped when
/// <see cref="IHomebrewRepository.HomebrewChanged"/> says an entry of the campaign's condition type was saved or deleted.
/// A system that flags no condition type, and a vault sheet (no campaign), get the catalog's definition back, unchanged, and nothing is loaded or cached.
/// </summary>
public sealed class CampaignConditionsService
{
    private static readonly IReadOnlyList<CampaignConditionProblem> None = Array.Empty<CampaignConditionProblem>();

    private readonly ISystemCatalog catalog;
    private readonly IHomebrewRepository homebrew;
    private readonly ILogger<CampaignConditionsService> log;

    // A merge, with what it left out. The slot keeps the canonical definition it was made from beside its task: a system reloaded since is a new object, so the merge is made again.
    private sealed record Built(SystemDefinition Definition, IReadOnlyList<CampaignConditionProblem> LeftOut);
    private sealed record Slot(SystemDefinition Canonical, Task<Built> Task);

    private readonly ConcurrentDictionary<(string Campaign, string System), Slot> cache = new();
    // Raised by each drop: a load that began before one and ended after it may have read the entries as they were, and is made again.
    private readonly ConcurrentDictionary<string, int> versions = new();

    /// <summary>For a test: runs after a merge was loaded and before it is judged current, with the campaign id.</summary>
    public Func<string, Task>? AfterLoad { get; set; }

    public CampaignConditionsService(ISystemCatalog catalog, IHomebrewRepository homebrew, ILogger<CampaignConditionsService> log)
    {
        this.catalog = catalog;
        this.homebrew = homebrew;
        this.log = log;
        homebrew.HomebrewChanged += OnChanged;
    }

    // An empty type (a campaign deleted) drops whatever the campaign has; otherwise only a change to the type its system flags matters.
    private void OnChanged(string campaignId, string type)
    {
        if (type.Length == 0 || cache.Any(p => p.Key.Campaign == campaignId
                && CampaignConditions.TypeOf(p.Value.Canonical) is { } flagged && string.Equals(flagged.Type, type, StringComparison.OrdinalIgnoreCase)))
        {
            Drop(campaignId);
        }
    }

    /// <summary>Forgets the campaign's merged definitions; the next read makes them again.</summary>
    public void Drop(string campaignId)
    {
        versions.AddOrUpdate(campaignId, 1, (_, v) => v + 1);
        foreach (var key in cache.Keys.Where(k => k.Campaign == campaignId).ToList()) cache.TryRemove(key, out _);
    }

    /// <summary>The campaign's system with its campaign conditions merged in, as in the catalog (not localized): what the rules and the checks read.
    /// Null when the catalog has no such system. Do not change what it returns.</summary>
    public Task<SystemDefinition?> MergedAsync(CampaignDocument campaign) => MergedAsync(campaign.Id, campaign.SystemId);

    public async Task<SystemDefinition?> MergedAsync(string campaignId, string systemId) => (await BuiltAsync(campaignId, systemId))?.Definition;

    /// <summary>The merged definition in the reader's language (the current UI culture when none is given): the canonical definition is merged first and the merged copy is
    /// localized, never the other way round, so the campaign's conditions are in it. Null when the catalog has no such system.</summary>
    public async Task<SystemDefinition?> LocalizedAsync(CampaignDocument campaign, string? culture = null) => await LocalizedAsync(campaign.Id, campaign.SystemId, culture);

    public async Task<SystemDefinition?> LocalizedAsync(string campaignId, string systemId, string? culture = null) =>
        (await MergedAsync(campaignId, systemId))?.Localize(culture ?? CultureInfo.CurrentUICulture.Name);

    /// <summary>The definition the sheet page works from: the running table's own (<paramref name="running"/>, the merged definition it started with, even if the system was
    /// reloaded since), else the campaign's merged one (the catalog's for a vault sheet, which has no campaign), either way in the reader's language. So the page's numbers are
    /// the table's while it runs.</summary>
    public async Task<SystemDefinition?> SheetDefinitionAsync(CampaignDocument campaign, SystemDefinition? running, string? culture = null) =>
        running?.Localize(culture ?? CultureInfo.CurrentUICulture.Name) ?? await LocalizedAsync(campaign, culture);

    /// <summary>What the campaign's merge left out, and why (the English text and the resource key of each, <see cref="CampaignConditionProblem"/>): an entry that failed its checks,
    /// a blank or repeated id. For the GM to see; a form or the world builder is told before a save by <see cref="CheckAsync(CampaignDocument, ContentEntry, bool)"/>.
    /// Empty for a system with no campaign conditions.</summary>
    public async Task<IReadOnlyList<CampaignConditionProblem>> LeftOutAsync(CampaignDocument campaign) =>
        (await BuiltAsync(campaign.Id, campaign.SystemId))?.LeftOut ?? None;

    /// <summary>Everything wrong with <paramref name="entry"/> as a condition of the campaign (<see cref="CampaignConditions.Check"/> against the campaign's merged definition): none
    /// means a save would be merged. With <paramref name="editing"/> the entry is a new version of the campaign condition of the same id. Nothing is saved or refused here: the repository
    /// saves what it is given, and the caller (the homebrew form, the world builder) asks first. An entry that is not of the system's condition type, or a system with none, has no problems.</summary>
    public async Task<IReadOnlyList<CampaignConditionProblem>> CheckAsync(CampaignDocument campaign, ContentEntry entry, bool editing = false)
    {
        var merged = await MergedAsync(campaign);
        if (merged == null || CampaignConditions.TypeOf(merged) is not { } type || !string.Equals(entry.Type, type.Type, StringComparison.OrdinalIgnoreCase)) return None;
        return CampaignConditions.Check(merged, entry, editing);
    }

    public Task<IReadOnlyList<CampaignConditionProblem>> CheckAsync(CampaignDocument campaign, HomebrewEntryDocument entry, bool editing = false)
    {
        var read = entry.ToEntry();
        read.PackId = CampaignConditions.HomebrewPackPrefix + campaign.Id;
        return CheckAsync(campaign, read, editing);
    }

    private async Task<Built?> BuiltAsync(string campaignId, string systemId)
    {
        if (catalog.GetDefinition(systemId) is not { } canonical) return null;
        if (campaignId.Length == 0 || CampaignConditions.TypeOf(canonical) == null) return new Built(canonical, None);

        var key = (campaignId, systemId);
        for (var attempt = 0; ; attempt++)
        {
            var version = versions.GetValueOrDefault(campaignId);
            var slot = cache.AddOrUpdate(key, _ => Start(campaignId, canonical), (_, held) => ReferenceEquals(held.Canonical, canonical) ? held : Start(campaignId, canonical));
            Built built;
            try
            {
                built = await slot.Task;
            }
            catch
            {
                // A failed load is not kept: the next read tries again.
                cache.TryRemove(new KeyValuePair<(string, string), Slot>(key, slot));
                throw;
            }

            if (AfterLoad != null) await AfterLoad(campaignId);
            if (versions.GetValueOrDefault(campaignId) == version || attempt >= 2) return built;
            // An entry changed while this was loading: what it read may be old, so it is not kept, and the merge is made again.
            cache.TryRemove(new KeyValuePair<(string, string), Slot>(key, slot));
        }
    }

    private Slot Start(string campaignId, SystemDefinition canonical) => new(canonical, BuildAsync(campaignId, canonical));

    private async Task<Built> BuildAsync(string campaignId, SystemDefinition canonical)
    {
        var type = CampaignConditions.TypeOf(canonical)!;
        // The GM's view: every entry of the type, published or not. A secret block is the GM's: it is out of the description before the merge, which stays pure.
        var entries = (await homebrew.GetOfTypeForCampaignAsync(campaignId, type.Type)).Select(h =>
        {
            var entry = h.ToEntry();
            if (entry.Description != null) entry.Description = SecretText.ForPlayers(entry.Description);
            return entry;
        }).ToList();
        var (merged, leftOut) = CampaignConditions.Merge(canonical, entries);
        foreach (var problem in leftOut)
        {
            log.LogWarning("Campaign {CampaignId}: the condition '{Name}' ({EntryId}) is left out: {Problem}", campaignId, problem.Name, problem.EntryId, problem);
        }

        return new Built(merged, leftOut);
    }
}
