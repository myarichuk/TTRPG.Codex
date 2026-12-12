using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Runtime;

/// <summary>Puts a degree on a roll that was made against a DC: the system's <c>dice.checkRoll</c> grades it (<see cref="SheetRolls.Grade"/>), so a roll
/// made off the table and one made at it say the same thing.</summary>
public static class CheckGrading
{
    /// <summary>Sets <see cref="RollLogEntry.Outcome"/> and <see cref="RollLogEntry.Mark"/> from the entry's total and check die when
    /// <paramref name="dc"/> is given and the system names a check roll. Otherwise the entry is left as it is.</summary>
    public static void Apply(RollLogEntry entry, SystemDefinition? system, IEntryResolver resolver, IReadOnlyDictionary<string, object>? sheet, int? dc)
    {
        if (dc is not { } target || system?.Dice.CheckRoll == null) return;
        int? natural = entry.CheckDieIndex is { } at && at >= 0 && at < entry.Kept.Count ? entry.Kept[at] : null;
        try
        {
            if (SheetRolls.Grade(system, resolver, sheet ?? new Dictionary<string, object>(), entry.Total, natural, target) is not { } grade) return;
            entry.Outcome = grade.Outcome;
            entry.Dc = target;
            entry.Mark = grade.Mark;
        }
        catch (Exception ex) when (ex is RollException or FormulaException or InvalidOperationException)
        {
            // A check roll that cannot be worked out is the system's to fix (the loader says so); the roll itself still stands.
        }
    }

    /// <summary>The mark the system's check roll gives its critical success (<c>mark: critical</c> on the outcome): what a critical effect waits for, so no outcome's name is read here.</summary>
    public const string CriticalMark = "critical";

    /// <summary>Puts the critical effect the roll's weapon had on <paramref name="entry"/> when the entry has been graded and is a critical success (<see cref="RollLogEntry.Mark"/>); any other degree, or a roll
    /// with no number it was against, takes nothing. Call it after <see cref="Apply"/>.</summary>
    public static void AttachEffect(RollLogEntry entry, RollLogEffect? effect)
    {
        entry.CriticalEffect = effect != null && entry.Outcome != null && entry.Mark == CriticalMark ? effect : null;
    }
}
