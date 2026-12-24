using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace Codex.Core.AI;

/// <summary>
/// Turns on Claude's prompt cache for a request sent through OpenRouter, for a caller that asked with
/// <see cref="PromptCachingChatClient.WithPromptCaching"/>. OpenRouter speaks the OpenAI protocol, which has no breakpoints, but takes one
/// <c>cache_control</c> beside the messages and has Claude cache everything up to the last of them. Without it, every round pays the
/// full price. The entries live for an hour, for the reason given at <see cref="PromptCachingChatClient"/>.
/// </summary>
internal sealed class OpenRouterClaudeCachingChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    /// <summary>True for OpenRouter's Claude models: "anthropic/claude-…", and the "~anthropic/…-latest" aliases.</summary>
    public static bool IsClaude(string model) => model.TrimStart('~').StartsWith("anthropic/", StringComparison.OrdinalIgnoreCase);

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = messages as IList<ChatMessage> ?? messages.ToList();
        var response = await base.GetResponseAsync(history, Prepare(history, options), cancellationToken);
        CountWrites(response.Usage, (response.RawRepresentation as ChatCompletion)?.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var history = messages as IList<ChatMessage> ?? messages.ToList();
        await foreach (var update in base.GetStreamingResponseAsync(history, Prepare(history, options), cancellationToken))
        {
            foreach (var usage in update.Contents.OfType<UsageContent>()) CountWrites(usage.Details, usage.RawRepresentation as ChatTokenUsage);
            yield return update;
        }
    }

#pragma warning disable SCME0001 // JsonPatch: the library's own way to send and read fields that OpenAI's protocol does not have.
    private static ChatOptions? Prepare(IList<ChatMessage> messages, ChatOptions? options)
    {
        if (options?.AdditionalProperties?.TryGetValue(PromptCachingChatClient.OptInKey, out var asked) != true || asked is not true
            || !PromptCachingChatClient.WorthMarking(messages, options.Tools))
        {
            return options;
        }

        var chosen = options.Clone();
        chosen.RawRepresentationFactory = _ =>
        {
            var raw = new ChatCompletionOptions();
            raw.Patch.Set("$.cache_control"u8, BinaryData.FromString("""{"type":"ephemeral","ttl":"1h"}"""));
            return raw;
        };
        return chosen;
    }

    // What was written to the cache, under the name the Anthropic client gives it, so the cost is worked out the same way.
    private static void CountWrites(UsageDetails? usage, ChatTokenUsage? raw)
    {
        if (usage != null && raw?.InputTokenDetails is { } details && details.Patch.TryGetValue("$.cache_write_tokens"u8, out long written) && written > 0)
        {
            (usage.AdditionalCounts ??= new AdditionalPropertiesDictionary<long>())["CacheCreationInputTokens"] = written;
        }
    }
#pragma warning restore SCME0001
}
