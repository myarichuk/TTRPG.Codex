using System.Text;
using System.Text.Json;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// What a system's table does by itself, for every character, homebrew ones too: what happens at zero hit points, concentration, rests, the outcomes of a roll, the penalty
/// for repeated attacks, points spent on a roll, what each condition does and when a script acts. A writer of homebrew (the world builder's model) reads it so that an ability
/// neither repeats a rule nor promises to change one that no homebrew reaches. All of it is read from system.yaml; a script is only named by its event, since what it does is code.
/// </summary>
public static class SystemRuleText
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The rules as text, a line each, or null when the system declares none.</summary>
    public static string? Describe(SystemDefinition system)
    {
        var lines = Vitals(system).Concat(Rolls(system)).Concat(Tracks(system)).Concat(Moments(system)).Concat(Conditions(system)).ToList();
        if (lines.Count == 0) return null;
        return "Rules the table runs by itself, for homebrew characters too. Do not write an ability that repeats one. An ability changes one of these numbers only through a modifier target " +
               "that homebrew_fields lists; any other change to them is text the game master applies.\n" + string.Join('\n', lines.Select(l => "- " + l));
    }

    private static IEnumerable<string> Vitals(SystemDefinition system)
    {
        if (system.Vitals is not { } vitals) yield break;
        if (vitals.Down is { } down)
        {
            yield return $"At 0 hit points: a player character is {down.Condition}{(down.NonPlayersDieAtZero ? $", any other creature is {down.DeadCondition}" : "")}." +
                         (down.InstantDeathAtMax ? $" Damage left over at 0 that equals the maximum: {down.DeadCondition}." : "");
        }

        if (vitals.DeathSaves is { } saves)
        {
            yield return $"Death saves: {saves.Die}, {saves.SuccessOn} or more succeeds; {saves.SuccessesToStabilize} successes: {vitals.Down?.StableCondition ?? "stable"}, " +
                         $"{saves.FailuresToDie} failures: {vitals.Down?.DeadCondition ?? "dead"}." +
                         (saves.CriticalSuccess is { } best ? $" A natural {best} brings the character back up." : "") +
                         (saves.CriticalFailure is { } worst ? $" A natural {worst} counts as two failures." : "");
        }

        if (vitals.Concentration is { } focus)
            yield return $"Concentration: {focus.Condition}; damage asks for a {focus.SaveAttribute} save against half of it, at least {focus.MinimumDc}.";
        if (vitals.Exhaustion is { Condition: { } tired } exhaustion) yield return $"{tired}: levels 1 to {exhaustion.MaxLevel}; the last one kills.";
        foreach (var rest in vitals.Rests)
        {
            var does = new List<string>();
            if (rest.Restores.Count > 0) does.Add("fills " + string.Join(", ", rest.Restores));
            if (rest.Clears.Count > 0) does.Add("empties " + string.Join(", ", rest.Clears));
            if (rest.SpendHitDice) does.Add("hit dice may be spent to heal");
            if (rest.HitDiceRegain != "none") does.Add($"hit dice back: {rest.HitDiceRegain}");
            if (rest.ClearsConditions.Count > 0) does.Add("ends " + string.Join(", ", rest.ClearsConditions));
            yield return $"{rest.Name}: {(does.Count > 0 ? string.Join("; ", does) + "; " : "")}counters that name it refill.";
        }
    }

    private static IEnumerable<string> Rolls(SystemDefinition system)
    {
        if (system.Rolls.FirstOrDefault(r => r.Key == system.Dice.CheckRoll) is { Outcomes.Count: > 0 } check)
        {
            yield return $"A check, save or attack ends in one of: {string.Join(", ", check.Outcomes.Select(o => o.Name))}. The table works it out." +
                         (system.Dice.SaveDamage.Count > 0 ? $" Part of the damage a save leaves when the entry says half: {JsonSerializer.Serialize(system.Dice.SaveDamage, Json)}, all of it otherwise." : "");
        }

        if (system.Dice.CriticalDice is { } dice) yield return $"A critical hit rolls the damage dice {dice} times.";
        if (system.Dice.CriticalDamage is { } times) yield return $"A critical hit multiplies the damage by {times}.";
        if (system.SheetRules?.MultipleAttack is { Penalties.Count: > 0 } repeated)
        {
            // A variant that needs a feature belongs to that feature, by name: no homebrew can have it.
            yield return $"What the first, second and later attacks of a turn add to the roll: {string.Join(", ", repeated.Penalties)}" +
                         string.Concat(repeated.Variants.Where(v => v.Feature == null && v.Has.Length > 0).Select(v => $"; with \"{v.Has}\" in {v.Property}: {string.Join(", ", v.Penalties)}")) +
                         (repeated.OutOfTurn != null ? "; none outside the creature's own turn." : ".");
        }
    }

    private static IEnumerable<string> Tracks(SystemDefinition system)
    {
        // A track is a number of the sheet, no pool: a feature's "spends" does not reach it. Hit points and the like are tracks of nobody's spending and are left out.
        var spent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Spent(string track, string how)
        {
            if (!spent.TryGetValue(track, out var ways)) spent[track] = ways = new List<string>();
            if (!ways.Contains(how)) ways.Add(how);
        }

        foreach (var spend in system.RollSpends.Where(s => s.Spend != null))
            Spent(spend.Spend!.Track, $"{spend.Label} (after a roll, costs {(spend.Spend.By == "ask" ? "as many as the player likes" : spend.Spend.By)})");
        foreach (var source in system.SheetRules?.Actions ?? new List<ActionSource>())
        {
            if (source.SpendsPool is not { } pool || system.Resources.Any(r => r.Key == pool.Key)) continue;
            var lists = source.Lists.Select(k => system.SheetRules!.Lists.FirstOrDefault(l => l.Key == k)?.Label ?? k);
            Spent(pool.Key, $"{source.Label} from {string.Join(", ", lists)} (costs {pool.Amount})");
        }

        foreach (var (key, ways) in spent)
        {
            var track = system.SheetKinds.SelectMany(k => k.Tracks).FirstOrDefault(t => t.Key == key);
            yield return $"\"{key}\" ({track?.Label ?? key}{(track?.Max is { } max && max.All(char.IsDigit) ? $", at most {max}" : "")}) is no pool: no ability's \"spends\" can draw on it. What spends it: {string.Join("; ", ways)}.";
        }
    }

    private static IEnumerable<string> Moments(SystemDefinition system)
    {
        // The party's moments refill counters; a creature's own is a button on its sheet.
        var shared = system.Moments.Where(m => m.Scope == "party").ToList();
        if (shared.Count > 0) yield return $"Moments beside the rests, which a counter may refill on: {string.Join(", ", shared.Select(m => $"\"{m.Key}\" ({m.Label})"))}.";
        foreach (var moment in system.Moments.Where(m => m.Scope != "party"))
            yield return $"Button \"{moment.Label}\"{(moment.While is { } held ? $", while {held}" : "")}{(moment.Note is { Length: > 0 } note ? $": {note}" : "")}.";

        var scripts = system.Events.Where(e => IsScript(e.Value)).Select(e => e.Key).ToList();
        foreach (var (name, handlers) in system.Events.Where(e => !scripts.Contains(e.Key))) yield return $"On {name}: {JsonSerializer.Serialize(handlers, Json)}.";
        if (scripts.Count > 0)
            yield return $"The game's own script also acts on: {string.Join(", ", scripts)}. The Library's rules and conditions say what happens then.";
    }

    private static bool IsScript(object? handler) => handler is System.Collections.IDictionary map ? map.Contains("script") : handler is IEnumerable<object> list && list.Any(IsScript);

    private static IEnumerable<string> Conditions(SystemDefinition system)
    {
        // A campaign's own conditions are in conditionEffects too; those are the campaign's, and named the same way.
        var names = system.Conditions.Concat(system.Effects).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) yield break;
        var plain = names.Where(n => !system.ConditionEffects.ContainsKey(n)).ToList();
        var acting = names.Where(system.ConditionEffects.ContainsKey).Select(n => $"{n} ({Effect(system.ConditionEffects[n])})");
        yield return "Conditions, named in an ability's text by these names; the game master or the player puts one on a creature, an ability never does it by itself. What the sheet counts for each: " +
                     string.Join("; ", acting) + (plain.Count > 0 ? $". Only text: {string.Join(", ", plain)}" : "") + ".";
    }

    private static string Effect(ConditionEffectDefinition effect)
    {
        var parts = new List<string>();
        if (effect.Value is { } value) parts.Add("has a value" + (value.Decrease is { } less ? $", {less.By} less on {less.On}" : ""));
        // Modifiers of one amount are one part: "-value to armorClass, save.dex".
        parts.AddRange(effect.Modifiers.GroupBy(m => (m.Amount, m.Type, Ticked: m.OptIn != null))
            .Select(g => $"{g.Key.Amount}{(g.Key.Type is { } type ? " " + type : "")} to {string.Join(", ", g.Select(m => m.Target))}{(g.Key.Ticked ? " when ticked" : "")}"));
        if (effect.Implies.Count > 0) parts.Add("brings " + string.Join(", ", effect.Implies.Select(i => i.Condition + (i.Value is { } much ? " " + much : ""))));
        if (effect.Damage is { } damage) parts.Add($"deals its damage each turn until a flat check of {damage.FlatCheck}");
        if (effect.FlatCheck is { } check) parts.Add($"flat check {check.Dc}{(check.AddValue ? " + value" : "")}{(check.By == "others" ? " for others" : "")}");
        return parts.Count == 0 ? "text" : string.Join("; ", parts);
    }
}
