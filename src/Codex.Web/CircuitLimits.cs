using Codex.Runtime;
using Microsoft.AspNetCore.SignalR;

namespace Codex.Web;

/// <summary>What one message from a page to the server may hold.</summary>
public static class CircuitLimits
{
    /// <summary>What a message carries besides the text: which event it is, and the framing around it.</summary>
    public const int EnvelopeBytes = 16 * 1024;

    /// <summary>The default is 32 KB, which a long wiki page passes: every keystroke in it then closed the connection. This is also what
    /// one message from any signed-in page may make the server allocate, so it is no larger than the longest text needs
    /// (<see cref="TextLimits.MaxChars"/>).</summary>
    public const long MaxMessageBytes = 1024 * 1024;

    public static void Apply(HubOptions options) => options.MaximumReceiveMessageSize = MaxMessageBytes;
}
