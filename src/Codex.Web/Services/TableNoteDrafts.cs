using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>What one person is writing in the table's notebook and has not added yet.</summary>
public sealed class TableNoteDraft
{
    public string Note { get; set; } = "";
    public NoteKind Kind { get; set; }
    /// <summary>Kept with the text: a secret note that came back without its tick would be added for everyone to read.</summary>
    public bool Secret { get; set; }

    public bool Dialogue { get; set; }
    public string Line { get; set; } = "";
    public List<ActorDocument> Cast { get; } = new();
    public string? SpeakerId { get; set; }
}

/// <summary>Keeps a half-written table note while its writer moves between pages, one per campaign. It lives as long as their
/// connection, so nobody else ever sees it; a reload after a lost connection has its own recovery (app-startup.js, "Drafts").</summary>
public sealed class TableNoteDrafts
{
    private readonly Dictionary<string, TableNoteDraft> _drafts = new();

    public TableNoteDraft Of(string campaignId)
    {
        if (!_drafts.TryGetValue(campaignId, out var draft)) _drafts[campaignId] = draft = new TableNoteDraft();
        return draft;
    }
}
