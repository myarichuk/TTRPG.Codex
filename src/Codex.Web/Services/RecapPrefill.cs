using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Rules;

namespace Codex.Web.Services;

/// <summary>
/// What "Pre-fill" puts in the recap box: the evening in order, one line for each event and each note. The recap is what
/// players read, so it holds only what every player may: the player-safe log, and no secret or private notes or DM blocks.
/// </summary>
public static class RecapPrefill
{
    /// <param name="pageNotes">The notes left on the session's own page; private ones are left out.</param>
    /// <param name="mentions">Turns the mentions in notes back into @Name, as the box is edited.</param>
    public static string Text(SessionDocument session, IEnumerable<NoteDocument> pageNotes, IReadOnlyCollection<ActorDocument> actors, MentionDirectory mentions,
        Localizer l, EventTermText? terms, Func<DateTime, DateTime> toViewer)
    {
        var known = actors.Where(a => a.Visibility == ActorVisibility.Known).ToDictionary(a => a.Id);

        // A note's own event says only that one was added; its words are here in its place.
        var events = SessionEventRedactor.ForPlayers(session.Events, actors)
            .Where(e => e.Type != "Note")
            .Select(e => (When: e.Timestamp, Line: $"[{TypeLabel(l, e.Type)}] {e.Text(l, terms)}"));
        var tableNotes = session.Notes
            .Where(n => !n.IsSecret)
            .Select(n => (n.Timestamp, n.SpeakerActorId, n.Kind, Words: Words(n.Text)))
            .Where(n => n.Words.Length > 0)
            .Select(n => (When: n.Timestamp, Line: n.SpeakerActorId != null
                ? $"{SessionQuotes.SpeakerName(n.SpeakerActorId, known, isDm: false, l["Session.UnknownSpeaker"])}: \"{n.Words}\""
                : $"[{NoteKindText.Label(l, n.Kind)}] {n.Words}"));
        var notes = pageNotes
            .Where(n => n.Visibility == CommentVisibility.Public)
            .Select(n => (When: n.CreatedAt, Words: Words(n.Content)))
            .Where(n => n.Words.Length > 0)
            .Select(n => (n.When, Line: $"[{NoteKindText.Label(l, NoteKind.Note)}] {n.Words}"));

        return string.Join("\n", events.Concat(tableNotes).Concat(notes).OrderBy(x => x.When).Select(x => $"{toViewer(x.When):HH:mm} {x.Line}"));

        string Words(string text) => mentions.ForEditing(SecretText.ForPlayers(text)).Trim();
    }

    /// <summary>An event type the log has no label for (one recorded by an older version) shows as stored.</summary>
    public static string TypeLabel(Localizer l, string type) => l.Has("Event.Type." + type) ? l.Get("Event.Type." + type) : type;
}
