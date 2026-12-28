using System.ComponentModel;
using Codex.Core.AI;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Microsoft.Extensions.AI;

namespace Codex.Web.Services;

/// <summary>An answer, and the Library entries that were read for it, in the order they were read.</summary>
public sealed record RulesAnswer(string Text, IReadOnlyList<LibraryItem> Read);

/// <summary>
/// Answers one rules question from the campaign's Library, for the quick lookup. The model gets two tools and both only read. What it is said to have
/// read is what <c>get_entry</c> handed out, not what the model claims. Everything goes through <see cref="CampaignLibrary"/> with the caller's access,
/// so a player's question reads what the player may.
/// </summary>
public sealed class RulesAdvisor(CampaignLibrary library, ISystemCatalog catalog)
{
    /// <summary>A quick question: a few searches and reads. A model that is still looking after this many rounds is asked to answer with what it has.</summary>
    public const int MaxToolRounds = 8;

    private const int MaxFound = 15;

    /// <param name="culture">The reader's language: the entries are read, and the answer written, in it.</param>
    public async Task<RulesAnswer> AskAsync(CampaignDocument campaign, CampaignAccess access, IChatClient model, string question, string culture, CancellationToken ct)
    {
        var read = new List<LibraryItem>();
        // Not disposed: disposing the pipeline disposes the model client under it, which the provider service keeps for every call.
        var client = new ChatClientBuilder(model)
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = MaxToolRounds;
                f.IncludeDetailedErrors = true;
            })
            .Build();
        var tools = new List<AITool>
        {
            AIFunctionFactory.Create(async ([Description("One or two words to look for: the name of a rule, a spell, a condition.")] string query) =>
                    WorldChat.Fenced(await SearchAsync(campaign, access, query, culture)), "search_library",
                "Searches the Library. Each line gives an entry's type/id, its name and how its text begins."),
            AIFunctionFactory.Create(async ([Description("The entry as search_library lists it: type/id.")] string entry) =>
                    WorldChat.Fenced(await EntryAsync(campaign, access, entry, culture, read)), "get_entry",
                "Reads one Library entry in full: its fields and its rules text.")
        };
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, AiPrompts.RulesQuestion(catalog.GetDisplayName(campaign.SystemId), access.IsDm, culture)),
            new(ChatRole.User, question.Trim())
        };
        var response = await client.GetResponseAsync(messages, PromptCachingChatClient.WithPromptCaching(new ChatOptions { Tools = tools, Temperature = 0.2f }), ct);
        return new RulesAnswer(response.Text.Trim(), read);
    }

    public async Task<string> SearchAsync(CampaignDocument campaign, CampaignAccess access, string query, string? culture)
    {
        var words = query.Trim();
        if (words.Length == 0) return "Give a word to look for.";
        var found = await library.SearchAsync(campaign, access, words, type: null, limit: MaxFound, culture: culture);
        if (found.Count == 0)
        {
            // The Library looks for the phrase as it is written. "Death saves" is nowhere, but "death" and "saves" are: the entries with the most of the words first.
            var each = new List<LibraryItem>();
            foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(w => w.Length > 2).Distinct().Take(6))
            {
                each.AddRange(await library.SearchAsync(campaign, access, word, type: null, limit: 200, culture: culture));
            }

            found = each.GroupBy(i => (i.Entry.Type, i.Entry.Id, i.IsHomebrew)).OrderByDescending(g => g.Count()).Select(g => g.First()).Take(MaxFound).ToList();
        }

        return found.Count == 0
            ? "No Library entry matches. Try another word."
            : string.Join('\n', found.Select(i => $"{i.Entry.Type}/{i.Entry.Id}: {i.Entry.Name}{CharacterAssist.Summary(i.Entry)}"));
    }

    private async Task<string> EntryAsync(CampaignDocument campaign, CampaignAccess access, string key, string? culture, List<LibraryItem> read)
    {
        if (key.Trim().Split('/') is not [var type, var id] || type.Length == 0 || id.Length == 0)
        {
            return $"\"{key}\" is not an entry; give type/id as search_library lists it (\"spell/fireball\").";
        }

        if (await library.GetOfferedAsync(campaign, access, type, id, culture) is not { } item) return $"There is no Library entry {type}/{id} you can use. Use search_library.";
        // The model may ask for two at once, and for one twice.
        lock (read)
        {
            if (!read.Any(r => r.Entry.Type == item.Entry.Type && r.Entry.Id == item.Entry.Id)) read.Add(item);
        }

        return CharacterAssist.EntryText(item.Entry, said: string.Empty, maxDescription: 6000);
    }
}
