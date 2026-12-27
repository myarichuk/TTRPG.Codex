using System.Text.Json;
using Codex.Core.AI;
using Codex.Core.Book;

namespace Codex.Core.WorldBuilder;

/// <summary>
/// What kinds of play a campaign is heading for. A campaign may have several; they steer what the World Builder suggests and which book layout fits.
/// </summary>
public static class CampaignDirections
{
    public const string OneShot = "one-shot";
    public const string Adventure = "adventure";
    public const string Sandbox = "sandbox";
    public const string Investigation = "investigation";
    public const string Intrigue = "intrigue";

    public static readonly IReadOnlyList<string> All = [OneShot, Adventure, Sandbox, Investigation, Intrigue];

    /// <summary>The known ones of <paramref name="directions"/>, each once, in the order of <see cref="All"/>.</summary>
    public static List<string> Clean(IEnumerable<string>? directions) => All.Where(d => directions?.Contains(d, StringComparer.OrdinalIgnoreCase) == true).ToList();

    /// <summary>The book layout that fits, or null when none does. The Adventure path also prints the world after its chapters, so it wins in a mix.
    /// So do the Investigation after its mysteries and the Intrigue after its factions, except in a one-shot, whose book has both beside its scenes already.</summary>
    public static string? BookTemplate(IEnumerable<string>? directions)
    {
        var known = Clean(directions);
        return known.Contains(Adventure) ? BookTemplates.Adventure
            : known.Contains(Investigation) && !known.Contains(OneShot) ? BookTemplates.Investigation
            : known.Contains(Intrigue) && !known.Contains(OneShot) ? BookTemplates.Intrigue
            : known.Contains(Sandbox) ? BookTemplates.World
            : known.Contains(OneShot) ? BookTemplates.OneShot
            : null;
    }

    /// <summary>What each direction asks of the model that builds the world.</summary>
    public static string Guidance(string direction) => direction switch
    {
        OneShot => "one-shot (one evening: a strong opening, three to five scenes, few people and places, an ending within reach)",
        Adventure => "adventure (a story in order: chapters that lead to one another, with the quests, places and fights of each)",
        Sandbox => "sandbox (an open world: places to choose between, factions that act on their own, rumours and hooks rather than one storyline)",
        Investigation => "investigation (a truth to uncover: who did what and why, and several clues to every conclusion, so that one missed clue never stops the party)",
        Intrigue => "intrigue (people and factions with aims, secrets and leverage over each other, more talk than fights)",
        _ => direction
    };
}

/// <summary>What an edit of the campaign itself (<c>existing:campaign:settings</c>) sets, or what the campaign held before it. Null: not changed.</summary>
public sealed class CampaignChange
{
    /// <summary>One line on the campaign card and header. Players read it.</summary>
    public string? Tagline { get; set; }

    /// <summary>The write-up on the overview, in Markdown. Players read it.</summary>
    public string? Description { get; set; }

    /// <summary>What the game master and the AI should know about the world. Players never see it.</summary>
    public string? WorldNotes { get; set; }

    /// <summary>The complete new directions, of <see cref="CampaignDirections.All"/>.</summary>
    public List<string>? Directions { get; set; }

    /// <summary>One of <see cref="BookTemplates.All"/>. In what the campaign held before: empty for the automatic layout.</summary>
    public string? BookLayout { get; set; }

    /// <summary>Whether it changes a text that players read.</summary>
    public bool PlayersRead() => Tagline != null || Description != null;

    public bool Same(CampaignChange other) =>
        Tagline == other.Tagline && Description == other.Description && WorldNotes == other.WorldNotes && BookLayout == other.BookLayout
        && (Directions ?? []).SequenceEqual(other.Directions ?? []);

    /// <summary>Reads the "campaign" object of an entry. An empty value says nothing (a model that fills in every field), so nothing is ever cleared this way.</summary>
    internal static CampaignChange? Read(JsonElement element, string label, List<string> errors)
    {
        if (!element.TryGetProperty("campaign", out var given) || given.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{label}: an edit of the campaign needs \"campaign\": an object with any of \"tagline\", \"description\", \"worldNotes\", \"directions\" and \"bookLayout\".");
            return null;
        }

        var before = errors.Count;
        var change = new CampaignChange
        {
            Tagline = FieldCoercion.String(given, "tagline"),
            Description = FieldCoercion.String(given, "description"),
            WorldNotes = FieldCoercion.String(given, "worldNotes"),
            BookLayout = FieldCoercion.String(given, "bookLayout")?.ToLowerInvariant()
        };
        if (change.BookLayout != null && BookTemplates.Known(change.BookLayout) == null)
        {
            errors.Add($"{label}: bookLayout '{change.BookLayout}' is not one of {string.Join(", ", BookTemplates.All)}.");
        }

        if (given.TryGetProperty("directions", out var list))
        {
            // One direction is often written as a plain string.
            var words = (list.ValueKind switch
            {
                JsonValueKind.Array => list.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.String).Select(d => d.GetString()!),
                JsonValueKind.String => list.GetString()!.Split(','),
                _ => []
            }).Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0).ToList();
            foreach (var unknown in words.Except(CampaignDirections.All))
            {
                errors.Add($"{label}: direction '{unknown}' is not one of {string.Join(", ", CampaignDirections.All)}.");
            }

            if (words.Count > 0) change.Directions = CampaignDirections.Clean(words);
        }

        // Neither text has hidden blocks on the overview: a secret written there would be read by everyone.
        if ($"{change.Tagline}\n{change.Description}".Contains(":::", StringComparison.Ordinal))
        {
            errors.Add($"{label}: players read the tagline and the description in full, so they hold no hidden (:::) blocks; put what players must not know in \"worldNotes\".");
        }

        if (errors.Count > before) return null;
        if (change is { Tagline: null, Description: null, WorldNotes: null, Directions: null, BookLayout: null })
        {
            errors.Add($"{label}: the edit of the campaign changes nothing; give at least one of \"tagline\", \"description\", \"worldNotes\", \"directions\" and \"bookLayout\".");
            return null;
        }

        return change;
    }
}
