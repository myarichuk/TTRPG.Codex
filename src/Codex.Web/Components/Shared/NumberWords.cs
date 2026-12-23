using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Services;

namespace Codex.Web.Components.Shared;

/// <summary>
/// How a number of the sheet was worked out, as the lines of its tooltip (<see cref="NumberTip"/>): what the number is, when the system says
/// (<see cref="DerivedField.Description"/>), the formula with this sheet's numbers in it, and a line per feature that changed it. The rule engine
/// did the sum; this only words it. Null when there is nothing to say beyond the number itself, so no empty tooltip is offered.
/// </summary>
public sealed class NumberWords(Localizer l, SystemDefinition system, SheetEvaluation evaluation, IReadOnlyDictionary<string, object> sheet, IContentRegistry registry, RollBonusNames names)
{
    /// <summary>A value the system derives with a formula.</summary>
    public string? Derived(DerivedField field)
    {
        // A creature's block may print the number, and then no formula made it.
        var printed = CreatureSheets.TypeOf(system, sheet)?.Fields.Any(f => f.Key == field.Key) == true && YamlValues.GetInt(sheet, field.Key) != null;
        var given = Given(field.Key);
        string? working = null;
        if (!printed && evaluation.DerivedInputs.TryGetValue(field.Key, out var inputs))
        {
            // A plain number ("20") is worth a line only as what a feature started from.
            if (inputs.Count > 0) working = Bidi.Ltr(Formula(system, field, inputs, sheet));
            else if (given.Count > 0) working = l["Actor.Why.StartsAt", field.Formula];
        }

        return Lines(given.Prepend(working).Prepend(field.Description));
    }

    /// <summary>A score of a general ranked list the system publishes (perception, a class DC).</summary>
    public string? Ranked(RankedListRule list, string key)
    {
        if (!evaluation.Ranked.TryGetValue(list.Key, out var scores) || scores.FirstOrDefault(s => s.Key == key) is not { Printed: false } score) return null;
        return Lines(Given(key)
            .Prepend(score.RankBonus == 0 ? null : l["Actor.Features.Adds", score.RankLabel ?? l["Actor.Why.Rank"], Signed(score.RankBonus)])
            .Prepend(l["Actor.Features.Adds", Attribute(score.Attribute), Signed(score.Bonus - (int)list.Base - score.RankBonus)])
            .Prepend(list.Base == 0 ? null : l["Actor.Why.StartsAt", list.Base]));
    }

    /// <summary>Armor class from the equipment and class, or that it was typed in.</summary>
    public string? ArmorClass(ArmorClassRules rules) =>
        evaluation.ArmorClass is { Active: true } worked ? Lines(worked.Parts.Select(p => ArmorLine(l, registry, system, rules, p))) : l["Actor.Hp.ModeManual"];

    /// <summary>Maximum hit points: what each class's levels gave, and what was added on top.</summary>
    public string? HitPoints()
    {
        if (evaluation.HitPoints is not { Active: true } hp) return null;
        var lines = hp.Levels.GroupBy(x => x.ClassName).Select(g => (string?)l["Actor.Why.Levels", g.Key, g.Count(), g.Sum(x => x.Gain)]).ToList();
        if (hp.Once != 0) lines.Add(l["Actor.Features.Adds", names.Source(hp.OnceSource ?? string.Empty), Signed(hp.Once)]);
        lines.AddRange((hp.Granted ?? []).Where(g => g.Counted).Select(Line));
        return Lines(lines.Prepend(l["Actor.Hp.Max"]));
    }

    /// <summary>A field the player fills in and features change (speed).</summary>
    public string? Field(string key) => Lines(Given(key));

    public string SpellSaveDc(SpellcastingScore casting)
    {
        var proficiency = system.SheetRules?.Skills?.BonusKey is { } key && YamlValues.ToNumber(evaluation.Derived.GetValueOrDefault(key)) is { } bonus ? (int)bonus : 0;
        return l["Actor.Skills.SumDc", casting.SaveDc - casting.AttackBonus, Signed(proficiency), Attribute(casting.Attribute), Signed(casting.AttackBonus - proficiency)];
    }

    /// <summary>One part of armor class: "Chain Mail: 16", "Dexterity: +2 (limited to +2)".</summary>
    public static string ArmorLine(Localizer l, IContentRegistry registry, SystemDefinition? system, ArmorClassRules rules, ArmorClassLine line)
    {
        var name = line.Entry == null ? line.Label : registry.Name(line.Entry, l.Culture.Name);
        var dexterity = system?.Attributes.FirstOrDefault(a => a.Key.Equals(rules.DexAttribute, StringComparison.OrdinalIgnoreCase))?.Label ?? line.Label;
        return line.Kind switch
        {
            "dex" when line.DexCap.HasValue => l["Actor.Ac.DexCapped", Signed(line.Value), line.DexCap, dexterity],
            "dex" => l["Actor.Ac.Dex", Signed(line.Value), dexterity],
            "misc" => $"{l["Actor.Ac.Other"]}: {Signed(line.Value)}",
            "bonus" or "rank" => $"{name}: {Signed(line.Value)}",
            "unarmored" => $"{l["Actor.Ac.Unarmored"]}: {Bidi.Ltr(line.Value.ToString())}",
            "defense" => $"{l["Actor.Ac.Defense", name]}: {Bidi.Ltr(line.Value.ToString())}",
            _ => $"{name}: {Bidi.Ltr(line.Value.ToString())}"
        };
    }

    /// <summary>The system's formula with this sheet's numbers in it.</summary>
    public static string Formula(SystemDefinition system, DerivedField field, IReadOnlyDictionary<string, double> inputs, IReadOnlyDictionary<string, object> sheet) =>
        FormulaWorking.Write(field.Formula, inputs, key => system.Attributes.FirstOrDefault(a => a.Key == key)?.Abbreviation, SheetRuleEngine.PrintsModifiers(sheet) || system.Attributes.Any(a => a.IsModifier));

    private List<string?> Given(string key) => evaluation.Granted.Where(g => g.Counted && g.Target == key).Select(Line).ToList();

    private string? Line(GrantedModifier granted)
    {
        var rule = ModifierStacking.RuleOf(system.ModifierTypes ?? new ModifierTypesDefinition(), granted.Type);
        var name = names.Source(granted.Feature.Name);
        return ModifierStacking.IsCeiling(rule) ? l["Actor.Features.AtMost", name, granted.Amount]
            : ModifierStacking.IsFloor(rule) ? l["Actor.Features.AtLeast", name, granted.Amount]
            : l["Actor.Features.Adds", name, Signed(granted.Amount)];
    }

    private string Attribute(string key) => system.Attributes.FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Abbreviation ?? key.ToUpperInvariant();

    private static string Signed(int value) => Bidi.Ltr(value >= 0 ? "+" + value : value.ToString());

    private static string? Lines(IEnumerable<string?> lines) => string.Join('\n', lines.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } text ? text : null;
}
