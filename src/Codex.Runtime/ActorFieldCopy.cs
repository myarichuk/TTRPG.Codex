using Codex.Localization;
using Codex.Rules;

namespace Codex.Persistence;

/// <summary>
/// How a save of an actor is copied onto the stored one: the fields a save may change, and a player's history and sheet text
/// merged with the blocks they may not read (<see cref="SecretText"/>). Used by the RavenDB <c>ActorRepository</c> and by
/// the live table (<see cref="Runtime.CampaignRuntime"/>); moved out of the repository so that the table builds without RavenDB.
/// </summary>
internal static class ActorFieldCopy
{
    // The history each copy of a player's own character was handed out with (and, after a save, the history as it then stood), so
    // their save can tell whether they changed it, and whether the DM changed it since they were given it.
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ActorDocument, string> GivenHistory = new();

    /// <summary>The sheet a player's save leaves: theirs, except that a text field with markers in the <paramref name="stored"/>
    /// sheet keeps its stored text when the player left it as given, and its hidden blocks when they changed it, as
    /// <see cref="MergedHistory"/> does for the history.</summary>
    internal static Dictionary<string, object> PlayerSheet(IReadOnlyDictionary<string, object> stored, Dictionary<string, object> fromPlayer)
    {
        var sheet = fromPlayer;
        foreach (var (key, value) in stored)
        {
            if (value is not string text || !SecretText.HasMarkers(text))
            {
                continue;
            }

            if (ReferenceEquals(sheet, fromPlayer))
            {
                sheet = new Dictionary<string, object>(fromPlayer);
            }

            sheet[key] = MergedHistory(text, fromPlayer.GetValueOrDefault(key) as string) ?? text;
        }

        return sheet;
    }

    /// <summary>
    /// The fields a sheet save may change, copied from <paramref name="source"/> onto
    /// <paramref name="target"/>. CampaignId never moves; only the DM can change ownership and DM
    /// notes (a player's save arrives with the notes redacted to null and leaves them alone).
    /// </summary>
    /// <param name="merged">The source is the live table's own copy, whose history a player's save already merged with the table's
    /// (<see cref="PlayerHistory"/>); see <see cref="MergedHistory"/>.</param>
    internal static void CopyEditableFields(ActorDocument target, ActorDocument source, bool isDm, bool merged = false)
    {
        // First, as it may refuse the save: nothing is copied then.
        var biography = isDm ? source.Biography : merged ? MergedHistory(target.Biography, source.Biography) : PlayerHistory(target.Biography, source);
        target.Name = source.Name;
        target.Kind = source.Kind;
        target.Visibility = source.Visibility;
        target.PublicName = source.PublicName;
        target.PublicDescription = source.PublicDescription;
        target.BlueprintId = source.BlueprintId;
        target.Sheet = isDm ? source.Sheet : PlayerSheet(target.Sheet, source.Sheet);
        target.State = source.State;
        target.Biography = biography;
        if (isDm)
        {
            target.OwnerUserId = source.OwnerUserId;
            target.DmNotes = source.DmNotes;
            target.WikiPageId = source.WikiPageId;
        }

        target.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// The history a player's save leaves on their character, from the <paramref name="stored"/> one. A player edits the history
    /// they were given, without the blocks they may not read:
    /// <list type="bullet">
    /// <item>left as given, the stored history stays exactly as it is, markers and all (a save of the sheet's numbers does not
    /// rewrite the DM's text);</item>
    /// <item>changed, while the DM changed the history since it was given (revealed a block, say), the save is refused: merging
    /// would lose one of the two, and the player's text is still in their editor;</item>
    /// <item>changed, and nothing else changed, the player's text is kept with the hidden blocks at its end
    /// (<see cref="SecretText.KeepSecrets"/>).</item>
    /// </list>
    /// A copy not handed out here (one a player made, a test's) is merged as in the last case.
    /// </summary>
    internal static string? PlayerHistory(string? stored, ActorDocument source)
    {
        if (GivenHistory.TryGetValue(source, out var given))
        {
            if (SameText(source.Biography, given))
            {
                return stored;
            }

            if (!SameText(SecretText.ForPlayers(stored), given))
            {
                throw new LocalizedException("Actor.Sheet.HistoryChanged");
            }
        }

        var merged = SecretText.KeepSecrets(stored, source.Biography);
        if (given != null)
        {
            // What this copy holds is now the stored history as a player reads it, so its next save compares with that.
            GivenHistory.AddOrUpdate(source, SecretText.ForPlayers(merged));
        }

        return merged;

        static bool SameText(string? a, string? b) => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.Ordinal);
    }

    /// <summary>The history a live table's player save leaves on the stored character. The table's copy may be older than the stored
    /// one (the DM can change a history without going through the table), so when the player-readable text is the same the stored
    /// history stays exactly as it is, and otherwise the player's text is kept with the stored hidden blocks at its end.</summary>
    private static string? MergedHistory(string? stored, string? fromTable) =>
        string.Equals(SecretText.ForPlayers(stored).Trim(), SecretText.ForPlayers(fromTable).Trim(), StringComparison.Ordinal)
            ? stored
            : SecretText.KeepSecrets(stored, fromTable);
}
