using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The effect an action's entry has on a critical success, worked out for this sheet (<see cref="SheetAction.CriticalEffect"/>, from <see cref="ActionSource.CriticalEffects"/>): the value that picked it
/// (<see cref="Group"/>, as the entry writes it: <c>sword</c>), its text, and what the player must make true for it to apply. The sheet applies nothing: the player may always decide not to.
/// </summary>
/// <param name="Group">The entry's value of the property that picks the effect (a weapon group), as the entry writes it.</param>
/// <param name="Text">The effect, read from <paramref name="Rule"/> in the entry's own language; empty when the entry could not be found.</param>
/// <param name="Conditions">What the sheet cannot know and the player must make true (system words, each once); empty when the effect is unconditional.</param>
/// <param name="Rule">The content entry whose line is the text, or null when it could not be found. A reader's language reads the same line of the translated entry (<see cref="CriticalEffects.Read"/>).</param>
public sealed record CriticalEffect(string Group, string Text, IReadOnlyList<string> Conditions, ContentEntry? Rule)
{
    /// <summary>Whether the effect always applies on a critical success, with nothing for the player to check.</summary>
    public bool Unconditional => Conditions.Count == 0;
}

/// <summary>Reads the lines of a critical effect entry: its description holds one <c>Label: text</c> line per value.</summary>
public static class CriticalEffects
{
    /// <summary>The lines of <paramref name="description"/> that read <c>Label: text</c> (a line with no colon, or with nothing on either side of it, is not one), in order.</summary>
    public static IReadOnlyList<(string Label, string Text)> Lines(string? description)
    {
        var lines = new List<(string Label, string Text)>();
        foreach (var raw in (description ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var label = line[..colon].Trim();
            var text = line[(colon + 1)..].Trim();
            if (label.Length > 0 && text.Length > 0) lines.Add((label, text));
        }

        return lines;
    }

    /// <summary>The position among <paramref name="rule"/>'s lines of the one labelled <paramref name="value"/> (ignoring case); -1 when none is.</summary>
    public static int IndexOf(ContentEntry rule, string value) =>
        Lines(rule.Description).ToList().FindIndex(l => l.Label.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The line of <paramref name="rule"/> for <paramref name="value"/>, or null when it has none.</summary>
    public static string? Line(ContentEntry rule, string value)
    {
        var lines = Lines(rule.Description);
        var at = IndexOf(rule, value);
        return at >= 0 ? lines[at].Text : null;
    }

    /// <summary>
    /// The effect's line as <paramref name="shown"/> (the same entry in the reader's language) says it: its label ("Sword") and text. A translated entry's labels are translated too ("Меч:" for
    /// <c>sword</c>), so the line is found by, in order: its label being the group (ignoring case); its label being <paramref name="word"/>, the reader's word for the group; the line at the group's
    /// position in the canonical entry, when the two entries have the same number of lines and that line's label is <paramref name="word"/> (so lines in another order are never mistaken); else the
    /// canonical text. The label is the reader's word for the group when the culture translates it, else the matched line's own label.
    /// </summary>
    public static (string Label, string Text) Read(CriticalEffect effect, ContentEntry? shown, string? word)
    {
        var translatedWord = !string.IsNullOrWhiteSpace(word) && !word.Trim().Equals(effect.Group.Trim(), StringComparison.OrdinalIgnoreCase) ? word.Trim() : null;
        var own = effect.Rule == null ? null : Lines(effect.Rule.Description).Cast<(string Label, string Text)?>().FirstOrDefault(l => l!.Value.Label.Equals(effect.Group.Trim(), StringComparison.OrdinalIgnoreCase));
        var fallback = (Label: translatedWord ?? own?.Label ?? effect.Group, Text: effect.Text);
        if (shown == null || effect.Rule == null || ReferenceEquals(shown, effect.Rule)) return fallback;

        var canonical = Lines(effect.Rule.Description);
        var lines = Lines(shown.Description);
        (string Label, string Text)? found = lines.Cast<(string Label, string Text)?>().FirstOrDefault(l => l!.Value.Label.Equals(effect.Group.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (translatedWord == null ? null : lines.Cast<(string Label, string Text)?>().FirstOrDefault(l => l!.Value.Label.Equals(translatedWord, StringComparison.OrdinalIgnoreCase)));
        var at = IndexOf(effect.Rule, effect.Group);
        if (found == null && translatedWord != null && at >= 0 && lines.Count == canonical.Count && lines[at].Label.Equals(translatedWord, StringComparison.OrdinalIgnoreCase)) found = lines[at];
        return found is { } line ? (translatedWord ?? line.Label, line.Text) : fallback;
    }

    /// <summary>The effect's text as <see cref="Read"/> finds it.</summary>
    public static string TextIn(CriticalEffect effect, ContentEntry? shown, string? word = null) => Read(effect, shown, word).Text;
}
