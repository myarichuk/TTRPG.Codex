using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Web.Components.Shared;

/// <summary>A valued condition as a stepper draws it: the name the rules know it by, the pool and sheet key its value lives under, and its highest value.</summary>
public sealed record ValuedCondition(string Name, string Key, int? Max);

/// <summary>A condition or spell effect that holds, for a list: the rules' name, its value when it has one (null for an unvalued one), the conditions that bring
/// it (<see cref="From"/>: empty for one that only the sheet or the table holds), and whether it is held on its own (<see cref="Listed"/>): one that is not
/// has no remove button, since it ends when its source does. <see cref="Derived"/> is one the sheet's own numbers bring (carried Bulk over the limit): it
/// is not listed and has no source condition, so it says where it comes from in words and has no remove button. <see cref="Waived"/> is a derived one the GM set
/// aside on this sheet: it brings nothing, is still drawn (marked, so everyone sees it is set aside and not gone) and the GM may lift it. <see cref="Reason"/> is the
/// GM's reason for the waive, or, for a condition set by hand, the reason it was set for.</summary>
public sealed record ConditionLine(string Name, int? Value, IReadOnlyList<string>? From = null, bool Listed = true, bool Derived = false, bool Waived = false, string? Reason = null)
{
    /// <summary>Whether another condition brings it (the line says "from" those); a derived line is told apart by <see cref="Derived"/>, not by this.</summary>
    public bool Implied => !Listed && !Derived && From is { Count: > 0 };

    /// <summary>Whether a table's read-only list shows this line beside the stored statuses: one another condition brings, or one the sheet's numbers bring.</summary>
    public bool ShownBeside => Implied || Derived;
}

/// <summary>One entry of the condition picker: what is typed (the name in the reader's language), what the list says beside it, whether it is a spell effect, and whether it is one
/// of the campaign's own conditions (<see cref="Campaign"/>).</summary>
public sealed record PickOption(string Name, string Shown, string Value, bool SpellEffect, bool Campaign = false);

/// <summary>
/// What the table and the sheet page show about conditions (docs/SHEET_CONDITIONS_DESIGN.md, "Sheet and table"): the valued conditions of a system
/// for the stepper, the conditions that hold for a read-only list, and the picker's entries. Plain data in and out, so each is tested without a page.
/// </summary>
public static class ConditionLines
{
    /// <summary>Every valued condition of the system, with its highest value worked out on <paramref name="sheet"/> (the live view, so a formula reads what
    /// the table holds now). Exhaustion declared only in <c>vitals.exhaustion</c>, with no <c>conditionEffects</c> entry, is still a stepper.</summary>
    public static IReadOnlyList<ValuedCondition> Valued(SystemDefinition? system, IReadOnlyDictionary<string, object>? sheet)
    {
        var found = new List<ValuedCondition>();
        if (system == null) return found;
        var engine = new SheetRuleEngine(system, NullEntryResolver.Instance);
        var live = sheet ?? new Dictionary<string, object>();
        foreach (var (name, key, _) in SheetConditions.Valued(system)) found.Add(new ValuedCondition(name, key, engine.ConditionMax(name, live)));
        if (system.Vitals?.Exhaustion is { } exhaustion && !found.Any(v => v.Key == exhaustion.Key))
        {
            found.Insert(0, new ValuedCondition(exhaustion.Condition ?? "Exhaustion", exhaustion.Key, exhaustion.MaxLevel));
        }

        return found;
    }

    /// <summary>The conditions and effects that hold on <paramref name="sheet"/> (<see cref="SheetConditions.Of"/>), each with its value when it has one.
    /// A valued one that is above 0 is listed once, under the name the system writes it by.</summary>
    public static IReadOnlyList<ConditionLine> Holding(SystemDefinition system, IReadOnlyDictionary<string, object> sheet, IReadOnlyDictionary<string, string>? statusReasons = null)
    {
        var valued = Valued(system, null).ToDictionary(v => v.Name, v => v.Key, StringComparer.OrdinalIgnoreCase);
        var lines = new List<ConditionLine>();
        // The one list that asks for a waived condition too: it is drawn, marked, and brings nothing (the effects read Holding without it).
        foreach (var held in SheetConditions.Holding(system, sheet, includeWaived: true))
        {
            int? value = valued.ContainsKey(held.Name) ? (int)held.Value : null;
            // A table status keeps its reason on the effect (statusReasons, by effect id); a condition on the sheet or a valued one, in the sheet's reasons.
            var reason = held.Waived ? held.WaiveReason
                : held.Listed ? SheetConditions.ReasonOf(sheet, held.Name) ?? (statusReasons != null && statusReasons.TryGetValue(held.Name, out var onEffect) ? onEffect : null)
                : null;
            lines.Add(new ConditionLine(held.Name, value, held.From, held.Listed, held.Derived, held.Waived, reason));
        }

        // Exhaustion held only by vitals.exhaustion (no conditionEffects entry) is not in Of; its level in the sheet is its record.
        foreach (var v in Valued(system, null).Where(v => !lines.Any(l => string.Equals(l.Name, v.Name, StringComparison.OrdinalIgnoreCase))))
        {
            if (YamlValues.ToNumber(sheet.GetValueOrDefault(v.Key)) is { } level && level > 0) lines.Add(new ConditionLine(v.Name, (int)level));
        }

        return lines;
    }

    /// <summary>Each valued condition the creature holds on its own, with its level as held: the table's pool, or what another condition brings when that is
    /// higher (Shaken stored at 1 and held at 3 by Dread reads 3). One that is only brought by another is not here: it shows as that condition's line.
    /// <paramref name="live"/> is the live sheet (<see cref="SheetConditions.LiveView"/>); <paramref name="pool"/> reads a pool by key.</summary>
    public static IReadOnlyList<(ValuedCondition Condition, int Level, IReadOnlyList<string> From)> HeldLevels(SystemDefinition? system, IReadOnlyDictionary<string, object> live, Func<string, int?> pool)
    {
        var levels = new List<(ValuedCondition, int, IReadOnlyList<string>)>();
        if (system == null) return levels;
        var lines = SheetConditions.Holding(system, live);
        foreach (var valued in Valued(system, null))
        {
            var held = lines.FirstOrDefault(h => h.Listed && string.Equals(h.Name, valued.Name, StringComparison.OrdinalIgnoreCase));
            var level = Math.Max(pool(valued.Key) ?? 0, held == null ? 0 : (int)held.Value);
            // Raised above its own number by another condition: it says which.
            if (level > 0) levels.Add((valued, level, held != null && level > (pool(valued.Key) ?? 0) ? held.From : Array.Empty<string>()));
        }

        return levels;
    }

    /// <summary>The picker's entries: the system's conditions (and its concentration condition), then its spell effects as their own group, then the campaign's own
    /// conditions (<see cref="SystemDefinition.CampaignConditions"/>) as a third. A datalist has no groups, so an effect or a campaign condition says so in its <c>label</c>;
    /// a valued condition that holds says its value there too. <paramref name="values"/> is the creature's value of each valued condition by key (0 when absent).
    /// <paramref name="group"/> is the spell effects' group name in the reader's language, <paramref name="campaignGroup"/> the campaign conditions'.</summary>
    public static IReadOnlyList<PickOption> Options(SystemDefinition? system, IReadOnlyDictionary<string, int>? values, string group, Func<string, int, string> withValue, string? campaignGroup = null)
    {
        var options = new List<PickOption>();
        if (system == null) return options;
        var valued = Valued(system, null).ToDictionary(v => v.Name, v => v.Key, StringComparer.OrdinalIgnoreCase);
        var campaign = system.CampaignConditions.Select(c => c.Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var conditions = system.Conditions
            .Concat(system.Vitals?.Concentration is { } concentration ? new[] { concentration.Condition } : Array.Empty<string>())
            .Concat(valued.Keys.Where(k => !system.Effects.Contains(k, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(c => !system.Effects.Contains(c, StringComparer.OrdinalIgnoreCase) && !campaign.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        void Add(string name, string? label, bool effect, bool own)
        {
            var shown = system.DisplayCondition(name);
            var level = valued.TryGetValue(name, out var key) ? values?.GetValueOrDefault(key) ?? 0 : 0;
            var text = level > 0 ? withValue(shown, level) : shown;
            options.Add(new PickOption(name, shown, label != null ? $"{text} ({label})" : text, effect, own));
        }

        foreach (var name in conditions) Add(name, null, false, false);
        foreach (var name in system.Effects.Distinct(StringComparer.OrdinalIgnoreCase)) Add(name, group, true, false);
        foreach (var name in campaign) Add(name, campaignGroup, false, true);
        return options;
    }

    private static List<string> KnownNames(SystemDefinition system) =>
        system.Conditions.Concat(system.Effects).Concat(system.ConditionEffects.Keys).Concat(system.CampaignConditions.Select(c => c.Name))
            .Concat(system.Vitals?.Concentration is { } concentration ? new[] { concentration.Condition } : Array.Empty<string>())
            .Concat(system.Vitals?.Exhaustion?.Condition is { } exhaustion ? new[] { exhaustion } : Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The rules' name for what was typed: a name as the system writes it, or one as the reader's language writes it (a name from the picker),
    /// matched without regard to case. Anything else is returned as typed, trimmed.</summary>
    public static string Canonical(SystemDefinition? system, string typed)
    {
        var text = typed.Trim();
        if (system == null || text.Length == 0) return text;
        var known = KnownNames(system);
        if (known.FirstOrDefault(k => string.Equals(k, text, StringComparison.OrdinalIgnoreCase)) is { } direct) return direct;
        return known.FirstOrDefault(k => string.Equals(system.DisplayCondition(k), text, StringComparison.CurrentCultureIgnoreCase)) ?? text;
    }

    /// <summary>Whether what was typed names a condition, spell effect or campaign condition of the system (<see cref="Canonical"/> finds it), as the rules' name or the
    /// reader's. Blank text names nothing. A free-text mark (one the GM just makes up) is not known: it changes nothing on the sheet.</summary>
    public static bool Known(SystemDefinition? system, string typed)
    {
        var text = typed.Trim();
        if (system == null || text.Length == 0) return false;
        return KnownNames(system).Any(k => string.Equals(k, text, StringComparison.OrdinalIgnoreCase) || string.Equals(system.DisplayCondition(k), text, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The valued condition of this name (without regard to case), or null when it has no value.</summary>
    public static ValuedCondition? ValuedNamed(SystemDefinition? system, IReadOnlyDictionary<string, object>? sheet, string name) =>
        Valued(system, sheet).FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
}
