using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Codex.Core.AI;

/// <summary>Turns a model's refusal into an error. A refused reply arrives as a success, empty or broken off, and would otherwise
/// read as an answer, or as a model that went quiet and is worth asking again.</summary>
internal sealed class RefusalChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        Check(response.FinishReason);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            Check(update.FinishReason);
            yield return update;
        }
    }

    private static void Check(ChatFinishReason? reason)
    {
        if (reason == ChatFinishReason.ContentFilter) throw new AiReplyException(AiFailureKind.Refused, "The model declined to answer.");
    }
}
