namespace Codex.Runtime;

/// <summary>How long a free text (a wiki page, a biography, a recap, a note) may be.</summary>
/// <remarks>A text box sends its whole value in one message to the server, and one over the hub's limit closes the connection
/// instead of being refused. So the boxes hold this much and the hub is set to take it: at worst JSON writes one UTF-16 unit as six bytes
/// (a control character, "\u0001"; Hebrew or Cyrillic is two), so 160,000 of them are 960,000 bytes, under the hub's 1 MB
/// (<c>CircuitLimits</c> in Codex.Web) with room for the rest of the message. Raise the two together.</remarks>
public static class TextLimits
{
    public const int MaxChars = 160_000;

    /// <summary>The first <paramref name="limit"/> UTF-16 units of <paramref name="text"/>, or one fewer when that would split a character made of two.</summary>
    public static string Cut(string text, int limit) =>
        text.Length <= limit ? text : text[..(limit > 0 && char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
}
