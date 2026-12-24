using System.Globalization;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;

namespace Codex.Rules;

/// <summary>Where a rank a key holds came from: <see cref="Kind"/> is one of <see cref="RankSourceKinds"/>; <see cref="Name"/> the entry or
/// feature that gave it ("Sage", "Rogue: Expertise"); <see cref="Feature"/> the feature, when it was one.</summary>
public sealed record RankSource(int Rank, string Kind, string Name, ActiveFeature? Feature = null);

/// <summary>The kinds of <see cref="RankSource"/>.</summary>
public static class RankSourceKinds
{
    /// <summary>The background's list (skills).</summary>
    public const string Background = "background";

    /// <summary>The first class's list (saving throws).</summary>
    public const string Class = "class";

    /// <summary>A feature's fixed <c>adds</c>.</summary>
    public const string Feature = "feature";

    /// <summary>A key the player picked for a choice grant.</summary>
    public const string Choice = "choice";

    /// <summary>A rank step up (<c>raise</c>), fixed or chosen.</summary>
    public const string Raise = "raise";
}

/// <summary>A key a choice offers, with the name to show.</summary>
public sealed record ChoiceOption(string Key, string Label, string? Description = null);

/// <summary>What a row choice adds to a <see cref="PendingChoice"/>: what happens to counters when the pick changes (<see cref="RowChoose.Keep"/>,
/// <see cref="RowChoose.Refill"/>, <see cref="RowChoose.Empty"/>) and the moments the pick is usually changed at (a rest's name, or initiative, dawn).</summary>
public sealed record RowChoiceInfo(string OnChange, IReadOnlyList<string> ChangesOn);

/// <summary>
/// A choice a feature leaves to the player (<see cref="FeatureChoice"/>), as the sheet stands. <see cref="Key"/> is the sheet key the picks are
/// stored under (<see cref="SheetRuleEngine.ChoiceKey"/>), a list of keys of <see cref="Target"/>; <see cref="Made"/> the picks that count now;
/// <see cref="Options"/> the keys the player may pick (the picks made are among them); <see cref="Rank"/> the rank the picks are put at, null for a
/// <see cref="Raise"/>. <see cref="Adopted"/>: nothing is stored yet, but the player's own ticks already cover the choice, so <see cref="Made"/> holds
/// them and confirming means writing them (<see cref="SheetRuleEngine.SetChoice"/>). <see cref="BlockedBy"/>: an entry choice that waits on another choice
/// of its feature (<c>containsChoice</c>, <c>equalsChoice</c>) names that choice's id and offers nothing until it is made. An entry choice's
/// <see cref="Target"/> is its list's key, a value choice's is <see cref="SheetRuleEngine.ValueTarget"/>; their picks are entry ids and values.
/// </summary>
public sealed record PendingChoice(string Key, string Label, string Source, int Count, IReadOnlyList<string> Made, IReadOnlyList<ChoiceOption> Options,
    int? Rank, string Target, bool Raise, bool Adopted, ActiveFeature Feature, int? MinRank = null, int? MaxRank = null, RowChoiceInfo? Row = null, string? BlockedBy = null,
    OpenSkillDefinition? OpenSkill = null, string? Noun = null)
{
    // Noun: what a value choice picks, as the system words it ("weapon group"), for the picker's title; null: the title says only how many.
    /// <summary>The choice also takes a subject the player names (<see cref="SkillRules.Open"/>: the Lore a background asks for, "related to the terrain you worked in"), so the picker
    /// shows a box to type it in, besides the options it offers (none, or the two the background names).</summary>
    public bool TakesSubject => OpenSkill != null;

    /// <summary>The choice picks among rows (an entry's rows, or a feature's options), not keys of a ranked list. <see cref="Target"/> is then
    /// <see cref="SheetRuleEngine.RowsTarget"/>, and the picks are the rows' names as the entry writes them.</summary>
    public bool IsRow => Row != null;

    /// <summary>How many more picks the choice asks for.</summary>
    public int Remaining => Math.Max(Count - Made.Count, 0);

    /// <summary>The picks as they would stand with <paramref name="key"/> ticked or unticked. A tick beyond <see cref="Count"/> is not taken.</summary>
    public IReadOnlyList<string> Toggled(string key, bool on)
    {
        // Picking among rows when only one is wanted replaces the pick (a radio), so changing it needs no unpicking first.
        if (on && IsRow && Count == 1) return Options.Any(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? new[] { key } : Made;
        var picks = Made.Where(m => !m.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (on && picks.Count < Count && Options.Any(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) picks.Add(key);
        return picks;
    }

    /// <summary>The picks made, by the names the sheet shows (the key when an option has no name).</summary>
    public IReadOnlyList<string> MadeLabels =>
        Made.Select(key => Options.FirstOrDefault(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Label ?? key).ToList();
}

public sealed partial class SheetRuleEngine
{
    // ---- Ranked lists: skills and saving throws ----

    /// <summary>The target a grant names for the skills (<c>adds: [{ to: skills, ... }]</c>).</summary>
    public const string SkillsTarget = "skills";

    /// <summary>The target a grant names for the saving throws.</summary>
    public const string SavesTarget = "saves";

    /// <summary>The id of the skills choice a class entry carries for its first class (<c>adds: [{ to: skills, choice: class-skills, ... }]</c>, read through
    /// a source <c>{ field: class, firstOnly: true }</c>). Its picks stay what the class's skill count reads (see <c>ClassChoicesProperty</c>).</summary>
    public const string ClassSkillsChoiceId = "class-skills";

    /// <summary>The id of the choice a background's <c>a|b</c> skill word makes (<see cref="SkillRules.BackgroundChoices"/>); a second such word is <c>background-skills-2</c>.</summary>
    public const string BackgroundSkillsChoiceId = "background-skills";

    /// <summary>The id of the choice a background's Lore makes when it is a description or two subjects joined by "or" (<see cref="OpenSkillDefinition.BackgroundProperty"/>); a second is <c>background-lore-2</c>.</summary>
    public const string BackgroundLoreChoiceId = "background-lore";

    /// <summary>The prefix of the sheet keys that hold a choice's picks: <c>choice__{entryId}__{choiceId}</c>.</summary>
    public const string ChoicePrefix = "choice__";

    /// <summary>The key of the warning for a skill two sources both make trained (<see cref="SkillRules.WarnRepeatedTraining"/>).</summary>
    public const string SkillTrainedTwiceKey = "Actor.Rule.SkillTrainedTwice";

    /// <summary>The key of the warning for a skill the player picked that another source gives too, in a system without <see cref="SkillRules.WarnRepeatedTraining"/>.</summary>
    public const string SkillPickedTwiceKey = "Actor.Rule.SkillPickedTwice";

    /// <summary>The key of the warning for a choice the player has not made (or made in part).</summary>
    public const string ChoicePendingKey = "Actor.Rule.ChoicePending";

    /// <summary>The key of the warning for a choice the player's own ticks already cover but who has not confirmed it.</summary>
    public const string ChoiceConfirmKey = "Actor.Rule.ChoiceConfirm";

    /// <summary>The key of the violation for a pick that no longer fits its choice, or one too many.</summary>
    public const string ChoiceStaleKey = "Actor.Rule.ChoiceStale";

    /// <summary>Whether a warning or violation says a choice is open (made in part, or unconfirmed): never a reason to refuse a save.</summary>
    public static bool IsChoiceNotice(RuleViolation notice) => notice.Key is ChoicePendingKey or ChoiceConfirmKey or ChoiceRowPendingKey;

    /// <summary>The sheet key holding the picks of choice <paramref name="choiceId"/> of entry <paramref name="entryId"/>. The second copy
    /// of a repeatable pick (a feat taken twice) has its own: <c>choice__{entryId}#2__{choiceId}</c>.</summary>
    public static string ChoiceKey(string entryId, int copy, string choiceId) =>
        ChoicePrefix + entryId + (copy > 1 ? "#" + copy.ToString(CultureInfo.InvariantCulture) : string.Empty) + "__" + choiceId;

    /// <summary>The entry, copy and choice id a <see cref="ChoiceKey"/> was made from; null when <paramref name="key"/> is not one.</summary>
    public static (string EntryId, int Copy, string ChoiceId)? ParseChoiceKey(string key)
    {
        if (!key.StartsWith(ChoicePrefix, StringComparison.Ordinal)) return null;
        var rest = key[ChoicePrefix.Length..];
        var split = rest.IndexOf("__", StringComparison.Ordinal);
        if (split <= 0 || split + 2 >= rest.Length) return null;
        var entry = rest[..split];
        var copy = 1;
        var hash = entry.LastIndexOf('#');
        if (hash > 0 && int.TryParse(entry[(hash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 1)
        {
            copy = n;
            entry = entry[..hash];
        }

        return (entry, copy, rest[(split + 2)..]);
    }

    /// <summary>Writes the player's picks for a choice to the sheet (<see cref="PendingChoice.Key"/>): the keys as a list, or nothing when
    /// there are none. This is how a pick is made, changed or confirmed.</summary>
    public static void SetChoice(Dictionary<string, object> sheet, string choiceKey, IEnumerable<string> picks)
    {
        var list = picks.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToList();
        if (list.Count == 0) sheet.Remove(choiceKey);
        else sheet[choiceKey] = list;
    }

    /// <summary>Sets the rank the player gives a key themselves: it goes in the sheet list of that rank only, and comes out of the lists of the
    /// others (0 takes it out of all). <paramref name="names"/> are the ways the sheet may hold it (its key, its label).</summary>
    public static void SetOwnRank(Dictionary<string, object> sheet, IReadOnlyList<RankDefinition> ranks, int rank, params string[] names)
    {
        for (var i = 0; i < ranks.Count; i++)
        {
            var list = RawList(sheet, ranks[i].SheetKey);
            list.RemoveAll(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            if (i + 1 == rank && names.Length > 0) list.Add(names[0]);
            if (list.Count == 0) sheet.Remove(ranks[i].SheetKey);
            else sheet[ranks[i].SheetKey] = list.Cast<object>().ToList();
        }
    }

    /// <summary>As <see cref="SetOwnRank(Dictionary{string, object}, IReadOnlyList{RankDefinition}, int, string[])"/> for a key that may be an open skill's subject: every raw name of the lists that
    /// normalizes to the same subject (<c>lore:Desert Lore</c>, <c>lore:desert</c>) is taken out first, so removing a row removes the subject however it was typed.</summary>
    public static void SetOwnRank(Dictionary<string, object> sheet, IReadOnlyList<RankDefinition> ranks, int rank, SkillRules skills, string key)
    {
        if (skills.OpenOf(key) is not { } open)
        {
            SetOwnRank(sheet, ranks, rank, key);
            return;
        }

        var canonical = SkillRules.OpenKey(open.Skill, open.Subject);
        foreach (var definition in ranks)
        {
            var list = RawList(sheet, definition.SheetKey);
            if (list.RemoveAll(n => skills.OpenOf(n) is { } same && SkillRules.OpenKey(same.Skill, same.Subject).Equals(canonical, StringComparison.OrdinalIgnoreCase)) == 0) continue;
            if (list.Count == 0) sheet.Remove(definition.SheetKey);
            else sheet[definition.SheetKey] = list.Cast<object>().ToList();
        }

        SetOwnRank(sheet, ranks, rank, canonical);
    }

    /// <summary>The ranked list and rank a grant's <c>to</c> names: <c>skills</c> or <c>saves</c> (no rank), or a rank's own sheet list
    /// (<c>skillExpertise</c>: that rank). Null when <paramref name="to"/> is no ranked list.</summary>
    private (string Target, int? Rank)? RankTargetOf(string to)
    {
        if (Rules is not { } rules) return null;
        if (rules.Skills is { } skills)
        {
            if (to.Equals(SkillsTarget, StringComparison.OrdinalIgnoreCase)) return (SkillsTarget, null);
            if (to.Equals(SavesTarget, StringComparison.OrdinalIgnoreCase)) return (SavesTarget, null);
            var skill = skills.SkillRanks().ToList().FindIndex(r => r.SheetKey.Equals(to, StringComparison.OrdinalIgnoreCase));
            if (skill >= 0) return (SkillsTarget, skill + 1);
            var save = skills.SaveRanks().ToList().FindIndex(r => r.SheetKey.Equals(to, StringComparison.OrdinalIgnoreCase));
            if (save >= 0) return (SavesTarget, save + 1);
        }

        foreach (var list in rules.Ranked)
        {
            if (list.Key.Equals(to, StringComparison.OrdinalIgnoreCase)) return (list.Key, null);
            var index = rules.RanksFor(list).ToList().FindIndex(r => r.SheetKey.Equals(to, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) return (list.Key, index + 1);
        }

        return null;
    }

    /// <summary>One-time: the entries an earlier version recorded in <c>granted__{rank list}</c> when a feature added them to a rank list on
    /// the sheet are taken off the list again, and the record dropped. Grants to ranked lists live only in the evaluation now; a skill the
    /// player ticked themself was never recorded, so it stays.</summary>
    private void CleanUpGrantedRanks(Dictionary<string, object> sheet)
    {
        if (Rules?.Skills is not { } skills) return;
        foreach (var rank in skills.SkillRanks().Concat(skills.SaveRanks()))
        {
            var marker = GrantedPrefix + rank.SheetKey;
            if (!sheet.TryGetValue(marker, out var recorded)) continue;
            if (recorded is not (long or int or double))
            {
                var added = RawList(sheet, marker);
                var held = RawList(sheet, rank.SheetKey);
                if (held.RemoveAll(raw => added.Contains(raw, StringComparer.OrdinalIgnoreCase)) > 0)
                {
                    if (held.Count > 0) sheet[rank.SheetKey] = held.Cast<object>().ToList();
                    else sheet.Remove(rank.SheetKey);
                }
            }

            sheet.Remove(marker);
        }
    }

    /// <summary>Takes off the sheet the picks of choices whose entry is no longer on it (a class, a feat taken off), and those of a copy of
    /// a repeatable pick that is gone. A choice of a feature that merely does not apply now (a level lost) is kept, for if it comes back.
    /// Run on save, not on every edit (<see cref="Recompute"/> leaves them alone), so taking a feat off and putting it back while editing loses nothing.</summary>
    /// <param name="linked">Resolves the sheets this sheet's links point to. While a link is unknown (the sheet names a linked actor and none is supplied)
    /// nothing is pruned: the picks of the features that link brings cannot be told from stale ones. A known link whose sheet no longer holds the
    /// entry (or whose actor is gone) is an ordinary absence, and its picks are taken off.</param>
    public void PruneChoices(Dictionary<string, object> sheet, ILinkedSheets? linked = null)
    {
        if (Apart(sheet) is { } apart)
        {
            apart.PruneChoices(sheet, linked);
            return;
        }

        if (system.SheetKinds.Count > 0 && SheetLinks.AnyUnknown(SheetLayout.KindOf(system, sheet), sheet, linked)) return;
        var kind = SheetLayout.KindOf(system, sheet) is { Features.Count: > 0 } withFeatures ? withFeatures : null;
        if (Rules is not { Features.Count: > 0 } && kind == null) return;
        var stored = sheet.Keys.Where(k => k.StartsWith(ChoicePrefix, StringComparison.Ordinal)).ToList();
        if (stored.Count == 0) return;

        // How many times each entry that carries features is on the sheet, by the id the sheet stores and the id it resolves to.
        var held = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Count(string type, string raw)
        {
            held[raw] = held.GetValueOrDefault(raw) + 1;
            if (resolver.Resolve(type, raw) is { } entry && !entry.Id.Equals(raw, StringComparison.OrdinalIgnoreCase)) held[entry.Id] = held.GetValueOrDefault(entry.Id) + 1;
        }

        if (Rules is { Features.Count: > 0 } rules)
        {
            var views = ClassViews(sheet, new List<ClassLevel>());
            var perClass = new HashSet<string>(StringComparer.Ordinal);
            if (rules.Multiclass is { } multiclass)
            {
                perClass.Add(multiclass.ClassField);
                if (multiclass.SubclassField != null) perClass.Add(multiclass.SubclassField);
            }

            foreach (var source in rules.Features)
            {
                if (source.List != null)
                {
                    if (rules.Lists.FirstOrDefault(l => l.Key == source.List) is not { } list) continue;
                    foreach (var raw in RawList(sheet, list.Key)) Count(list.TargetEntityType, ParsePick(raw).Id);
                }
                else if (source.Field != null && system.ActorFields.FirstOrDefault(f => f.Key == source.Field)?.TargetEntityType is { } type)
                {
                    foreach (var view in perClass.Contains(source.Field) && !source.FirstOnly ? views : views.Take(1))
                    {
                        if (YamlValues.GetString(view, source.Field) is { Length: > 0 } id) Count(type, id);
                    }
                }
            }
        }

        // A sheet kind's own sources: the picks of the kind's lists.
        foreach (var source in kind?.Features ?? new List<FeatureSource>())
        {
            // A link source reads the linked sheet's picks: its entries are held through the link (the choices stay on this sheet, under the entry's id).
            if (source.Link != null)
            {
                foreach (var (_, entry) in LinkedEntries(system, kind!, source, resolver, sheet, linked)) held[entry.Id] = held.GetValueOrDefault(entry.Id) + 1;
                continue;
            }

            if (source.List == null || kind!.Lists.FirstOrDefault(l => l.Key == source.List) is not { Type: { } listType } list) continue;
            foreach (var id in PickIds(sheet, list.Key)) Count(listType, id);
        }

        foreach (var key in stored)
        {
            if (ParseChoiceKey(key) is not { } parsed) continue;
            if (held.GetValueOrDefault(parsed.EntryId) < parsed.Copy) sheet.Remove(key);
        }
    }

    // One ranked list while the engine works on it: the keys it ranks, the ranks the player set (Own), and the ranks features, the
    // background, the class and choices gave (Granted), with where each came from.
    private sealed class RankedList(string target, string label, IReadOnlyList<RankDefinition> ranks, IReadOnlyList<RankedKey> keys)
    {
        public string Target { get; } = target;
        public string Label { get; } = label;

        /// <summary>A general list's base number (10 for a DC); 0 for the skills and the saves.</summary>
        public int Base { get; init; }
        public IReadOnlyList<RankDefinition> Ranks { get; } = ranks;

        /// <summary>The keys the list is declared with.</summary>
        public IReadOnlyList<RankedKey> FixedKeys { get; } = keys;

        /// <summary>The open skills (<see cref="SkillRules.Open"/>) whose subjects the list takes as keys of their own; none for a list that has none.</summary>
        public IReadOnlyList<OpenSkillDefinition> OpenSkills { get; init; } = Array.Empty<OpenSkillDefinition>();

        // The subjects some source or the player named (lore:scribing), registered as they are met: each is a key of the list from then on.
        private readonly Dictionary<string, RankedKey> open = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The declared keys, then the open subjects met so far, in the order of their names.</summary>
        public IReadOnlyList<RankedKey> Keys => open.Count == 0 ? FixedKeys : FixedKeys.Concat(open.Values.OrderBy(k => k.Label, StringComparer.OrdinalIgnoreCase)).ToList();
        public Dictionary<string, int> Own { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> Granted { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<RankSource>> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The keys the player ticked at the first rank.</summary>
        public HashSet<string> FirstRankTicks { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Top => Ranks.Count;

        /// <summary>How many keys two sources both make trained (the book moves the second one's training to another skill): the number of skills that raise the trained-twice warning.</summary>
        public int RepeatedTraining() => Keys.Count(k => Sources.TryGetValue(k.Key, out var g)
            && g.Where(s => s.Rank == 1 && s.Kind is RankSourceKinds.Background or RankSourceKinds.Feature or RankSourceKinds.Choice).Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2);

        /// <summary>The rank a key holds at this point: the player's or a source's, whichever is higher.</summary>
        public int Now(string key) => Math.Max(Own.GetValueOrDefault(key), Granted.GetValueOrDefault(key));

        public RankedKey? Match(string name) =>
            FixedKeys.FirstOrDefault(k => k.Names.Contains(name, StringComparer.OrdinalIgnoreCase)) ?? Subject(name);

        /// <summary>The key of an open subject written <c>lore:scribing</c> (the subject normalized, so "Lore:Scribing " is the same key); null when the name is no such key.
        /// The key is registered, so it shows as a row of the list.</summary>
        public RankedKey? Subject(string name)
        {
            if (OpenSkills.Count == 0 || name.IndexOf(SkillRules.OpenSeparator) <= 0) return null;
            var head = name[..name.IndexOf(SkillRules.OpenSeparator)].Trim();
            if (OpenSkills.FirstOrDefault(o => o.Key.Equals(head, StringComparison.OrdinalIgnoreCase)) is not { } skill) return null;
            var subject = SkillRules.NormalizeSubject(name[(name.IndexOf(SkillRules.OpenSeparator) + 1)..], skill);
            if (subject.Length == 0) return null;
            var key = SkillRules.OpenKey(skill, subject);
            if (!open.TryGetValue(key, out var found)) open[key] = found = new RankedKey(key, skill.LabelOf(subject), skill.Attribute, new[] { key }, skill);
            return found;
        }

        /// <summary>The keys a source gives a rank of 1 or more without needing the player's own ranks: the background, fixed ranks, choices with
        /// no <c>minRank</c>. Only these excuse a tick from the class's skill count; an expertise pick needs the proficiency it sits on.</summary>
        public HashSet<string> Independent { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gives <paramref name="key"/> at least <paramref name="rank"/>, noting where from. <paramref name="independent"/>: the
        /// source holds whatever the player has ticked.</summary>
        public void Give(string key, int rank, string kind, string name, ActiveFeature? feature, bool independent = false)
        {
            if (independent && rank >= 1) Independent.Add(key);
            if (rank > Granted.GetValueOrDefault(key)) Granted[key] = rank;
            if (!Sources.TryGetValue(key, out var sources)) Sources[key] = sources = new List<RankSource>();
            sources.Add(new RankSource(rank, kind, name, feature));
        }

        /// <summary>A rank step up from where the key stands, capped at the top.</summary>
        public void Raise(string key, int steps, string name, ActiveFeature? feature)
        {
            var rank = Math.Min(Top, Now(key) + steps);
            Give(key, rank, RankSourceKinds.Raise, name, feature, independent: Now(key) == 0); // a raise from nothing is a rank of its own
        }
    }

    /// <summary><see cref="OpenSkill"/> is set for an open subject (<c>lore:scribing</c>): such a key is only offered by a choice that names it.</summary>
    private sealed record RankedKey(string Key, string Label, string? Attribute, IReadOnlyList<string> Names, OpenSkillDefinition? OpenSkill = null);

    private sealed record ChoiceInstance(ActiveFeature Feature, FeatureAdd Add, FeatureChoice Choice, string Key);

    private IReadOnlyList<RankedList> BuildRankedLists(SkillRules rules)
    {
        var skills = new RankedList(SkillsTarget, rules.Label, rules.SkillRanks(),
            rules.List.Select(s => new RankedKey(s.Key, s.Label, s.Attribute, new[] { s.Key, s.Label, s.CanonicalLabel ?? s.Label })).ToList()) { OpenSkills = rules.Open };
        var saves = new RankedList(SavesTarget, "Saving throws", rules.SaveRanks(),
            // A system that names its saving throws (Fortitude, Reflex, Will) has those and no others; the rest have one per attribute.
            system.Attributes.Where(a => a.Save != null || system.Attributes.All(other => other.Save == null)).Select(a => new RankedKey(a.Key, a.SaveLabel, a.Key,
                new[] { a.Key, a.Save, a.Abbreviation, a.Label, a.CanonicalAbbreviation, a.CanonicalLabel }.Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList())).ToList());
        return new[] { skills, saves };
    }

    /// <summary>A rank named by key or number: 0 is none, 1 the first rank listed. <paramref name="fallback"/> when nothing is named; null
    /// when the name is no rank of the list.</summary>
    private static int? ResolveRank(RankedList list, string? text, int fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        text = text.Trim();
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number <= list.Top ? number : null;
        var index = list.Ranks.ToList().FindIndex(r => r.Key.Equals(text, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index + 1 : text.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0 : null;
    }

    private void WarnFeature(SheetEvaluation result, HashSet<string> warned, string name)
    {
        if (!warned.Add(name)) return;
        // The general lists' pass and the skills' pass each keep a set: a feature with a bad grant in both says it once.
        if (Rules?.Ranked.Count > 0 && result.Warnings.Any(w => w.Key == "Actor.Rule.FeatureError" && w.Args is { Count: 1 } a && Equals(a[0], name))) return;
        result.Warnings.Add(new RuleViolation("features", $"{name}: what this feature grants can't be worked out, so it is left out. The GM can check the entry.", "Actor.Rule.FeatureError", new object?[] { name }));
    }

    /// <summary>
    /// The skills' and the saving throws' ranks, in one pass per list (no loop): the player's own ranks, then fixed sources (the background, the
    /// class's saves, fixed <c>adds</c>), then the choices that put keys at a rank (lowest <c>minRank</c> first, each checked against the ranks so
    /// far without its own picks, so Skilled's picks can feed Expertise), then <c>raise</c> grants, fixed and chosen. The highest rank wins; ranks
    /// are not modifiers, so <c>sheetRules.stacking</c> does not touch them. Fills <see cref="SheetEvaluation.Skills"/>,
    /// <see cref="SheetEvaluation.SavingThrows"/> and the choice lists; returns the skills' list for the checks that follow.
    /// </summary>
    private RankedList? EvaluateRanks(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, IReadOnlyList<RankedList> lists, SkillRules? skillRules)
    {
        var warned = new HashSet<string>(StringComparer.Ordinal);

        foreach (var list in lists)
        {
            // The player's own ranks: the highest sheet list that names a key. A name that is no key of the list is said once.
            var unknown = new List<(string Name, string SheetKey)>();
            for (var i = 0; i < list.Ranks.Count; i++)
            {
                foreach (var name in RawList(sheet, list.Ranks[i].SheetKey))
                {
                    if (list.Match(name) is not { } key)
                    {
                        unknown.Add((name, list.Ranks[i].SheetKey));
                        continue;
                    }

                    if (i + 1 > list.Own.GetValueOrDefault(key.Key)) list.Own[key.Key] = i + 1;
                    if (i == 0) list.FirstRankTicks.Add(key.Key);
                }
            }

            foreach (var (name, sheetKey) in unknown.DistinctBy(u => u.Name, StringComparer.OrdinalIgnoreCase))
            {
                var what = list.Target == SkillsTarget ? "a skill this system has" : list.Target == SavesTarget ? "a saving throw this system has" : "on this list";
                result.Warnings.Add(new RuleViolation(sheetKey, $"{list.Label}: \"{name}\" is not {what}."));
            }
        }

        var skills = lists.FirstOrDefault(l => l.Target == SkillsTarget);
        var saves = lists.FirstOrDefault(l => l.Target == SavesTarget);

        // Fixed sources: the background gives skills, the first class gives saving throws, both at the first rank.
        // A background word written a|b (BackgroundChoices) is no skill: it is a pick between those skills, made below with the other choices.
        ContentEntry? pickingBackground = null;
        var backgroundPicks = new List<string[]>();
        // The background's Lore (SkillRules.Open): a plain subject is trained like its skills; two joined by "or" are a pick between them; a longer text is a description of a subject the player names.
        var lorePicks = new List<(OpenSkillDefinition Open, IReadOnlyList<string> From)>();
        ContentEntry? loreBackground = null;
        if (skillRules is { } rules && skills != null && saves != null)
        {
            if (ReferencedEntry(rules.BackgroundField, sheet) is { } background)
            {
                var listed = background.Properties.GetValueOrDefault(rules.BackgroundProperty);
                foreach (var name in Names(listed))
                {
                    if (rules.BackgroundChoices && name.Contains('|', StringComparison.Ordinal))
                    {
                        pickingBackground = background;
                        backgroundPicks.Add(name.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    }
                    else if (skills.Match(name) is { } key) skills.Give(key.Key, 1, RankSourceKinds.Background, background.Name, null, independent: true);
                }

                foreach (var open in rules.Open.Where(o => !string.IsNullOrWhiteSpace(o.BackgroundProperty)))
                {
                    var text = background.Properties.GetValueOrDefault(open.BackgroundProperty!)?.ToString()?.Trim() ?? string.Empty;
                    var subjects = text.Split(" or ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var oneWord = subjects.Length > 0 && subjects.All(s => s.Length > 0 && !s.Contains(' ', StringComparison.Ordinal));
                    if (oneWord && subjects.Length == 1)
                    {
                        if (skills.Subject(SkillRules.OpenKey(open, SkillRules.NormalizeSubject(subjects[0], open))) is { } key) skills.Give(key.Key, 1, RankSourceKinds.Background, background.Name, null, independent: true);
                    }
                    else if (text.Length > 0)
                    {
                        loreBackground = background;
                        lorePicks.Add((open, oneWord ? subjects.Select(s => SkillRules.OpenKey(open, SkillRules.NormalizeSubject(s, open))).ToList() : new[] { open.Key }));
                    }
                }
            }

            if (FirstClass(sheet, result, rules.ClassField) is { } firstClass)
            {
                foreach (var attribute in AttributesNamedIn(firstClass.Properties.GetValueOrDefault(rules.SavingThrowsProperty)))
                {
                    if (saves.Match(attribute) is { } key) saves.Give(key.Key, 1, RankSourceKinds.Class, firstClass.Name, null, independent: true);
                }
            }
        }

        // Grants: fixed ranks now, raises and choices in their turn below.
        var fixedRanks = new List<(RankedList List, ActiveFeature Feature, FeatureAdd Add, int Rank)>();
        var fixedRaises = new List<(RankedList List, ActiveFeature Feature, FeatureAdd Add)>();
        var choices = new List<(RankedList List, ChoiceInstance Choice)>();
        // A row choice of the entry with the same id would share its picks: the keys of the row choices are taken already.
        var keysSeen = result.PendingChoices.Concat(result.MadeChoices).Where(c => c.IsRow).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        keysSeen.UnionWith(result.RankChoiceKeys);
        foreach (var feature in result.Features.Where(f => !f.OnKind)) // a sheet kind's features are read by EvaluateKeyedChoices
        {
            foreach (var add in feature.Adds)
            {
                if (RankTargetOf(add.To) is not { } target)
                {
                    // A choice over a list's entries, or of a value, is the entry choices' (EvaluateEntryChoices); any other list is not supported.
                    // Said in the skills' pass when the system has skills, in the general lists' pass when it has none: once either way.
                    if ((skillRules != null || Rules?.Skills == null) && add.Choice != null && !IsEntryChoice(add) && !add.IsValueChoice && !add.IsMarkOnly)
                        WarnFeature(result, warned, feature.Name);
                    continue;
                }

                // A grant to a list the other pass owns is that pass's.
                if (lists.FirstOrDefault(l => l.Target.Equals(target.Target, StringComparison.OrdinalIgnoreCase)) is not { } list) continue;
                if (!AddApplies(feature, add)) continue;
                if (add.Raise != 0 && add.Rank != null)
                {
                    WarnFeature(result, warned, feature.Name); // rank and raise exclude each other
                    continue;
                }

                if (add.Choice is { } choice)
                {
                    var key = ChoiceKey(feature.Source.Id, feature.Copy, feature.ScopedChoiceId(choice.Id));
                    if (!keysSeen.Add(key))
                    {
                        WarnFeature(result, warned, feature.Name); // two choices of one entry with one id would share their picks
                        continue;
                    }

                    if (skillRules == null) result.RankChoiceKeys.Add(key);
                    choices.Add((list, new ChoiceInstance(feature, add, choice, key)));
                }
                else if (add.Raise > 0)
                {
                    fixedRaises.Add((list, feature, add));
                }
                else if (ResolveRank(list, add.Rank, target.Rank ?? 1) is { } rank and > 0)
                {
                    fixedRanks.Add((list, feature, add, rank));
                }
                else
                {
                    WarnFeature(result, warned, feature.Name); // a rank the list does not have
                }
            }
        }

        // The background's a|b words: each is a choice of one skill among its options, at the first rank. It is the choice of a feature of the background's own (named
        // for the field it comes from, "Trained skills"), so it is stored, warned and shown as any other choice. It runs with the others, after the fixed ranks, so a skill
        // the background or the class already trains is not offered again.
        if (pickingBackground != null && skills != null && skillRules != null)
        {
            var fieldLabel = system.EntityTypes.FirstOrDefault(t => t.Type == pickingBackground.Type)?.Fields.FirstOrDefault(f => f.Key == skillRules.BackgroundProperty)?.Label;
            var number = 0;
            foreach (var words in backgroundPicks)
            {
                var id = ++number == 1 ? BackgroundSkillsChoiceId : BackgroundSkillsChoiceId + "-" + number;
                var choice = new FeatureChoice(id, true, 1, words, null, null, null);
                var add = new FeatureAdd(SkillsTarget, Array.Empty<string>(), null, null, 0, choice);
                var feature = new ActiveFeature(string.IsNullOrWhiteSpace(fieldLabel) ? skillRules.BackgroundProperty : fieldLabel!, null, pickingBackground, null, sheet, null,
                    Array.Empty<FeatureModifier>(), new[] { add }, null);
                var key = ChoiceKey(pickingBackground.Id, 1, id);
                if (keysSeen.Add(key)) choices.Add((skills, new ChoiceInstance(feature, add, choice, key)));
            }
        }

        // The background's Lore picks: a choice of one subject at the first rank, stored as the skill pick is (`background-lore`, `-2` for a second family).
        if (loreBackground != null && skills != null && skillRules != null)
        {
            var number = 0;
            foreach (var (open, from) in lorePicks)
            {
                var id = ++number == 1 ? BackgroundLoreChoiceId : BackgroundLoreChoiceId + "-" + number;
                var fieldLabel = system.EntityTypes.FirstOrDefault(t => t.Type == loreBackground.Type)?.Fields.FirstOrDefault(f => f.Key == open.BackgroundProperty)?.Label;
                var choice = new FeatureChoice(id, true, 1, from, null, null, null);
                var add = new FeatureAdd(SkillsTarget, Array.Empty<string>(), null, null, 0, choice);
                var feature = new ActiveFeature(string.IsNullOrWhiteSpace(fieldLabel) ? open.BackgroundProperty! : fieldLabel!, null, loreBackground, null, sheet, null,
                    Array.Empty<FeatureModifier>(), new[] { add }, null);
                var key = ChoiceKey(loreBackground.Id, 1, id);
                if (keysSeen.Add(key)) choices.Add((skills, new ChoiceInstance(feature, add, choice, key)));
            }
        }

        string SourceName(ActiveFeature f) => f.Name.Equals(f.Source.Name, StringComparison.OrdinalIgnoreCase) ? f.Name : $"{f.Source.Name}: {f.Name}";

        // On a list of one key, a grant may leave its entries out: it means that key.
        // A grant that names no entry on a list of several keys says nothing about which one: it is said, not guessed.
        IEnumerable<string> EntriesOf(RankedList list, FeatureAdd add, ActiveFeature feature)
        {
            if (add.Entries.Count > 0) return add.Entries;
            if (list.Keys.Count == 1) return new[] { list.Keys[0].Key };
            WarnFeature(result, warned, feature.Name);
            return Array.Empty<string>();
        }

        foreach (var (list, feature, add, rank) in fixedRanks)
        {
            foreach (var name in EntriesOf(list, add, feature))
            {
                if (list.Match(name) is { } key) list.Give(key.Key, rank, RankSourceKinds.Feature, SourceName(feature), feature, independent: true);
                else WarnFeature(result, warned, feature.Name);
            }
        }

        foreach (var list in lists)
        {
            // Choices that set a rank, lowest minRank first; the sort is stable, so equals keep the order of the features.
            var ordered = choices.Where(c => c.List == list && c.Choice.Add.Raise == 0)
                .OrderBy(c => ResolveRank(list, c.Choice.Choice.MinRank, 0) ?? 0).Select(c => c.Choice);
            foreach (var choice in ordered) ApplyChoice(list, choice, sheet, result, warned, SourceName(choice.Feature));

            foreach (var (_, feature, add) in fixedRaises.Where(r => r.List == list))
            {
                foreach (var name in EntriesOf(list, add, feature).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (list.Match(name) is { } key) list.Raise(key.Key, add.Raise, SourceName(feature), feature);
                    else WarnFeature(result, warned, feature.Name);
                }
            }

            var raises = choices.Where(c => c.List == list && c.Choice.Add.Raise > 0)
                .OrderBy(c => ResolveRank(list, c.Choice.Choice.MinRank, 0) ?? 0).Select(c => c.Choice);
            foreach (var choice in raises) ApplyChoice(list, choice, sheet, result, warned, SourceName(choice.Feature));
        }

        // A skill two sources both make trained: the book has the second source's training go to another skill of the player's choice (rules `backgrounds`, `initial-proficiencies`,
        // `skills`). The sheet has no shape for moving a grant, so it says so, and the player ticks the other skill themself. Only first-rank grants count, not a rank step up.
        if (skillRules is { WarnRepeatedTraining: true } && skills != null)
        {
            // The player's own replacement: a skill they ticked that no source trains. One for each repeat clears the warning, so it is a to-do the player can finish.
            var repeats = skills.RepeatedTraining();
            var replacements = skills.Keys.Count(k => skills.Own.GetValueOrDefault(k.Key) >= 1 && skills.Granted.GetValueOrDefault(k.Key) < 1);
            foreach (var key in repeats > replacements ? skills.Keys : Array.Empty<RankedKey>())
            {
                if (!skills.Sources.TryGetValue(key.Key, out var given)) continue;
                var trained = given.Where(s => s.Rank == 1 && s.Kind is RankSourceKinds.Background or RankSourceKinds.Feature or RankSourceKinds.Choice).Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (trained.Count < 2) continue;
                result.Warnings.Add(new RuleViolation(skillRules.SkillRanks()[0].SheetKey, $"{key.Label}: trained by {string.Join(" and ", trained)}. You become trained in another skill of your choice instead; tick it yourself.",
                    SkillTrainedTwiceKey, new object?[] { key.Label, string.Join(", ", trained) }));
            }
        }

        // Elsewhere, a pick of the player's own that lands on a skill they already have from another source is wasted: said, so they can pick another. Two fixed grants are nobody's pick.
        else if (skillRules != null && skills != null)
        {
            foreach (var key in skills.Keys)
            {
                if (!skills.Sources.TryGetValue(key.Key, out var given)) continue;
                var first = given.Where(s => s.Rank == 1 && s.Kind is RankSourceKinds.Background or RankSourceKinds.Feature or RankSourceKinds.Choice).ToList();
                var names = first.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (names.Count < 2 || first.All(s => s.Kind != RankSourceKinds.Choice)) continue;
                result.Warnings.Add(new RuleViolation(skillRules.SkillRanks()[0].SheetKey, $"{key.Label}: you have it from more than one source ({string.Join(", ", names)}). The second one adds nothing, so you can pick another skill.",
                    SkillPickedTwiceKey, new object?[] { key.Label, string.Join(", ", names) }));
            }
        }

        // Values: what each rank is worth, worked out once and only if a key holds it.
        var values = new Dictionary<(string Target, int Rank), int>();
        int ValueOf(RankedList list, int rank)
        {
            if (rank <= 0) return 0;
            if (values.TryGetValue((list.Target, rank), out var known)) return known;
            var definition = list.Ranks[rank - 1];
            var worked = rank;
            if (!string.IsNullOrWhiteSpace(definition.Value))
            {
                try
                {
                    var numbers = FormulaContext(sheet);
                    foreach (var (name, number) in DerivedNumbers(result)) numbers[name] = number;
                    worked = (int)EvaluateFormula(sheet, numbers, definition.Value);
                }
                catch (Exception)
                {
                    var warning = FormulaError(definition.Key, string.IsNullOrWhiteSpace(definition.Label) ? definition.Key : definition.Label);
                    // Lists that take another list's ranks share their formulas: one warning for the same words, not one per list.
                    var repeated = Rules?.Ranked.Count > 0 && result.Warnings.Any(w => w.FieldKey == warning.FieldKey && w.Message == warning.Message);
                    if (!repeated) result.Warnings.Add(warning);
                    worked = 0;
                }
            }

            return values[(list.Target, rank)] = worked;
        }

        var creature = CreatureSheets.TypeOf(system, sheet);

        SkillScore ScoreOf(RankedList list, RankedKey key)
        {
            var rank = list.Now(key.Key);
            var label = rank > 0 ? (string.IsNullOrWhiteSpace(list.Ranks[rank - 1].Label) ? list.Ranks[rank - 1].Key : list.Ranks[rank - 1].Label) : null;
            var rankBonus = ValueOf(list, rank);
            // What features add to this check or save through the roll targets (docs/ROLL_BONUSES_DESIGN.md): the always-on numbers are in the bonus.
            var general = list.Target != SkillsTarget && list.Target != SavesTarget;
            // A general list has no roll site: its score is read where it is used, and the number is the list's base, the attribute and the rank.
            var site = general ? null : SiteBonus(result, list.Target == SkillsTarget ? SkillSite(key.Key) : SaveSite(key.Key));
            // A creature's block prints the whole number (its proficiency is in it), and one it does not print is the bare modifier.
            var printed = general || creature == null ? null : CreatureSheets.PrintedBonus(system, sheet, list.Target == SavesTarget, key.Key, key.Label);
            return new SkillScore(key.Key, key.Label, key.Attribute ?? string.Empty, rank >= 1, rank >= 2,
                (printed ?? list.Base + ModifierOf(sheet, result, key.Attribute ?? string.Empty) + rankBonus) + (site?.Number ?? 0), rank, label,
                list.Sources.TryGetValue(key.Key, out var sources) ? sources : Array.Empty<RankSource>(), list.Own.GetValueOrDefault(key.Key), rankBonus)
            {
                Printed = printed != null,
                Extra = site?.Number ?? 0,
                Bonuses = site?.Bonuses ?? Array.Empty<RollBonus>()
            };
        }

        foreach (var list in lists)
        {
            // An open subject is a row only while it is held at some rank: one a choice merely offered (the second of two Lore subjects a background names) is not.
            var keys = list.Keys.Where(k => k.OpenSkill == null || list.Now(k.Key) > 0).ToList();
            if (list.Target == SkillsTarget) result.Skills.AddRange(keys.Select(k => ScoreOf(list, k)));
            else if (list.Target == SavesTarget) result.SavingThrows.AddRange(keys.Select(k => ScoreOf(list, k)));
            else result.Ranked[list.Target] = keys.Select(k => ScoreOf(list, k)).ToList();
        }

        // What each rank is worth now, held or not, so the level-up can say how the numbers move.
        foreach (var list in lists)
        {
            for (var i = 0; i < list.Ranks.Count; i++)
            {
                var definition = list.Ranks[i];
                result.RankValues.Add(new RankValue(list.Target, i + 1, definition.Key, string.IsNullOrWhiteSpace(definition.Label) ? definition.Key : definition.Label, ValueOf(list, i + 1)));
            }
        }

        return skills;
    }

    /// <summary>The general ranked lists (<c>sheetRules.ranked</c>), worked out right after the features: their ranks, as the skills' pass works out
    /// the skills', and each published list's scores as derived values (base + attribute + rank value + the key's own modifiers, which stack once).
    /// The published value does not read the roll targets (<c>check</c>, <c>save</c>): a condition on perception would count twice. Known limit: a
    /// feature's amount or <c>when</c>, and a derived formula, that names a published value cannot read it: those are worked out in <see cref="EvaluateFeatures"/> and before it.</summary>
    private void EvaluateRankedLists(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules is not { Ranked.Count: > 0 } rules) return;
        EvaluateRanks(sheet, result, BuildGeneralLists(sheet, result), null);
        foreach (var list in rules.Ranked.Where(l => l.Publish))
        {
            if (!result.Ranked.TryGetValue(list.Key, out var scores)) continue;
            foreach (var score in scores)
            {
                var pending = result.Pending.GetValueOrDefault(score.Key) ?? new List<(ActiveFeature Feature, string? Type, int Amount)>();
                result.Derived[score.Key] = (long)WithModifiers(score.Bonus, pending, score.Key, result.Granted);
                result.DerivedInputs[score.Key] = new Dictionary<string, double>
                {
                    ["base"] = list.Base,
                    ["rank"] = score.RankBonus,
                    ["attribute"] = score.Bonus - list.Base - score.RankBonus
                };
            }
        }
    }

    /// <summary>The attribute the player's boost from <paramref name="field"/>'s entry went to, when one of its slots offers all of <paramref name="options"/> and is picked (or stands for the class's key attribute).</summary>
    private string? PickedKeyBoost(string field, IReadOnlyList<string> options, SheetEvaluation result)
    {
        var source = Rules?.Attributes?.Boosts?.Sources.FirstOrDefault(s => s.Field == field);
        var summary = source == null ? null : result.Attributes?.Boosts?.Sources.FirstOrDefault(s => s.Key == source.Key);
        return summary?.Slots.FirstOrDefault(s => s.Kind == BoostKinds.OneOf && s.Picked != null && options.All(o => s.Options.Contains(o)))?.Picked;
    }

    /// <summary>The attribute a held <see cref="FeatureGrant"/> names for the list, while no other feature gives the list a rank; null otherwise.</summary>
    private string? GrantedAttribute(RankedListRule rule, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var naming = Rules!.Grants.Where(g => g.Attributes.Keys.Contains(rule.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        if (naming.Count == 0) return null;
        bool Grants(FeatureGrant grant, ActiveFeature feature) => IsNamedFeature(feature, grant.Feature, grant.Source);
        if (result.Features.Any(f => f.Adds.Any(a => a.To.Equals(rule.Key, StringComparison.OrdinalIgnoreCase)) && !naming.Any(g => Grants(g, f)))) return null;
        return naming.Where(g => result.Features.Any(f => Grants(g, f)))
            .Select(g => g.Attributes.First(a => a.Key.Equals(rule.Key, StringComparison.OrdinalIgnoreCase)).Value)
            .OrderByDescending(a => ModifierOf(sheet, result, a)).FirstOrDefault();
    }

    private IReadOnlyList<RankedList> BuildGeneralLists(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var rules = Rules!;
        var lists = new List<RankedList>();
        foreach (var rule in rules.Ranked)
        {
            // The attribute a referenced entry names (the class's key attribute), read as the saving throws' property is.
            string? fromEntry = null;
            if (rule.AttributeFrom is { } from)
            {
                var classField = rules.Multiclass?.ClassField ?? rules.Skills?.ClassField ?? "class";
                var entry = from.Field == classField ? FirstClass(sheet, result, from.Field) : ReferencedEntry(from.Field, sheet);
                var named = entry?.Properties.GetValueOrDefault(from.Property);
                List<string>? choiceOptions = null;
                if (named is string choice && choice.Contains('|', StringComparison.Ordinal))
                {
                    // "str|dex": a choice between attributes. The class DC cannot know which one the player chose, so the one with the higher modifier counts.
                    choiceOptions = AttributesNamedIn(AttributeWords(choice));
                    fromEntry = choiceOptions.OrderByDescending(a => ModifierOf(sheet, result, a)).FirstOrDefault();
                }
                else
                {
                    fromEntry = entry == null ? null : AttributesNamedIn(named).FirstOrDefault();
                }

                // What a second entry allows joins the choice (a rogue's racket may allow Strength beside the class's Dexterity). The key attribute is the one the player put the class's boost in
                // (the boost slot that offers all of them); with no such pick (a typed-in sheet, or no boosts built), the higher modifier of them all counts.
                if (entry != null)
                {
                    var extra = from.Also is { } also ? AttributesNamedIn(AttributeWords(ReferencedEntry(also.Field, sheet)?.Properties.GetValueOrDefault(also.Property))) : new List<string>();
                    var all = (choiceOptions ?? (fromEntry == null ? new List<string>() : new List<string> { fromEntry })).Concat(extra).Distinct().ToList();
                    if (all.Count > 1) fromEntry = PickedKeyBoost(from.Field, all, result) ?? all.OrderByDescending(a => ModifierOf(sheet, result, a)).FirstOrDefault();
                }
            }

            fromEntry = GrantedAttribute(rule, sheet, result) ?? fromEntry;
            var keys = rule.Keys().Select(k => new RankedKey(k.Key, string.IsNullOrEmpty(k.Label) ? k.Key : k.Label, k.Attribute ?? rule.Attribute ?? fromEntry,
                new[] { k.Key, k.Label, k.CanonicalLabel ?? k.Label }.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())).ToList();
            lists.Add(new RankedList(rule.Key, string.IsNullOrEmpty(rule.Label) ? rule.Key : rule.Label, rules.RanksFor(rule), keys) { Base = rule.Base });
        }

        return lists;
    }

    /// <summary>One choice, in its turn: which of the stored picks still fit (the rest are violations: choose again), which keys the player
    /// may pick now, the ranks the valid picks give, and whether the choice is open. A choice with nothing stored adopts the player's own ticks
    /// when they already cover it.</summary>
    private void ApplyChoice(RankedList list, ChoiceInstance instance, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, HashSet<string> warned, string sourceName)
    {
        var (feature, add, choice, storeKey) = instance;
        var raise = add.Raise > 0;
        var rank = raise ? (int?)null : ResolveRank(list, add.Rank, 1);
        var min = ResolveRank(list, choice.MinRank, 0);
        var max = ResolveRank(list, choice.MaxRank, list.Top);
        if (min == null || max == null || (rank == null && !raise) || rank == 0)
        {
            WarnFeature(result, warned, feature.Name);
            return;
        }

        // A word of `from` that names an open skill's family (`lore`) lets the player name any subject of it; the subjects named in full (`lore:legal`) are options like fixed skills.
        var typed = choice.From?.Select(n => list.OpenSkills.FirstOrDefault(o => o.Key.Equals(n, StringComparison.OrdinalIgnoreCase))).OfType<OpenSkillDefinition>().FirstOrDefault();
        var from = choice.From?.Select(n => list.Match(n)?.Key).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The first class's own pick of skills (a grant on the class entry): its picks are not "beyond the class's skills", they are those
        // skills, so the class count still reads the ticks and a pick the player makes through the choice is not an over-pick.
        var isClassChoice = list.Target == SkillsTarget && choice.Id == ClassSkillsChoiceId && Rules?.Skills is { } classRules && FirstClass(sheet, result, classRules.ClassField) is { } firstOwner
            && firstOwner.Type == feature.Source.Type && firstOwner.Id.Equals(feature.Source.Id, StringComparison.OrdinalIgnoreCase);

        // Whether a key fits, by the ranks so far: this choice's own picks are not in them yet, so a pick never props up itself.
        // An open subject is only a pick of a choice that names it or its family: "any skill" never offers the Lore subjects the sheet happens to hold.
        bool Fits(RankedKey key) =>
            (key.OpenSkill != null ? from?.Contains(key.Key) == true || typed == key.OpenSkill : from == null || from.Contains(key.Key)) && FilterAllows(key, choice)
            && list.Now(key.Key) >= min.Value && list.Now(key.Key) <= max.Value && (!raise || list.Now(key.Key) < list.Top);

        var offered = list.Keys.Where(k => Fits(k) && list.Now(k.Key) < (raise ? list.Top : rank!.Value)).ToList();

        var stored = RawList(sheet, storeKey);
        var valid = new List<RankedKey>();
        var stale = new List<string>();
        foreach (var name in stored)
        {
            if (list.Match(name) is { } key && Fits(key) && valid.All(v => v.Key != key.Key) && valid.Count < choice.Choose) valid.Add(key);
            else stale.Add(list.Match(name)?.Label ?? name);
        }

        var adopted = false;
        if (stored.Count == 0 && !raise && choice.MinRank != null)
        {
            // A choice that builds on a rank the key already has (expertise on a proficiency): the player's own ticks, made before the
            // choice existed, already put enough eligible keys at its rank. Count them as the picks.
            var covered = list.Keys.Where(k => Fits(k) && list.Own.GetValueOrDefault(k.Key) >= rank!.Value && list.Granted.GetValueOrDefault(k.Key) < rank.Value).ToList();
            if (covered.Count >= choice.Choose)
            {
                valid = covered.Take(choice.Choose).ToList();
                adopted = true;
            }
        }
        else if (stored.Count == 0 && !raise && choice.MinRank == null && list.Target == SkillsTarget && rank == 1 && Rules?.Skills is { } skillRules)
        {
            // A plain pick at the first rank (Keen Senses, Primal Knowledge): the player's own first-rank ticks include the background's
            // (a source's, not counted here) and the first class's allowance. Only the ticks beyond that allowance can be this pick, and only
            // when the class's allowance is known (one class, a number in its entry). Otherwise it stays open: taking class-skill ticks as
            // the picks would hide a real over-pick.
            var ticks = list.Keys.Where(k => list.FirstRankTicks.Contains(k.Key) && !list.Independent.Contains(k.Key)).ToList();
            var covered = ticks.Where(k => Fits(k) && list.Granted.GetValueOrDefault(k.Key) < rank.Value).ToList();
            if (isClassChoice)
            {
                // The first class's own skill pick, which runs first: the player's ticks within its list are the picks (all of them: Confirm;
                // fewer: they hold and the rest is still to pick).
                if (covered.Count > 0)
                {
                    valid = covered.Take(choice.Choose).ToList();
                    adopted = covered.Count >= choice.Choose;
                }
            }
            else
            {
                var allowed = result.Classes.Count <= 1 && FirstClass(sheet, result, skillRules.ClassField) is { } firstClass
                    ? ChoiceCount(firstClass.Properties.GetValueOrDefault(skillRules.ClassChoicesProperty))
                    : null;
                if (allowed.HasValue && ticks.Count - allowed.Value >= choice.Choose && covered.Count >= choice.Choose)
                {
                    valid = covered.Take(choice.Choose).ToList();
                    adopted = true;
                }
            }
        }

        foreach (var name in stale)
        {
            result.Violations.Add(new RuleViolation(storeKey, $"{feature.Name} ({feature.Source.Name}): \"{name}\" no longer fits this choice. Choose again.", ChoiceStaleKey,
                new object?[] { feature.Name, feature.Source, name }));
        }

        foreach (var key in valid)
        {
            if (raise) list.Raise(key.Key, add.Raise, sourceName, feature);
            else list.Give(key.Key, rank!.Value, RankSourceKinds.Choice, sourceName, feature, independent: min.Value == 0 && !isClassChoice);
        }

        // A subject the player may name is always one more thing to pick, so the choice is open until it is made.
        var open = offered.Count(k => valid.All(v => v.Key != k.Key)) + (typed != null ? 1 : 0);
        var remaining = choice.Choose - valid.Count;
        var options = list.Keys.Where(k => offered.Contains(k) || valid.Contains(k)).Select(k => new ChoiceOption(k.Key, k.Label)).ToList();
        var pending = new PendingChoice(storeKey, feature.Name, feature.Source.Name, choice.Choose, valid.Select(v => v.Key).ToList(), options,
            raise ? null : rank, list.Target, raise, adopted, feature, choice.MinRank == null ? null : min, choice.MaxRank == null ? null : max, OpenSkill: typed);

        if (adopted)
        {
            result.PendingChoices.Add(pending);
            result.Warnings.Add(new RuleViolation(storeKey, $"{feature.Name} ({feature.Source.Name}): your {valid.Count} {list.Label.ToLowerInvariant()} already match this choice. Confirm them.",
                ChoiceConfirmKey, new object?[] { feature.Name, feature.Source, valid.Count, list.Label }));
        }
        else if (remaining > 0 && open > 0)
        {
            result.PendingChoices.Add(pending);
            result.Warnings.Add(new RuleViolation(storeKey, $"{feature.Name} ({feature.Source.Name}): choose {Math.Min(remaining, open)} more {list.Label.ToLowerInvariant()}.",
                ChoicePendingKey, new object?[] { feature.Name, feature.Source, Math.Min(remaining, open), list.Label }));
        }
        else if (valid.Count > 0)
        {
            result.MadeChoices.Add(pending);
        }
    }

    /// <summary>Whether a key passes a choice's filter on the key's own fields (<c>from: { attribute: [str, dex] }</c>).</summary>
    private bool FilterAllows(RankedKey key, FeatureChoice choice)
    {
        if (choice.Filter == null) return true;
        foreach (var (property, values) in choice.Filter)
        {
            var own = property.ToLowerInvariant() switch { "attribute" => key.Attribute, "key" => key.Key, "label" => key.Label, _ => null };
            if (own == null) return false;
            var named = property.Equals("attribute", StringComparison.OrdinalIgnoreCase) ? AttributesNamedIn(values.Cast<object>().ToList()) : values;
            if (!named.Contains(own, StringComparer.OrdinalIgnoreCase)) return false;
        }

        return true;
    }
}
