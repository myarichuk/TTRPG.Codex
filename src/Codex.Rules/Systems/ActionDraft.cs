using System.Globalization;
using System.Text.RegularExpressions;

namespace Codex.Rules.Systems;

public enum ActionKind { Attack, Save, Spell, Other }

/// <summary>
/// A creature's action as the action builder asks for it, and the stat block text it becomes. The text is worded so that <see cref="PrintedRolls"/> reads
/// every roll back off it: that is how a built action gets its buttons.
/// </summary>
public sealed partial class ActionDraft
{
    public static readonly IReadOnlyList<string> DamageTypes = new[]
    {
        "acid", "bludgeoning", "cold", "fire", "force", "lightning", "necrotic", "piercing", "poison", "psychic", "radiant", "slashing", "thunder"
    };

    /// <summary>How often an action can be used, as a stat block prints it after the name; empty for any time.</summary>
    public static readonly IReadOnlyList<string> Limits = new[] { "", "Recharge 4–6", "Recharge 5–6", "Recharge 6", "1/Day", "2/Day", "3/Day" };

    public ActionKind Kind { get; set; } = ActionKind.Attack;
    public string Name { get; set; } = string.Empty;
    public string Limit { get; set; } = string.Empty;

    public bool Ranged { get; set; }
    /// <summary>The reach or range in feet ("5", "80/320").</summary>
    public string Distance { get; set; } = "5";
    public int Bonus { get; set; }

    /// <summary>The attribute the target saves with, in the text's words ("Dexterity").</summary>
    public string SaveWith { get; set; } = "Dexterity";
    public int Dc { get; set; } = 10;
    /// <summary>Who has to save ("each creature in a 30-foot Cone").</summary>
    public string Area { get; set; } = string.Empty;
    public bool Half { get; set; } = true;

    public string Damage { get; set; } = string.Empty;
    public string DamageType { get; set; } = "slashing";
    public string ExtraDamage { get; set; } = string.Empty;
    public string ExtraType { get; set; } = "fire";

    /// <summary>What else happens on a hit or a failed save, or the whole text of an action of another kind.</summary>
    public string Effect { get; set; } = string.Empty;

    public string Spell { get; set; } = string.Empty;
    /// <summary>What the spell asks for: an attack roll, a save, or neither (<see cref="ActionKind.Other"/>).</summary>
    public ActionKind SpellRolls { get; set; } = ActionKind.Other;

    /// <summary>The kind of roll the action makes: a spell's own, else its kind.</summary>
    public ActionKind Rolls => Kind == ActionKind.Spell ? SpellRolls : Kind;

    /// <summary>Dice a damage box takes: "2d6", "2d6 + 4". Empty is an action without that damage.</summary>
    public static bool IsDice(string? dice) => string.IsNullOrWhiteSpace(dice) || DiceShape().Match(dice.Trim()) is { Success: true } m && Count(m) is >= 1 and <= 99 && Sides(m) is >= 2 and <= 100;

    public bool DiceAreRight => Rolls == ActionKind.Other || (IsDice(Damage) && IsDice(ExtraDamage));

    public string Title => Limit.Length == 0 ? Name.Trim() : $"{Name.Trim()} ({Limit})";

    public string Text
    {
        get
        {
            var parts = new List<string>();
            if (Kind == ActionKind.Spell && Spell.Trim().Length > 0) parts.Add($"The creature casts *{Spell.Trim()}*.");
            var damage = string.Join(" plus ", new[] { Printed(Damage, DamageType), Printed(ExtraDamage, ExtraType) }.Where(d => d.Length > 0));
            if (Rolls == ActionKind.Attack)
            {
                var distance = Distance.Trim().Length == 0 ? string.Empty : $", {(Ranged ? "range" : "reach")} {Distance.Trim()} ft";
                parts.Add($"{(Ranged ? "Ranged" : "Melee")} Attack Roll: {Bonus.ToString("+0;-0;+0", CultureInfo.InvariantCulture)}{distance}.");
                if (damage.Length > 0) parts.Add($"Hit: {damage}.");
                Add(parts, Effect, damage.Length > 0 ? string.Empty : "Hit: ");
            }
            else if (Rolls == ActionKind.Save)
            {
                parts.Add(Area.Trim().Length == 0 ? $"{SaveWith} Saving Throw: DC {Dc}." : $"{SaveWith} Saving Throw: DC {Dc}, {Area.Trim().TrimEnd('.')}.");
                if (damage.Length > 0) parts.Add($"Failure: {damage}.");
                Add(parts, Effect, damage.Length > 0 ? string.Empty : "Failure: ");
                if (Half && damage.Length > 0) parts.Add("Success: Half damage.");
            }
            else
            {
                Add(parts, Effect, string.Empty);
            }

            return string.Join(" ", parts);
        }
    }

    private static void Add(List<string> parts, string text, string lead)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        parts.Add(lead + text + (char.IsPunctuation(text[^1]) ? string.Empty : "."));
    }

    /// <summary>"2d6+4" of slashing as a stat block prints it: "11 (2d6 + 4) Slashing damage".</summary>
    private static string Printed(string dice, string type)
    {
        if (string.IsNullOrWhiteSpace(dice) || !IsDice(dice)) return string.Empty;
        var match = DiceShape().Match(dice.Trim());
        var modifier = match.Groups["m"] is { Success: true } m ? int.Parse(m.Value.Replace(" ", string.Empty), CultureInfo.InvariantCulture) : 0;
        var average = Math.Max(1, Count(match) * (Sides(match) + 1) / 2 + modifier);
        var shown = $"{Count(match)}d{Sides(match)}" + (modifier == 0 ? string.Empty : modifier > 0 ? $" + {modifier}" : $" - {-modifier}");
        var word = type.Trim().Length == 0 ? string.Empty : char.ToUpperInvariant(type.Trim()[0]) + type.Trim()[1..] + " ";
        return $"{average} ({shown}) {word}damage";
    }

    private static int Count(Match match) => int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
    private static int Sides(Match match) => int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<n>[0-9]{1,3})\s*[dD]\s*(?<s>[0-9]{1,3})(?:\s*(?<m>[+-]\s*[0-9]{1,3}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex DiceShape();
}
