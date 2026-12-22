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
                case "entry" when string.IsNullOrEmpty(YamlValues.GetString(sheet, widget.Key ?? "")):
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
                case "attributes":
                    gaps.AddRange(AttributeGaps(system, evaluation.Attributes));
                    break;
            }
        }

        // A feature that leaves several choices (a spell list, its cantrips, its spell) is said once, with all it asks for.
        return gaps.GroupBy(g => (g.Kind, g.Label)).Select(g => g.First() with { Count = g.Sum(x => x.Count) }).ToList();
    }

    /// <summary>The lists a <c>picks</c> widget shows in a step: those it names (none: all) that this character may pick from or has picked in.</summary>
    public static IEnumerable<ListRule> ListsOf(SystemDefinition system, LayoutWidget widget, SheetEvaluation evaluation) =>
        (system.SheetRules?.Lists ?? new List<ListRule>())
        .Where(l => widget.Keys.Count == 0 || widget.Keys.Contains(l.Key))
        .Where(l => HasPicks(l, evaluation)
            || ((evaluation.ListLimits.GetValueOrDefault(l.Key) ?? evaluation.Slots.FirstOrDefault(s => s.List == l.Key)?.Earned) is { } limit
                ? limit > 0
                : evaluation.ListOptions.GetValueOrDefault(l.Key)?.Count > 0));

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
