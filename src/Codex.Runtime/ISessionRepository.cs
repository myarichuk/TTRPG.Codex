namespace Codex.Runtime;

/// <remarks>Copy semantics, which the live table (<see cref="CampaignRuntime"/>) relies on: every document a
/// method returns is the caller's own copy, never an instance the store keeps, and a save or an update stores what it was
/// given (or what <c>mutate</c> left) without the caller's object staying attached to the store. An in-memory implementation
/// must clone on the way in and out (a JSON round trip will do); one that hands out its live instances has the table apply
/// a session's events twice, once to its copy and once through the store.</remarks>
public interface ISessionRepository
{
    Task<SessionDocument?> GetAsync(string sessionId);

    /// <summary>
    /// The session as <paramref name="access"/> may read it, or null when it is not this campaign's. The DM gets it whole. A
    /// player gets no DM summary, no secret notes, the recap and notes without the blocks they may not read, the log through
    /// <see cref="SessionEventRedactor"/>, and no secret rolls or rolls of actors they can't see. The copy can't be saved.
    /// </summary>
    Task<SessionDocument?> GetVisibleAsync(string sessionId, CampaignAccess access);

    /// <summary>Stores a session whole, with no check of who asks: the live table and restoring a campaign export. A page creates one
    /// through <see cref="CreateAsync"/>.</summary>
    Task SaveAsync(SessionDocument session);

    /// <summary>Adds a session to <paramref name="access"/>'s campaign. DM only, by their role in the campaign as stored now (F13); false when the
    /// caller may not or the id is taken.</summary>
    Task<bool> CreateAsync(SessionDocument session, CampaignAccess access);

    /// <summary>
    /// Reload-then-mutate: loads the stored session, applies <paramref name="mutate"/> and saves under
    /// optimistic concurrency (retrying on a collision). Edit single fields (Recap, DmSummary, Title,
    /// Status) or append to the event, roll and note lists through this; never store a copy loaded
    /// earlier, which would drop whatever the live table appended since. Returns the stored
    /// document, or null when the session does not exist. This one does not check who asks: it is the live table's.
    /// </summary>
    Task<SessionDocument?> UpdateAsync(string sessionId, Action<SessionDocument> mutate);

    /// <summary>The same for a page. DM only, by their role in the campaign as stored now (F13): null, with nothing stored, when the caller may not
    /// or the session is not in <paramref name="access"/>'s campaign.</summary>
    Task<SessionDocument?> UpdateAsync(string sessionId, CampaignAccess access, Action<SessionDocument> mutate);


    /// <summary>Every session of a campaign whole, with its log, rolls and notes: an export. A list of sessions reads
    /// <see cref="ListForCampaignAsync"/>, a search through what was written in them <see cref="GetWritingForCampaignAsync"/>.</summary>
    Task<IEnumerable<SessionDocument>> GetAllForCampaignAsync(string campaignId);

    /// <summary>What a list of the campaign's sessions shows, the latest first. The database sends only that, however long the sessions' logs are.</summary>
    Task<IReadOnlyList<SessionSummary>> ListForCampaignAsync(string campaignId);

    /// <summary>What people wrote in the campaign's sessions, the latest first: the recap, the DM's summary and the table notes, secret ones too.
    /// The log and the rolls are left empty (after two years of play they are most of the campaign), so these copies can't be saved.</summary>
    Task<IReadOnlyList<SessionDocument>> GetWritingForCampaignAsync(string campaignId);

    /// <summary>Deletes one session with its notes, log and rolls, and the encounters fought in it (U7). DM only; false for a
    /// session outside the campaign. The caller makes sure the table is not running it. Journal entries that named it keep
    /// their text and lose the link.</summary>
    Task<bool> DeleteAsync(string sessionId, CampaignAccess access);

    /// <summary>Deletes every session belonging to a campaign (B13 cascade delete).</summary>
    Task DeleteAllForCampaignAsync(string campaignId);
}
