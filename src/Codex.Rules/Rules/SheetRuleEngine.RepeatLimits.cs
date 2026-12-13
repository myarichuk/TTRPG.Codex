using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>The level a character must have reached for one copy of a repeatable entry: <see cref="Copy"/> is 2 for the second copy (the first is the entry's own level, checked elsewhere).</summary>
public sealed record CopyGate(int Copy, int Level);

/// <summary>What an entry's text says about how many copies a character may hold (<see cref="RepeatableWhen.Limits"/>). <see cref="Max"/> is the most copies there are (null: no top); <see cref="Gates"/> are the
/// levels the later copies need.</summary>
public sealed record CopyLimit(int? Max, IReadOnlyList<CopyGate> Gates)
{
    /// <summary>The level the n-th copy needs: the highest level among the gates on that copy or an earlier one (a later copy is never easier than an earlier one), or null when no gate reaches it. The one rule the picker and the warning both use.</summary>
    public int? EffectiveLevel(int copy) => Gates.Where(g => g.Copy <= copy).Select(g => (int?)g.Level).Max();

    /// <summary>The most copies there are: <see cref="Max"/>, else the highest copy a gate names, else no top.</summary>
    public int Top => Max ?? (Gates.Count > 0 ? Gates.Max(g => g.Copy) : int.MaxValue);

    /// <summary>How many copies a character of this level may hold: the highest copy up to <see cref="Top"/> whose <see cref="EffectiveLevel"/> the level has reached, at least one. No level known: the gates are not read.</summary>
    public int AllowedAt(int? level)
    {
        if (!level.HasValue || Gates.Count == 0) return Top; // a top is finite whenever there are gates
        var allowed = 1;
        for (var copy = 2; copy <= Top; copy++)
        {
            if (EffectiveLevel(copy) is { } needed && needed > level.Value) break;
            allowed = copy;
        }

        return allowed;
    }

    internal static CopyLimit Combine(CopyLimit a, CopyLimit b) =>
        new(a.Max.HasValue && b.Max.HasValue ? Math.Min(a.Max.Value, b.Max.Value) : a.Max ?? b.Max, a.Gates.Concat(b.Gates).ToList());
}

public sealed partial class SheetRuleEngine
{
    // ---- Caps on the copies of a repeatable entry (a list's repeatableWhen.limits) ----

    /// <summary>The key of the warning for an entry held more times than its text allows.</summary>
    public const string RepeatCapKey = "Actor.Rule.RepeatCap";

    /// <summary>The key of the warning for a copy of an entry taken before the level its text asks for.</summary>
    public const string RepeatLevelKey = "Actor.Rule.RepeatLevel";

    /// <summary>The cap the entry's text (<see cref="RepeatableWhen.Property"/>, the text <see cref="RepeatableByText"/> reads) puts on its copies; null for an entry that is not repeatable by that text, one whose text names no cap, and a rule with
    /// no limits. A limit pattern that is no regular expression, or captures a word the rule's <see cref="RepeatableWhen.Numbers"/> do not know, is skipped (the loader reports the first).</summary>
    public static CopyLimit? RepeatLimitOf(RepeatableWhen rule, ContentEntry entry)
    {
        if (rule.Limits.Count == 0 || !RepeatableByText(rule, entry)) return null;
        var text = RepeatText(rule, entry);
        if (string.IsNullOrEmpty(text)) return null;

        int? max = null;
        var gates = new List<CopyGate>();
        foreach (var limit in rule.Limits)
        {
            if (string.IsNullOrWhiteSpace(limit.Matches)) continue;
            var pattern = RepeatablePatterns.GetOrAdd(limit.Matches, CompilePattern);
            if (pattern == null) continue;
            MatchCollection matches;
            try
            {
                matches = pattern.Matches(text);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            foreach (Match match in matches)
            {
                if (match.Groups["count"] is { Success: true } count)
                {
                    if (RepeatNumber(rule, count.Value) is { } most && most > 0) max = max.HasValue ? Math.Min(max.Value, most) : most;
                }
                else if (match.Groups["ordinal"] is { Success: true } ordinal && match.Groups["level"] is { Success: true } level
                    && RepeatNumber(rule, ordinal.Value) is { } copy && copy > 1 && RepeatNumber(rule, level.Value) is { } needed)
                {
                    gates.Add(new CopyGate(copy, needed));
                }
            }
        }

        // The highest copy a text names with a level is the most copies there are.
        if (gates.Count > 0) max = max.HasValue ? Math.Min(max.Value, gates.Max(g => g.Copy)) : gates.Max(g => g.Copy);
        return max == null && gates.Count == 0 ? null : new CopyLimit(max, gates);
    }

    private static int? RepeatNumber(RepeatableWhen rule, string word)
    {
        if (int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out var digits)) return digits;
        foreach (var (name, value) in rule.Numbers)
        {
            if (name.Equals(word, StringComparison.OrdinalIgnoreCase)) return value;
        }

        return null;
    }

    /// <summary>The level the character is, as the system's rules read it (the level role, else the progression's or the multiclass rules' level field); null when the system names none.</summary>
    private int? CharacterLevel(IReadOnlyDictionary<string, object> sheet)
    {
        var key = system.FieldRoles.Level ?? Rules?.Progression?.LevelField ?? Rules?.Multiclass?.LevelField;
        if (string.IsNullOrEmpty(key)) return null;
        return YamlValues.GetInt(sheet, key) ?? (int)(ToDouble(system.ActorFields.FirstOrDefault(f => f.Key == key)?.DefaultValue) ?? 1);
    }

    /// <summary>The list that is the widest of the lists <paramref name="list"/> narrows (<see cref="ListRule.Within"/>, followed up): the lists that share one are one family, and a copy in any of them is a copy of the same entry.</summary>
    private string FamilyOf(ListRule list)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { list.Key };
        var current = list;
        while (current.Within != null && seen.Add(current.Within) && Rules!.Lists.FirstOrDefault(l => l.Key.Equals(current.Within, StringComparison.OrdinalIgnoreCase)) is { } wider) current = wider;
        return current.Key;
    }

    /// <summary>The cap an entry has for the lists of one family: what each of the family's lists reads from the entry's text, the lowest of them.</summary>
    private static CopyLimit? LimitIn(IEnumerable<ListRule> family, ContentEntry entry)
    {
        CopyLimit? found = null;
        foreach (var list in family)
        {
            if (list.RepeatableWhen is not { } rule || RepeatLimitOf(rule, entry) is not { } limit) continue;
            found = found == null ? limit : CopyLimit.Combine(found, limit);
        }

        return found;
    }

    /// <summary>Warns for an entry held more times than its text allows, or a copy taken before its level, and takes the entries whose cap is reached out of what the lists offer. Copies are counted over a family of lists
    /// (a list and the lists that narrow it), one copy for each pick, a granted pick included.</summary>
    private void EvaluateRepeatLimits(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules == null || Rules.Lists.All(l => l.RepeatableWhen is not { Limits.Count: > 0 })) return;
        var level = CharacterLevel(sheet);
        foreach (var family in Rules.Lists.GroupBy(FamilyOf, StringComparer.OrdinalIgnoreCase))
        {
            var lists = family.ToList();
            if (lists.All(l => l.RepeatableWhen is not { Limits.Count: > 0 })) continue;

            var held = lists.SelectMany(l => (result.ListPicks.GetValueOrDefault(l.Key) ?? Array.Empty<SheetPick>()).Select(p => (List: l, p.Entry)))
                .GroupBy(x => x.Entry.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (First: g.First(), Copies: g.Count()), StringComparer.OrdinalIgnoreCase);

            foreach (var (_, (first, copies)) in held)
            {
                if (LimitIn(lists, first.Entry) is not { } limit) continue;
                var most = limit.Max ?? int.MaxValue;
                if (copies > most)
                {
                    result.Warnings.Add(new RuleViolation(first.List.Key, $"{first.Entry.Name}: taken {copies} times; at most {most}.", RepeatCapKey, new object?[] { first.Entry, copies, most }));
                }

                if (!level.HasValue) continue;
                for (var copy = 2; copy <= Math.Min(copies, most); copy++)
                {
                    if (limit.EffectiveLevel(copy) is { } needed && level.Value < needed)
                    {
                        result.Warnings.Add(new RuleViolation(first.List.Key, $"{first.Entry.Name}: copy {copy} needs level {needed}.", RepeatLevelKey, new object?[] { first.Entry, copy, needed }));
                    }
                }
            }

            // What the picker offers: an entry whose copies are all the character's level allows is not offered again, in any list of the family.
            foreach (var list in lists)
            {
                if (!result.ListOptions.TryGetValue(list.Key, out var options)) continue;
                result.ListOptions[list.Key] = options.Where(c =>
                    !(held.TryGetValue(c.Id, out var h) && LimitIn(lists, c) is { } limit && h.Copies >= limit.AllowedAt(level))).ToList();
            }
        }
    }
}
