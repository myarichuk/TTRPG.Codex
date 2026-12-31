using System.Text.Json.Serialization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace Codex.Web.Services;

/// <summary>A tool whose parameters are the fields of <see cref="ProposalInput"/> themselves. A function taking one ProposalInput puts them inside an
/// object of its own, and small models trip there: Claude Haiku 5.5 now and then opened that object and went on with the markup of a direct parameter
/// (<c>{"proposal": &lt;parameter name="summary"&gt;…</c>), which is not JSON.</summary>
public sealed class ProposalTool(string name, string description, Func<ProposalInput, Task<string>> run) : AIFunction
{
    private static readonly JsonElement Schema = AIJsonUtilities.CreateJsonSchema(typeof(ProposalInput));

    public override string Name => name;
    public override string Description => description;
    public override JsonElement JsonSchema => Schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) => await run(Read(arguments));

    /// <summary>Reads the arguments, also in two shapes the schema does not ask for: everything inside "proposal" (what the tool took until 2026-12-25;
    /// a chat stored before shows the model such calls), and a list or object sent as a string of JSON.</summary>
    public static ProposalInput Read(IDictionary<string, object?> arguments)
    {
        var given = JsonSerializer.SerializeToNode(new Dictionary<string, object?>(arguments), AIJsonUtilities.DefaultOptions)!.AsObject();
        if (given.ContainsKey("proposal"))
        {
            Unquote(given, "proposal");
            if (given["proposal"] is JsonObject inner)
            {
                given.Remove("proposal");
                foreach (var (key, value) in inner) given.TryAdd(key, value?.DeepClone());
            }
        }

        Unquote(given, "entries");
        foreach (var entry in (given["entries"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>()) GatherFields(entry);
        return given.Deserialize<ProposalInput>(AIJsonUtilities.DefaultOptions)!;
    }

    // A model may put a homebrew entry's fields on the entry itself, beside "properties" or with none. Read as they are they would be dropped without a word, and the entry left with only its text.
    private static void GatherFields(JsonObject entry)
    {
        if (entry["kind"] is not JsonValue kind || !kind.TryGetValue<string>(out var word) || !word.Equals("homebrew", StringComparison.OrdinalIgnoreCase)) return;
        var stray = entry.Where(p => !EntryKeys.Contains(p.Key)).ToList();
        if (stray.Count == 0 || entry["properties"] is not (null or JsonObject)) return;
        if (entry["properties"] is not JsonObject properties) entry["properties"] = properties = new JsonObject();
        foreach (var (key, value) in stray)
        {
            entry.Remove(key);
            properties.TryAdd(key, value);
        }
    }

    private static readonly HashSet<string> EntryKeys = typeof(ProposalEntry).GetProperties()
        .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void Unquote(JsonObject given, string key)
    {
        if (given[key] is not JsonValue value || !value.TryGetValue<string>(out var text)) return;
        try
        {
            given[key] = JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"\"{key}\" was sent as a string, and what it holds is not valid JSON ({ex.Message}) Send it as plain JSON, not inside a string.", ex);
        }
    }
}
