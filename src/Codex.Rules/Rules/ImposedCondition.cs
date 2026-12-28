using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A condition that a hit, a failed save or a feature's use puts on its target (an entry's <c>use.conditions</c>, a feature's <c>imposes.conditions</c>):
/// <c>{ name, value, rounds, repeatSave, on }</c>, or the name alone. The table offers it to the GM, who confirms it for each target; nothing puts it on by itself.</summary>
/// <param name="Name">The condition or effect as the system writes it.</param>
/// <param name="Value">For a condition with a value (frightened 2): how much. 1 for any other.</param>
/// <param name="Rounds">How many of the target's own turns it lasts; 0 lasts until it is removed.</param>
/// <param name="RepeatSave">The target may repeat the save to end it (the table's button to break free of the condition).</param>
/// <param name="On">The value by outcome (<c>{ success: 1, failure: 2 }</c>), where a passed save gives some too or a worse failure gives more; 0 is none. An outcome left out: none when passed, <paramref name="Value"/> when failed.</param>
/// <param name="RoundsOn">The rounds by outcome (<c>rounds: { success: 1, failure: 10 }</c>); one left out lasts <paramref name="Rounds"/>.</param>
public sealed record ImposedCondition(string Name, int Value = 1, int Rounds = 0, bool RepeatSave = false, Dictionary<string, int>? On = null, Dictionary<string, int>? RoundsOn = null)
{
    /// <summary>The one outcome after which <see cref="RepeatSave"/> holds (<c>repeatSave: failure</c>: a critical failure gives no more saves); null: any.</summary>
    public string? RepeatAfter { get; init; }

    /// <summary>Whether the target may repeat the save after that outcome.</summary>
    public bool RepeatsAfter(string? outcome) => RepeatSave && (RepeatAfter == null || outcome == null || RepeatAfter == outcome);

    /// <summary>Reads a <c>conditions</c> list; what names no condition or effect of the system is left out.</summary>
    public static List<ImposedCondition> Read(SystemDefinition system, object? value)
    {
        var read = new List<ImposedCondition>();
        foreach (var item in Items(value))
        {
            var map = item as IDictionary<string, object>;
            if (Named(system, (map?.TryGetValue("name", out var named) == true ? named : map == null ? item : null)?.ToString()) is not { } name) continue;
            object? Cell(string key) => map?.TryGetValue(key, out var cell) == true ? cell : null;
            read.Add(new ImposedCondition(name, Math.Max(Whole(Cell("value")) ?? 1, 1), Math.Max(Whole(Cell("rounds")) ?? 0, 0), Cell("repeatSave") is true or string { Length: > 0 }, ByOutcome(Cell("on")), ByOutcome(Cell("rounds")))
            {
                RepeatAfter = Cell("repeatSave") as string
            });
        }

        return read;
    }

    /// <summary>The names in a <c>conditions</c> list that the system has no condition or effect for.</summary>
    public static IEnumerable<string> Unknown(SystemDefinition system, object? value) =>
        Items(value).Select(item => item is IDictionary<string, object> map ? map.TryGetValue("name", out var name) ? name?.ToString() : null : item?.ToString())
            .Where(name => Named(system, name) == null).Select(name => name ?? string.Empty);

    /// <summary>How much of it a target takes for a save's outcome; 0 is none of it.</summary>
    public int OfSave(string outcome, bool passed) => On?.TryGetValue(outcome, out var much) == true ? much : passed ? 0 : Value;

    /// <summary>How much of it a hit gives, which <see cref="On"/> may say by <see cref="LastingDamage.Hit"/> and <see cref="LastingDamage.CriticalHit"/>.</summary>
    public int OfHit(bool critical) => On?.TryGetValue(critical ? LastingDamage.CriticalHit : LastingDamage.Hit, out var much) == true ? much : Value;

    /// <summary>How many rounds it lasts after that outcome; 0 is until it is removed.</summary>
    public int RoundsOf(string? outcome) => outcome != null && RoundsOn?.TryGetValue(outcome, out var rounds) == true ? rounds : Rounds;

    private static string? Named(SystemDefinition system, string? name) => string.IsNullOrWhiteSpace(name) ? null
        : system.Conditions.Concat(system.Effects).Concat(system.ConditionEffects.Keys).FirstOrDefault(c => c.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<object?> Items(object? value) => value switch
    {
        null => Array.Empty<object?>(),
        string or IDictionary<string, object> => new[] { value },
        IEnumerable<object> many => many,
        _ => Array.Empty<object?>()
    };

    private static Dictionary<string, int>? ByOutcome(object? value) => value is IDictionary<string, object> map ? map.ToDictionary(m => m.Key, m => Math.Max(Whole(m.Value) ?? 0, 0)) : null;

    private static int? Whole(object? value) => value is IDictionary<string, object> ? null
        : int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ? whole : null;
}

/// <summary>What a feature's use does to its targets (<c>imposes: { save, dc, conditions }</c>), as its data states it: the attribute they save with, and the number to reach as a formula, and the conditions as <see cref="ImposedCondition.Read"/> reads them.</summary>
public sealed record FeatureImposes(string? Save, string? Dc, object Conditions);

/// <summary>The same, with the number worked out for the sheet.</summary>
public sealed record ImposedOnUse(string? Save, int? SaveDc, IReadOnlyList<ImposedCondition> Conditions);
