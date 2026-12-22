using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Codex.Core.AI;

/// <summary>
/// Keeps the API key out of what a failed AI call says. A service may repeat the key it refused ("Bad key sk-..."), and its words
/// reach the log, which people send to whoever helps them, and the screen, where the key may be the server's and the reader a player.
/// An error that holds the key is replaced by one with the same status and reason, without the original inside: a logger writes the
/// whole chain. Any other error passes as it is.
/// </summary>
internal sealed class AiKeyGuard
{
    private const string Hidden = "[key hidden]";

    // Shorter is a stand-in for a server that takes any key ("none", "ollama"), and hiding it would only garble the message.
    private const int ShortestKey = 8;
    private const int ShortestKeyInAddress = 20;

    private readonly string[] secrets;

    public AiKeyGuard(AIConfiguration config)
    {
        var found = new List<string>();
        if (config.ApiKey?.Trim() is { Length: >= ShortestKey } key) found.Add(key);
        if (Uri.TryCreate(config.Endpoint?.Trim(), UriKind.Absolute, out var address))
        {
            // Some gateways take the key as a part of the address, and SDK errors name the path they called.
            found.AddRange(address.AbsolutePath.Split('/').Where(p => p.Length >= ShortestKeyInAddress && p.Any(char.IsAsciiDigit) && p.Any(char.IsAsciiLetter)));
        }

        // As it is, as a JSON body escapes it, and as an address does. Longest first, so no part of a longer form is left.
        secrets = found.SelectMany(s => new[] { s, JsonEncodedText.Encode(s).ToString(), Uri.EscapeDataString(s), Uri.UnescapeDataString(s) })
            .Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length).ToArray();
    }

    public string Clean(string text) => secrets.Aggregate(text, (t, s) => t.Replace(s, Hidden, StringComparison.OrdinalIgnoreCase));

    public bool Leaks(Exception ex) => secrets.Length > 0 && AiFailure.Texts(ex).Any(t => secrets.Any(s => t.Contains(s, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The error to throw instead: <see cref="AiFailure"/> reads the same kind and status from it.</summary>
    public Exception Safe(Exception ex)
    {
        var failure = AiFailure.From(ex, Clean);
        var status = AiFailure.StatusOf(ex);
        Exception? cause = status != 0 ? new HttpRequestException(failure.Detail, null, (HttpStatusCode)status)
            : failure.Kind == AiFailureKind.Timeout ? new TimeoutException(failure.Detail)
            : failure.Kind == AiFailureKind.Network ? new HttpRequestException(failure.Detail)
            : null;
        return new InvalidOperationException(failure.Detail, cause);
    }
}

/// <summary>Any chat client, with <see cref="AiKeyGuard"/> over its errors. Outermost, so what is inside still sees the SDK's own.</summary>
internal sealed class KeyGuardChatClient(IChatClient inner, AiKeyGuard guard) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception ex) when (guard.Leaks(ex))
        {
            throw guard.Safe(ex);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var source = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await source.MoveNextAsync()) yield break;
            }
            catch (Exception ex) when (guard.Leaks(ex))
            {
                throw guard.Safe(ex);
            }

            yield return source.Current;
        }
    }
}
