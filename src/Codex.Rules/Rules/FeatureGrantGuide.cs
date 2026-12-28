using System.Text;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// What a writer of entries (a model homebrewing a subclass, a pack's author) is told about making a feature do something on
/// the sheet: where on an entry of a type the system reads features (<see cref="SheetRules.Features"/>), and the names this
/// system gives the things a feature may change. Every name comes from the system; nothing here is any game's word.
/// </summary>
public static class FeatureGrantGuide
{
    /// <summary>The guide for entries of <paramref name="entityType"/>, or null when the system reads no features from them.</summary>
    public static string? For(SystemDefinition system, string entityType)
    {
        if (FeatureGrantVocabulary.For(system) is not { } vocabulary || vocabulary.CarrierFor(entityType) is not { } carrier) return null;
        var rowProperties = carrier.RowProperties;

        var where = rowProperties.Count > 0
            ? $"Each row of {string.Join(" and ", rowProperties.Select(p => $"\"{p}\""))} may carry, beside its name and description,"
            : "The entry may carry, among its properties,";
        var sb = new StringBuilder();
        sb.AppendLine($"What a feature does on the sheet. {where} the keys below; the sheet then applies them, so a player does not have to. " +
                      "Use them for everything the text states as a plain fact about the sheet, keep the text as it is, and leave out of them whatever needs a ruling at the table.");

        var targets = vocabulary.Targets.Select(t => t.Described).ToList();
        if (targets.Count > 0)
        {
            sb.AppendLine($"- \"modifiers\": [{{\"target\": key, \"amount\": number or formula, \"type\": optional}}]. Targets: {string.Join(", ", targets)}. " +
                          $"A formula reads the sheet's numbers ({string.Join(", ", vocabulary.FormulaNames)}) and mod(attribute). Without a type the amount is added." +
                          Stacking(vocabulary));
            if (targets.Any(t => t.StartsWith(RollSiteTargets.Attack, StringComparison.Ordinal) || t.StartsWith(RollSiteTargets.Check, StringComparison.Ordinal)))
            {
                sb.AppendLine("  - Some targets name one kind of roll (an attack, damage, a saving throw, a check, and the narrower ones listed, such as a ranged weapon attack or one skill's check). " +
                              "A modifier on one of those applies only to that roll, and an amount of dice (\"1d4\", \"-1d4\") is added to the roll's dice, not to the sheet's number.");
                if (RollEdges.Fits(system))
                {
                    sb.AppendLine("  - " + RollEdges.Guide);
                }
            }

            sb.AppendLine("  - \"optIn\": {\"label\": short text, \"spends\": {\"key\": pool key, \"amount\": number}} on a modifier makes it a box the player ticks at the roll, for a bonus that applies only when the story says so " +
                          "(\"when you attack from hiding\", \"once per turn\"). It counts only in a roll where it is ticked. \"label\" and \"spends\" are optional; leave \"optIn\" off anything that always applies.");
        }

        var lists = vocabulary.Lists.Where(l => !l.IsRanked && !vocabulary.DamageListKeys.Contains(l.Key)).Select(l => $"{l.Key} ({l.Label}: {l.EntityType} ids or names)").ToList();
        if (vocabulary.DamageListKeys.Count > 0)
        {
            var types = vocabulary.DamageTypes.Count > 0 ? ": " + string.Join(", ", vocabulary.DamageTypes) : "";
            lists.Add($"{string.Join(", ", vocabulary.DamageListKeys)} (damage types{types})");
        }

        if (lists.Count > 0)
        {
            sb.AppendLine($"- \"adds\": [{{\"to\": list key, \"entries\": [..], \"level\": optional}}]: entries the feature puts on a list, from that level on when one is given. Lists: {string.Join("; ", lists)}.");
        }

        RankedLists(sb, vocabulary);

        var rests = vocabulary.Rests;
        sb.Append("- \"uses\": {\"max\": number or formula, \"recoversOn\": [rest names]}: a feature that can be used a limited number of times gets a counter.");
        if (rests.Count > 0) sb.Append($" Rests: {string.Join(", ", rests)}.");
        sb.AppendLine();

        var rest = rests.Count > 0 ? rests[0] : "Long Rest";
        var other = rests.Count > 1 ? rests[1] : rest;
        sb.AppendLine("  - \"key\" in \"uses\" names the pool so features can share it: the feature that owns the pool sets \"max\", features that only spend from it use \"spends\" and set no \"uses\". " +
                      "If two features set a maximum for one key, the highest is used and the sheet warns. Example: {\"uses\": {\"max\": \"level\", \"key\": \"focus\", \"recoversOn\": [\"" + rest + "\"]}}.");
        sb.AppendLine($"  - \"recovers\" in \"uses\" is for refills that are not a full refill on a rest: [{{\"on\": rest name, \"amount\": \"all\" | number | formula | dice, \"when\": optional}}]. " +
                      $"\"on\" may also be {string.Join(", ", vocabulary.Moments.Select(m => $"\"{m}\""))} (initiative: when the creature joins the initiative order; dawn: when the GM calls it). " +
                      "\"when\": \"empty\" refills only when none is left. \"recoversOn\": [X] is the same as {\"on\": X, \"amount\": \"all\"}. " +
                      $"Example: {{\"uses\": {{\"max\": 4, \"recovers\": [{{\"on\": \"{other}\", \"amount\": 1}}, {{\"on\": \"{rest}\", \"amount\": \"all\"}}, {{\"on\": \"initiative\", \"amount\": 1, \"when\": \"empty\"}}]}}}}. " +
                      "\"regain\": \"gm\" lets only the GM add a use back by hand.");
        sb.AppendLine("  - \"heals\" in \"uses\": {\"count\": how many dice, \"sides\": their size, \"plus\": what is added}, each a number or a formula: a use rolls that and heals whoever uses it. \"temporary\": true makes it temporary hit points.");
        if (vocabulary.Lists.Any(l => l is { IsRanked: false, EntityType: not null }))
        {
            sb.AppendLine("  - An \"adds\" item that puts spells or other entries on a list may carry \"free\": \"atWill\", or a counter like \"uses\" ({\"max\": 1, \"recoversOn\": [\"" + (rests.Count > 0 ? rests[^1] : vocabulary.Moments[0]) + "\"]}): they are then cast without a slot.");
        }

        sb.AppendLine("- \"spends\": {\"key\": pool key, \"amount\": number or formula or \"ask\"}: the feature gets a Use button that spends from a pool another feature owns (its \"uses\".\"key\"), disabled when too little is left; " +
                      "\"ask\" lets the player choose how much each time. The pool must exist on the same sheet." + Slots(system) + " Example: {\"spends\": {\"key\": \"focus\", \"amount\": 1}}.");
        if (system.Conditions.Count > 0)
        {
            var saves = system.Attributes.Where(a => a.Save != null).ToList() is { Count: > 0 } some ? some : system.Attributes;
            sb.AppendLine("- \"imposes\": {\"save\": attribute key, \"dc\": number or formula, \"conditions\": [..]}: using the feature offers the conditions to the game master, who picks the targets, rolls their saves and confirms. " +
                          "It goes with the feature's \"uses\" or \"spends\", or stands alone for one used at will. Leave \"save\" and \"dc\" out when nothing is saved against. " +
                          $"The save is with one of {string.Join(", ", saves.Select(a => a.Key))}; the formula may also read {string.Join(", ", vocabulary.DcNames)}.");
            sb.AppendLine("  - " + ConditionRows(system));
        }

        if (vocabulary.ActionCosts.Count > 0)
        {
            sb.AppendLine($"- \"takes\": {string.Join(" or ", vocabulary.ActionCosts.Select(c => $"\"{c}\""))}: what using the feature costs of a turn, shown beside its button. Give it whenever the text says so.");
        }

        sb.AppendLine("- \"options\" with \"choose\": for \"choose one of the following\" inside a feature. \"options\": [{\"name\": .., \"description\": .., and any of the keys above: \"modifiers\", \"adds\", \"uses\", \"spends\", \"imposes\", \"takes\"}] are the things to choose between; " +
                      "\"choose\": {\"id\": required, unique in the entry, \"count\": how many the player picks (default 1), \"onChange\": \"keep\" | \"refill\" | \"empty\", \"changesOn\": [" + (rests.Count > 0 ? $"\"{rests[0]}\"" : "rest names") + "]}. " +
                      "Only the options picked become features, named \"<feature>: <option>\"; the others give nothing. \"onChange\" says what happens to counters when the pick changes: \"keep\" (default) keeps what was spent of a counter both options name with the same \"uses\".\"key\", " +
                      "\"refill\" starts the new option's counters full, \"empty\" at 0. \"changesOn\" only says when the pick is usually changed; it is never a limit. " +
                      "Always write the options as rows, never only in the description, and never without \"choose\" and its \"id\". " +
                      "This \"choose\" belongs to the feature and is an object; the \"choose\" of an \"adds\" item is a number.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>How a condition for a target is written, in a feature's <c>imposes</c> and in an entry's roll map alike.</summary>
    public static string ConditionRows(SystemDefinition system)
    {
        var valued = system.Conditions.FirstOrDefault(c => SheetConditions.EffectOf(system, c)?.Effect.Value != null);
        var degrees = system.Dice.SaveDamage.Count > 0 ? system.Rolls.FirstOrDefault(r => r.Key == system.Dice.CheckRoll)?.Outcomes.Select(o => o.Name).ToList() : null;
        return "A condition is {\"name\": one of the system's own, \"rounds\": how many of the target's turns it lasts (leave out: until removed), \"repeatSave\": true when the target repeats the save each turn to end it}." +
               (valued != null ? $" One with a value has \"value\": {{\"name\": \"{valued}\", \"value\": 2}}." : "") +
               (degrees != null ? $" When the results of the save give different amounts, say each: \"on\": {{{string.Join(", ", degrees.Select((d, i) => $"\"{d}\": {i}"))}}}; 0 is none." : "") +
               $" Names: {string.Join(", ", system.Conditions.Concat(system.Effects).Distinct(StringComparer.OrdinalIgnoreCase))}.";
    }

    /// <summary>How an ability spends a slot, on this system's own pools; empty when it has none.</summary>
    private static string Slots(SystemDefinition system) =>
        system.SheetRules?.SlotPools.Where(p => p.Sources.Count == 0).ToList() is { Count: > 0 } pools
            ? $" A slot is a pool too, by its level: {string.Join(", ", pools.Select(p => $"\"{p.Key}_1\" is a level 1 slot of {p.Label}"))}."
            : string.Empty;

    /// <summary>
    /// The lists that hold each key at a rank (skills, saving throws): the three ways a feature adds to one, a fixed rank, a step up, and a
    /// choice left to the player, each with an example on this system's own keys and ranks. Said plainly that anything "of your choice" is a
    /// choice with an id, never fixed entries.
    /// </summary>
    private static void RankedLists(StringBuilder sb, FeatureGrantVocabulary vocabulary)
    {
        var ranked = vocabulary.Lists.Where(l => l.IsRanked).ToList();
        if (ranked.Count == 0) return;

        var first = ranked[0];
        var ranks = first.Ranks!;
        var topRank = ranks[^1].Key;
        var firstRank = ranks[0].Key;
        var keys = first.Keys is { Count: > 0 } ? first.Keys.Select(k => k.Key).ToList() : new List<string> { "key" };
        string Key(int i) => keys[Math.Min(i, keys.Count - 1)];

        sb.AppendLine("  - Ranked lists hold each key at a rank: " +
                      string.Join("; ", ranked.Select(l => $"\"{l.Key}\" ({l.Label}; keys: {string.Join(", ", (l.Keys ?? Array.Empty<GrantName>()).Select(k => k.Described))}; ranks, lowest first: {string.Join(", ", l.Ranks!.Select(r => r.Described))})")) +
                      ". Add to them in one of three ways, and give no \"level\" unless the feature comes at one:");
        sb.AppendLine($"    - Fixed, the keys the text names: {{\"to\": \"{first.Key}\", \"entries\": [\"{Key(0)}\", \"{Key(1)}\"], \"rank\": \"{firstRank}\"}}. Without \"rank\" the first rank is meant.");
        sb.AppendLine($"    - Raise, each named key one rank up, to the top rank at most: {{\"to\": \"{first.Key}\", \"entries\": [\"{Key(0)}\"], \"raise\": 1}}. \"rank\" and \"raise\" are never given together.");
        sb.AppendLine($"    - Choice, anything \"of your choice\" or \"your choice of\": {{\"to\": \"{first.Key}\", \"choice\": \"expertise-3\", \"choose\": 2, \"from\": [\"{Key(0)}\", \"{Key(1)}\", \"{Key(2)}\"] or \"any\", \"minRank\": \"{firstRank}\", \"maxRank\": \"{topRank}\", \"rank\": \"{topRank}\" or \"raise\": 1}}. " +
                      "The player picks \"choose\" keys; \"from\" lists the keys they may pick from (\"any\" is every key; for saving throws it may be {\"attribute\": [..]}); \"minRank\" and \"maxRank\" say the rank a key must already hold (\"a skill you are proficient in\" is \"minRank\": \"" + firstRank + "\"); \"rank\" is the rank the picks are put at, or \"raise\": 1 lifts them a step. " +
                      "Every choice needs \"choose\" and its own \"choice\" id, unique within the entry (a short slug of the feature's name and level). A choice is never written as fixed \"entries\", because the sheet would then decide for the player.");
    }

    /// <summary>
    /// What the system's modifier types do, in the one rule they share: modifiers of a type form a group that keeps one member, and
    /// a type the system does not name (or none) adds. <c>max</c> and <c>min</c> keep the group's greatest or least amount and set
    /// the number to it when that beats the number's start (a floor or a ceiling, not an addition); <c>highest</c> and
    /// <c>lowest</c> keep one bonus and add it; <c>sum</c> adds all.
    /// </summary>
    private static string Stacking(FeatureGrantVocabulary vocabulary)
    {
        if (vocabulary.StackingRules.Count == 0) return string.Empty;
        string Meaning(string rule) => rule switch
        {
            ModifierStacking.Max => "only the greatest amount of that type counts, and the number becomes at least that much (a floor, not an addition)",
            ModifierStacking.Min => "only the least amount of that type counts, and the number becomes at most that much (a ceiling, not an addition)",
            "highest" => "only the largest bonus of that type is added",
            "lowest" => "only the smallest bonus of that type is added",
            _ => "all of that type are added"
        };

        var types = vocabulary.StackingRules.Select(t => $"\"type\": \"{t.Key}\" ({Meaning(t.Value)})");
        return $" Types: {string.Join("; ", types)}. A type not listed adds.";
    }
}
