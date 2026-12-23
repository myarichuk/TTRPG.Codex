using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Codex.Core.AI;
using Codex.Plugin.Abstractions;
using Microsoft.Extensions.AI;

namespace Codex.Web.Services;

/// <summary>Something that can be picked at a place, by the id the page draws it under and the name the reader sees.</summary>
public sealed record GuideOption(string Id, string Name);

/// <summary>A place in a step of the guided creation that a mark can point at: a field, a list, a choice or an ability.</summary>
/// <param name="Key">The page's own name for it (its <c>data-rule-key</c>).</param>
/// <param name="Options">What the rules let the player pick there now.</param>
/// <param name="Type">The Library type its options are entries of; null when they are not entries.</param>
/// <param name="Text">The rules text open there (the picked class), as plain text; a mark may point at a passage of it.</param>
public sealed record GuidePlace(string Key, string Label, IReadOnlyList<GuideOption> Options, string? Type = null, string? Text = null);

/// <summary>One step as the reader sees it, with what it still asks for and what can be pointed at. The last one is the review.</summary>
public sealed record GuideStep(string Name, string? Hint, IReadOnlyList<string> Left, IReadOnlyList<GuidePlace> Places);

/// <summary>Something the AI points at while it answers. It changes nothing.</summary>
/// <param name="Step">The step it is in, from 0.</param>
/// <param name="Key">The place; null marks the step itself.</param>
/// <param name="Option">The option at the place, by id; null marks the whole place.</param>
/// <param name="Quote">A passage of the place's text.</param>
/// <param name="Shown">What is marked, as the reader reads it.</param>
public sealed record GuideMark(int Number, int Step, string? Key, string? Option, string? Quote, string Shown, string Reason);

/// <summary>A question asked before and its answer, so a follow-up makes sense.</summary>
public sealed record GuideTurn(string Question, string Answer);

public sealed record GuideAnswer(string Text, IReadOnlyList<GuideMark> Marks);

/// <summary>One mark as the model writes it in <c>highlight</c>.</summary>
public sealed class GuideMarkInput
{
    [Description("Where: a place's key exactly as the guide lists it (\"class\"), or a step (\"step 3\").")]
    public string? Place { get; set; }

    [Description("Optional: an option of that place, by the id the guide lists.")]
    public string? Option { get; set; }

    [Description("Optional: a short passage of that place's text, copied word for word.")]
    public string? Quote { get; set; }

    [Description("One short line on why you point at it, for the person to read.")]
    public string? Reason { get; set; }
}

public sealed class GuideMarksInput
{
    [JsonPropertyName("marks")]
    public List<GuideMarkInput>? Marks { get; set; }
}

/// <summary>
/// Answers questions about a character being built step by step, and points at what the answer is about (docs/CHARACTER_CREATION_DESIGN.md). The
/// model gets tools to read and one to point (<c>highlight</c>), and none that change the character: the player makes every pick. A mark names a place
/// of the guide by key, and is checked here before anyone sees it, so it always points at something that is there. Kept apart from the page, so an MCP
/// server can offer the same tool.
/// </summary>
public sealed partial class CreationAdvisor(CharacterAssist assist, ISystemCatalog catalog)
{
    /// <summary>Most marks one answer may make: more than this points at nothing.</summary>
    public const int MaxMarks = 8;

    /// <summary>Most options listed to the model for one place; it finds the rest with <c>search_library</c>.</summary>
    private const int MaxOptions = 120;

    /// <summary>How many earlier questions go along with a new one.</summary>
    private const int MaxTurns = 6;

    /// <param name="step">The open step, from 0.</param>
    /// <param name="concept">Who the player wants the character to be; may be empty.</param>
    /// <param name="question">Empty asks what in the open step fits the character.</param>
    public async Task<GuideAnswer> AskAsync(CharacterAssistSession session, IReadOnlyList<GuideStep> steps, int step, IChatClient model, string? concept, string? question,
        IReadOnlyList<GuideTurn> earlier, string? language, CancellationToken ct)
    {
        IReadOnlyList<GuideMark> marks = Array.Empty<GuideMark>();
        // Not disposed: disposing the pipeline disposes the model client under it, which the provider service keeps for every call.
        var client = new ChatClientBuilder(model)
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = CharacterAssist.MaxToolRounds;
                f.IncludeDetailedErrors = true;
            })
            .Build();

        var tools = assist.ReadingTools(session);
        tools.Add(AIFunctionFactory.Create((GuideMarksInput highlights) =>
            {
                var (found, reply) = Check(steps, highlights);
                if (found != null) marks = found;
                return reply;
            }, "highlight",
            "Points at places on the person's screen: a step, a place, an option of it, or a passage of its text. Changes nothing and picks nothing. Returns errors to fix, or the number of each mark."));

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, AiPrompts.CreationAdvice(catalog.GetDisplayName(session.Campaign.SystemId), session.Access.IsDm, MaxMarks, language))
        };
        foreach (var turn in earlier.TakeLast(MaxTurns))
        {
            messages.Add(new(ChatRole.User, turn.Question));
            messages.Add(new(ChatRole.Assistant, Numbers().Replace(turn.Answer, string.Empty)));
        }

        messages.Add(new(ChatRole.User,
            WorldChat.Fenced(Guide(steps, step) + "\n\nThe character so far:\n" + assist.ReadSheet(session))
            + (string.IsNullOrWhiteSpace(concept) ? "" : "\n\nWho the character is meant to be: " + concept.Trim())
            + "\n\n" + (string.IsNullOrWhiteSpace(question) ? "What in the open step fits this character?" : "Question: " + question.Trim())));

        var response = await client.GetResponseAsync(messages, PromptCachingChatClient.WithPromptCaching(new ChatOptions { Tools = tools, Temperature = 0.5f }), ct);
        return new GuideAnswer(response.Text.Trim(), marks);
    }

    /// <summary>The guide as the model reads it: every step, and of every place its key, its options and the text open there.</summary>
    public static string Guide(IReadOnlyList<GuideStep> steps, int open)
    {
        var sb = new StringBuilder("The guide's steps:");
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            sb.Append($"\n\nstep {i + 1}: {step.Name}{(i == open ? " (open now)" : "")}");
            if (step.Left.Count > 0) sb.Append("\n  Still to do: ").AppendJoin("; ", step.Left);
            foreach (var place in step.Places)
            {
                sb.Append($"\n- place \"{place.Key}\" ({place.Label}{(place.Type == null ? "" : $", Library type {place.Type}")})");
                if (place.Options.Count > 0)
                {
                    sb.Append(": options ").AppendJoin(", ", place.Options.Take(MaxOptions).Select(o => o.Id == o.Name ? o.Id : $"{o.Id} ({o.Name})"));
                    if (place.Options.Count > MaxOptions) sb.Append($", and {place.Options.Count - MaxOptions} more: find them with search_library");
                }

                // Only the open step's text is on the screen; the rest can be read with get_entry.
                if (i == open && place.Text is { Length: > 0 } text) sb.Append("\n  Text there: ").Append(text.Length > 6000 ? text[..6000] : text);
            }
        }

        return sb.ToString();
    }

    /// <summary>The marks the model asked for, numbered in its order; or no marks and what to fix.</summary>
    public static (IReadOnlyList<GuideMark>? Marks, string Reply) Check(IReadOnlyList<GuideStep> steps, GuideMarksInput input)
    {
        var errors = new List<string>();
        var marks = new List<GuideMark>();
        var given = input.Marks ?? new List<GuideMarkInput>();
        if (given.Count == 0) errors.Add("There are no marks.");
        if (given.Count > MaxMarks) errors.Add($"Make at most {MaxMarks} marks.");
        foreach (var (mark, n) in given.Take(MaxMarks).Select((m, i) => (m, i + 1)))
        {
            var (made, error) = CheckOne(steps, mark, n);
            if (error != null) errors.Add($"Mark {n}: {error}");
            else marks.Add(made!);
        }

        return errors.Count > 0
            ? (null, "Nothing was marked. Fix these and call highlight again with the whole list:\n- " + string.Join("\n- ", errors))
            : (marks, "Marked: " + string.Join(", ", marks.Select(m => $"[{m.Number}] {m.Shown}")) + ". Now answer, and write each number where you speak of what it marks.");
    }

    private static (GuideMark? Mark, string? Error) CheckOne(IReadOnlyList<GuideStep> steps, GuideMarkInput mark, int n)
    {
        var key = mark.Place?.Trim() ?? string.Empty;
        var reason = mark.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0) return (null, "give a one-line reason.");
        if (reason.Length > 200) reason = reason[..200];

        if (StepName().Match(key) is { Success: true } named)
        {
            return int.TryParse(named.Groups[1].Value, out var number) && number >= 1 && number <= steps.Count
                ? (new GuideMark(n, number - 1, null, null, null, steps[number - 1].Name, reason), null)
                : (null, $"there is no {key}; the guide has {steps.Count} steps.");
        }

        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].Places.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is not { } place) continue;
            if (mark.Option?.Trim() is { Length: > 0 } wanted)
            {
                // The model may have the id from the Library ("spell/light").
                var id = wanted[(wanted.IndexOf('/') + 1)..];
                var option = place.Options.FirstOrDefault(o => o.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase) || o.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                             ?? place.Options.FirstOrDefault(o => o.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
                return option == null
                    ? (null, $"\"{wanted}\" can't be picked at {place.Key} now; use an id the guide lists there.")
                    : (new GuideMark(n, i, place.Key, option.Id, null, option.Name, reason), null);
            }

            if (mark.Quote?.Trim() is { Length: > 0 } quote)
            {
                return place.Text != null && Squeezed(place.Text).Contains(Squeezed(quote), StringComparison.OrdinalIgnoreCase)
                    ? (new GuideMark(n, i, place.Key, null, quote, quote, reason), null)
                    : (null, $"that passage is not in the text of {place.Key}; copy it word for word, or leave the quote out.");
            }

            return (new GuideMark(n, i, place.Key, null, null, place.Label, reason), null);
        }

        return (null, $"there is no place \"{key}\"; use a key the guide lists, or \"step 3\".");
    }

    /// <summary>An answer cut at its numbers: text, and the marks it speaks of. A number that marks nothing stays text.</summary>
    public static IEnumerable<(string Text, GuideMark? Mark)> Pieces(GuideAnswer answer)
    {
        var at = 0;
        foreach (Match number in Numbers().Matches(answer.Text))
        {
            if (answer.Marks.FirstOrDefault(m => m.Number.ToString() == number.Groups[1].Value) is not { } mark) continue;
            if (number.Index > at) yield return (answer.Text[at..number.Index], null);
            yield return (number.Value, mark);
            at = number.Index + number.Length;
        }

        if (at < answer.Text.Length) yield return (answer.Text[at..], null);
    }

    /// <summary>The words of rendered rules text, as they stand on the screen.</summary>
    public static string PlainText(string html) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

    // Spaces, and the colon after a row's name, fall in different places in the page's elements than in its text, so a passage is looked for without
    // them (as creationMarks does on the page).
    private static string Squeezed(string text) => Spaces().Replace(text, string.Empty).Replace(":", string.Empty);

    [GeneratedRegex(@"\[(\d+)\]")]
    private static partial Regex Numbers();

    [GeneratedRegex(@"^step\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex StepName();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
