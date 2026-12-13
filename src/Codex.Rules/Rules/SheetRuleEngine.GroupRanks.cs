using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>Where a raised rank of an action came from (<see cref="SheetAction.RankFrom"/>): the feature, the group the player picked for it (null for a
/// rank given to one named entry, a favored weapon), and the rank it gave, by key and as the list words it. <paramref name="AsCategory"/> is the label of the category the entry
/// counted as (a weapon treated as martial, <see cref="RankLookup.AsCategory"/>) when that is what raised it; null otherwise. When a group pick raised the rank for a category the entry only counted as,
/// <paramref name="Feature"/> and <paramref name="Group"/> are the pick's and <paramref name="AsFeature"/> is the feature that made the entry count as that category.</summary>
public sealed record RankOrigin(string Feature, string? Group, string RankKey, string RankLabel, string? AsCategory = null, string? AsFeature = null);

public sealed partial class SheetRuleEngine
{
    // ---- Group picks and named entries that raise an action's rank (RankLookup.ByGroup, RankLookup.ByEntry) ----
    //
    // The feature rows are generated content, so the pick cannot be written on them: the system names the feature (by name, and the entry that carries it when two share the name),
    // and once the sheet has it the player picks one group of the entries (a weapon group). The pick is a value choice like any other (choice__{entryId}__{choice}, a warning until
    // made, ChoicePicker shows it), keyed by the feature's own entry so the fighter's two features have a pick each. An action's entries in the picked group use the higher of
    // the rank their own key holds and the rank the pick gives for that key. Nothing is added: a rank the feature's own adds already give is not counted twice.

    /// <summary>One group pick as it stands: the rule that asked, the grant (a <c>byGroup</c> item) or the category alias (an <c>asCategory</c> item with a <c>choice</c>) that asked, the feature that
    /// has it, and the group the player picked (null while none is valid).</summary>
    private sealed record GroupPick(RankByGroup Rule, GroupRankGrant? Grant, RankAsCategory? Alias, ActiveFeature Feature, string? Group);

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
        // Distinct() is by reference: actions that share one RankLookup object (a YAML anchor) are asked once. Two actions that each write their own lookup with the same choice ids are not merged:
        // the first asks and its picks are made under the shared stored keys; the second finds the keys taken (keysSeen) and adds no picks of its own, so its byGroup and asCategory picks do not
        // reach its entries. A system that wants two actions to read one pick should share the lookup by an anchor. (The Four Degrees system has one Strike.)
        foreach (var lookup in Rules!.Actions.Select(a => a.Rank).Where(r => r?.ByGroup != null).OfType<RankLookup>().Distinct())
        {
            var rule = lookup.ByGroup!;
            List<string>? groups = null;
            var label = string.IsNullOrWhiteSpace(rule.Label) ? rule.Property : rule.Label!;
            // The features that ask for a pick: the group grants, then the category aliases that name a choice (an advanced weapon treated as martial, for the group picked).
            var asking = rule.From.Select(g => (g.Feature, g.Source, g.Choice, Grant: (GroupRankGrant?)g, Alias: (RankAsCategory?)null))
                .Concat(lookup.AsCategory.Where(a => !string.IsNullOrWhiteSpace(a.Choice)).Select(a => (a.Feature, a.Source, Choice: a.Choice!, Grant: (GroupRankGrant?)null, Alias: (RankAsCategory?)a)));
            foreach (var (featureName, featureSource, choiceId, grant, alias) in asking)
            {
                if (result.Features.FirstOrDefault(f => IsNamedFeature(f, featureName, featureSource)) is not { } feature) continue;
                groups ??= GroupsOf(rule);
                if (groups.Count == 0) break;
                var key = ChoiceKey(feature.Source.Id, feature.Copy, choiceId);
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

                picks.Add(new GroupPick(rule, grant, alias, feature, picked));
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
    /// what a pick or a favored-entry grant gives, and, for each category a feature lets the entry count as (<see cref="RankLookup.AsCategory"/>), what that category's rank and the picks
    /// give for it. The number is what the rank is worth now. <c>RankFrom</c> says where a raised rank came from; null when nothing raised it. <paramref name="attack"/> is the entry's attack kind,
    /// for the aliases that select by it.</summary>
    private (int Index, int Value, RankOrigin? From) RaisedRank(RankLookup lookup, ContentEntry entry, string? attack, string? rankKey, int index, int value,
        IReadOnlyList<GroupPick> picks, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var best = (Index: index, Value: value, From: (RankOrigin?)null);
        void Offer(string feature, string? group, string? rankName, string? asCategory = null, string? asFeature = null)
        {
            if (string.IsNullOrWhiteSpace(rankName)) return;
            var rank = result.RankValues.FirstOrDefault(r => r.Target.Equals(lookup.List, StringComparison.OrdinalIgnoreCase) && r.Key.Equals(rankName, StringComparison.OrdinalIgnoreCase));
            if (rank != null && rank.Rank > best.Index) best = (rank.Rank, rank.Value, new RankOrigin(feature, group, rank.Key, rank.Label, asCategory, asFeature));
        }

        var entryGroup = lookup.ByGroup is { } own ? Property(entry, own.Property)?.ToString()?.Trim() : null;

        // The categories the entry counts as, each with the feature that says so (and the group its pick named). Its own key is tried first, with no feature.
        var categories = new List<(string Key, ActiveFeature? Feature, string? Group)> { (rankKey ?? string.Empty, null, null) };
        if (rankKey != null)
        {
            foreach (var alias in lookup.AsCategory)
            {
                if (result.Features.FirstOrDefault(f => IsNamedFeature(f, alias.Feature, alias.Source)) is not { } feature) continue;
                var mapped = alias.Map.FirstOrDefault(m => m.Key.Equals(rankKey, StringComparison.OrdinalIgnoreCase)).Value;
                if (string.IsNullOrWhiteSpace(mapped)) continue;
                string? pickedGroup = null;
                if (!string.IsNullOrWhiteSpace(alias.Choice))
                {
                    var pick = picks.FirstOrDefault(p => p.Alias == alias && p.Feature == feature);
                    if (pick?.Group == null || entryGroup == null || !pick.Group.Equals(entryGroup, StringComparison.OrdinalIgnoreCase)) continue;
                    pickedGroup = pick.Group;
                }
                else if (!alias.Fits.Any(v => VariantFits(v, entry, attack)) && !alias.Entries.Contains(entry.Id, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                categories.Add((mapped, feature, pickedGroup));
            }
        }

        var scores = result.Ranked.TryGetValue(lookup.List, out var rankScores) ? rankScores : null;
        var list = Rules!.Ranked.FirstOrDefault(l => l.Key.Equals(lookup.List, StringComparison.OrdinalIgnoreCase));
        foreach (var (key, via, viaGroup) in categories)
        {
            var label = via == null ? null : list?.Keys().FirstOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Label ?? key;
            if (via != null)
            {
                // The rank the entry has in the category it counts as. Offered when it is higher than anything so far: the own category's is already in best.
                var held = scores?.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (held != null && held.Rank > best.Index
                    && result.RankValues.FirstOrDefault(r => r.Target.Equals(lookup.List, StringComparison.OrdinalIgnoreCase) && r.Rank == held.Rank) is { } heldRank)
                {
                    best = (held.Rank, held.RankBonus, new RankOrigin(via.Name, viaGroup, heldRank.Key, heldRank.Label, label));
                }
            }

            if (lookup.ByGroup is { } byGroup && entryGroup is { Length: > 0 } group)
            {
                foreach (var pick in picks.Where(p => p.Rule == byGroup && p.Grant != null && p.Group != null && p.Group.Equals(group, StringComparison.OrdinalIgnoreCase)))
                {
                    var rankName = pick.Grant!.Ranks.FirstOrDefault(r => r.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
                    // A raise for a category the entry only counts as says so too: the group's feature, and the feature that made the weapon count as that category.
                    Offer(pick.Feature.Name, pick.Group, rankName, label, via?.Name);
                }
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
