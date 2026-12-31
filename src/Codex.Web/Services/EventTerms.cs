using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Web.Services;

/// <summary>The game terms inside session log messages (conditions, damage types, rests, pools, slots, users, actors the reader cannot see) in the reader's
/// language, from the campaign's system translation and its member names.</summary>
public static class EventTerms
{
    /// <param name="system">The campaign's system as the rules know it (not a localized copy).</param>
    /// <param name="registry">The packs, whose entries' translations name the features a roll's bonuses come from; without it a bonus is only
    /// translated as far as the system's own words go.</param>
    public static EventTermText For(SystemDefinition? system, Localizer l, IReadOnlyDictionary<string, string> userNames, IContentRegistry? registry = null)
    {
        var culture = l.Culture.Name;
        var shown = system?.Localize(culture);
        var bonuses = RollBonusNames.For(registry, system, culture);
        var features = new FeatureNames(registry, system, culture);
        return (kind, key) => kind switch
        {
            EventTerm.UserKind => userNames.TryGetValue(key, out var name) ? name : null,
            EventTerm.UnseenKind => l["Event.Someone"],
            EventTerm.ConditionKind => system?.DisplayCondition(culture, key),
            EventTerm.DamageTypeKind or EventTerm.RestKind => system?.DisplayOption(culture, string.Empty, key),
            EventTerm.MomentKind => shown?.Moments.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase)) is { Label.Length: > 0 } moment ? moment.Label : null,
            EventTerm.ResourceKind => shown?.Resources.FirstOrDefault(r => r.Key == key)?.Label ?? shown?.ActorFields.FirstOrDefault(f => f.Key == key)?.Label, // or a coin
            EventTerm.SlotKind => Slot(system, shown, l, key),
            EventTerm.SystemKind => SystemWord(shown, features, key),
            EventTerm.RollKind when key.Split(EventTerm.ListSeparator).Select(w => SystemWord(shown, features, w) ?? w).ToList() is var words => EventTerm.RollWords(words[0], words.Skip(1).ToList()),
            EventTerm.RankKind => Rank(system, shown, key),
            EventTerm.ConditionListKind => Conditions(system, culture, key),
            EventTerm.RouteKind => Route(registry, system, culture, key, step: false),
            EventTerm.StepKind => Route(registry, system, culture, key, step: true),
            EventTerm.BonusKind => Bonus(bonuses, key),
            EventTerm.EntryKind => Entry(registry, system, culture, key),
            EventTerm.SkillKind => shown?.SheetRules?.Skills?.List.FirstOrDefault(s => s.Key == key)?.Label,
            EventTerm.AttributeKind => shown?.Attributes.FirstOrDefault(a => a.Key == key)?.Label,
            EventTerm.AttributeShortKind => shown?.Attributes.FirstOrDefault(a => a.Key == key) is { } attribute ? attribute.Abbreviation ?? attribute.Label : null,
            EventTerm.SaveKind => shown?.Attributes.FirstOrDefault(a => a.Key == key)?.SaveLabel,
            EventTerm.SaveShortKind => shown?.Attributes.FirstOrDefault(a => a.Key == key)?.SaveShortLabel,
            EventTerm.SourceKind => bonuses.Source(key),
            EventTerm.DegreeKind => l.Has("Actor.Degree." + key) ? l["Actor.Degree." + key] : shown?.DisplayValue(key),
            EventTerm.DiceKind => l["Actor.Bonus.PoolAmount", key],
            _ => null
        };
    }

    // The names of a hazard's conditions, each as the system's translation says it (its own name where it has no word), joined as they were stored.
    private static string? Conditions(SystemDefinition? system, string culture, string key) =>
        system == null ? null : string.Join(", ", key.Split(EventTerm.ListSeparator).Select(c => system.DisplayCondition(culture, c) ?? c));

    // A route (detect, or disarm when the key says so) or a step of a pack's hazard entry, named as the entry's translation names it, by the same safe pairing the hazard panel
    // uses (HazardShown: a route is paired with its translation by the data the rules read, a routine only as a whole, never by a name or a loose place). The entry and the levels
    // are read as the placement used them. Null (the stored English name) for anything not found or not paired.
    private static string? Route(IContentRegistry? registry, SystemDefinition? system, string culture, string key, bool step)
    {
        var parts = key.Split(EventTerm.BonusSeparator);
        if (registry == null || system == null || parts.Length is < 4 or > 5 || (step && parts.Length != 5) ||!registry.IsLocalized(culture)) return null;
        var (type, id, levels, route) = (parts[0], parts[1], parts[2], parts[3]);
        if (system.EntityTypes.FirstOrDefault(t => t.Type == type) is not { Hazard: { } hazard } definition) return null;
        if (registry.GetEntry(system.Id, type, id) is not { } entry) return null;
        var numbers = HazardNumbers.For(entry, definition, levels);
        var translated = HazardNumbers.For(registry.Localize(entry, culture), definition, levels);
        var shown = HazardShown.Of(numbers, translated, hazard);
        if (step)
        {
            // The step's place in the English routine, which must still hold the stored English name (the entry may have changed since the line was stored); HazardShown lays the
            // translated words only when the whole routine matches, else the list is the English one.
            var englishSteps = HazardNumbers.Routine(numbers, hazard);
            return int.TryParse(route, out var place) && place >= 0 && place < englishSteps.Count && englishSteps[place].Name == parts[4]
                && place < shown.Routine.Count && shown.Routine[place].Name.Length > 0 ? shown.Routine[place].Name : null;
        }

        var disarm = parts.Length == 5 && parts[4] == EventTerm.DisarmList;
        if (parts.Length == 5 && !disarm) return null;
        var english = disarm ? HazardNumbers.DisableRoutes(numbers, hazard) : HazardNumbers.NoticeRoutes(numbers, hazard);
        var words = disarm ? shown.Disarm : shown.Detect;
        var at = english.ToList().FindIndex(r => HazardRoutes.KeyOf(r) == route);
        return at >= 0 && at < words.Count && words[at].Shown.Length > 0 ? words[at].Shown : null;
    }

    // A skill rank by its key or label: the translation's label for the rank at the same place in the list.
    private static string? Rank(SystemDefinition? system, SystemDefinition? shown, string key)
    {
        var ranks = system?.SheetRules?.Skills?.Ranks;
        var translated = shown?.SheetRules?.Skills?.Ranks;
        if (ranks == null || translated == null || ranks.Count != translated.Count) return null;
        var at = ranks.ToList().FindIndex(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Label, key, StringComparison.OrdinalIgnoreCase));
        return at < 0 || string.IsNullOrWhiteSpace(translated[at].Label) ? null : translated[at].Label;
    }

    // A word of the system, as the system's translation says it. A class feature's counter is logged under its feature's own (English) name, which is not one of the
    // system's words but the pack's entry (or one row of an entry a feature source reads), so when the system has no word for it that name, matched whole, is looked up
    // among the features only (FeatureNames). Older stored lines are the same term, so they read the same way.
    private static string? SystemWord(SystemDefinition? shown, FeatureNames features, string key)
    {
        var word = shown?.DisplayValue(key);
        if (word != null && !string.Equals(word, key, StringComparison.Ordinal)) return word;
        return features.Translate(key) ?? word;
    }

    // A pack's entry by its type and id, as long as it still has the name the roll was made under.
    private static string? Entry(IContentRegistry? registry, SystemDefinition? system, string culture, string key)
    {
        var parts = key.Split(EventTerm.BonusSeparator);
        return parts.Length == 3 && system != null && registry?.GetEntry(system.Id, parts[0], parts[1]) is { } entry && entry.Name == parts[2] ? registry.Name(entry, culture) : null;
    }

    // A roll bonus's key is its label and the feature it came from (EventTerm.Bonus).
    private static string? Bonus(RollBonusNames names, string key)
    {
        var at = key.IndexOf(EventTerm.BonusSeparator);
        return at < 0 ? null : names.Label(key[..at], key[(at + 1)..]);
    }

    // "slots_3" -> "level 3 spell slot", with the pool's slot named as the system's translation names it. English keeps the
    // wording the table wrote, which already reads that way.
    private static string? Slot(SystemDefinition? system, SystemDefinition? shown, Localizer l, string key)
    {
        var rule = system?.SheetRules?.SlotPools.FirstOrDefault(p => p.Owns(key));
        // A level's count ("slots_2") and one of its prepared slots ("slots_2_s1") are slots of the same rank.
        if (rule == null || !rule.TryAnyLevel(key, out var level)) return null;
        if (l.IsEnglish) return null;
        return l["Event.Slot.Other", level, shown?.DisplayValue(rule.UnitName) ?? rule.UnitName];
    }
}
