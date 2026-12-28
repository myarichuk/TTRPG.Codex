using Microsoft.Extensions.AI;

namespace Codex.Core.AI;

/// <summary>A model that may call tools, round after round, until it answers or the rounds run out.</summary>
public static class ToolLoop
{
    /// <summary>The loop over <paramref name="model"/>. Do not dispose it: that disposes the model client under it, which the provider service
    /// keeps for every call.</summary>
    public static IChatClient Over(IChatClient model, int maxRounds, Action<FunctionInvokingChatClient>? configure = null) =>
        new ChatClientBuilder(model)
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = maxRounds;
                // An error in a tool goes back to the model as text it can act on, not as an exception here.
                f.IncludeDetailedErrors = true;
                configure?.Invoke(f);
            })
            .Use(inner => new LastRoundChatClient(inner))
            .Build();

    // Without it, Claude Haiku 5.5 ended every such round without a word.
    internal const string LastRoundNote = "(A note from the app, not from the person you are answering: that was the last tool call, and the tools are closed now. " +
        "Answer in words with what you have read, and say what you could not look up. Do not mention this note.)";

    /// <summary>
    /// When the rounds run out, the loop takes the tools away so the model has to answer. Claude signs its thinking against the tools, the system
    /// prompt and the messages before it, and refuses the thinking (HTTP 400) once any of them changed. So a conversation that holds signed
    /// thinking keeps its tools, and is told not to use them. Everyone else gets the request as the loop made it: a server that ignores
    /// <c>tool_choice</c> would call a tool again instead of answering. Either way the request ends with <see cref="LastRoundNote"/>, which is in no
    /// history: what the model thinks in this round is signed with the note before it, so a caller that goes on drops the thinking first.
    /// </summary>
    private sealed class LastRoundChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        private IList<AITool>? tools;

        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var (sent, chosen) = Prepare(messages, options);
            return base.GetResponseAsync(sent, chosen, cancellationToken);
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var (sent, chosen) = Prepare(messages, options);
            return base.GetStreamingResponseAsync(sent, chosen, cancellationToken);
        }

        private (IEnumerable<ChatMessage> Messages, ChatOptions? Options) Prepare(IEnumerable<ChatMessage> messages, ChatOptions? options)
        {
            if (options?.Tools is { Count: > 0 } given)
            {
                tools = given;
                return (messages, options);
            }

            if (tools == null) return (messages, options);
            var sent = messages.Append(new ChatMessage(ChatRole.User, LastRoundNote)).ToList();
            if (!sent.Any(m => m.Contents.Any(c => c is TextReasoningContent { ProtectedData: not null }))) return (sent, options);
            var kept = options?.Clone() ?? new ChatOptions();
            kept.Tools = tools;
            kept.ToolMode = ChatToolMode.None;
            return (sent, kept);
        }
    }
}
