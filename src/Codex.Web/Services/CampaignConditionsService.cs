using System.Collections.Concurrent;
using System.Globalization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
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

    // What HoldersAsync reads, and who is told when the conditions change. All optional: without them the service merges and checks as before, holds nobody and tells no table.
    private readonly IActorRepository? actors;
    private readonly Func<string, string, Task<CampaignAccess?>>? access;
    private readonly ComponentRegistry? components;
    private readonly CampaignRuntimeManager? runtimes;
    // What ListedByAsync and TakeOffListsAsync read and change: the places and the prepared encounters that list a condition.
    private readonly IRegionRepository? regions;
    private readonly IPreparedEncounterRepository? plans;

    public CampaignConditionsService(ISystemCatalog catalog, IHomebrewRepository homebrew, ILogger<CampaignConditionsService> log,
        IActorRepository? actors = null, Func<string, string, Task<CampaignAccess?>>? access = null, ComponentRegistry? components = null, CampaignRuntimeManager? runtimes = null,
        IRegionRepository? regions = null, IPreparedEncounterRepository? plans = null)
    {
        this.catalog = catalog;
        this.homebrew = homebrew;
        this.log = log;
        this.actors = actors;
        this.access = access;
        this.components = components;
        this.runtimes = runtimes;
        this.regions = regions;
        this.plans = plans;
        homebrew.HomebrewChanged += OnChanged;
    }

    // An empty type (a campaign deleted) drops whatever the campaign has; otherwise only a change to the type its system flags matters: the type of a merge the cache holds, or of
    // the running table's own system (a table can run with nothing cached, and a table's system may be older than the catalog's).
    // The table and the open pages are told here, after the drop and in the same handler, so what they read is the new merge: a separate listener could run first and read the old one.
    private void OnChanged(string campaignId, string type)
    {
        if (type.Length == 0)
        {
            Drop(campaignId);
            return;
        }

        bool Flags(SystemDefinition? system) => system != null && CampaignConditions.TypeOf(system) is { } flagged && string.Equals(flagged.Type, type, StringComparison.OrdinalIgnoreCase);
        var cached = cache.Any(p => p.Key.Campaign == campaignId && Flags(p.Value.Canonical));
        var atTable = runtimes?.TryGet(campaignId) is { } runtime && Flags(runtime.BaseSystem);
        if (cached) Drop(campaignId);
        if ((cached || atTable) && runtimes != null) _ = TellTableAsync(campaignId);
    }

    private async Task TellTableAsync(string campaignId)
    {
        try
        {
            await runtimes!.ApplyCampaignConditionsAsync(campaignId);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Campaign {CampaignId}: the table could not take the changed conditions", campaignId);
        }
    }

    /// <summary>The names of the actors that hold the campaign condition <paramref name="name"/> (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.4), each once, in name order: a status at the
    /// running table or stored in the actor's state, a name in its sheet's <c>conditions</c> list, or a value above 0 under the condition's key. <paramref name="entryId"/> gives the key
    /// of a valued condition that the merge left out; otherwise it is found by name. Empty when the service was built without the actors, or the campaign has none.</summary>
    public async Task<IReadOnlyList<string>> HoldersAsync(CampaignDocument campaign, string name, string? entryId = null)
    {
        if (actors == null || access == null || components == null || string.IsNullOrWhiteSpace(name)) return Array.Empty<string>();
        if (await access(campaign.Id, campaign.OwnerId) is not { IsDm: true } gm) return Array.Empty<string>();

        var merged = await MergedAsync(campaign);
        var key = entryId != null ? CampaignConditions.KeyOf(entryId)
            : merged == null ? null : SheetConditions.Valued(merged).Where(v => string.Equals(v.Condition, name, StringComparison.OrdinalIgnoreCase)).Select(v => v.Key).FirstOrDefault();
        var live = runtimes?.TryGet(campaign.Id)?.Snapshot;
        bool Same(string? other) => string.Equals(other?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

        var held = new List<string>();
        // A retired actor counts: it keeps its sheet and state, a rename would leave its stored name doing nothing, and it may come back.
        foreach (var actor in await actors.GetVisibleForCampaignAsync(gm))
        {
            var sheetNames = ListedNames(actor.Sheet);
            var hydrated = components.Hydrate(actor.State).ToList();
            var stored = hydrated.OfType<ActiveEffectsComponent>().SelectMany(c => c.Effects).Select(e => e.EffectId);
            var pools = hydrated.OfType<ResourcePoolComponent>().Select(p => key != null && p.Pools.TryGetValue(key, out var v) ? v : 0).DefaultIfEmpty(0).Max();
            var atTable = live?.Actor(actor.Id);
            var holds = sheetNames.Any(Same) || stored.Any(Same) || (key != null && (YamlValues.GetInt(actor.Sheet, key) ?? 0) > 0) || pools > 0
                || (atTable != null && (atTable.Effects.Any(e => Same(e.EffectId)) || (atTable.SheetConditions ?? Array.Empty<string>()).Any(Same) || (key != null && (atTable.Pool(key) ?? 0) > 0)));
            if (holds) held.Add(actor.Name);
        }

        return held.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<string> ListedNames(IReadOnlyDictionary<string, object> sheet) =>
        sheet.TryGetValue(SheetModel.ConditionsKey, out var raw) && raw is System.Collections.IEnumerable list and not string ? list.Cast<object?>().Select(i => i?.ToString() ?? string.Empty) : Array.Empty<string>();

    /// <summary>The entry ids of the campaign's STORED condition entries, merged or left out alike (a place's or encounter's list may still name one the merge left out), or null when they cannot be
    /// read (no such system, a system with no campaign conditions, the store failed): the caller then keeps every ref.</summary>
    public async Task<IReadOnlyList<string>?> StoredEntryIdsAsync(CampaignDocument campaign)
    {
        try
        {
            if (await MergedAsync(campaign) is not { } merged || CampaignConditions.TypeOf(merged) is not { } type) return null;
            return (await homebrew.GetOfTypeForCampaignAsync(campaign.Id, type.Type)).Select(h => h.EntryId).ToList();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Campaign {CampaignId}: the stored conditions could not be read", campaign.Id);
            return null;
        }
    }

    /// <summary>Whether the entry is a valued condition as the merge reads it (<c>value</c> a map), not whether it has a <c>value</c> key: <c>value: false</c> or an empty one is not valued.
    /// Both sides of the valued-ness guard are judged by this.</summary>
    public static bool IsValued(ContentEntry entry) => CampaignConditions.Read(entry).Effect.Value != null;

    /// <summary>The guard of 3.4, shared by the homebrew form and the world builder: who holds the STORED entry <paramref name="storedDocId"/> (its document id) when the save would change
    /// what a held status stores of it: its name, its type or its entry id (<paramref name="newType"/>, <paramref name="newEntryId"/>, <paramref name="newName"/> are what the save would
    /// write), or when it is deleted (<paramref name="newType"/> null). It is judged by the stored entry's type, not the new one, so changing a held condition into another type is refused
    /// too. Empty when there is no such stored entry (a new one), it is not of the campaign's condition type, nothing about it changes, or nobody holds it. Imports are not guarded.</summary>
    /// <param name="newHasValue">Whether the save would leave the entry with a <c>value</c> (null: not asked). Gaining or losing one changes what a holder stores (a status becomes a number, or a number loses its chip and stepper), so it is guarded as a rename is.</param>
    public async Task<IReadOnlyList<string>> HeldAgainstChangeAsync(CampaignDocument campaign, string? storedDocId, string? newType, string? newEntryId, string? newName, bool? newHasValue = null)
    {
        if (string.IsNullOrEmpty(storedDocId) || access == null || await access(campaign.Id, campaign.OwnerId) is not { IsDm: true } gm) return Array.Empty<string>();
        if (await homebrew.GetVisibleAsync(storedDocId, gm) is not { } stored || stored.CampaignId != campaign.Id) return Array.Empty<string>();
        if (await MergedAsync(campaign) is not { } merged || CampaignConditions.TypeOf(merged) is not { } flagged
            || !string.Equals(flagged.Type, stored.Type, StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();

        var unchanged = newType != null && string.Equals(newType, stored.Type, StringComparison.OrdinalIgnoreCase)
            && string.Equals(newEntryId, stored.EntryId, StringComparison.Ordinal)
            && string.Equals(newName?.Trim(), stored.Name.Trim(), StringComparison.Ordinal)
            && (newHasValue == null || newHasValue == IsValued(stored.ToEntry()));
        return unchanged ? Array.Empty<string>() : await HoldersAsync(campaign, stored.Name, stored.EntryId);
    }

    /// <summary>Who lists a campaign condition (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.4 and 6.1): <see cref="EntryId"/> and the names of the places and of the prepared encounters whose list holds it.</summary>
    public sealed record ConditionListing(string EntryId, IReadOnlyList<string> Places, IReadOnlyList<string> Encounters)
    {
        public bool Any => Places.Count > 0 || Encounters.Count > 0;
    }

    /// <summary>The places and prepared encounters whose list holds the STORED condition entry <paramref name="storedDocId"/> (its document id), for the confirm before it is deleted. Null when there is no
    /// such entry, it is not of the campaign's condition type, or the service was built without the places and encounters or the campaign's GM. Names in name order.</summary>
    public async Task<ConditionListing?> ListedByAsync(CampaignDocument campaign, string? storedDocId)
    {
        if (string.IsNullOrEmpty(storedDocId) || access == null || regions == null || plans == null || await access(campaign.Id, campaign.OwnerId) is not { IsDm: true } gm) return null;
        if (await homebrew.GetVisibleAsync(storedDocId, gm) is not { } stored || stored.CampaignId != campaign.Id) return null;
        // The merge may be unavailable (a campaign whose merge fails); the system's own flag on the type is enough to know the entry is a condition, so the sweep still runs.
        if ((await MergedAsync(campaign) ?? catalog.GetDefinition(campaign.SystemId)) is not { } merged || CampaignConditions.TypeOf(merged) is not { } flagged
            || !string.Equals(flagged.Type, stored.Type, StringComparison.OrdinalIgnoreCase)) return null;

        return await ListedByEntryAsync(gm, stored.EntryId, flagged.Type);
    }

    /// <summary>Whether another stored entry of the campaign's condition type has the same id as <paramref name="entryId"/> once slugged (<c>my-hex</c> beside <c>My_Hex</c>), though not as written: it
    /// is the survivor of a delete of this one, and the lists that name the id still name it, so a sweep by <see cref="CampaignConditions.SameId"/> must leave them alone.</summary>
    private async Task<bool> HasSurvivorAsync(string campaignId, string type, string entryId) =>
        (await homebrew.GetOfTypeForCampaignAsync(campaignId, type)).Any(h => !string.Equals(h.EntryId, entryId, StringComparison.Ordinal) && CampaignConditions.SameId(h.EntryId, entryId));

    /// <summary>The same by the condition's entry id, for a caller that already knows the entry is a campaign condition (the world builder's removal card). With <paramref name="type"/> (the condition
    /// type) it says nothing is listed when another entry with the same slugged id survives. Null when the service was built without the places and encounters.</summary>
    public async Task<ConditionListing?> ListedByEntryAsync(CampaignAccess gm, string entryId, string? type = null)
    {
        if (regions == null || plans == null || !gm.IsDm || string.IsNullOrWhiteSpace(entryId)) return null;
        if (type != null && await HasSurvivorAsync(gm.CampaignId, type, entryId)) return new ConditionListing(entryId, Array.Empty<string>(), Array.Empty<string>());
        var places = (await regions.GetVisibleForCampaignAsync(gm)).SelectMany(r => r.Locations).Where(l => ConditionLists.Lists(l.Conditions, entryId)).Select(l => l.Name);
        var encounters = (await plans.ListAsync(gm)).Where(p => ConditionLists.Lists(p.Conditions, entryId)).Select(p => p.Name);
        IReadOnlyList<string> Sorted(IEnumerable<string> names) => names.Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new ConditionListing(entryId, Sorted(places), Sorted(encounters));
    }

    /// <summary>The one sweep: takes the campaign condition <paramref name="entryId"/> off the list of every place and prepared encounter of the campaign that holds it (3.4). Both ways a condition is
    /// deleted, the homebrew form and the world builder, call it after the entry is gone. Server-side, one write per region and per plan that touches only the lists, so what else was edited
    /// meanwhile stays. Returns how many places and encounters changed; 0 when the service was built without the repositories or the campaign's GM.</summary>
    public async Task<int> TakeOffListsAsync(CampaignDocument campaign, string entryId)
    {
        if (string.IsNullOrWhiteSpace(entryId) || regions == null || plans == null || access == null || await access(campaign.Id, campaign.OwnerId) is not { IsDm: true }) return 0;
        // Lists are matched by the slugged id, so an entry that survives under another spelling of it (my-hex beside My_Hex) keeps the refs that name it: nothing is swept then.
        if ((await MergedAsync(campaign) ?? catalog.GetDefinition(campaign.SystemId)) is { } merged && CampaignConditions.TypeOf(merged) is { } flagged && await HasSurvivorAsync(campaign.Id, flagged.Type, entryId)) return 0;
        var item = CampaignConditions.ListReference(entryId);
        return await regions.RemoveListedConditionAsync(campaign.Id, item) + await plans.RemoveListedConditionAsync(campaign.Id, item);
    }

    /// <summary>The text of a refusal naming the holders: the resource key and its argument, for a <see cref="Codex.Localization.LocalizedException"/> or a page's own words.</summary>
    public const string HeldKey = "Wizard.Condition.HeldBy";

    /// <summary>The refusal when some of the holders are retired actors: it names them as retired, and says to restore them first (a retired actor is out of the table's lists, so it would not be found to end it on).</summary>
    public const string HeldRetiredKey = "Wizard.Condition.HeldByRetired";

    /// <summary>The characters and creatures whose sheet names <paramref name="entryId"/> (a species, a feat, an item carried), for the question asked before the entry is deleted: a sheet
    /// that points at an entry that is gone shows its key and breaks a rule. Retired ones are left out.</summary>
    public async Task<IReadOnlyList<string>> UsedByAsync(CampaignDocument campaign, string entryId)
    {
        if (actors == null || access == null || await access(campaign.Id, campaign.OwnerId) is not { IsDm: true } gm) return Array.Empty<string>();
        return (await actors.GetVisibleForCampaignAsync(gm)).Where(a => !a.Retired && a.Sheet.Values.Any(v => Names(v, entryId))).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // A pick is stored as its entry's id, with what the sheet keeps about it after a bar (longsword|equipped:1).
    private static bool Names(object? value, string entryId) => value switch
    {
        string text => text == entryId || text.StartsWith(entryId + "|", StringComparison.Ordinal),
        IDictionary<string, object> map => map.Values.Any(v => Names(v, entryId)),
        System.Collections.IEnumerable many => many.Cast<object?>().Any(v => Names(v, entryId)),
        _ => false
    };

    /// <summary>The refusal's resource key and arguments for <paramref name="holders"/> (what <see cref="HoldersAsync"/> or <see cref="HeldAgainstChangeAsync"/> returned): <see cref="HeldKey"/> with the
    /// names, or <see cref="HeldRetiredKey"/> with the names and then the retired ones among them.</summary>
    public async Task<(string Key, object?[] Args)> HeldMessageAsync(CampaignDocument campaign, IReadOnlyList<string> holders)
    {
        var retired = new List<string>();
        if (actors != null && access != null && await access(campaign.Id, campaign.OwnerId) is { IsDm: true } gm)
        {
            var names = holders.ToHashSet(StringComparer.OrdinalIgnoreCase);
            retired = (await actors.GetVisibleForCampaignAsync(gm)).Where(a => a.Retired && names.Contains(a.Name)).Select(a => a.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        return retired.Count == 0 ? (HeldKey, new object?[] { HeldNames(holders) }) : (HeldRetiredKey, new object?[] { HeldNames(holders), HeldNames(retired) });
    }

    /// <summary>The holders' names for the refusal: each in a bidirectional isolate (so a name in another script does not reorder the sentence around it), joined with a comma.</summary>
    /// <summary>A problem in the reader's words. The text arguments (names, targets, what was typed) are isolated, as <see cref="HeldNames"/> does, so a name in the other direction does not
    /// scramble the sentence around it; the loader's own text (<c>Loader</c>, one whole sentence) is not.</summary>
    public static string Say(Codex.Localization.Localizer localizer, CampaignConditionProblem problem) =>
        localizer.Get(problem.Key, problem.Args.Select(a => a is string { Length: > 0 } s && problem.Key != CampaignConditionProblems.Loader ? "⁨" + s + "⁩" : a).ToArray());

    public static string HeldNames(IEnumerable<string> names) => string.Join(", ", names.Select(n => "⁨" + n + "⁩"));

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

    /// <summary>The campaign's conditions merged onto <paramref name="baseDefinition"/>, which is what a running table started with: not cached, and never the catalog's current
    /// definition, so a table does not change system version mid-session because the system was reloaded. With no base, as <see cref="MergedAsync(CampaignDocument)"/>.</summary>
    public async Task<SystemDefinition?> MergedAsync(CampaignDocument campaign, SystemDefinition? baseDefinition)
    {
        if (baseDefinition == null) return await MergedAsync(campaign);
        if (campaign.Id.Length == 0 || CampaignConditions.TypeOf(baseDefinition) == null) return baseDefinition;
        return (await BuildAsync(campaign.Id, baseDefinition)).Definition;
    }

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
            // Every text the entry carries, not only its description: what a player's page, the log or the card reads of it must hold nothing of the GM's.
            if (entry.Description != null) entry.Description = SecretText.ForPlayers(entry.Description);
            if (entry.Name != null) entry.Name = SecretText.ForPlayers(entry.Name);
            if (entry.Tags is { Count: > 0 }) entry.Tags = entry.Tags.Select(t => SecretText.ForPlayers(t)).ToList();
            foreach (var (key, value) in entry.Properties.ToList())
            {
                if (value is string text) entry.Properties[key] = SecretText.ForPlayers(text);
            }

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
