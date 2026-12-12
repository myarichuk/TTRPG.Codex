using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>Where a raised rank of an action came from (<see cref="SheetAction.RankFrom"/>): the feature, the group the player picked for it (null for a
/// rank given to one named entry, a favored weapon), and the rank it gave, by key and as the list words it.</summary>
public sealed record RankOrigin(string Feature, string? Group, string RankKey, string RankLabel);

public sealed partial class SheetRuleEngine
{
    // ---- Group picks and named entries that raise an action's rank (RankLookup.ByGroup, RankLookup.ByEntry) ----
    //
    // The feature rows are generated content, so the pick cannot be written on them: the system names the feature (by name, and the entry that carries it when two share the name),
    // and once the sheet has it the player picks one group of the entries (a weapon group). The pick is a value choice like any other (choice__{entryId}__{choice}, a warning until
    // made, ChoicePicker shows it), keyed by the feature's own entry so the fighter's two features have a pick each. An action's entries in the picked group use the higher of
    // the rank their own key holds and the rank the pick gives for that key. Nothing is added: a rank the feature's own adds already give is not counted twice.

    /// <summary>One group pick as it stands: the rule that asked, the grant, the feature that has it, and the group the player picked (null while none is valid).</summary>
    private sealed record GroupPick(RankByGroup Rule, GroupRankGrant Grant, ActiveFeature Feature, string? Group);

    /// <summary>Whether <paramref name="feature"/> is the one a grant names: an exact name, and the entry that carries it when the grant says which.</summary>
    private static bool IsNamedFeature(ActiveFeature feature, string name, string? source) =>
        !feature.OnKind && feature.Name == name && (string.IsNullOrEmpty(source) || feature.Source.Id.Equals(source, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="entry"/> is the one the referenced entry (a faith) names on the rule's property (its favored weapon).</summary>
    private bool IsFavoredEntry(RankByEntry byEntry, ContentEntry entry, IReadOnlyDictionary<string, object> sheet) =>
        ReferencedEntry(byEntry.Field, sheet) is { } holder && Property(holder, byEntry.Property)?.ToString() is { Length: > 0 } named
        && named.Equals(entry.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>The groups an entity type's entries name on <paramref name="property"/>, each once, in order. The resolver gives the campaign's entries too.</summary>
    private List<string> GroupsOf(RankByGroup rule) =>
        resolver.Candidates(rule.Type)
            .Select(e => Property(e, rule.Property)?.ToString()?.Trim())
            .Where(g => !string.IsNullOrEmpty(g))
            .Select(g => g!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Works out the group picks of the features the sheet has: makes each a pending or made choice (a warning while it is open, a violation for a pick
    /// the entries no longer have) and returns the picks that count. The loader refuses two grants with one choice id; a choice of the entry that already has the key is left alone.
    /// The entries are only scanned for groups once the sheet has a feature that asks.</summary>
    private List<GroupPick> EvaluateGroupPicks(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var picks = new List<GroupPick>();
        var keysSeen = result.PendingChoices.Concat(result.MadeChoices).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in Rules!.Actions.Select(a => a.Rank?.ByGroup).OfType<RankByGroup>().Distinct())
        {
            List<string>? groups = null;
            var label = string.IsNullOrWhiteSpace(rule.Label) ? rule.Property : rule.Label!;
            foreach (var grant in rule.From)
            {
                if (result.Features.FirstOrDefault(f => IsNamedFeature(f, grant.Feature, grant.Source)) is not { } feature) continue;
                groups ??= GroupsOf(rule);
                if (groups.Count == 0) break;
                var key = ChoiceKey(feature.Source.Id, feature.Copy, grant.Choice);
                if (!keysSeen.Add(key)) continue; // another choice of the entry already uses this id: its picks are not ours

                string? picked = null;
                foreach (var raw in RawList(sheet, key))
                {
                    var match = groups.FirstOrDefault(g => g.Equals(raw, StringComparison.OrdinalIgnoreCase));
                    if (match != null && picked == null) picked = match;
                    else if (match == null)
                    {
                        result.Violations.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): \"{raw}\" no longer fits this choice. Choose again.", ChoiceStaleKey,
                            new object?[] { feature.Name, feature.Source, raw }));
                    }
                }

                picks.Add(new GroupPick(rule, grant, feature, picked));
                var choice = new PendingChoice(key, feature.Name, feature.Source.Name, 1, picked == null ? Array.Empty<string>() : new[] { picked },
                    groups.Select(g => new ChoiceOption(g, g)).ToList(), null, ValueTarget, false, false, feature, Noun: label);
                if (picked == null)
                {
                    result.PendingChoices.Add(choice);
                    result.Warnings.Add(new RuleViolation(key, $"{feature.Name} ({feature.Source.Name}): choose 1 more {label.ToLowerInvariant()}.", ChoicePendingKey,
                        new object?[] { feature.Name, feature.Source, 1, label }));
                }
                else
                {
                    result.MadeChoices.Add(choice);
                }
            }
        }

        return picks;
    }

    /// <summary>The rank an entry of an action holds once the group picks and the named entry have raised it: the higher of <paramref name="index"/> (its own key's) and
    /// what a pick or a favored-entry grant gives. The number is what the rank is worth now. <c>RankFrom</c> says where a raised rank came from; null when nothing raised it.</summary>
    private (int Index, int Value, RankOrigin? From) RaisedRank(RankLookup lookup, ContentEntry entry, string? rankKey, int index, int value,
        IReadOnlyList<GroupPick> picks, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var best = (Index: index, Value: value, From: (RankOrigin?)null);
        void Offer(string feature, string? group, string? rankName)
        {
            if (string.IsNullOrWhiteSpace(rankName)) return;
            var rank = result.RankValues.FirstOrDefault(r => r.Target.Equals(lookup.List, StringComparison.OrdinalIgnoreCase) && r.Key.Equals(rankName, StringComparison.OrdinalIgnoreCase));
            if (rank != null && rank.Rank > best.Index) best = (rank.Rank, rank.Value, new RankOrigin(feature, group, rank.Key, rank.Label));
        }

        if (lookup.ByGroup is { } byGroup && rankKey != null && Property(entry, byGroup.Property)?.ToString()?.Trim() is { Length: > 0 } group)
        {
            foreach (var pick in picks.Where(p => p.Rule == byGroup && p.Group != null && p.Group.Equals(group, StringComparison.OrdinalIgnoreCase)))
            {
                var rankName = pick.Grant.Ranks.FirstOrDefault(r => r.Key.Equals(rankKey, StringComparison.OrdinalIgnoreCase)).Value;
                Offer(pick.Feature.Name, pick.Group, rankName);
            }
        }

        if (lookup.ByEntry is { } byEntry && IsFavoredEntry(byEntry, entry, sheet))
        {
            foreach (var grant in byEntry.From)
            {
                if (result.Features.FirstOrDefault(f => IsNamedFeature(f, grant.Feature, grant.Source)) is { } feature) Offer(feature.Name, null, grant.Rank);
            }
        }

        return best;
    }
}
