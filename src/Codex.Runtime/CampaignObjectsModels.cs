using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>
/// A campaign's own objects (overhaul step 7): its clocks and tables, as <see cref="CampaignObjects"/> reads them. A document of
/// its own, one per campaign, rather than a field of <see cref="CampaignDocument"/>: a clock ticks at the table every few
/// minutes, and the campaign document is saved whole from the settings page, so sharing one would have each lose the other's
/// writes.
/// </summary>
public class CampaignObjectsDocument
{
    public static string IdFor(string campaignId) => "CampaignObjects/" + campaignId;

    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;

    /// <summary><c>clocks</c> and each table's rows, by key.</summary>
    public Dictionary<string, object> State { get; set; } = new();

    /// <summary>What the party owns together: items and coins under the same keys as on a sheet (<see cref="ItemMove.Stash"/>).</summary>
    public Dictionary<string, object> Stash { get; set; } = new();

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public interface ICampaignObjectsRepository
{
    /// <summary>The campaign's objects as <paramref name="access"/> may see them: whole for the GM, without what is kept for the
    /// GM for a player. Empty when there are none.</summary>
    Task<Dictionary<string, object>> GetVisibleAsync(CampaignAccess access, SystemDefinition system);

    /// <summary>The party's stash, whole: everyone in the campaign may look into it.</summary>
    Task<Dictionary<string, object>> GetStashAsync(CampaignAccess access);

    /// <summary>Changes the stored objects: <paramref name="change"/> runs on a fresh load (more than once when another writer
    /// got in between) and returns false to leave them unsaved. GM only; null when refused, else the objects as saved.</summary>
    Task<Dictionary<string, object>?> TryChangeAsync(CampaignAccess access, Func<Dictionary<string, object>, bool> change);

    /// <summary>Writes <paramref name="keys"/> from <paramref name="state"/> (a key it lacks is removed), leaving the others as
    /// stored: the live table's write-back, which knows which keys its commands changed.</summary>
    Task WriteKeysAsync(string campaignId, IReadOnlyDictionary<string, object> state, IEnumerable<string> keys);

    /// <summary>Export and the live table's start: the stored document, or null.</summary>
    Task<CampaignObjectsDocument?> GetDocumentAsync(string campaignId);

    /// <summary>Import only.</summary>
    Task SaveDocumentAsync(CampaignObjectsDocument document);

    Task DeleteAllForCampaignAsync(string campaignId);
}
