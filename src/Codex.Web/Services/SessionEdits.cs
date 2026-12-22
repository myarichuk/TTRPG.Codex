using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>What the GM changed on a session's page since it was loaded, in the form it is stored in; null for a field they left alone. The session is also
/// changed from elsewhere while the page is open (the table starting makes it Live, a co-GM saves the recap), so a save writes these fields and no others.</summary>
public sealed record SessionEdits(string? Title, SessionStatus? Status, DateTime? Date, string? Recap, string? DmSummary)
{
    public bool Any => this != new SessionEdits(null, null, null, null, null);

    /// <param name="loaded">The session as the page loaded it.</param>
    /// <param name="date">The new date, or null when the GM picked none.</param>
    /// <param name="recap">The box's text, with its mentions as typed (<c>@Name</c>); so is <paramref name="dmSummary"/>.</param>
    public static SessionEdits Between(SessionDocument loaded, string title, SessionStatus status, DateTime? date, string recap, string dmSummary, MentionDirectory mentions) => new(
        title.Trim() == (loaded.Title ?? string.Empty).Trim() ? null : title.Trim(),
        status == loaded.Status ? null : status,
        date,
        // Compared as the box shows it: encoding the text again may write a mention's name anew, which is no edit of the GM's.
        recap == mentions.ForEditing(loaded.Recap ?? string.Empty) ? null : mentions.Encode(recap),
        dmSummary == mentions.ForEditing(loaded.DmSummary ?? string.Empty) ? null : mentions.Encode(dmSummary));

    public void ApplyTo(SessionDocument stored)
    {
        if (Title != null) stored.Title = Title;
        if (Status is { } status) stored.Status = status;
        if (Date is { } date) stored.Date = date;
        if (Recap != null) stored.Recap = Recap;
        if (DmSummary != null) stored.DmSummary = DmSummary;
    }
}
