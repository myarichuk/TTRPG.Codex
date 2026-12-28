using Codex.Plugin.Abstractions;
using Codex.Localization;
using Codex.Rules;

namespace Codex.Web.Components.Shared;

/// <summary>How a condition that a hit, a failed save or a use offers (<see cref="ImposedCondition"/>) is said to a reader: "Paralyzed (10 rounds)", "Frightened 1–3".</summary>
public static class ImposedWords
{
    public static string Say(Localizer L, SystemDefinition? system, ImposedCondition condition)
    {
        var name = system?.DisplayCondition(condition.Name) ?? condition.Name;
        if (HasValue(system, condition))
        {
            var values = (condition.On?.Values.Where(v => v > 0) ?? Array.Empty<int>()).DefaultIfEmpty(condition.Value).ToList();
            name += " " + (values.Min() == values.Max() ? values.Max().ToString() : Bidi.Ltr($"{values.Min()}–{values.Max()}"));
        }

        return condition.Rounds > 0 ? $"{name} ({L["Count.Rounds", condition.Rounds]})" : name;
    }

    /// <summary>All of them, by commas.</summary>
    public static string Say(Localizer L, SystemDefinition? system, IEnumerable<ImposedCondition> conditions) => string.Join(", ", conditions.Select(c => Say(L, system, c)));

    /// <summary>Whether the system counts the condition by a value (frightened 2), which a creature then has at least that much of.</summary>
    public static bool HasValue(SystemDefinition? system, ImposedCondition condition) => system != null && SheetConditions.EffectOf(system, condition.Name)?.Effect.Value != null;
}
