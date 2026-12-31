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

    /// <summary>What the GM is showing everyone at the table now; null when nothing.</summary>
    public ShownThing? Shown { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A picture, a letter or both that the GM holds up for the players. The picture is one the campaign already keeps, so showing a
/// place's picture reveals that picture and the words typed with it, and nothing else about the place.</summary>
public sealed class ShownThing
{
    public const int MaxTitle = 200;
    public const int MaxText = 8000;

    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>The document the picture is attached to and the attachment's name; both null for words alone.</summary>
    public string? PictureOn { get; set; }
    public string? PictureName { get; set; }

    /// <summary>When it was shown, in ticks: a new one each time, so a browser never keeps the picture shown before.</summary>
    public long Version { get; set; }
}

public interface ICampaignObjectsRepository
{
    /// <summary>The campaign's objects as <paramref name="access"/> may see them: whole for the GM, without what is kept for the
    /// GM for a player. Empty when there are none.</summary>
    Task<Dictionary<string, object>> GetVisibleAsync(CampaignAccess access, SystemDefinition system);

    /// <summary>The party's stash, whole: everyone in the campaign may look into it.</summary>
    Task<Dictionary<string, object>> GetStashAsync(CampaignAccess access);

    /// <summary>What the GM is showing the table now, or null.</summary>
    Task<ShownThing?> GetShownAsync(CampaignAccess access);

    /// <summary>Shows it to everyone in the campaign (null: puts it away) and tells the open pages. GM only; false when refused or the
    /// picture is not this campaign's.</summary>
    Task<bool> ShowAsync(CampaignAccess access, ShownThing? thing);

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
