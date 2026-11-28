namespace Codex.Persistence;

/// <remarks>Copy semantics, which the live table (<see cref="Runtime.CampaignRuntime"/>) relies on: every document a
/// method returns is the caller's own copy, never an instance the store keeps, and a save or an update stores what it was
/// given (or what <c>mutate</c> left) without the caller's object staying attached to the store. An in-memory implementation
/// must clone on the way in and out (a JSON round trip will do); one that hands out its live instances has the table apply
/// a session's events twice, once to its copy and once through the store.</remarks>
public interface IEncounterRepository
{
    Task<EncounterDocument?> GetAsync(string encounterId);
    Task SaveAsync(EncounterDocument encounter);
    Task<IEnumerable<EncounterDocument>> GetAllForCampaignAsync(string campaignId);

    /// <summary>Deletes every encounter belonging to a campaign (B13 cascade delete).</summary>
    Task DeleteAllForCampaignAsync(string campaignId);
}
