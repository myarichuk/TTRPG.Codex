using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    // ---- Choices over Library entries (docs/ENTRY_CHOICES_DESIGN.md) ----
    //
    // `adds: [{ to: grantedSpells, choice: mystic-arcanum-6, choose: 1, where: [...] }]`: the player picks entries of a list of Library entries
    // (spells), among the candidates that meet every `where` condition (the conditions of a list's own `where`, plus `contains`, `containsChoice`
    // and `equalsChoice`). Or `adds: [{ choice: spell-list, choose: 1, from: [Cleric, Druid, Wizard] }]`: a choice of a value, no list, which later
    // choices of the same feature read. The picks are stored as choice__{entryId}[#copy]__{id}, entry ids or values; the valid picks of an entry
    // choice are put on its list like fixed entries (ApplyGranted), and a pick that no longer fits is stale (a violation, choose again).

    /// <summary>The <see cref="PendingChoice.Target"/> of a choice of a value, which puts nothing on a list.</summary>
    public const string ValueTarget = "value";

    /// <summary>How much of an entry's text an option carries.</summary>
    private const int OptionTextLength = 140;

    /// <summary>The list of Library entries <paramref name="to"/> names (one with a target entity type), or null when it names none.</summary>
    private ListRule? EntryList(string to) =>
        to.Length == 0 ? null : Rules?.Lists.FirstOrDefault(l => l.Key.Equals(to, StringComparison.Ordinal) && l.TargetEntityType != null);

    /// <summary>Whether an <c>adds</c> item leaves entries of a list of Library entries to the player.</summary>
    private bool IsEntryChoice(FeatureAdd add) => add.Choice != null && add.Rank == null && add.Raise == 0 && EntryList(add.To) != null;

    /// <summary>The entries the sheet's entry choices and mark-only choices hold, as stored (valid or not, and a choice waiting on another still
    /// keeps its picks): the choice's key, the content type of what it picks, and the entry ids. A choice of a value is not here. This is what
    /// a sheet uses through its choices, for <see cref="SheetReferences"/>.</summary>
    public IReadOnlyList<(string Key, string Type, IReadOnlyList<string> Ids)> EntryPicks(IReadOnlyDictionary<string, object> sheet)
    {
        var found = new List<(string, string, IReadOnlyList<string>)>();
        if (Rules == null || Rules.Features.Count == 0 || Apart(sheet) != null) return found;
        foreach (var feature in ActiveFeatures(sheet).Where(f => !f.OnKind))
        {
            foreach (var add in feature.Adds)
            {
                if (add.Choice is not { } choice || add.Rank != null || add.Raise != 0 || add.IsValueChoice) continue;
                var list = EntryList(add.To) ?? (add.IsMarkOnly ? EntryList(choice.FromList!) : null);
                if (list?.TargetEntityType is not { } type) continue;
                var key = ChoiceKey(feature.Source.Id, feature.Copy, feature.ScopedChoiceId(choice.Id));
                var ids = RawList(sheet, key).Select(r => r?.ToString() ?? string.Empty).Where(id => id.Length > 0).ToList();
                if (ids.Count > 0) found.Add((key, type, ids));
            }
        }

        return found;
    }

    /// <summary>One entry choice or value choice of a feature, worked out against the sheet: what it offers, what is picked and fits
    /// (<see cref="Valid"/>), what is stored and does not (<see cref="Stale"/>), and the choice it waits on, when it does.</summary>
    private sealed record EntryChoiceState(ActiveFeature Feature, FeatureAdd Add, FeatureChoice Choice, string Key, ListRule? List,
        IReadOnlyList<ChoiceOption> Options, IReadOnlyList<string> Valid, IReadOnlyList<string> Stale, string? BlockedBy);

    /// <summary>
    /// Works out the entry choices and value choices of <paramref name="features"/>, each feature's in the order its <c>adds</c> are written, so a choice
    /// reads what the ones before it hold (<c>containsChoice</c>). A choice that reads a choice with no valid pick offers nothing. Reads the sheet
    /// only, so <see cref="ApplyGranted"/> can call it before the evaluation.
    /// </summary>
    private List<EntryChoiceState> ResolveEntryChoices(IEnumerable<ActiveFeature> features, IReadOnlyDictionary<string, object> sheet)
    {
        var states = new List<EntryChoiceState>();
        foreach (var feature in features)
        {
            var picked = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var add in feature.Adds)
            {
                if (add.Choice is not { } choice || add.Rank != null || add.Raise != 0) continue;
                // A mark-only choice has no list of its own: it reads the entries of the one it picks from.
                var list = EntryList(add.To) ?? (add.IsMarkOnly ? EntryList(choice.FromList!) : null);
                if (list == null && !add.IsValueChoice) continue; // a ranked list's, or a kind's, choice: not this one's
                if (!AddApplies(feature, add)) continue;

                var key = ChoiceKey(feature.Source.Id, feature.Copy, feature.ScopedChoiceId(choice.Id));
                var blocked = list == null ? null : BlockedBy(choice, picked);
                var options = list == null
                    ? (choice.From ?? Array.Empty<string>()).Select(v => new ChoiceOption(v, v)).ToList()
                    : blocked != null ? new List<ChoiceOption>() : EntryOptions(feature, choice, list, sheet, picked);

                // While the choice it reads has no pick, what this one holds is kept as stored: not valid, not granted, and not stale (it comes back with the pick).
                var valid = new List<string>();
                var stale = new List<string>();
                if (choice.Made)
                {
                    // What the sheet stored before the entry said it does not count, and nothing is asked.
                    picked[choice.Id] = options.Select(o => o.Key).ToList();
                    continue;
                }

                foreach (var raw in blocked != null ? Array.Empty<string>() : RawList(sheet, key).ToArray())
                {
                    var match = options.FirstOrDefault(o => o.Key.Equals(raw, StringComparison.OrdinalIgnoreCase));
                    if (match == null) stale.Add(raw); // no longer offered: choose again
                    else if (!valid.Contains(match.Key, StringComparer.OrdinalIgnoreCase) && valid.Count < choice.Choose) valid.Add(match.Key); // more than asked for, or twice: dropped, not wrong
                }

                picked[choice.Id] = valid;
                states.Add(new EntryChoiceState(feature, add, choice, key, list, options, valid, stale, blocked));
            }
        }

        return states;
    }

    /// <summary>The id of the first choice <paramref name="choice"/>'s conditions read that has no valid pick yet, or null.</summary>
    private static string? BlockedBy(FeatureChoice choice, IReadOnlyDictionary<string, IReadOnlyList<string>> picked)
    {
        foreach (var condition in choice.Where ?? Array.Empty<RuleCondition>())
        {
            foreach (var read in new[] { condition.ContainsChoice, condition.EqualsChoice }.OfType<string>())
            {
                if (!picked.TryGetValue(read, out var made) || made.Count == 0) return read;
            }
        }

        return null;
    }

    /// <summary>The entries a choice offers: every candidate of the list's type that meets each <c>where</c> condition, narrowed to what the sheet already
    /// holds on <c>fromList</c> when that is named. Candidates are what the resolver gives, so a campaign's homebrew counts. By name.</summary>
    private List<ChoiceOption> EntryOptions(ActiveFeature feature, FeatureChoice choice, ListRule list, IReadOnlyDictionary<string, object> sheet,
        IReadOnlyDictionary<string, IReadOnlyList<string>> picked)
    {
        var held = choice.FromList == null
            ? null
            : RawList(sheet, choice.FromList).Select(raw => ParsePick(raw).Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var views = ChoiceViews(feature, sheet);
        return resolver.Candidates(list.TargetEntityType)
            .Where(c => held == null || held.Contains(c.Id))
            .Where(c => views.Any(view => (choice.Where ?? Array.Empty<RuleCondition>()).All(w => Holds(w, c, view, picked))))
            .DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ChoiceOption(c.Id, c.Name, ShortText(c.Description)))
            .ToList();
    }

    /// <summary>The sheets a choice's conditions are judged on, any one of which is enough: a class's or subclass's own feature is that class's alone, while a
    /// feature from elsewhere (a feat, a talent, a species) belongs to the character, so every class counts, as it does for the lists themselves.</summary>
    private IReadOnlyList<IReadOnlyDictionary<string, object>> ChoiceViews(ActiveFeature feature, IReadOnlyDictionary<string, object> sheet)
    {
        if (Rules?.Multiclass is not { } multiclass) return new[] { feature.View };
        bool Is(string? field) => field != null && system.ActorFields.FirstOrDefault(f => f.Key == field)?.TargetEntityType is { } type && type.Equals(feature.Source.Type, StringComparison.OrdinalIgnoreCase);
        return Is(multiclass.ClassField) || Is(multiclass.SubclassField) ? new[] { feature.View } : ClassViews(sheet, new List<ClassLevel>());
    }

    /// <summary>The first line of an entry's text without its markdown, cut short: what an option says about itself in a long list.</summary>
    private static string? ShortText(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var line = description.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(l => !l.StartsWith('|') && !l.StartsWith('#'));
        if (line == null) return null;
        line = line.Replace("*", string.Empty, StringComparison.Ordinal).Replace("_", " ", StringComparison.Ordinal).Trim();
        return line.Length <= OptionTextLength ? line : line[..OptionTextLength].TrimEnd() + "…";
    }

    /// <summary>Turns the entry choices and value choices of the features into pending and made choices, with the warnings and violations they bring: a
    /// warning while a choice is open (never a reason to refuse a save), a violation for a pick that no longer fits.</summary>
    private void EvaluateEntryChoices(IReadOnlyList<ActiveFeature> features, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (!features.Any(f => f.Adds.Any(a => a.Choice != null && (a.IsValueChoice || a.IsMarkOnly || IsEntryChoice(a))))) return;
        var keysSeen = result.PendingChoices.Concat(result.MadeChoices).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var warned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in ResolveEntryChoices(features.Where(f => !f.OnKind), sheet))
        {
            var (feature, _, choice, key, list, options, valid, stale, blocked) = state;
            if (!keysSeen.Add(key))
            {
                WarnFeature(result, warned, feature.Name); // two choices of one entry with one id would share their picks
                continue;
            }

            // A stale entry is named by its entry (shown translated), not by its id; a stale value by the word.
            var pickType = (list ?? (choice.FromList == null ? null : EntryList(choice.FromList)))?.TargetEntityType;
            foreach (var name in stale)
            {
                var entry = pickType == null ? null : resolver.Resolve(pickType, name);
                result.Violations.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): \"{entry?.Name ?? name}\" no longer fits this choice. Choose again.", ChoiceStaleKey,
                    new object?[] { feature.Name, feature.Source, entry ?? (object)name }));
            }

            var remaining = choice.Choose - valid.Count;
            var open = options.Count(o => !valid.Contains(o.Key, StringComparer.OrdinalIgnoreCase));
            var pending = new PendingChoice(key, feature.Name, feature.Source.Name, choice.Choose, valid, options, null, choice.FromList is { } from && state.Add.To.Length == 0 ? from : list?.Key ?? ValueTarget, false, false, feature, BlockedBy: blocked);
            if (blocked != null)
            {
                result.PendingChoices.Add(pending); // the picker says what to choose first; no warning of its own, the choice it waits on has one
            }
            else if (remaining > 0 && open > 0)
            {
                result.PendingChoices.Add(pending);
                var label = list == null ? EntryChoiceWords.Humanize(choice.Id) : string.IsNullOrWhiteSpace(list.Label) ? list.Key : list.Label;
                result.Warnings.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): choose {Math.Min(remaining, open)} more {label.ToLowerInvariant()}.", ChoicePendingKey,
                    new object?[] { feature.Name, feature.Source, Math.Min(remaining, open), label }));
            }
            else if (valid.Count > 0)
            {
                result.MadeChoices.Add(pending);
            }
        }
    }
}
