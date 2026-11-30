using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;

namespace Codex.Web.Services;

/// <summary>The game terms inside session log messages (conditions, damage types, rests, pools, slots, users, actors the reader cannot see) in the reader's
/// language, from the campaign's system translation and its member names.</summary>
public static class EventTerms
{
    /// <summary>A skill rank of the system, by its key or its label (a hazard route's required rank). Display only, never stored: the page puts it on a copy of a message
    /// before rendering it, so no stored message carries this kind.</summary>
    public const string RankKind = "rank";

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
            EventTerm.ResourceKind => shown?.Resources.FirstOrDefault(r => r.Key == key)?.Label,
            EventTerm.SlotKind => Slot(system, shown, l, key),
            EventTerm.SystemKind => SystemWord(shown, features, key),
            RankKind => Rank(system, shown, key),
            EventTerm.BonusKind => Bonus(bonuses, key),
            EventTerm.DegreeKind => l.Has("Actor.Degree." + key) ? l["Actor.Degree." + key] : shown?.DisplayValue(key),
            EventTerm.DiceKind => l["Actor.Bonus.PoolAmount", key],
            _ => null
        };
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
        if (rule == null || !int.TryParse(key[(rule.Key.Length + 1)..], out var level)) return null;
        if (l.IsEnglish) return null;
        return l["Event.Slot.Other", level, shown?.DisplayValue(rule.UnitName) ?? rule.UnitName];
    }
}
