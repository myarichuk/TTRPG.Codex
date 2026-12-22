using System.Text.RegularExpressions;
using Codex.Runtime;
using Raven.Client.Documents.Conventions;

namespace Codex.Persistence;

/// <summary>
/// Which ids of an imported file may be written. The ids are the file's own claim and a repository's save is a blind upsert, so without this a GM of one
/// campaign could write over any document whose id they know: another campaign's, or another kind's. An id may be written when what is stored there is this
/// campaign's own document of that kind, or when nothing is stored there and a document of that kind can have the id. One guard serves one import, because
/// it also remembers the ids the file has already claimed: a second kind claiming the same free id is refused before it can fail halfway through.
/// (<see cref="RavenPreparedEncounterRepository"/> applies the same rule to the plans itself.)
/// </summary>
internal sealed partial class ImportGuard
{
    private readonly string _campaignId;
    private readonly IReadOnlyDictionary<string, StoredDocument> _stored;
    private readonly Dictionary<string, Type> _claimed = new(StringComparer.OrdinalIgnoreCase);

    private ImportGuard(string campaignId, IReadOnlyDictionary<string, StoredDocument> stored)
    {
        _campaignId = campaignId;
        _stored = stored;
    }

    /// <summary>Reads what is stored at every id the import would write, before it writes anything.</summary>
    public static async Task<ImportGuard> ForAsync(ICampaignRepository campaigns, string campaignId, IEnumerable<string> ids) =>
        new(campaignId, await campaigns.FindStoredAsync(ids.Append(campaignId).Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));

    /// <summary>Whether the campaign's own id is a campaign's, stored or free.</summary>
    public bool MayWriteCampaign() =>
        Claim<CampaignDocument>(_campaignId, _stored.TryGetValue(_campaignId, out var stored) ? stored.Collection == Collection<CampaignDocument>() : IsFreeIdOf<CampaignDocument>(_campaignId));

    /// <summary>Whether a <typeparamref name="T"/> of the campaign may be written at <paramref name="id"/>. An empty id is new: the database makes one.</summary>
    public bool MayWrite<T>(string? id) =>
        string.IsNullOrEmpty(id)
        || Claim<T>(id, _stored.TryGetValue(id, out var stored) ? stored.Collection == Collection<T>() && stored.CampaignId == _campaignId : IsFreeIdOf<T>(id));

    /// <summary>What is stored now at an id this import may write; null when the document is new.</summary>
    public StoredDocument? Stored(string? id) => string.IsNullOrEmpty(id) ? null : _stored.GetValueOrDefault(id);

    private bool Claim<T>(string id, bool allowed) =>
        allowed && (_claimed.TryAdd(id, typeof(T)) || _claimed[id] == typeof(T));

    /// <summary>The app names these documents with a GUID, and the database names one that has none <c>{collection}/{number}-{node}</c>. Any plain
    /// name is taken, not only a GUID, so that no document of an odd or older file is lost; what is never taken is an id with a separator, as every id
    /// derived from a campaign has (<c>CampaignObjects/{id}</c> and the like, whose first save would then fail) and the server's own documents have.</summary>
    private static bool IsFreeIdOf<T>(string id) =>
        id.Length <= 200 && (PlainId().IsMatch(id)
            || (id.StartsWith(Collection<T>() + "/", StringComparison.Ordinal) && NumberedId().IsMatch(id[(Collection<T>().Length + 1)..])));

    private static string Collection<T>() => DocumentConventions.DefaultGetCollectionName(typeof(T));

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z")]
    private static partial Regex PlainId();

    [GeneratedRegex(@"\A[0-9]+-[A-Z]+\z")]
    private static partial Regex NumberedId();
}
