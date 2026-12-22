namespace Codex.Runtime;

/// <summary>A session as a list of sessions shows it: none of its log, rolls, notes or texts.</summary>
public sealed record SessionSummary
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public DateTime Date { get; init; }
    public SessionStatus Status { get; init; }

    /// <summary>How many events its log holds.</summary>
    public int EventCount { get; init; }
}
