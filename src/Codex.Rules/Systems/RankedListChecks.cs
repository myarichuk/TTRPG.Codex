using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>What is wrong with a system's <c>sheetRules.ranked</c> lists, and with the places that read them (<c>armorClass.rank</c>, an action's
/// <c>rank</c>). Kept apart from the loader's other checks; the loader makes one call.</summary>
internal static class RankedListChecks
{
    private static readonly string[] Reserved = { SheetRuleEngine.SkillsTarget, SheetRuleEngine.SavesTarget };

    private static IEnumerable<string> Duplicates(IEnumerable<string> keys) =>
        keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key);

    public static IEnumerable<string> Problems(SystemDefinition d, HashSet<string> fieldKeys, HashSet<string> listKeys)
    {
        if (d.SheetRules is not { } rules) yield break;
        var referenceFields = d.ActorFields.Where(f => f.Type == FieldType.EntityReference).Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Names a list or a published value may not take: the sheet's own, and what the other rules write to.
        var taken = new HashSet<string>(fieldKeys.Concat(listKeys).Concat(rules.Derived.Select(x => x.Key)), StringComparer.OrdinalIgnoreCase);
        foreach (var own in new[] { rules.ArmorClass?.Key, rules.HitPoints?.Key, rules.HitPoints?.CurrentKey })
        {
            if (!string.IsNullOrEmpty(own)) taken.Add(own);
        }

        // Sheet keys already used by the skills' and the saves' ranks.
        var sheetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (rules.Skills is { } skills)
        {
            foreach (var rank in skills.SkillRanks().Concat(skills.SaveRanks())) sheetKeys.Add(rank.SheetKey);
        }

        if (rules.Ranked.Any(l => string.IsNullOrWhiteSpace(l.Key))) yield return "sheetRules.ranked needs a key on every list.";

        var named = rules.Ranked.Where(l => !string.IsNullOrWhiteSpace(l.Key)).ToList();
        foreach (var duplicate in Duplicates(named.Select(l => l.Key))) yield return $"sheetRules.ranked key '{duplicate}' is declared more than once.";

        var published = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in named)
        {
            var k = list.Key;
            var path = $"sheetRules.ranked.{k}.ranks";
            if (Reserved.Contains(k, StringComparer.OrdinalIgnoreCase)) yield return $"sheetRules.ranked key '{k}' is reserved (skills, saves).";

            var names = new List<string> { k };
            if (list.Publish) names.AddRange(list.Keys().Select(x => x.Key));
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (list.Publish && !published.Add(name))
                {
                    yield return $"sheetRules.ranked '{name}' is published by more than one ranked list.";
                }
                else if (taken.Contains(name))
                {
                    yield return $"sheetRules.ranked '{name}' collides with an actor field, a derived value, a sheetRules.lists key, or the armor class or hit point key.";
                }
            }

            if ((list.Ranks.Count > 0) == !string.IsNullOrEmpty(list.RanksOf))
            {
                yield return $"sheetRules.ranked '{k}' needs ranks or ranksOf, not both.";
            }
            else if (!string.IsNullOrEmpty(list.RanksOf))
            {
                var o = list.RanksOf;
                var ok = ((o.Equals(SheetRuleEngine.SkillsTarget, StringComparison.OrdinalIgnoreCase) || o.Equals(SheetRuleEngine.SavesTarget, StringComparison.OrdinalIgnoreCase)) && rules.Skills != null)
                    || rules.Ranked.Any(x => x != list && x.Key.Equals(o, StringComparison.OrdinalIgnoreCase) && x.Ranks.Count > 0);
                if (!ok) yield return $"sheetRules.ranked '{k}' ranksOf '{o}' names no list with ranks of its own.";
            }

            var ranks = rules.RanksFor(list);
            foreach (var duplicate in Duplicates(ranks.Select(r => r.Key))) yield return $"{path} key '{duplicate}' is declared more than once.";
            if (list.Ranks.Any(r => string.IsNullOrWhiteSpace(r.Key))) yield return $"every {path} entry needs a key.";
            foreach (var rank in ranks)
            {
                if (int.TryParse(rank.Key, out _)) yield return $"{path} key '{rank.Key}' cannot be a number: a grant names a rank by key or by its number.";
                if (!sheetKeys.Add(rank.SheetKey)) yield return $"{path} sheetKey '{rank.SheetKey}' is used by more than one rank.";
                else if (taken.Contains(rank.SheetKey)) yield return $"{path} sheetKey '{rank.SheetKey}' collides with an actor field, a derived value, a sheetRules.lists key, or the armor class or hit point key.";
            }

            foreach (var rank in list.Ranks.Where(r => !string.IsNullOrWhiteSpace(r.Value)))
            {
                if (SheetFormulas.For(d).Check(rank.Value) is { } formulaError) yield return $"{path} '{rank.Key}' value '{rank.Value}' cannot be read: {formulaError}";
            }

            foreach (var duplicate in Duplicates(list.Keys().Select(x => x.Key))) yield return $"sheetRules.ranked '{k}' key '{duplicate}' is declared more than once.";

            foreach (var attribute in new[] { list.Attribute }.Concat(list.List.Select(x => x.Attribute)).Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!d.Attributes.Any(a => a.Key.Equals(attribute, StringComparison.OrdinalIgnoreCase)))
                {
                    yield return $"sheetRules.ranked '{k}' uses attribute '{attribute}', which is not one of the system's attributes.";
                }
            }

            if (list.AttributeFrom is { } from && !referenceFields.Contains(from.Field))
            {
                yield return $"sheetRules.ranked '{k}' attributeFrom.field '{from.Field}' is not an EntityReference actor field.";
            }

            if (list.AttributeFrom?.Also is { } also && !referenceFields.Contains(also.Field))
            {
                yield return $"sheetRules.ranked '{k}' attributeFrom.also.field '{also.Field}' is not an EntityReference actor field.";
            }
        }

        if (rules.ArmorClass?.Rank is { } armor)
        {
            var target = named.FirstOrDefault(l => l.Key.Equals(armor.List, StringComparison.OrdinalIgnoreCase));
            if (target == null)
            {
                yield return $"sheetRules.armorClass.rank.list '{armor.List}' is not a sheetRules.ranked list.";
            }
            else if (!string.IsNullOrEmpty(armor.Unarmored) && !target.Keys().Any(x => x.Key.Equals(armor.Unarmored, StringComparison.OrdinalIgnoreCase)))
            {
                yield return $"sheetRules.armorClass.rank.unarmored '{armor.Unarmored}' is not a key of {armor.List}.";
            }
        }

        if (rules.ArmorClass?.Rank is { } armorRank && (armorRank.ByGroup != null || armorRank.ByEntry != null || armorRank.AsCategory.Count > 0))
        {
            yield return "sheetRules.armorClass.rank.byGroup, byEntry and asCategory are read by an action's rank only.";
        }

        var choiceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in rules.Actions.Where(a => a.Rank != null))
        {
            var lookup = action.Rank!;
            var list = named.FirstOrDefault(l => l.Key.Equals(lookup.List, StringComparison.OrdinalIgnoreCase));
            if (list == null)
            {
                yield return $"sheetRules.actions '{action.Key}' rank.list '{lookup.List}' is not a sheetRules.ranked list.";
                continue;
            }

            var rankKeys = rules.RanksFor(list).Select(r => r.Key).ToList();
            var where = $"sheetRules.actions '{action.Key}' rank";
            foreach (var problem in GroupProblems(d, where, lookup.ByGroup, list, rankKeys, choiceIds)) yield return problem;
            foreach (var problem in EntryProblems(where, lookup.ByEntry, referenceFields, rankKeys)) yield return problem;
            foreach (var problem in CategoryProblems(where, lookup, list, choiceIds)) yield return problem;
        }
    }

    private static IEnumerable<string> CategoryProblems(string where, RankLookup lookup, RankedListRule list, HashSet<string> choiceIds)
    {
        var categories = list.Keys().Select(k => k.Key).ToList();
        for (var i = 0; i < lookup.AsCategory.Count; i++)
        {
            var alias = lookup.AsCategory[i];
            var path = $"{where}.asCategory[{i}]";
            var named = string.IsNullOrWhiteSpace(alias.Feature) ? "(no name)" : alias.Feature;
            if (string.IsNullOrWhiteSpace(alias.Feature)) yield return $"{path}: feature is required.";
            if (alias.Map.Count == 0) yield return $"{path}: '{named}' needs a map, the category each category counts as.";
            foreach (var (from, to) in alias.Map)
            {
                if (!categories.Contains(from, StringComparer.OrdinalIgnoreCase)) yield return $"{path}: '{named}' map key '{from}' is not a key of {list.Key}.";
                if (!categories.Contains(to, StringComparer.OrdinalIgnoreCase)) yield return $"{path}: '{named}' map '{from}: {to}' is not a key of {list.Key}.";
                else if (from.Equals(to, StringComparison.OrdinalIgnoreCase)) yield return $"{path}: '{named}' map '{from}: {to}' changes nothing.";
            }

            var picksGroup = !string.IsNullOrWhiteSpace(alias.Choice);
            if (alias.Choice != null && !picksGroup) yield return $"{path}: '{named}' choice is empty; leave it out for a feature that picks no group.";
            if (picksGroup)
            {
                if (lookup.ByGroup == null) yield return $"{path}: '{named}' choice needs the rank's byGroup, which names the groups to pick from.";
                if (alias.Choice!.Contains("__", StringComparison.Ordinal)) yield return $"{path}: '{named}' choice '{alias.Choice}' cannot contain '__' (it joins the parts of the stored key).";
                else if (!choiceIds.Add(alias.Choice)) yield return $"{path}: '{named}' choice '{alias.Choice}' is used by another group pick; two would share their picks.";
                if (alias.Fits.Count > 0 || alias.Entries.Count > 0) yield return $"{path}: '{named}' names a choice and fits or entries; the pick is what selects the entries, give one or the other.";
            }
            else if (alias.Fits.Count == 0 && alias.Entries.Count == 0)
            {
                yield return $"{path}: '{named}' selects no entries; give fits, entries or a choice.";
            }

            for (var f = 0; f < alias.Fits.Count; f++)
            {
                foreach (var problem in ActionDiceChecks.FitProblems(alias.Fits[f], $"{path}.fits[{f}]", "a fit only picks which entries count as the other category")) yield return problem;
            }

            if (alias.Entries.Any(string.IsNullOrWhiteSpace)) yield return $"{path}: '{named}' entries holds an empty id.";
        }
    }

    private static IEnumerable<string> GroupProblems(SystemDefinition d, string where, RankByGroup? by, RankedListRule list, List<string> rankKeys, HashSet<string> choiceIds)
    {
        if (by == null) yield break;
        var path = $"{where}.byGroup";
        if (string.IsNullOrWhiteSpace(by.Property)) yield return $"{path}.property is required.";
        if (string.IsNullOrWhiteSpace(by.Type)) yield return $"{path}.type is required.";
        else if (d.FindType(by.Type) == null) yield return $"{path}.type '{by.Type}' is not one of the system's entity types.";
        if (by.From.Count == 0) yield return $"{path}.from needs at least one feature.";
        var categories = list.Keys().Select(k => k.Key).ToList();
        foreach (var grant in by.From)
        {
            var named = string.IsNullOrWhiteSpace(grant.Feature) ? "(no name)" : grant.Feature;
            if (string.IsNullOrWhiteSpace(grant.Feature)) yield return $"{path}.from needs a feature name on every item.";
            if (string.IsNullOrWhiteSpace(grant.Choice)) yield return $"{path}.from '{named}' needs a choice id.";
            else if (grant.Choice.Contains("__", StringComparison.Ordinal)) yield return $"{path}.from '{named}' choice '{grant.Choice}' cannot contain '__' (it joins the parts of the stored key).";
            else if (!choiceIds.Add(grant.Choice)) yield return $"{path}.from '{named}' choice '{grant.Choice}' is used by another group pick; two would share their picks.";
            if (grant.Ranks.Count == 0) yield return $"{path}.from '{named}' needs ranks.";
            foreach (var (category, rank) in grant.Ranks)
            {
                if (!categories.Contains(category, StringComparer.OrdinalIgnoreCase)) yield return $"{path}.from '{named}' ranks key '{category}' is not a key of {list.Key}.";
                if (!rankKeys.Contains(rank, StringComparer.OrdinalIgnoreCase)) yield return $"{path}.from '{named}' ranks '{category}: {rank}' is not a rank of {list.Key}.";
            }
        }
    }

    private static IEnumerable<string> EntryProblems(string where, RankByEntry? by, HashSet<string> referenceFields, List<string> rankKeys)
    {
        if (by == null) yield break;
        var path = $"{where}.byEntry";
        if (!referenceFields.Contains(by.Field)) yield return $"{path}.field '{by.Field}' is not an EntityReference actor field.";
        if (string.IsNullOrWhiteSpace(by.Property)) yield return $"{path}.property is required.";
        if (by.From.Count == 0) yield return $"{path}.from needs at least one feature.";
        foreach (var grant in by.From)
        {
            var named = string.IsNullOrWhiteSpace(grant.Feature) ? "(no name)" : grant.Feature;
            if (string.IsNullOrWhiteSpace(grant.Feature)) yield return $"{path}.from needs a feature name on every item.";
            if (!rankKeys.Contains(grant.Rank, StringComparer.OrdinalIgnoreCase)) yield return $"{path}.from '{named}' rank '{grant.Rank}' is not a rank of the list.";
        }
    }
}
