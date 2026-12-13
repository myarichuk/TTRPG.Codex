using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    /// <summary>The message key of the warning that a source's critical effect entry could not be found.</summary>
    public const string CriticalEffectMissingKey = "Actor.Rule.CriticalEffectMissing";

    // ---- Critical effects (ActionSource.CriticalEffects): what a Strike's weapon group does on a critical success, for the sheet that is allowed it ----
    //
    // For each entry of an action the system's `from` items are tried: the sheet must have the item's feature (a class row at its level, a picked feat), the item's restrictions must hold (level, the
    // rank the action worked out), and the entry must be selected by it. Any one item that holds gives the effect. The line of the effect is read from the content entry the system names, at run time.
    // Several items that hold are one effect: an item with no condition makes the effect unconditional, otherwise the conditions of all of them are kept, each once. Nothing is applied to the sheet.

    /// <summary>The critical effect of one entry of <paramref name="source"/>, or null when the sheet has none for it. <paramref name="rankIndex"/> is the rank the action worked out for the entry (raises
    /// included), <paramref name="dice"/> the damage the Strike really rolls (after the rune dice), for a widening's die limit; <paramref name="level"/> the sheet's level.</summary>
    private CriticalEffect? CriticalEffectOf(ActionSource source, ContentEntry entry, string? attack, string? dice, int rankIndex, double? level,
        IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (source.CriticalEffects is not { } rules || Property(entry, rules.Property)?.ToString()?.Trim() is not { Length: > 0 } value) return null;

        var held = false;
        var unconditional = false;
        var conditions = new List<string>();
        foreach (var grant in rules.From)
        {
            if (!CriticalGrantHolds(grant, source, entry, attack, dice, rankIndex, level, sheet, result)) continue;
            held = true;
            if (string.IsNullOrWhiteSpace(grant.When)) unconditional = true;
            else if (!conditions.Contains(grant.When, StringComparer.OrdinalIgnoreCase)) conditions.Add(grant.When);
        }

        if (!held) return null;
        var rule = resolver.Resolve(rules.Text.Type, rules.Text.Id);
        if (rule == null)
        {
            // The sheet has the right but the entry that says what it is cannot be read (the pack is not loaded): say so once, and keep the effect's name.
            if (!result.Warnings.Any(w => w.Key == CriticalEffectMissingKey && w.FieldKey == source.Key))
            {
                result.Warnings.Add(new RuleViolation(source.Key, $"{source.Label}: the rules entry '{rules.Text.Id}' that says what a critical specialization does was not found, so its text is left out.",
                    CriticalEffectMissingKey, new object?[] { source.Label, rules.Text.Id }));
            }

            return new CriticalEffect(value, string.Empty, unconditional ? Array.Empty<string>() : conditions, null);
        }

        // A value the entry has no line for (a homebrew group) has no effect, whoever may use it.
        return CriticalEffects.Line(rule, value) is { } text ? new CriticalEffect(value, text, unconditional ? Array.Empty<string>() : conditions, rule) : null;
    }

    private bool CriticalGrantHolds(CriticalEffectGrant grant, ActionSource source, ContentEntry entry, string? attack, string? dice, int rankIndex, double? level,
        IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (!result.Features.Any(f => IsNamedFeature(f, grant.Feature, grant.Source))) return false;
        if (grant.MinLevel is { } minLevel && (level ?? 0) < minLevel) return false;
        if (grant.MinRank != null)
        {
            if (source.Rank == null) return false;
            var needed = result.RankValues.FirstOrDefault(r => r.Target.Equals(source.Rank.List, StringComparison.OrdinalIgnoreCase) && r.Key.Equals(grant.MinRank, StringComparison.OrdinalIgnoreCase));
            if (needed == null || rankIndex < needed.Rank) return false;
        }

        // Any one selector that is given suffices; none given selects every entry.
        if (grant.Fits.Count == 0 && grant.Entries.Count == 0 && !grant.Favored && grant.WidenedBy == null) return true;
        return grant.Fits.Any(v => VariantFits(v, entry, attack))
            || grant.Entries.Contains(entry.Id, StringComparer.OrdinalIgnoreCase)
            || (grant.Favored && source.Rank?.ByEntry is { } byEntry && IsFavoredEntry(byEntry, entry, sheet))
            || (grant.WidenedBy is { } widened && dice != null && ReachedByWidening(source, widened, entry, dice, result));
    }

    /// <summary>Whether a <c>damageDice</c> rule of the source (one whose own feature the sheet has) is widened to the entry by the named feature, which the sheet has too, within its die limit.</summary>
    private bool ReachedByWidening(ActionSource source, CriticalEffectWidening widened, ContentEntry entry, string dice, SheetEvaluation result) =>
        source.DamageDice.Any(rule => result.Features.Any(f => IsNamedFeature(f, rule.Feature, rule.Source))
            && rule.Widen.Any(w => w.Feature == widened.Feature
                && (string.IsNullOrEmpty(widened.Source) || widened.Source.Equals(w.Source, StringComparison.OrdinalIgnoreCase))
                && result.Features.Any(f => IsNamedFeature(f, w.Feature, w.Source))
                && WithinDieLimit(w, entry, dice)));
}
