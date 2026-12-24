using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>One carried item: its place in the sheet's raw list, the entry it names and what the sheet says about it.</summary>
public sealed record InventoryItem(int Index, string Raw, ContentEntry Entry, int Quantity, bool Equipped);

/// <summary>What one character level adds to maximum hit points.</summary>
public sealed record HitPointLevel(int Level, string ClassName, int Die, int Base, bool IsRolled, int Modifier, int Gain, int Extra = 0);

/// <summary>Maximum hit points as the rules work them out. <see cref="Active"/> is false in manual mode
/// or while no class with a hit die is chosen: the sheet's own number stands.</summary>
/// <param name="Granted">What features add on top of the levels, each with its source (already in <paramref name="Max"/>).</param>
public sealed record HitPointSummary(string Mode, bool Active, int Max, int Modifier, IReadOnlyList<HitPointLevel> Levels, int LevelExtra = 0, string? ExtraSource = null,
    IReadOnlyList<GrantedModifier>? Granted = null, int Once = 0, string? OnceSource = null);

/// <summary>One contribution to armor class. <see cref="Kind"/> says what it is (body, dex, unarmored, defense, bonus, misc) so the UI words it in
/// the reader's language; <see cref="Entry"/> is the item, class or feat behind it, whose name the UI shows translated.</summary>
public sealed record ArmorClassLine(string Kind, string Label, int Value, ContentEntry? Entry = null, int? DexCap = null)
{
    /// <summary>The English line, for logs and tests.</summary>
    public override string ToString() => Kind switch
    {
        "dex" => $"Dexterity: {(Value >= 0 ? "+" : "")}{Value}{(DexCap is > 0 ? $" (limited to +{DexCap})" : string.Empty)}",
        "bonus" or "misc" or "rank" => $"{Label}: {(Value >= 0 ? "+" : "")}{Value}",
        _ => $"{Label}: {Value}"
    };
}

/// <summary>Armor class as the rules work it out, with a line per contribution for display.</summary>
/// <param name="ShieldRaised">The system raises shields (<see cref="ArmorClassRules.ShieldRaisedEffect"/>), a shield is equipped and the effect is held. Whether the
/// shield's own line counts is another matter: a bigger bonus of the same type can win.</param>
/// <param name="ShieldWhenRaised">With the same setting and a shield equipped but not raised: what raising it would give. It is not in <paramref name="Parts"/>
/// and not in the total.</param>
public sealed record ArmorClassSummary(string Mode, bool Active, int Total, IReadOnlyList<ArmorClassLine> Parts, bool ShieldRaised = false, ArmorClassLine? ShieldWhenRaised = null)
{
    /// <summary>The equipped shield's wear, on a system whose shields block (<see cref="ArmorClassRules.Block"/>); null without one.</summary>
    public ShieldState? Shield { get; init; }

    /// <summary>The creature can block a blow now: the shield is raised and whole enough, and it has the feature.</summary>
    public bool CanBlock { get; init; }

    public IReadOnlyList<string> Lines => Parts.Select(p => p.ToString()).ToList();

    /// <summary>A shield is equipped on a system that raises shields: the table may offer the action, and the sheet says which state it is in.</summary>
    public bool ShieldRaisable => ShieldRaised || ShieldWhenRaised != null;
}

public sealed partial class SheetRuleEngine
{
    private static readonly Regex HitDie = new(@"^\s*[dD]?(?<sides>\d+)\s*$", RegexOptions.Compiled);

    // ---- Inventory ----

    private void EvaluateInventory(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules?.Inventory is not { } rules) return;

        var raw = RawList(sheet, rules.Key);
        for (var index = 0; index < raw.Count; index++)
        {
            var (id, choices) = ParsePick(raw[index]);
            var entry = rules.Types.Select(type => resolver.Resolve(type, id)).FirstOrDefault(e => e != null);
            if (entry == null)
            {
                result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: \"{id}\" is not in the Library.", "Actor.Rule.NotInLibrary", new object?[] { rules.Label, id }));
                continue;
            }

            var quantity = choices.TryGetValue(rules.QuantityChoice, out var q) ? Math.Max(q, 1) : 1;
            var equipped = choices.TryGetValue(rules.EquippedChoice, out var e) && e > 0;
            result.Inventory.Add(new InventoryItem(index, raw[index], entry, quantity, equipped));
            CheckRunes(rules, entry, choices, result);
        }

        // What it all weighs, and how much the character can carry (F24). The limits' formulas read the attribute totals (boosts and increases included), as the
        // armor strength check does, so they are right on a sheet no recompute has written the totals onto.
        // A campaign that switched off the carried weight (HouseRules.CarriedWeight) has no total, no limits and no warning.
        var tracked = TracksCarried;
        result.TracksCarried = tracked;
        result.CarriedWeight = tracked ? CarriedWeightOf(rules, result.Inventory, sheet, result.Warnings) : 0;
        // A system that names neither a text weight nor an encumbrance limit (srd5e) reads the sheet as stored, exactly as before.
        var limits = rules.Weight != null || rules.Encumbered != null ? WithAttributeTotals(sheet) : sheet;
        if (tracked && rules.Encumbered is { Above.Length: > 0 } encumbrance)
        {
            try
            {
                result.EncumberedAbove = ScaledLimit(rules, limits, EvaluateFormula(limits, FormulaContext(limits), encumbrance.Above));
            }
            catch (Exception)
            {
                result.Warnings.Add(FormulaError(rules.Key, $"{rules.Label} encumbrance"));
            }
        }

        // A creature that prints modifiers has no Strength score to work a load out from.
        if (tracked && !string.IsNullOrWhiteSpace(rules.Capacity) && !PrintsModifiers(sheet))
        {
            try
            {
                result.CarryingCapacity = ScaledLimit(rules, limits, EvaluateFormula(limits, WithDerived(FormulaContext(limits), result), rules.Capacity));
            }
            catch (Exception)
            {
                result.Warnings.Add(FormulaError(rules.Key, $"{rules.Label} capacity"));
            }

            if (result.CarryingCapacity is { } capacity && result.CarriedWeight > capacity)
            {
                result.Warnings.Add(new RuleViolation(rules.Key, $"{rules.Label}: carrying {result.CarriedWeight:0.##} of the {capacity} you can carry.", "Actor.Rule.OverCapacity",
                    new object?[] { rules.Label, result.CarriedWeight, capacity }));
            }
        }

        if (Rules.ArmorClass is { } armor)
        {
            var worn = result.Inventory.Where(i => i.Equipped).ToList();
            if (worn.Count(i => IsBodyArmor(i.Entry, armor)) > 1)
            {
                result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: only one suit of armor can be worn at a time.", "Actor.Rule.OneArmor", new object?[] { rules.Label }));
            }

            if (worn.Count(i => IsShield(i.Entry, armor)) > 1)
            {
                result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: only one shield can be carried in hand.", "Actor.Rule.OneShield", new object?[] { rules.Label }));
            }
        }
    }

    /// <summary>The names a limit's formula reads, with the derived values as they are after the features' modifiers.</summary>
    private static Dictionary<string, double> WithDerived(Dictionary<string, double> values, SheetEvaluation result)
    {
        foreach (var (key, value) in result.Derived)
        {
            if (IsIdentifier(key) && YamlValues.ToNumber(value) is { } number) values.TryAdd(key, number);
        }

        return values;
    }

    /// <summary>The sheet value for an item with its quantity and equipped state, ready to store in the list.</summary>
    public static string FormatItem(InventoryRules rules, string id, int quantity, bool equipped)
    {
        var choices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (quantity > 1) choices[rules.QuantityChoice] = quantity;
        if (equipped) choices[rules.EquippedChoice] = 1;
        return FormatPick(id, choices);
    }

    // ---- Hit points ----

    /// <summary>The hit die's sides from text like "d10" (null when it isn't one).</summary>
    public static int? ParseHitDie(object? value) =>
        value != null && HitDie.Match(value.ToString() ?? string.Empty) is { Success: true } m
        && int.TryParse(m.Groups["sides"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sides) && sides > 0
            ? sides
            : null;

    /// <summary>The sheet's classes with their levels: the multiclass views when the system has them, else the one class.</summary>
    private List<ClassLevel> SheetClasses(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, string classField, string levelField)
    {
        if (Rules?.Multiclass != null) return result.Classes;

        var id = YamlValues.GetString(sheet, classField);
        if (string.IsNullOrEmpty(id)) return new List<ClassLevel>();
        var type = system.ActorFields.FirstOrDefault(f => f.Key == classField)?.TargetEntityType;
        var field = system.ActorFields.FirstOrDefault(f => f.Key == levelField);
        var level = YamlValues.GetInt(sheet, levelField) ?? (int)(ToDouble(field?.DefaultValue) ?? 1);
        return new List<ClassLevel> { new(id, type == null ? null : resolver.Resolve(type, id), Math.Max(level, 1), true) };
    }

    private int ModifierOf(IReadOnlyDictionary<string, object> sheet, string attributeKey)
    {
        var attribute = system.Attributes.FirstOrDefault(a => a.Key.Equals(attributeKey, StringComparison.OrdinalIgnoreCase));
        if (attribute == null) return 0;
        attribute = OnSheet(attribute, sheet);
        return attribute.ModifierFor(YamlValues.GetInt(sheet, attribute.Key) ?? attribute.Default) ?? 0;
    }

    private void EvaluateHitPoints(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules?.HitPoints is not { } rules) return;

        var flat = !string.IsNullOrEmpty(rules.FlatProperty);
        // Without hit dice there is nothing to type in by default: a sheet that names no mode follows the rules.
        var requested = (YamlValues.GetString(sheet, rules.ModeKey) ?? (flat ? rules.Default : "manual")).ToLowerInvariant();
        var mode = requested == "manual" ? "manual" : rules.Modes.Contains(requested) ? requested : rules.Default;
        if (flat && mode == "rolled") mode = "average"; // a number per level has no die to roll
        var modifier = ModifierOf(sheet, rules.Attribute);
        var rolls = RawList(sheet, rules.RollsKey).Select(r => int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).ToList();

        // A species can add to every level (Dwarven Toughness).
        var extraEntry = rules.PerLevelBonus == null ? null : ReferencedEntry(rules.PerLevelBonus.Field, sheet);
        var extra = extraEntry == null ? 0 : (int)(ToDouble(extraEntry.Properties.GetValueOrDefault(rules.PerLevelBonus!.Property)) ?? 0);
        var levels = new List<HitPointLevel>();
        var number = 0;
        foreach (var cls in SheetClasses(sheet, result, rules.ClassField, rules.LevelField))
        {
            if (flat)
            {
                // Hit points a level gives are a number of the class entry itself: no die, no roll.
                var perLevel = cls.Entry != null && cls.Entry.Properties.TryGetValue(rules.FlatProperty!, out var given) ? ToDouble(given) : null;
                if (perLevel == null && cls.Entry != null)
                {
                    result.Warnings.Add(new RuleViolation(rules.Key, $"{cls.Entry.Name} has no hit points per level, so its levels add no hit points.", "Actor.Rule.NoHitPointsPerLevel", new object?[] { cls.Entry }));
                }

                for (var i = 0; i < cls.Level; i++)
                {
                    number++;
                    if (perLevel == null) continue;
                    var flatBase = (int)perLevel.Value;
                    levels.Add(new HitPointLevel(number, cls.Entry!.Name, 0, flatBase, false, modifier, Math.Max(flatBase + modifier + extra, rules.MinimumPerLevel), extra));
                }

                continue;
            }

            var die = cls.Entry != null && cls.Entry.Properties.TryGetValue(rules.DieProperty, out var raw) ? ParseHitDie(raw) : null;
            if (die == null && cls.Entry != null)
            {
                // A homebrew class with no hit die (or one like "big") used to add nothing without a word (F24).
                result.Warnings.Add(new RuleViolation(rules.Key, $"{cls.Entry.Name} has no hit die, so its levels add no hit points.", "Actor.Rule.NoHitDie", new object?[] { cls.Entry }));
            }

            for (var i = 0; i < cls.Level; i++)
            {
                number++;
                if (die == null) continue;
                var rolled = false;
                int baseValue;
                if (number == 1)
                {
                    baseValue = rules.FirstLevelGain(die.Value);
                }
                else if (mode == "rolled" && number - 2 < rolls.Count && rolls[number - 2] > 0)
                {
                    baseValue = Math.Clamp(rolls[number - 2], 1, die.Value);
                    rolled = true;
                }
                else
                {
                    baseValue = rules.AverageOf(die.Value);
                }

                levels.Add(new HitPointLevel(number, cls.Entry!.Name, die.Value, baseValue, rolled, modifier, Math.Max(baseValue + modifier + extra, rules.MinimumPerLevel), extra));
            }
        }

        // What an entry adds once (an ancestry's hit points), when the class gives a number per level.
        var onceEntry = flat && levels.Count > 0 && rules.Once != null ? ReferencedEntry(rules.Once.Field, sheet) : null;
        var once = onceEntry == null ? 0 : (int)(ToDouble(onceEntry.Properties.GetValueOrDefault(rules.Once!.Property)) ?? 0);
        var fromLevels = levels.Sum(l => l.Gain) + once;
        var granted = new List<GrantedModifier>();
        var max = result.Pending.TryGetValue(rules.Key, out var pending) && levels.Count > 0 ? Math.Max(WithModifiers(fromLevels, pending, rules.Key, granted), 1) : fromLevels;
        result.Granted.AddRange(granted);
        result.HitPoints = new HitPointSummary(mode, mode != "manual" && levels.Count > 0, max, modifier, levels, extra, extra != 0 ? extraEntry!.Name : null, granted,
            once, once != 0 ? onceEntry!.Name : null);
    }

    /// <summary>
    /// Writes the computed maximum hit points to the sheet and keeps current hit points in step: a
    /// character whose maximum grows gains the difference (a level up arrives healthy), one whose
    /// maximum shrinks loses the same amount (never below 0), and a fresh character starts at full health.
    /// </summary>
    public void ApplyHitPoints(Dictionary<string, object> sheet, SheetEvaluation evaluation)
    {
        if (Rules?.HitPoints is not { } rules || evaluation.HitPoints is not { Active: true } summary) return;

        var previousMax = YamlValues.GetInt(sheet, rules.Key);
        var current = YamlValues.GetInt(sheet, rules.CurrentKey);
        sheet[rules.Key] = (long)summary.Max;
        var next = previousMax == null || current == null ? summary.Max : current.Value + (summary.Max - previousMax.Value);
        sheet[rules.CurrentKey] = (long)Math.Clamp(next, 0, summary.Max);
    }

    // ---- Armor class ----

    public static bool IsBodyArmor(ContentEntry entry, ArmorClassRules rules) => ToDouble(Property(entry, rules.BaseProperty)).HasValue;

    public static bool IsShield(ContentEntry entry, ArmorClassRules rules) =>
        string.Equals(Property(entry, rules.TypeProperty)?.ToString(), rules.ShieldType, StringComparison.OrdinalIgnoreCase);

    private static object? Property(ContentEntry entry, string key) => entry.Properties.TryGetValue(key, out var value) ? value : null;

    private void EvaluateArmorClass(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules?.ArmorClass is not { } rules) return;

        var requested = (YamlValues.GetString(sheet, rules.ModeKey) ?? "manual").ToLowerInvariant();
        var mode = requested == "auto" ? "auto" : "manual";
        var values = FormulaContext(sheet);

        // On the primitives (overhaul step 6): typed modifiers on armor class, stacked by ModifierStacking. The base is the best
        // of its candidates (worn armor; else Unarmored Defense, each class's defense, or 10 + Dexterity); the rest are untyped and
        // add up. A line per modifier that counts, in this order.
        // A broken shield is as good as none: it gives nothing and cannot be raised.
        var shield = result.Inventory.Where(i => i.Equipped).Select(i => ShieldOf(i, rules)).FirstOrDefault(s => s != null);
        var worn = result.Inventory.Where(i => i.Equipped && ShieldOf(i, rules) is not { Broken: true }).Select(i => i.Entry).ToList();
        var body = worn.Where(e => IsBodyArmor(e, rules)).OrderByDescending(e => ToDouble(Property(e, rules.BaseProperty))).FirstOrDefault();
        var shielded = worn.Any(e => IsShield(e, rules));
        var dex = ModifierOf(sheet, rules.DexAttribute);
        var candidates = new List<(string Type, double Amount, ArmorClassLine Line)>();

        if (body != null)
        {
            var baseValue = (int)ToDouble(Property(body, rules.BaseProperty))!.Value;
            var cap = ToDouble(Property(body, rules.DexCapProperty));
            var dexPart = !cap.HasValue ? dex
                : rules.DexCapLimitsOnlyBonus ? Math.Min(dex, (int)Math.Max(0, cap.Value)) // a maximum of the bonus: a negative modifier still counts
                : cap.Value <= 0 ? 0 : Math.Min(dex, (int)cap.Value);
            candidates.Add((BaseType, baseValue, new ArmorClassLine("body", body.Name, baseValue, body)));
            // Shown at +0 while uncapped, so a reader sees Dexterity was counted; left out when the armor allows none.
            if (dexPart != 0 || !cap.HasValue)
            {
                var label = system.Attributes.FirstOrDefault(a => a.Key.Equals(rules.DexAttribute, StringComparison.OrdinalIgnoreCase))?.Label ?? rules.DexAttribute;
                candidates.Add((Untyped, dexPart, new ArmorClassLine("dex", label, dexPart, null, cap is > 0 ? (int)cap.Value : null)));
            }
        }
        else
        {
            var bases = 0;
            try
            {
                var unarmored = EvaluateFormula(sheet, values, rules.Unarmored);
                candidates.Add((BaseType, unarmored, new ArmorClassLine("unarmored", "Unarmored", (int)unarmored)));
                bases++;
            }
            catch (Exception)
            {
                result.Warnings.Add(FormulaError(rules.Key, "Armor Class"));
            }

            foreach (var cls in SheetClasses(sheet, result, Rules.HitPoints?.ClassField ?? system.FieldRoles.Class ?? string.Empty, Rules.HitPoints?.LevelField ?? system.FieldRoles.Level ?? string.Empty))
            {
                if (cls.Entry == null || !cls.Entry.Properties.TryGetValue(rules.ClassFormulaProperty, out var formula) || string.IsNullOrWhiteSpace(formula?.ToString())) continue;
                var shieldAllowed = !cls.Entry.Properties.TryGetValue(rules.ClassShieldProperty, out var allows) || allows is not (false or "false" or "False");
                if (shielded && !shieldAllowed) continue;
                try
                {
                    var defense = EvaluateFormula(sheet, values, formula!.ToString()!);
                    candidates.Add((BaseType, defense, new ArmorClassLine("defense", $"{cls.Entry.Name} defense", (int)defense, cls.Entry)));
                    bases++;
                }
                catch (Exception)
                {
                    result.Warnings.Add(FormulaError(rules.Key, $"{cls.Entry.Name} defense"));
                }
            }

            if (bases == 0) candidates.Add((BaseType, 10 + dex, new ArmorClassLine("unarmored", "Unarmored", 10 + dex)));
        }

        // A shield's bonus counts while the system's raised effect is held (when it names one), and is of the type the system gives it. The gate is the item being
        // a shield, not the bonus property, which any item may carry. A shield that is not raised leaves a line saying what raising it would give, outside the total.
        var raised = rules.ShieldRaisedEffect != null && SheetConditions.Holding(system, sheet).Any(h => string.Equals(h.Name, rules.ShieldRaisedEffect, StringComparison.OrdinalIgnoreCase));
        var shieldType = string.IsNullOrWhiteSpace(rules.ShieldBonusType) ? Untyped : rules.ShieldBonusType;
        ArmorClassLine? whenRaised = null;
        foreach (var entry in worn)
        {
            var bonus = ToDouble(Property(entry, rules.BonusProperty));
            if (!bonus.HasValue || bonus.Value == 0) continue;
            var line = new ArmorClassLine("bonus", entry.Name, (int)bonus.Value, entry);
            if (!IsShield(entry, rules))
            {
                candidates.Add((Untyped, (long)bonus.Value, line));
                continue;
            }

            if (rules.ShieldRaisedEffect == null || raised) candidates.Add((shieldType, (long)bonus.Value, line));
            else whenRaised ??= line with { Kind = ShieldWhenRaisedKind };
        }

        foreach (var listKey in rules.BonusLists)
        {
            foreach (var pick in result.ListPicks.GetValueOrDefault(listKey) ?? Array.Empty<SheetPick>())
            {
                var bonus = ToDouble(Property(pick.Entry, rules.BonusProperty));
                if (!bonus.HasValue || bonus.Value == 0) continue;
                if ((Property(pick.Entry, rules.RequiresArmorProperty) is true or "true" or "True") && body == null) continue;
                candidates.Add((Untyped, (long)bonus.Value, new ArmorClassLine("bonus", pick.Entry.Name, (int)bonus.Value, pick.Entry)));
            }
        }

        // The rank in what is worn (a ranked list's value): the worn body armor's category, or the unarmored key. An untrained or unlisted key adds nothing.
        if (rules.Rank is { } lookup && result.Ranked.TryGetValue(lookup.List, out var rankScores))
        {
            var category = body == null ? lookup.Unarmored : Property(body, lookup.Property)?.ToString();
            if (body != null && string.IsNullOrEmpty(category))
            {
                result.Warnings.Add(new RuleViolation(rules.Key, $"{body.Name} has no {lookup.Property}, so no armor rank counts while it is worn.", "Actor.Rule.NoArmorCategory", new object?[] { body, lookup.Property }));
            }

            if (!string.IsNullOrEmpty(category)
                && rankScores.FirstOrDefault(s => s.Key.Equals(category, StringComparison.OrdinalIgnoreCase)) is { Rank: > 0 } score)
            {
                var listLabel = Rules.Ranked.FirstOrDefault(l => l.Key.Equals(lookup.List, StringComparison.OrdinalIgnoreCase))?.Label is { Length: > 0 } named ? named : lookup.List;
                candidates.Add((Untyped, score.RankBonus, new ArmorClassLine("rank", $"{listLabel} ({score.RankLabel})", score.RankBonus)));
            }
        }

        // What features grant: a type the system stacks as best is another base to choose from, the rest add up.
        foreach (var (feature, type, amount) in result.Pending.GetValueOrDefault(rules.Key) ?? new())
        {
            var isBase = IsBestType(type);
            if (isBase && body != null) continue; // a feature's own defense, like a class's, is for the unarmored
            candidates.Add((isBase ? BaseType : type ?? Untyped, amount, new ArmorClassLine(isBase ? "defense" : "bonus", feature.Name, amount)));
        }

        var misc = YamlValues.GetInt(sheet, rules.MiscField) ?? 0;
        if (misc != 0) candidates.Add((Untyped, misc, new ArmorClassLine("misc", "Other bonuses", misc)));

        var stacked = ModifierStacking.Stack(candidates.Select(c => (c.Type, c.Amount, c.Line)), system.ModifierTypes, ArmorClassTypes);
        var total = (long)stacked.Where(s => s.Counted).Sum(s => s.Amount);
        var lines = stacked.Where(s => s.Counted).Select(s => s.Item).ToList();

        result.ArmorClass = new ArmorClassSummary(mode, mode == "auto", (int)total, lines, rules.ShieldRaisedEffect != null && shielded && raised, whenRaised)
        {
            Shield = shield,
            CanBlock = raised && shield is { Broken: false }
                && (rules.Block!.From.Count == 0 || rules.Block.From.Any(from => result.Features.Any(f => IsNamedFeature(f, from.Feature, from.Source))))
        };
    }

    /// <summary>Writes the computed armor class to the sheet while the sheet follows the rules.</summary>
    public void ApplyArmorClass(Dictionary<string, object> sheet, SheetEvaluation evaluation)
    {
        if (Rules?.ArmorClass is not { } rules || evaluation.ArmorClass is not { Active: true } summary) return;
        sheet[rules.Key] = (long)summary.Total;
    }

    /// <summary>Armor class's modifier types: the base is the best of its candidates, whatever a system says of its other types.</summary>
    public const string BaseType = "base";

    private const string Untyped = "untyped";

    /// <summary>The <see cref="ArmorClassLine.Kind"/> of the line that says what a shield not yet raised would give (<see cref="ArmorClassSummary.ShieldWhenRaised"/>).</summary>
    public const string ShieldWhenRaisedKind = "shield-when-raised";

    private static readonly IReadOnlyDictionary<string, string> ArmorClassTypes = new Dictionary<string, string> { [BaseType] = ModifierStacking.Best };

    private static string Signed(int value) => value >= 0 ? "+" + value : value.ToString(CultureInfo.InvariantCulture);
}
