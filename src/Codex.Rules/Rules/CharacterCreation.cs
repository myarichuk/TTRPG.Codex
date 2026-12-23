using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>What a <see cref="CreationGap"/> is still missing.</summary>
public enum CreationGapKind
{
    /// <summary>A field with no entry picked (the class).</summary>
    Entry,

    /// <summary>A choice a feature leaves open, or a list with room for more picks.</summary>
    More,

    /// <summary>Point-buy points not spent.</summary>
    Points,

    /// <summary>Bonuses (a background's) not put on any attribute.</summary>
    Bonuses
}

/// <summary>Something a step of the guided creation still asks for: its name, how many are left, and the sheet key it is made under.</summary>
public sealed record CreationGap(CreationGapKind Kind, string Label, int Count, string Key);

/// <summary>
/// The guided creation of a character (<see cref="SystemDefinition.Creation"/>, or the sheet kind's own): which steps a sheet has, and what
/// each still asks for. It holds no rules of its own: everything is read from the sheet's evaluation, so the guide and the sheet cannot disagree.
/// </summary>
public static class CharacterCreation
{
    /// <summary>The steps for this sheet; empty when its system or kind declares none.</summary>
    public static IReadOnlyList<LayoutSection> StepsFor(SystemDefinition? system, IReadOnlyDictionary<string, object> sheet) =>
        system == null ? Array.Empty<LayoutSection>()
        : system.SheetKinds.Count > 0 ? SheetLayout.KindOf(system, sheet)?.Creation ?? new List<LayoutSection>()
        : system.Creation;

    /// <summary>What a step still asks for, in the order of its widgets.</summary>
    public static IReadOnlyList<CreationGap> Gaps(SystemDefinition system, LayoutSection step, IReadOnlyDictionary<string, object> sheet, SheetEvaluation evaluation)
    {
        var gaps = new List<CreationGap>();
        foreach (var widget in step.Widgets)
        {
            switch (widget.Widget.ToLowerInvariant())
            {
                case "entry" when string.IsNullOrEmpty(YamlValues.GetString(sheet, widget.Key ?? "")) && Offers(widget, sheet, evaluation):
                    gaps.Add(new CreationGap(CreationGapKind.Entry, system.ActorFields.FirstOrDefault(f => f.Key == widget.Key)?.Label ?? widget.Key ?? "", 1, widget.Key ?? ""));
                    break;
                case "choices":
                    // One the player's own ticks cover still waits to be confirmed.
                    gaps.AddRange(evaluation.PendingChoices.Where(c => Asks(system, sheet, widget, c))
                        .Select(c => new CreationGap(CreationGapKind.More, c.Label, Math.Max(c.Remaining, 1), c.Key)));
                    break;
                case "picks":
                    gaps.AddRange(ListsOf(system, widget, evaluation).Select(l => new CreationGap(CreationGapKind.More, l.Label, Room(l, evaluation), l.Key)).Where(g => g.Count > 0));
                    break;
                case "fields":
                    gaps.AddRange(system.ActorFields.Where(f => widget.Keys.Contains(f.Key))
                        .Select(f => new CreationGap(CreationGapKind.More, f.Label, (CountOf(f, evaluation) ?? 0) - YamlValues.GetStrings(sheet, f.Key).Count, f.Key)).Where(g => g.Count > 0));
                    break;
                case "skills" when evaluation.FirstLevelSkills is { Left: > 0 } training:
                    gaps.Add(new CreationGap(CreationGapKind.More, system.SheetRules?.Skills?.Label ?? "", training.Left, SkillsKey));
                    break;
                case "attributes":
                    gaps.AddRange(AttributeGaps(system, evaluation.Attributes));
                    break;
            }
        }

        // A feature that leaves several choices (a spell list, its cantrips, its spell) is said once, with all it asks for.
        return gaps.GroupBy(g => (g.Kind, g.Label)).Select(g => g.First() with { Count = g.Sum(x => x.Count) }).ToList();
    }

    /// <summary>The key the skills are marked and asked for under.</summary>
    public const string SkillsKey = "skills";

    /// <summary>Whether an <c>entry</c> widget has anything to ask: the rules may leave no entry for this character (a class with no subclasses), and then the step goes without it. One already picked always shows.</summary>
    public static bool Offers(LayoutWidget widget, IReadOnlyDictionary<string, object> sheet, SheetEvaluation evaluation) =>
        !string.IsNullOrEmpty(YamlValues.GetString(sheet, widget.Key ?? "")) || evaluation.AllowedOptions.GetValueOrDefault(widget.Key ?? "") is not { Count: 0 };

    /// <summary>How many entries a field asks for (<see cref="FieldDefinition.CountFrom"/>), as the sheet works it out; null when it does not say.</summary>
    public static int? CountOf(FieldDefinition field, SheetEvaluation evaluation) =>
        field.CountFrom is { } key && evaluation.Derived.GetValueOrDefault(key) is { } value ? (int)Convert.ToDouble(value, CultureInfo.InvariantCulture) : null;

    /// <summary>Sets a new character's attributes on the method its guide builds them by (<see cref="LayoutWidget.Method"/>), and says whether it did. A sheet past its first level, on another method, or with a
    /// number typed in is left as it is.</summary>
    public static bool Begin(SystemDefinition system, Dictionary<string, object> sheet)
    {
        if (system.SheetRules?.Attributes is not { } rules || StepsFor(system, sheet).SelectMany(s => s.Widgets).FirstOrDefault(w => w.Method != null)?.Method is not { } method) return false;
        if ((YamlValues.GetString(sheet, SheetRuleEngine.MethodKey) ?? rules.Default) != rules.Default || method == rules.Default) return false;
        if (YamlValues.GetInt(sheet, system.FieldRoles.Level ?? "level") > 1) return false;
        if (system.Attributes.Any(a => (YamlValues.GetInt(sheet, SheetRuleEngine.BasePrefix + a.Key) ?? YamlValues.GetInt(sheet, a.Key) ?? a.Default) != a.Default)) return false;
        sheet[SheetRuleEngine.MethodKey] = method;
        return true;
    }

    /// <summary>The lists a <c>picks</c> widget shows in a step: those it names (none: all) that this character may pick from or has picked in.</summary>
    public static IEnumerable<ListRule> ListsOf(SystemDefinition system, LayoutWidget widget, SheetEvaluation evaluation) =>
        (system.SheetRules?.Lists ?? new List<ListRule>())
        .Where(l => widget.Keys.Count == 0 || widget.Keys.Contains(l.Key))
        .Where(l => evaluation.ListLimits.GetValueOrDefault(l.Key) is null && evaluation.Slots.FirstOrDefault(s => s.List == l.Key) is { } slot
            // What a feature put in the list (the background's feat) uses no slot: with none earned there is nothing to pick.
            ? slot.Earned > 0 || slot.Used > 0 || evaluation.ListMissing.GetValueOrDefault(l.Key)?.Count > 0
            : HasPicks(l, evaluation) || (evaluation.ListLimits.GetValueOrDefault(l.Key) is { } limit ? limit > 0 : evaluation.ListOptions.GetValueOrDefault(l.Key)?.Count > 0));

    /// <summary>What a step offers for a list: its options, without the entries of a slot's list that are above the character's level (a level 13 feat).</summary>
    public static IReadOnlyList<ContentEntry> OptionsFor(SystemDefinition system, ListRule list, SheetEvaluation evaluation, int level)
    {
        var options = evaluation.ListOptions.GetValueOrDefault(list.Key) ?? Array.Empty<ContentEntry>();
        if (system.SheetRules?.Progression is not { } progression || progression.Slots.All(s => s.List != list.Key)) return options;
        return options.Where(o => o.Properties.GetValueOrDefault(progression.EntryLevelProperty) is not { } at
            || !double.TryParse(at.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var needed) || needed <= level).ToList();
    }

    private static bool HasPicks(ListRule list, SheetEvaluation evaluation) =>
        evaluation.ListPicks.GetValueOrDefault(list.Key)?.Count > 0 || evaluation.ListMissing.GetValueOrDefault(list.Key)?.Count > 0;

    /// <summary>Whether a <c>choices</c> widget asks for this choice: it is left by the entry in one of its fields, or it names no field and no
    /// other step asks for it.</summary>
    public static bool Asks(SystemDefinition system, IReadOnlyDictionary<string, object> sheet, LayoutWidget widget, PendingChoice choice)
    {
        bool From(string key) => system.ActorFields.FirstOrDefault(f => f.Key == key)?.TargetEntityType == choice.Feature.Source.Type
            && string.Equals(YamlValues.GetString(sheet, key), choice.Feature.Source.Id, StringComparison.OrdinalIgnoreCase);

        return widget.Keys.Count > 0
            ? widget.Keys.Any(From)
            : !StepsFor(system, sheet).SelectMany(s => s.Widgets).Where(w => w.Widget.Equals("choices", StringComparison.OrdinalIgnoreCase)).SelectMany(w => w.Keys).Any(From);
    }

    // How many more picks a list takes: up to its own limit, else up to what the level has earned for it.
    private static int Room(ListRule list, SheetEvaluation evaluation) =>
        evaluation.ListLimits.GetValueOrDefault(list.Key) is { } limit
            ? limit - (evaluation.ListPicks.GetValueOrDefault(list.Key)?.Count ?? 0)
            : evaluation.Slots.FirstOrDefault(s => s.List == list.Key)?.Left ?? 0;

    private static IEnumerable<CreationGap> AttributeGaps(SystemDefinition system, AttributeSummary? scores)
    {
        if (scores == null) yield break;
        if (scores.PointsBudget is { } budget && budget > scores.PointsSpent)
        {
            yield return new CreationGap(CreationGapKind.Points, "", budget - scores.PointsSpent, "attributes");
        }

        if (scores.EligibleBonusAttributes.Count > 0 && scores.Bonuses.Count == 0)
        {
            yield return new CreationGap(CreationGapKind.Bonuses, system.SheetRules?.Attributes?.Bonuses?.Label ?? "", 1, "attributes");
        }

        foreach (var source in scores.Boosts?.Sources ?? Array.Empty<BoostSourceSummary>())
        {
            var open = source.Slots.Count(s => s.Key != null && s.Picked == null);
            if (open > 0) yield return new CreationGap(CreationGapKind.More, source.Label, open, "boosts");
        }
    }
}
