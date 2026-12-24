using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public enum DamageTraitKind
{
    Immunity,
    Weakness,
    Resistance
}

/// <summary>One row of a creature's immunities, weaknesses or resistances, in a system whose rows carry a number (<see cref="DamageTypeRules.Flat"/>).</summary>
/// <param name="Key">Names the row while the creature's sheet stays as it is; what the GM's tick sends back.</param>
/// <param name="Exception">The row's own words for when it does not hold ("except silver"); null for none.</param>
public sealed record DamageTrait(string Key, DamageTraitKind Kind, string Type, int Value, string? Exception);

/// <summary>
/// Which of a creature's immunities, weaknesses and resistances meet a blow. A row that names the damage's type, or a group that holds it
/// (<see cref="DamageTypeRules.Groups"/>), counts by itself. A row with an exception, or one that names something else than a type of damage (a
/// material, a trait), hangs on what dealt the blow: the table asks the GM (<see cref="Asked"/>) and counts what the GM says.
/// </summary>
public static class DamageTraits
{
    public static IReadOnlyList<DamageTrait> Of(DamageTypeRules? rules, IReadOnlyDictionary<string, object>? sheet)
    {
        if (rules is not { Flat: true } || sheet == null) return Array.Empty<DamageTrait>();
        return Rows(DamageTraitKind.Immunity, rules.ImmunitiesField).Concat(Rows(DamageTraitKind.Weakness, rules.VulnerabilitiesField)).Concat(Rows(DamageTraitKind.Resistance, rules.ResistancesField)).ToList();

        IEnumerable<DamageTrait> Rows(DamageTraitKind kind, string field)
        {
            if (sheet.GetValueOrDefault(field) is not System.Collections.IEnumerable rows || rows is string) yield break;
            var index = -1;
            foreach (var raw in rows)
            {
                index++;
                if (YamlValues.Normalize(raw) is not IDictionary<string, object> row || Text(row, "type") is not { } type) continue;
                yield return new DamageTrait($"{kind}:{index}", kind, type, (int)(YamlValues.ToNumber(row.TryGetValue("value", out var value) ? value : null) ?? 0), Text(row, "exception"));
            }
        }

        static string? Text(IDictionary<string, object> row, string key) => row.TryGetValue(key, out var value) && value?.ToString()?.Trim() is { Length: > 0 } text ? text : null;
    }

    /// <summary>The rows the GM is asked about for a blow of these types: those whose exception may hold, and those that name no type of damage. An immunity of the
    /// second kind is to a condition, not to damage, so it is not asked.</summary>
    public static IReadOnlyList<DamageTrait> Asked(DamageTypeRules? rules, IReadOnlyDictionary<string, object>? sheet, IEnumerable<string?> types)
    {
        var dealt = types.OfType<string>().ToList();
        return Of(rules, sheet).Where(t => IsType(rules!, t.Type)
            ? t.Exception != null && dealt.Any(type => Meets(rules!, t, type))
            : t.Kind != DamageTraitKind.Immunity && t.Value > 0).ToList();
    }

    /// <summary>What the GM's tick starts as: a row that holds but for its exception does, unless the exception names the very type dealt ("except slashing"). A material
    /// or a trait does not.</summary>
    public static bool Usual(DamageTypeRules rules, DamageTrait trait, IEnumerable<string?> types) =>
        IsType(rules, trait.Type) && types.OfType<string>().Any(type => Meets(rules, trait, type) && !Excepts(trait, type));

    /// <summary>The rows that count against one part of a blow. <paramref name="counted"/> are the keys of the rows the GM says hold; <paramref name="first"/> is false for
    /// the further types of a blow of <paramref name="several"/>, which a material or a trait does not count against again.</summary>
    internal static IEnumerable<DamageTrait> Against(DamageTypeRules rules, IReadOnlyDictionary<string, object> sheet, string type, IReadOnlyCollection<string>? counted, bool first, bool several)
    {
        return Of(rules, sheet).Where(t => IsType(rules, t.Type)
            ? Meets(rules, t, type) && (t.Exception == null || (Said(t) && !(several && Excepts(t, type))))
            : first && t.Kind != DamageTraitKind.Immunity && Said(t));

        bool Said(DamageTrait trait) => counted?.Contains(trait.Key) == true;
    }

    private static bool IsType(DamageTypeRules rules, string word) => Has(rules.Types, word) || rules.Groups.Keys.Contains(word, StringComparer.OrdinalIgnoreCase);

    private static bool Meets(DamageTypeRules rules, DamageTrait trait, string type) =>
        string.Equals(trait.Type, type, StringComparison.OrdinalIgnoreCase) || rules.Groups.Any(g => string.Equals(g.Key, trait.Type, StringComparison.OrdinalIgnoreCase) && Has(g.Value, type));

    private static bool Excepts(DamageTrait trait, string type) => trait.Exception != null && Regex.IsMatch(trait.Exception, $@"\b{Regex.Escape(type)}\b", RegexOptions.IgnoreCase);

    private static bool Has(IEnumerable<string> words, string word) => words.Contains(word, StringComparer.OrdinalIgnoreCase);
}
