using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A prerequisite of the form "trained in Athletics" read from an entry's text: the rank wanted (<see cref="Rank"/>, its number in the skills' ranks; <see cref="RankName"/> as the system words it) and
/// the skills any one of which will do (<see cref="Skills"/>, as the sheet names them). Text that names no skill of the system is not a prerequisite the sheet can read.</summary>
public sealed record RankPrerequisite(int Rank, string RankName, IReadOnlyList<string> Skills);

public sealed partial class SheetRuleEngine
{
    // ---- Feat slots, skill increases and the background's feat (sheetRules.progression, sheetRules.skills.backgroundFeat) ----

    /// <summary>The key of the warning for a slot the sheet holds more of than the level has earned.</summary>
    public const string SlotOverKey = "Actor.Rule.SlotOver";

    /// <summary>The key of the warning for a feat whose level is above the character's.</summary>
    public const string FeatLevelKey = "Actor.Rule.FeatLevel";

    /// <summary>The key of the warning for a feat whose prerequisite rank the character does not hold.</summary>
    public const string FeatPrerequisiteKey = "Actor.Rule.FeatPrerequisite";

    /// <summary>The key of the warning for a skill rank taken before the level the rules allow it.</summary>
    public const string SkillRankLevelKey = "Actor.Rule.SkillRankLevel";

    /// <summary>The key of the softer warning for more skills trained by the player than the first level gives and the unspent increases explain.</summary>
    public const string SkillTrainedBeyondKey = "Actor.Rule.SkillTrainedBeyond";

    /// <summary>The key of the warning for a feat that sits in two of the slot lists.</summary>
    public const string FeatTwiceKey = "Actor.Rule.FeatTwice";

    /// <summary>The key of the warning for a feat whose prerequisite is a rank in any one of several skills.</summary>
    public const string FeatPrerequisiteAnyKey = "Actor.Rule.FeatPrerequisiteAny";

    /// <summary>The key of the warning for a background whose feat the player's skill pick has not decided.</summary>
    public const string BackgroundFeatPendingKey = "Actor.Rule.BackgroundFeatPending";

    /// <summary>The feat a background grants and the list it goes into. <see cref="FeatId"/> is null while the background's skill pick has not decided between two.</summary>
    private sealed record BackgroundFeatGrant(string List, ContentEntry Background, string? FeatId);

    private BackgroundFeatGrant? BackgroundFeatOf(IReadOnlyDictionary<string, object> sheet)
    {
        if (Rules?.Skills is not { BackgroundFeat: { } rule } skills) return null;
        if (ReferencedEntry(skills.BackgroundField, sheet) is not { } background) return null;
        // The feat is one id, a list of ids (a reference list) or, as hand-written entries have it, ids joined by `|`.
        var stored = background.Properties.GetValueOrDefault(rule.Property);
        var feats = (stored is string or null ? new[] { stored?.ToString() ?? string.Empty } : stored is IEnumerable<object> storedList ? storedList.Select(o => o?.ToString() ?? string.Empty) : new[] { stored.ToString() ?? string.Empty })
            .SelectMany(s => s.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToArray();
        if (feats.Length == 0) return null;
        if (feats.Length == 1) return new BackgroundFeatGrant(rule.List, background, feats[0]);

        // Two feats (a list, or "cat-fall|quick-jump"): the n-th feat goes with the n-th skill of the background's `a|b` skill word, whichever the player picked.
        var listed = background.Properties.GetValueOrDefault(skills.BackgroundProperty);
        var words = (listed is not string and IEnumerable<object> many ? many.Select(o => o?.ToString() ?? string.Empty) : new[] { listed?.ToString() ?? string.Empty })
            .Where(w => w.Contains('|', StringComparison.Ordinal)).Select(w => w.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).FirstOrDefault();
        if (!skills.BackgroundChoices || words == null || words.Length != feats.Length) return new BackgroundFeatGrant(rule.List, background, null);
        var picked = RawList(sheet, ChoiceKey(background.Id, 1, BackgroundSkillsChoiceId)).FirstOrDefault();
        var index = picked == null ? -1 : Array.FindIndex(words, w => w.Equals(picked, StringComparison.OrdinalIgnoreCase));
        return new BackgroundFeatGrant(rule.List, background, index < 0 ? null : feats[index]);
    }

    private void EvaluateBackgroundFeat(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (BackgroundFeatOf(sheet) is not { FeatId: null } pending) return;
        var key = Rules!.Skills!.BackgroundFeat!.List;
        result.Warnings.Add(new RuleViolation(key, $"{pending.Background.Name}: pick the background's skill to decide which feat it gives.", BackgroundFeatPendingKey, new object?[] { pending.Background }));
    }

    private void EvaluateProgression(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, RankedList skills, SkillRules skillRules)
    {
        if (Rules?.Progression is not { } progression) return;
        var level = YamlValues.GetInt(sheet, progression.LevelField) ?? 1;
        var cls = FirstClass(sheet, result, progression.ClassField);

        // What the class earns: its own override of the slot's levels, else the slot's.
        SlotLevels LevelsOf(SlotRule slot) =>
            cls != null && slot.Overrides.FirstOrDefault(o => o.Key.Equals(cls.Id, StringComparison.OrdinalIgnoreCase)) is { Value: { } over } ? over : slot;

        // The player's own picks of a list: what a grant put there (a background's feat) is not a slot's.
        int Own(string list)
        {
            return PlayersOwn(sheet, list, RawList(sheet, list), raw => ParsePick(raw).Id).Count;
        }

        var listSlots = progression.Slots.Where(s => s.List != null).ToList();
        var earned = progression.Slots.ToDictionary(s => s.Key, s => LevelsOf(s).CountAt(level) + ExtraSlots(s, sheet, result));
        var own = listSlots.ToDictionary(s => s.Key, s => Own(s.List!));
        var moved = listSlots.ToDictionary(s => s.Key, _ => 0); // picks of this slot's list that another slot took in
        var extra = listSlots.ToDictionary(s => s.Key, _ => 0); // picks of other lists this slot took in

        // A skill feat is a general feat too (rules entry `class-features`, "General Feats"), and a general feat with the skill trait may use a free skill slot: a list that holds more than its own slots
        // overflows into a slot that lists it, while that has room, as long as the feat is one the slot's own list would take.
        var views = ClassViews(sheet, result.Classes);
        foreach (var slot in listSlots.Where(s => s.AlsoLists.Count > 0))
        {
            var target = Rules.Lists.FirstOrDefault(l => l.Key.Equals(slot.List, StringComparison.OrdinalIgnoreCase));
            foreach (var other in slot.AlsoLists.Select(l => listSlots.FirstOrDefault(s => s.List!.Equals(l, StringComparison.OrdinalIgnoreCase))).OfType<SlotRule>())
            {
                var fits = PlayersOwn(sheet, other.List!, result.ListPicks.GetValueOrDefault(other.List!) ?? Array.Empty<SheetPick>(), p => p.Entry.Id)
                    .Count(p => (target == null || views.Any(v => target.Where.All(w => Holds(w, p.Entry, v)))));
                var overflow = Math.Min(Math.Max(own[other.Key] - earned[other.Key] - moved[other.Key], 0), fits);
                var room = Math.Max(earned[slot.Key] - (own[slot.Key] - moved[slot.Key]) - extra[slot.Key], 0);
                var take = Math.Min(overflow, room);
                extra[slot.Key] += take;
                moved[other.Key] += take;
            }
        }

        foreach (var slot in progression.Slots)
        {
            var steps = 0;
            if (slot.SkillIncreases) steps = SkillIncreasesUsed(sheet, result, skills, skillRules, slot, cls, earned[slot.Key]);
            var used = slot.SkillIncreases ? steps : own[slot.Key] + extra[slot.Key] - moved[slot.Key];
            result.Slots.Add(new SlotUse(slot.Key, slot.Label, slot.List, earned[slot.Key], used));
            if (used > earned[slot.Key])
            {
                result.Warnings.Add(new RuleViolation(slot.List ?? skillRules.SkillRanks()[0].SheetKey,
                    $"{slot.Label}: {used} taken, but only {earned[slot.Key]} earned by level {level}.", SlotOverKey, new object?[] { slot.Label, used, earned[slot.Key], level }));
            }
        }

        // A feat in two of the slot lists is one feat, but it is taken twice (the second list adds nothing). Said once, with the lists' names.
        var inLists = new Dictionary<string, List<(string Label, ContentEntry Entry)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in listSlots)
        {
            var label = Rules.Lists.FirstOrDefault(l => l.Key.Equals(slot.List, StringComparison.OrdinalIgnoreCase))?.Label ?? slot.Label;
            foreach (var pick in PlayersOwn(sheet, slot.List!, result.ListPicks.GetValueOrDefault(slot.List!) ?? Array.Empty<SheetPick>(), p => p.Entry.Id))
            {
                if (!inLists.TryGetValue(pick.Entry.Id, out var seen)) inLists[pick.Entry.Id] = seen = new();
                if (seen.All(s => s.Label != label)) seen.Add((label, pick.Entry));
            }
        }

        // A repeatable feat (the lists' `repeatableProperty` / `repeatableWhen`) in two lists is two copies, as the book allows: nothing to say.
        bool RepeatableInSlotLists(ContentEntry entry) =>
            Rules.Lists.Where(l => listSlots.Any(s => s.List!.Equals(l.Key, StringComparison.OrdinalIgnoreCase))).Any(l => IsRepeatable(l, entry));

        foreach (var twice in inLists.Values.Where(v => v.Count > 1 && !RepeatableInSlotLists(v[0].Entry)))
        {
            var names = string.Join(", ", twice.Select(t => t.Label));
            result.Warnings.Add(new RuleViolation(listSlots[0].List!, $"{twice[0].Entry.Name}: it is in {names}. It is one feat, so take it in one of them.", FeatTwiceKey, new object?[] { twice[0].Entry, names }));
        }

        // The level a rank may first be reached at through a skill increase: the player's own rank above what a source gives (the rules entry `class-features`, "Skill Increases").
        var ranks = skills.Ranks;
        foreach (var gate in progression.RankGates.Where(g => g.Level > level))
        {
            var index = ranks.ToList().FindIndex(r => r.Key.Equals(gate.Rank, StringComparison.OrdinalIgnoreCase)) + 1;
            if (index <= 0) continue;
            var label = string.IsNullOrWhiteSpace(ranks[index - 1].Label) ? ranks[index - 1].Key : ranks[index - 1].Label;
            foreach (var key in skills.Keys.Where(k => skills.Own.GetValueOrDefault(k.Key) >= index && skills.Granted.GetValueOrDefault(k.Key) < index))
            {
                result.Warnings.Add(new RuleViolation(ranks[index - 1].SheetKey, $"{key.Label}: {label.ToLowerInvariant()} needs level {gate.Level}.", SkillRankLevelKey,
                    new object?[] { key.Label, label.ToLowerInvariant(), gate.Level }));
            }
        }

        // A feat above the character's level, and one whose rank prerequisite the character lacks: for each pick of a slot's lists.
        var lists = listSlots.SelectMany(s => s.AlsoLists.Prepend(s.List!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var list in lists)
        {
            foreach (var pick in result.ListPicks.GetValueOrDefault(list) ?? Array.Empty<SheetPick>())
            {
                if (ToDouble(pick.Entry.Properties.GetValueOrDefault(progression.EntryLevelProperty)) is { } featLevel && featLevel > level)
                {
                    result.Warnings.Add(new RuleViolation(list, $"{pick.Entry.Name}: it is a level {(int)featLevel} feat, and you are level {level}.", FeatLevelKey, new object?[] { pick.Entry, (int)featLevel, level }));
                }

                if (progression.PrerequisitesProperty is { } property && ReadPrerequisite(pick.Entry.Properties.GetValueOrDefault(property)?.ToString()) is { } needed
                    && !MeetsRank(needed, skills, result))
                {
                    result.Warnings.Add(new RuleViolation(list, $"{pick.Entry.Name}: needs {needed.RankName.ToLowerInvariant()} in {(needed.Skills.Count > 1 ? "one of: " : "")}{string.Join(", ", needed.Skills)}.",
                        needed.Skills.Count > 1 ? FeatPrerequisiteAnyKey : FeatPrerequisiteKey,
                        new object?[] { pick.Entry, needed.RankName.ToLowerInvariant(), string.Join(", ", needed.Skills) }));
                }
            }
        }
    }

    /// <summary>The picks of a list the player made themself: what a grant put there (<c>granted__list</c>, one entry for each id) is not theirs. A grant takes one copy of its id when the entry is repeatable (the player's own
    /// copies stay), and every copy when it is not.</summary>
    private List<T> PlayersOwn<T>(IReadOnlyDictionary<string, object> sheet, string listKey, IEnumerable<T> picks, Func<T, string> idOf)
    {
        var left = RawList(sheet, GrantedPrefix + listKey).GroupBy(id => id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var list = Rules?.Lists.FirstOrDefault(l => l.Key.Equals(listKey, StringComparison.OrdinalIgnoreCase));
        var own = new List<T>();
        foreach (var pick in picks)
        {
            var id = idOf(pick);
            if (left.TryGetValue(id, out var remaining))
            {
                var repeats = list != null && resolver.Resolve(list.TargetEntityType, id) is { } entry && IsRepeatable(list, entry);
                if (!repeats) continue;
                if (remaining > 0)
                {
                    left[id] = remaining - 1;
                    continue;
                }
            }

            own.Add(pick);
        }

        return own;
    }

    /// <summary>How many slots the character's feats give by their own text (<see cref="SlotRule.ExtraFrom"/>): one for each entry named that the character holds, as a field's value or as a pick of a list.</summary>
    private int ExtraSlots(SlotRule slot, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var count = 0;
        foreach (var source in slot.ExtraFrom)
        {
            var wanted = source.Entries.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (source.Field != null && ReferencedEntry(source.Field, sheet) is { } held && wanted.Contains(held.Id)) count++;
            if (source.List != null)
            {
                count += PlayersOwn(sheet, source.List, result.ListPicks.GetValueOrDefault(source.List) ?? Array.Empty<SheetPick>(), p => p.Entry.Id).Count(p => wanted.Contains(p.Entry.Id));
            }
        }

        return count;
    }

    /// <summary>The skill increases the player's own ranks use: each step above trained that no source gave. The skills the player trained themself beyond what the first level gives are not increases (a feat,
    /// a heritage or doubled training may give more), so they are a softer warning of their own, raised only when they are more than the first level's allowance and the increases not yet spent could account for.</summary>
    private int SkillIncreasesUsed(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, RankedList skills, SkillRules skillRules, SlotRule slot, ContentEntry? cls, int earned)
    {
        var steps = 0;
        var trained = 0;
        foreach (var key in skills.Keys)
        {
            var own = skills.Own.GetValueOrDefault(key.Key);
            var granted = skills.Granted.GetValueOrDefault(key.Key);
            if (own <= granted) continue;
            steps += Math.Max(own - Math.Max(granted, 1), 0);
            if (granted == 0) trained++;
        }

        if (slot.FirstLevel is { } first && cls != null && ToDouble(cls.Properties.GetValueOrDefault(first.Property)) is { } number)
        {
            // What the first level lets the player train: the class's number and a positive attribute modifier (the "Initial Proficiencies" rows), one more for a class or a racket that picks a skill of its own,
            // and one for each skill two sources train (the book gives the second one's training to another skill of the player's choice).
            var subclass = Rules!.Progression?.SubclassField is { } subclassField ? ReferencedEntry(subclassField, sheet)?.Id : null;
            var allowance = (int)number + Math.Max(ModifierOf(sheet, result, first.Attribute), 0) + first.Plus
                + first.PlusByClass.FirstOrDefault(p => p.Key.Equals(cls.Id, StringComparison.OrdinalIgnoreCase)).Value
                + (subclass == null ? 0 : first.PlusBySubclass.FirstOrDefault(p => p.Key.Equals(subclass, StringComparison.OrdinalIgnoreCase)).Value)
                + (skillRules.WarnRepeatedTraining ? skills.RepeatedTraining() : 0);
            result.FirstLevelSkills = new SkillTraining(allowance, trained);
            var unspent = Math.Max(earned - steps, 0);
            if (trained > allowance + unspent)
            {
                result.Warnings.Add(new RuleViolation(skillRules.SkillRanks()[0].SheetKey,
                    $"{skillRules.Label}: you trained {trained} yourself, but {cls.Name} gives {allowance} at the first level. A feat, heritage or doubled training may give more.",
                    SkillTrainedBeyondKey, new object?[] { skillRules.Label, trained, allowance, cls }));
            }
        }

        return steps;
    }

    private static readonly Regex RankPhrase = new(@"^\s*(?<rank>[A-Za-z]+)\s+in\s+(?<what>[^;]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Alternatives = new(@",|\bor\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Reads "trained in Athletics", "expert in Arcana, Nature, or Religion; Esoteric Polymath" or "trained in Alcohol Lore, Cooking Lore, or Crafting": a rank word of the skills' ranks, "in", then the skills
    /// (or Lore subjects of an open skill) any one of which will do. Words that are no skill (a feat's name after a comma) are left out; text with no skill in it, or of another shape, is null.</summary>
    public RankPrerequisite? ReadPrerequisite(string? text)
    {
        if (Rules?.Skills is not { } rules || string.IsNullOrWhiteSpace(text) || RankPhrase.Match(text) is not { Success: true } match) return null;
        var ranks = rules.SkillRanks();
        var word = match.Groups["rank"].Value;
        var index = ranks.ToList().FindIndex(r => r.Key.Equals(word, StringComparison.OrdinalIgnoreCase) || r.Label.Equals(word, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return null;

        var named = new List<string>();
        foreach (var item in Alternatives.Split(match.Groups["what"].Value).Select(i => i.Trim().TrimEnd('.')).Where(i => i.Length > 0))
        {
            if (rules.List.FirstOrDefault(s => s.Key.Equals(item, StringComparison.OrdinalIgnoreCase) || s.Label.Equals(item, StringComparison.OrdinalIgnoreCase) || s.CanonicalLabel?.Equals(item, StringComparison.OrdinalIgnoreCase) == true) is { } skill)
            {
                named.Add(skill.Label);
            }
            else if (OpenFamilyOf(rules, item) != null)
            {
                named.Add(item);
            }
            else if (Rules.Ranked.FirstOrDefault(r => r.Label.Equals(item, StringComparison.OrdinalIgnoreCase) || r.Key.Equals(item, StringComparison.OrdinalIgnoreCase)) is { } ranked)
            {
                named.Add(string.IsNullOrWhiteSpace(ranked.Label) ? ranked.Key : ranked.Label);
            }
        }

        if (named.Count == 0) return null;
        var rank = ranks[index];
        return new RankPrerequisite(index + 1, string.IsNullOrWhiteSpace(rank.Label) ? rank.Key : rank.Label, named);
    }

    // "Lore" or "Cooking Lore": the open skill whose key ends the words, and the subject before it (empty for any).
    private static (OpenSkillDefinition Skill, string Subject)? OpenFamilyOf(SkillRules rules, string item)
    {
        foreach (var open in rules.Open)
        {
            if (item.Equals(open.Key, StringComparison.OrdinalIgnoreCase)) return (open, string.Empty);
            if (item.EndsWith(" " + open.Key, StringComparison.OrdinalIgnoreCase)) return (open, SkillRules.NormalizeSubject(item[..^(open.Key.Length + 1)]));
        }

        return null;
    }

    private bool MeetsRank(RankPrerequisite needed, RankedList skills, SheetEvaluation result)
    {
        var rules = Rules!.Skills!;
        foreach (var name in needed.Skills)
        {
            if (skills.FixedKeys.FirstOrDefault(k => k.Label.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } fixedKey)
            {
                if (skills.Now(fixedKey.Key) >= needed.Rank) return true;
            }
            else if (OpenFamilyOf(rules, name) is { } family)
            {
                // "Lore" is any subject the character holds at the rank; "Cooking Lore" the one.
                var held = skills.Keys.Where(k => k.OpenSkill == family.Skill && (family.Subject.Length == 0 || k.Key.Equals(SkillRules.OpenKey(family.Skill, family.Subject), StringComparison.OrdinalIgnoreCase)));
                if (held.Any(k => skills.Now(k.Key) >= needed.Rank)) return true;
            }
            else if (Rules.Ranked.FirstOrDefault(r => (string.IsNullOrWhiteSpace(r.Label) ? r.Key : r.Label).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } ranked
                && result.Ranked.GetValueOrDefault(ranked.Key) is { Count: > 0 } scores && scores.Any(s => s.Rank >= needed.Rank))
            {
                return true;
            }
        }

        return false;
    }
}
