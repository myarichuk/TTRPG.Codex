using System.Collections;
using System.Text;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// Two small records the GM keeps on a sheet about conditions (docs/CONDITION_WAIVE_DESIGN.md): a derived condition set aside, and the reason a condition
/// was set by hand. Both are maps from a condition's name to a short text, stored under their own keys, and every write here builds a new map: an undo point
/// holds a shallow copy of the sheet, so a map changed in place would look unchanged to it.
/// </summary>
public static partial class SheetConditions
{
    /// <summary>The longest reason kept, in characters.</summary>
    public const int MaxReasonLength = 80;

    /// <summary>A reason as it is kept: trimmed, its line breaks and runs of spaces made one space, cut at <see cref="MaxReasonLength"/>. Null when nothing is left.</summary>
    public static string? CleanReason(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Trim())
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = clean.Length > 0;
                continue;
            }

            if (space) clean.Append(' ');
            space = false;
            clean.Append(c);
        }

        if (clean.Length == 0) return null;
        var one = clean.ToString();
        return one.Length <= MaxReasonLength ? one : one[..MaxReasonLength].TrimEnd();
    }

    /// <summary>The conditions the sheet's rules can derive on their own (the ones <see cref="Holding"/> brings from the sheet's numbers), as the system names them: the
    /// ones a GM may set aside. Today the condition <c>inventory.encumbered</c> names.</summary>
    public static IReadOnlyList<string> Derivable(SystemDefinition system) =>
        system.SheetRules?.Inventory?.Encumbered is { Condition: { Length: > 0 } condition } ? new[] { condition } : Array.Empty<string>();

    /// <summary>The conditions the GM set aside on this sheet, with the reason (empty for none). Names compare without regard to case.</summary>
    public static IReadOnlyDictionary<string, string> Waived(IReadOnlyDictionary<string, object> sheet) => ReadMap(sheet, SheetModel.WaivedConditionsKey);

    /// <summary>Sets <paramref name="name"/> aside on the sheet, with a reason (cleaned by <see cref="CleanReason"/>) or none. Returns whether the sheet changed.</summary>
    public static bool SetWaived(Dictionary<string, object> sheet, string name, string? reason) => WriteEntry(sheet, SheetModel.WaivedConditionsKey, name, CleanReason(reason) ?? string.Empty);

    /// <summary>Lifts the waive of <paramref name="name"/>. Returns whether the sheet changed.</summary>
    public static bool LiftWaived(Dictionary<string, object> sheet, string name) => WriteEntry(sheet, SheetModel.WaivedConditionsKey, name, null);

    /// <summary>Every reason kept on the sheet, by condition name (without regard to case).</summary>
    public static IReadOnlyDictionary<string, string> Reasons(IReadOnlyDictionary<string, object> sheet) => ReadMap(sheet, SheetModel.ConditionReasonsKey);

    /// <summary>The reason a condition was set by hand for, or null. Only for a condition the sheet holds on its own; a table status keeps its reason on the effect.</summary>
    public static string? ReasonOf(IReadOnlyDictionary<string, object> sheet, string name) =>
        ReadMap(sheet, SheetModel.ConditionReasonsKey).TryGetValue(name, out var reason) && reason.Length > 0 ? reason : null;

    /// <summary>Keeps <paramref name="reason"/> (cleaned) for <paramref name="name"/>, or forgets the old one when there is none: adding a condition without a reason leaves
    /// no reason of an earlier one behind. Returns whether the sheet changed.</summary>
    public static bool SetReason(Dictionary<string, object> sheet, string name, string? reason) =>
        WriteEntry(sheet, SheetModel.ConditionReasonsKey, name, CleanReason(reason));

    /// <summary>Forgets the reason of <paramref name="name"/>. Returns whether the sheet changed.</summary>
    public static bool ClearReason(Dictionary<string, object> sheet, string name) => WriteEntry(sheet, SheetModel.ConditionReasonsKey, name, null);

    /// <summary>A valued condition's number moved from <paramref name="was"/> to <paramref name="now"/> by a path that carries no reason (a sheet intent, a handler): the reason it
    /// was set for does not outlive it (it reached 0), and a condition that starts again from 0 never inherits an old one. Returns whether the stored reasons changed.</summary>
    public static bool ForgetReasonOnLevelChange(Dictionary<string, object> sheet, string condition, double was, double now) =>
        (now <= 0 || was <= 0) && now != was && ClearReason(sheet, condition);

    private static Dictionary<string, string> ReadMap(IReadOnlyDictionary<string, object> sheet, string key)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!sheet.TryGetValue(key, out var raw) || raw is string) return map;
        var entries = raw is IDictionary dictionary ? dictionary : YamlValues.Normalize(raw) as IDictionary;
        if (entries == null) return map;
        foreach (DictionaryEntry entry in entries)
        {
            if (entry.Key?.ToString() is { Length: > 0 } name) map[name] = entry.Value?.ToString() ?? string.Empty;
        }

        return map;
    }

    /// <summary>Writes (or, for a null <paramref name="text"/>, removes) one entry of a map as a new map, and removes the key once the map is empty.</summary>
    private static bool WriteEntry(Dictionary<string, object> sheet, string key, string name, string? text)
    {
        var map = ReadMap(sheet, key);
        if (text == null ? !map.Remove(name) : map.TryGetValue(name, out var was) && was == text) return false;
        if (text != null) map[name] = text;
        if (map.Count == 0) sheet.Remove(key);
        else sheet[key] = map.ToDictionary(p => p.Key, p => (object)p.Value, StringComparer.Ordinal);
        return true;
    }
}
