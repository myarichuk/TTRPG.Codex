using System.Text;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// What a writer of entries (a model proposing a condition for a campaign) is told about a campaign condition: what it is, the shape its
/// <c>properties</c> take (<see cref="CampaignConditions.ReservedKeys"/>), and the names this system gives the things it may change, end at and bring
/// (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 5.4). Every list is <see cref="ConditionVocabulary"/>'s, so the guide offers what <see cref="CampaignConditions.Check"/>
/// accepts and nothing else; nothing here is any game's word. Short on purpose: it goes into the model's prompt.
/// </summary>
public static class ConditionGuide
{
    /// <summary>The guide for entries of <paramref name="entityType"/>, or null when it is not the type the system marks <c>campaignConditions</c>.</summary>
    public static string? For(SystemDefinition system, string entityType)
    {
        if (CampaignConditions.TypeOf(system) is not { } type || !string.Equals(type.Type, entityType, StringComparison.OrdinalIgnoreCase)) return null;
        var vocabulary = ConditionVocabulary.For(system);
        var targets = vocabulary.Targets.Select(t => t.Described).ToList();
        var types = vocabulary.ModifierTypes;
        var moments = vocabulary.EndMoments.Select(m => m.Described).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("A campaign condition is a condition of this campaign alone: a curse, a blessing, a lingering wound, a mood of a place. The game master puts it on a creature at the table, " +
                      "where it works as a condition of the rules does; you only propose it, and never put it on anyone. Write its name, and its text in your own words: " +
                      "never copy the text of a condition the rules have. The name is at most " + CampaignConditions.MaxNameLength + " characters and must not be one the system already has (in any language) or another campaign condition's.");
        sb.AppendLine("What it does on the sheet is optional, under \"properties\", in the keys below. Most conditions need no numbers: a condition that is only text, which the story keeps track of, " +
                      "is fine and often right (a debt, a mood, a mark). Add numbers only for what the text states as a plain fact, and keep to few effects: " +
                      $"one to three is usual, never more than {CampaignConditions.MaxModifiers} modifiers or {CampaignConditions.MaxImplies} brought conditions.");

        if (targets.Count > 0)
        {
            sb.AppendLine("- \"modifiers\": [{\"target\": key, \"amount\": number or formula, \"type\": optional}], and nothing else in a modifier. " +
                          $"Targets: {string.Join(", ", targets)}. " +
                          (types.Count > 0 ? $"Types: {string.Join(", ", types)}; without a type the amount is added. " : "A modifier has no type here; the amount is added. ") +
                          $"A formula reads the sheet's numbers ({string.Join(", ", vocabulary.FormulaNames)}) and mod(attribute); \"value\" only in a condition that has one.");
            if (targets.Count > 0 && vocabulary.Targets.Any(t => RollEdges.Reaches(system, t.Key))) sb.AppendLine("  " + RollEdges.Guide);
        }
        else
        {
            sb.AppendLine("This system's sheet has no number a modifier can reach, so leave \"modifiers\" out: its campaign conditions are text, endings and brought conditions.");
        }

        sb.AppendLine("- \"value\": {\"max\": whole number, \"decrease\": {\"on\": when, \"by\": whole number}}: a condition with levels, held as a value from 1 up to \"max\" (\"Name 2\"). " +
                      $"It steps down by itself at \"on\", one of: {string.Join(", ", vocabulary.DecreaseMoments.Select(m => m.Described))}. " +
                      "Leave \"decrease\" out for one that only the game master lowers. A valued condition has no \"ends\": its value is its ending. Never write a \"key\" in \"value\".");

        var implied = vocabulary.Implied.Select(i => i.ValueAllowed ? $"{i.Name} (takes a value{(i.Max != null ? " up to " + i.Max : "")})" : i.Name).ToList();
        if (implied.Count > 0)
        {
            sb.AppendLine($"- \"implies\": [name, or {{\"condition\": name, \"value\": number, \"stays\": true}}]: conditions of the rules it brings with it, held while it is held. " +
                          $"Names: {string.Join(", ", implied)}. A \"value\" only for one marked as taking a value; \"stays\": true keeps the brought one when this ends. It cannot bring another campaign condition.");
        }

        sb.AppendLine("- \"ends\": how it ends on a creature, exactly one kind: " +
                      "{\"rounds\": 1 to " + CampaignConditions.MaxRounds + ", \"turn\": \"end\" or \"start\" (default end)}, counted on the creature's own turns" +
                      (moments.Count > 0 ? $"; or {{\"moment\": when, \"times\": optional whole number 1 to {CampaignConditions.MaxTimes}}}, until the creature's next such moment (\"times\": until the nth). Moments: {string.Join(", ", moments)}" : "") +
                      ". Leave \"ends\" out for \"until the game master removes it\", the usual choice for a curse. There are no dates: a campaign has no calendar yet.");

        sb.Append("Example: ").Append(Example(type.Type, targets.Count > 0 ? vocabulary.Targets[0].Key : null, vocabulary.EndMoments.Count > 0 ? vocabulary.EndMoments[0].Key : null));
        return sb.ToString().TrimEnd();
    }

    private static string Example(string type, string? target, string? moment)
    {
        var properties = new List<string>();
        if (target != null) properties.Add($"\"modifiers\": [{{\"target\": \"{target}\", \"amount\": -1}}]");
        properties.Add(moment != null ? $"\"ends\": {{\"moment\": \"{moment}\"}}" : "\"ends\": {\"rounds\": 3}");
        return $"{{\"ref\": \"c\", \"kind\": \"homebrew\", \"type\": \"{type}\", \"name\": \"Gloom\", \"text\": \"A damp dread settles into the bones and will not lift.\", \"properties\": {{{string.Join(", ", properties)}}}}}.";
    }
}
