using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>What part of the damage a saving throw leaves. The words are the content's (<c>use.onSave</c> of a spell, <c>onSave</c> of a hazard); the numbers by degree are the system's
/// (<see cref="DiceConventions.SaveDamage"/>).</summary>
public static class SaveDamage
{
    public const string Half = "half";
    public const string None = "none";

    /// <summary>The part of the damage taken: 0, 0.5, 1 or whatever the system names for <paramref name="outcome"/>. All of it when <paramref name="onSave"/> does not say.</summary>
    public static double Factor(SystemDefinition? system, string? onSave, string? outcome, bool passed)
    {
        if (string.Equals(onSave, None, StringComparison.OrdinalIgnoreCase)) return passed ? 0 : 1;
        if (!string.Equals(onSave, Half, StringComparison.OrdinalIgnoreCase)) return 1;
        return outcome != null && system?.Dice.SaveDamage.TryGetValue(outcome, out var part) == true ? part : passed ? 0.5 : 1;
    }

    /// <summary>Halves are rounded down.</summary>
    public static int Of(int amount, double factor) => (int)Math.Floor(amount * factor);
}
