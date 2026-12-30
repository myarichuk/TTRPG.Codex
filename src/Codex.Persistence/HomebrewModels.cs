using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// A piece of table-made content (a homebrew spell, a custom monster, a house rule entry) that
/// lives with a campaign rather than in a pack on disk. Same shape as <see cref="ContentEntry"/>
/// so the Library can list, search and pick it alongside SRD material; the DM can later export a
/// campaign's homebrew as a real pack.
/// </summary>
public class HomebrewEntryDocument
{
    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;
    public string SystemId { get; set; } = string.Empty;

    /// <summary>A content type of the campaign's system ("spell", "monster"...), or a free type for systems without schemas.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Stable id inside the campaign, slug-like; becomes the entry id when exported.</summary>
    public string EntryId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public List<string> Tags { get; set; } = new();
    public Dictionary<string, object> Properties { get; set; } = new();

    /// <summary>True once the DM wants players to see it in their Library; false while drafting.</summary>
    public bool IsPublished { get; set; } = true;

    public string AuthorUserId { get; set; } = string.Empty;

    /// <summary>Set when the entry was copied in from another campaign or cloned from a pack entry: where it came from, for the attribution line.</summary>
    public string? ImportedFrom { get; set; }

    /// <summary>True once art is stored as the "art" attachment; <see cref="ArtVersion"/> busts caches.
    /// Set only through <see cref="IHomebrewRepository.SetArtAsync"/>, never by a plain save.</summary>
    public bool HasArt { get; set; }
    public int ArtVersion { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The scripts that saves of this entry changed or took out, newest first, so one can be put back. Written only by <see cref="IHomebrewRepository.TrySaveAsync"/>, for the GM alone.</summary>
    public List<ScriptCopy> EarlierScripts { get; set; } = new();

    public const string PackIdPrefix = "homebrew:";

    public ContentEntry ToEntry() => new()
    {
        Id = EntryId,
        Type = Type,
        SystemId = SystemId,
        PackId = PackIdPrefix + CampaignId,
        Name = Name,
        Description = Description,
        Tags = new List<string>(Tags),
        Properties = new Dictionary<string, object>(Properties),
        Source = "Homebrew"
    };
}

/// <summary>An ability's script as it was until <see cref="ReplacedAt"/>.</summary>
public sealed record ScriptCopy(string Name, string Script, DateTime ReplacedAt)
{
    private const int PerAbility = 5;
    private const int PerEntry = 20;

    /// <summary><paramref name="earlier"/> with the scripts that are in <paramref name="before"/> and no longer in <paramref name="after"/>. The oldest go when there are many.</summary>
    public static List<ScriptCopy> Keep(IReadOnlyList<ScriptCopy> earlier, ContentEntry before, ContentEntry after, DateTime now)
    {
        var still = AbilityScripts.In(after).Select(s => s.Source).ToHashSet(StringComparer.Ordinal);
        var gone = AbilityScripts.In(before).Where(s => !still.Contains(s.Source)).Select(s => new ScriptCopy(s.Name, s.Source, now));
        return gone.Concat(earlier.Where(c => !still.Contains(c.Script))).DistinctBy(c => (c.Name, c.Script)).GroupBy(c => c.Name).SelectMany(g => g.Take(PerAbility)).OrderByDescending(c => c.ReplacedAt).Take(PerEntry).ToList();
    }
}

public interface IHomebrewRepository
{
    /// <summary>Raised with the campaign id and the entry's type after an entry was saved or deleted, by whichever path (a save, a delete, an import, a campaign import,
    /// a character brought in with its entries). A cache of what the campaign's homebrew says (the merged campaign conditions) drops the campaign on it. Art does not raise it.</summary>
    event Action<string, string>? HomebrewChanged;

    /// <summary>Entries of a campaign the caller may see: everything for the DM, published only for players.</summary>
    Task<IEnumerable<HomebrewEntryDocument>> GetVisibleForCampaignAsync(CampaignAccess access);

    Task<HomebrewEntryDocument?> GetVisibleAsync(string id, CampaignAccess access);

    /// <summary>Creates or updates an entry. DM only. Returns false (and saves nothing) otherwise.</summary>
    Task<bool> TrySaveAsync(HomebrewEntryDocument entry, CampaignAccess access);

    /// <summary>Records that the entry's art was stored or removed (bumping its version). DM only.</summary>
    Task<bool> SetArtAsync(string id, bool hasArt, CampaignAccess access);

    /// <summary>Deletes one entry. DM only.</summary>
    Task<bool> TryDeleteAsync(string id, CampaignAccess access);

    /// <summary>Every entry in a campaign regardless of publication - export/backup only.</summary>
    Task<IEnumerable<HomebrewEntryDocument>> GetAllForCampaignAsync(string campaignId);

    /// <summary>The entries of one type, published or not, as the GM sees them (nothing redacted): what the merge of a campaign's own conditions reads. Not for a player's reading.</summary>
    Task<IEnumerable<HomebrewEntryDocument>> GetOfTypeForCampaignAsync(string campaignId, string type);

    Task SaveAsync(HomebrewEntryDocument entry);

    Task DeleteAllForCampaignAsync(string campaignId);

    /// <summary>What the campaign changed in its books' entries, as the GM sees it (a player's reading goes through the Library, which takes the GM's blocks out); null when nothing.</summary>
    Task<EntryChangesDocument?> GetEntryChangesAsync(string campaignId) => Task.FromResult<EntryChangesDocument?>(null);

    /// <summary>Replaces the changes of one entry with what <paramref name="change"/> makes of the stored ones; none left and the entry is as in the book. DM only. False, and
    /// nothing is saved, when the caller is no DM or <paramref name="change"/> returns null. It may run again when someone else saved in between.
    /// Raises <see cref="HomebrewChanged"/>, as a changed entry reaches the table the way homebrew does.</summary>
    Task<bool> TryChangeEntryAsync(CampaignAccess access, string type, string entryId, string name, Func<IReadOnlyList<EntryChange>, IReadOnlyList<EntryChange>?> change) => Task.FromResult(false);

    /// <summary>Stores the document of an import over the campaign's own.</summary>
    Task SaveEntryChangesAsync(EntryChangesDocument document) => Task.CompletedTask;
}

/// <summary>Homebrew by tag: the tags a campaign's entries use, and the entries that carry any of a set of them, for exporting
/// one set of homebrew to share. Tags match whatever their case or spacing ("Grey Coast" is "grey coast ").</summary>
public static class HomebrewTags
{
    /// <summary>Each tag the entries use, as first written, with how many entries carry it; most used first.</summary>
    public static IReadOnlyList<(string Tag, int Count)> Tally(IEnumerable<HomebrewEntryDocument> entries) =>
        entries.SelectMany(e => e.Tags.Select(Normal).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Tag: g.First(), Count: g.Count()))
            .OrderByDescending(t => t.Count).ThenBy(t => t.Tag, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The entries carrying at least one of <paramref name="tags"/>; every entry when there are none.</summary>
    public static IReadOnlyList<HomebrewEntryDocument> Tagged(IEnumerable<HomebrewEntryDocument> entries, IReadOnlyCollection<string> tags)
    {
        if (tags.Count == 0) return entries.ToList();
        var wanted = tags.Select(Normal).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return entries.Where(e => e.Tags.Any(t => wanted.Contains(Normal(t)))).ToList();
    }

    private static string Normal(string tag) => string.Join(' ', tag.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
