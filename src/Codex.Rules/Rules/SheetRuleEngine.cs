using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;

namespace Codex.Rules;

/// <summary>Where the engine finds the entries a sheet references (packs plus a campaign's homebrew).</summary>
public interface IEntryResolver
{
    ContentEntry? Resolve(string type, string id);
    IEnumerable<ContentEntry> Candidates(string type);

    /// <summary>The engine rules the campaign this resolver was built for has switched off (<see cref="HouseRules"/> keys). Empty: every rule is on. A resolver that wraps another
    /// must forward it.</summary>
    IReadOnlySet<string> RulesOff => HouseRules.None;
}

/// <summary>Engine rules a campaign may switch off at its table (<c>CampaignDocument.RulesOff</c>). Everything is on unless a key is named.</summary>
public static class HouseRules
{
    /// <summary>The Bulk of coins (<see cref="InventoryRules.Coins"/>): off, coins weigh nothing.</summary>
    public const string CoinBulk = "coinBulk";

    /// <summary>All carried weight (<see cref="InventoryRules.Weight"/>, its limits and the condition <see cref="InventoryRules.Encumbered"/> names): off, nothing is worked out or shown.
    /// Coins then count for nothing too.</summary>
    public const string CarriedWeight = "carriedWeight";

    /// <summary>No rule is off.</summary>
    public static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>The keys of the rules a campaign can switch off.</summary>
    public static readonly IReadOnlyList<string> All = new[] { CarriedWeight, CoinBulk };
}

/// <summary>A resolver that knows no entries - enough for <see cref="SheetRuleEngine.InitializeSheet"/>.</summary>
public sealed class NullEntryResolver : IEntryResolver
{
    public static readonly NullEntryResolver Instance = new();
    public ContentEntry? Resolve(string type, string id) => null;
    public IEnumerable<ContentEntry> Candidates(string type) => Enumerable.Empty<ContentEntry>();
}

/// <summary>A rule the sheet breaks (or a warning). <see cref="Message"/> is English, for logs and tests; when <see cref="Key"/> is set the
/// UI shows the localized sentence instead, built from <see cref="Args"/> (strings, numbers, and the <see cref="ContentEntry"/> an entry's
/// name is taken from, so it can be shown in the reader's language).</summary>
public sealed record RuleViolation(string FieldKey, string Message, string? Key = null, IReadOnlyList<object?>? Args = null);

/// <summary>What the attribute rules make of the sheet's current scores.</summary>
public sealed record AttributeSummary(
    string Method,
    int PointsSpent,
    int? PointsBudget,
    IReadOnlyList<string> EligibleBonusAttributes,
    IReadOnlyDictionary<string, int> Bonuses,
    IReadOnlyDictionary<string, int> Increases,
    IReadOnlyDictionary<string, int> Totals,
    BoostSummary? Boosts = null);

/// <summary>One entry picked in a list. <see cref="Index"/> is its position in the sheet's raw list
/// (the same entry can appear twice when the list allows repeats); <see cref="Choices"/> is what the
/// player chose for it, such as where an Ability Score Improvement's points go.</summary>
public sealed record SheetPick(int Index, string Raw, ContentEntry Entry, IReadOnlyDictionary<string, int> Choices);

/// <summary>A pick whose Library entry is gone (removed, or its pack unloaded): still on the sheet at <see cref="Index"/>, so
/// it can be shown and taken off.</summary>
public sealed record MissingPick(int Index, string Id);

/// <summary>One progression slot on this sheet (<see cref="SlotRule"/>): <see cref="Earned"/> the character has by its level, <see cref="Used"/> the sheet holds (the player's own picks of the
/// slot's list, those of the lists that overflow into it, or the skill increases the ranks use). <see cref="List"/> is the slot's list key, null for skill increases.</summary>
public sealed record SlotUse(string Key, string Label, string? List, int Earned, int Used)
{
    public int Left => Math.Max(Earned - Used, 0);

    /// <summary>Where the sheet spends the slot: its list, or the skills for skill increases.</summary>
    public string Place => List ?? CharacterCreation.SkillsKey;
}

/// <summary>The skills a character may train of the player's own choice at the first level, and those the player trained that no source gave.</summary>
public sealed record SkillTraining(int Allowed, int Trained)
{
    public int Left => Math.Max(Allowed - Trained, 0);
}

/// <summary>A picked entry that grants score increases, and what the player did with them.</summary>
public sealed record IncreaseGrant(SheetPick Pick, int Points, IReadOnlyList<string> Options, int? Cap);

/// <summary>One of the sheet's classes and how many of the character's levels are in it.</summary>
public sealed record ClassLevel(string Id, ContentEntry? Entry, int Level, bool IsFirst, string? SubclassId = null, ContentEntry? Subclass = null);

/// <summary>A class other than the first, as stored: <c>"class-id:levels:subclass-id"</c>.</summary>
public sealed record OtherClass(string Id, int Level, string? Subclass = null);

/// <summary>One skill or saving throw as the sheet shows it. <see cref="Rank"/> is the rank it holds (0: none; 1 the first rank of the system's
/// list, see <see cref="SkillRules.Ranks"/>) and <see cref="RankLabel"/> its name; <see cref="Proficient"/> and <see cref="Expert"/> are rank 1
/// and up, rank 2 and up. <see cref="Sources"/> are the ranks the background, the class, features and choices gave, with where from;
/// <see cref="OwnRank"/> the rank the player's own ticks give. A rank at or below one a source gives is locked on the sheet.</summary>
public sealed record SkillScore(string Key, string Label, string Attribute, bool Proficient, bool Expert, int Bonus,
    int Rank = 0, string? RankLabel = null, IReadOnlyList<RankSource>? Sources = null, int OwnRank = 0, int RankBonus = 0)
{
    /// <summary>The highest rank a source gives; the player's own ticks at or below it change nothing.</summary>
    public int GrantedRank => Sources is { Count: > 0 } ? Sources.Max(s => s.Rank) : 0;

    /// <summary>What features add to the check or the save through the roll targets (<c>check</c>, <c>check.{attribute}</c>, <c>check.skill.{key}</c>,
    /// <c>save</c>, <c>save.{attribute}</c>): already in <see cref="Bonus"/>, so the attribute's part of a sum is <c>Bonus - RankBonus - Extra</c>.</summary>
    public int Extra { get; init; }

    /// <summary>The number is a creature's, as its stat block prints it: it has no ranks to take apart.</summary>
    public bool Printed { get; init; }

    /// <summary>Who gave <see cref="Extra"/>, and how much each.</summary>
    public IReadOnlyList<RollBonus> Bonuses { get; init; } = Array.Empty<RollBonus>();

    /// <summary>The source that locks <paramref name="rank"/> on (the lowest one that gives it or more), or null when the player's own ticks hold it.</summary>
    public RankSource? LockedBy(int rank) => Sources?.Where(s => s.Rank >= rank).OrderBy(s => s.Rank).FirstOrDefault();
}

/// <summary>What one rank of a ranked list is worth on this sheet (<see cref="SkillRules.Ranks"/>): <see cref="Target"/> is <c>skills</c> or
/// <c>saves</c>, <see cref="Rank"/> the rank's number (1 the first), <see cref="Value"/> its bonus now.</summary>
public sealed record RankValue(string Target, int Rank, string Key, string Label, int Value);

/// <summary>A passive score such as passive Perception.</summary>
public sealed record PassiveScore(string Key, string Label, int Value);

/// <summary>A spellcasting class's ability, save DC and spell attack bonus.</summary>
public sealed record SpellcastingScore(string ClassName, string Attribute, int SaveDc, int AttackBonus);

/// <summary>A slot pool's maximum slots per slot level for this sheet.</summary>
/// <param name="Prepared">The sheet's class prepares a spell into each slot of this pool (<see cref="SlotPoolRule.Prepared"/>): each slot has its own spent counter and spell.</param>
public sealed record SlotPool(SlotPoolRule Rule, IReadOnlyDictionary<int, int> Max, bool Prepared = false)
{
    /// <summary>The trades the sheet may make in this pool now (<see cref="SlotPoolRule.Trade"/>); <see cref="Max"/> has those made already taken into account.</summary>
    public IReadOnlyList<SlotTrade> Trades { get; init; } = Array.Empty<SlotTrade>();
}

/// <summary>One trade of slots a sheet may make: <paramref name="Key"/> is the sheet value it is kept under, <paramref name="Level"/> the level of the slot it gives (null: more picks of the rule's list),
/// <paramref name="Given"/> the level of the slots given up (null: not made) and <paramref name="Options"/> the levels that can be given up.</summary>
public sealed record SlotTrade(string Key, int? Level, int? Given, IReadOnlyList<int> Options);

/// <summary>
/// One slot of a preparing caster's pool (<see cref="SlotPoolRule.Prepared"/>): the <see cref="Index"/>th slot of <see cref="Level"/>, the spell prepared in it (<see cref="Spell"/>, null while empty),
/// and the spells the player may put there (<see cref="Choices"/>: the entries an action spending the pool offers, of a level from 1 up to the slot's).
/// </summary>
public sealed record PreparedSlot(SlotPoolRule Rule, int Level, int Index, ContentEntry? Spell, IReadOnlyList<ContentEntry> Choices)
{
    /// <summary>The slot's counter: 1 while unspent, 0 once cast from.</summary>
    public string SpentKey => Rule.SpentKeyFor(Level, Index);

    public string SpentMaxKey => Rule.SpentMaxKeyFor(Level, Index);

    /// <summary>The sheet value holding the prepared spell's entry id.</summary>
    public string SpellKey => Rule.SpellKeyFor(Level, Index);
}

/// <summary>The engine's whole verdict on one sheet, used by the UI to render and by save to decide.</summary>
public sealed class SheetEvaluation
{
    public Dictionary<string, object> Derived { get; } = new();

    /// <summary>What the system's sheet kind worked out (<see cref="SheetModel"/>), with every modifier that reached each value;
    /// null for a system without sheet kinds.</summary>
    public SheetModelResult? Model { get; set; }

    /// <summary>For each derived value, the numbers its formula read (<c>level</c> 3, <c>dex</c> 14), so a page can show
    /// the working (<see cref="FormulaWorking"/>).</summary>
    public Dictionary<string, IReadOnlyDictionary<string, double>> DerivedInputs { get; } = new();
    public List<RuleViolation> Violations { get; } = new();

    /// <summary>For each constrained reference field, the entries the sheet may currently pick.</summary>
    public Dictionary<string, IReadOnlyList<ContentEntry>> AllowedOptions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For each list rule, the entries that may be added now (conditions met, not yet picked unless repeatable).</summary>
    public Dictionary<string, IReadOnlyList<ContentEntry>> ListOptions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For each list rule, the resolved picks in sheet order (unresolvable ids are reported as violations).</summary>
    public Dictionary<string, IReadOnlyList<SheetPick>> ListPicks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For each list rule, the picks the Library no longer has. A strict sheet can't be saved while there are any, so the
    /// player must be able to remove them (R7).</summary>
    public Dictionary<string, IReadOnlyList<MissingPick>> ListMissing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, int?> ListLimits { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each progression slot (<see cref="ProgressionRules"/>) has earned at the character's level and how much of it the sheet holds. Empty without progression rules.</summary>
    public List<SlotUse> Slots { get; } = new();

    /// <summary>The skills the class lets the player train at the first level (<see cref="SlotRule.FirstLevel"/>), and how many the player has trained. Null without such a rule, or before there is a class.</summary>
    public SkillTraining? FirstLevelSkills { get; set; }

    public AttributeSummary? Attributes { get; set; }

    /// <summary>Picks that grant score increases (empty when the system declares none).</summary>
    public List<IncreaseGrant> Increases { get; } = new();

    /// <summary>The sheet's classes, first class first (empty without multiclass rules).</summary>
    public List<ClassLevel> Classes { get; } = new();

    /// <summary>Classes that can be added now: not taken yet and prerequisites met.</summary>
    public IReadOnlyList<ContentEntry> MulticlassOptions { get; set; } = Array.Empty<ContentEntry>();

    public List<SlotPool> SlotPools { get; } = new();

    /// <summary>The slots of the pools whose class prepares a spell into each (<see cref="SlotPool.Prepared"/>), by level and place, with the spell in each and the spells that may go there.</summary>
    public List<PreparedSlot> PreparedSlots { get; } = new();

    /// <summary>The features the sheet has now (empty when the system names no feature sources).</summary>
    public List<ActiveFeature> Features { get; } = new();

    /// <summary>What features contributed to each number they target, with whether it counted, for the working.</summary>
    public List<GrantedModifier> Granted { get; } = new();

    /// <summary>The features' counters of uses, with their maximums.</summary>
    public List<FeatureCounter> Counters { get; } = new();

    /// <summary>The features that spend from a pool (<c>spends</c>), each with the cost of one press; a spender whose pool
    /// the sheet lacks is not here, and is warned about.</summary>
    public List<FeatureSpender> Spenders { get; } = new();

    /// <summary>The spells features let the character cast without a slot, and the counters of those that are limited (<c>adds[].free</c>).</summary>
    public List<FreeCasting> FreeCastings { get; } = new();

    /// <summary>Feature amounts on armor class and hit points, waiting for those stages.</summary>
    internal Dictionary<string, List<(ActiveFeature Feature, string? Type, int Amount)>> Pending { get; } = new(StringComparer.Ordinal);

    /// <summary>The modifiers of the conditions that hold, which the sheet-rules side owns (<see cref="SheetRuleEngine.ConditionModifiers"/>).</summary>
    internal List<ConditionModifier> Conditions { get; } = new();

    /// <summary>The check penalties of the worn items (<see cref="ArmorClassRules.Penalties"/>), as one feature per item that the roll sites read beside the others.</summary>
    internal List<ActiveFeature> WornPenalties { get; } = new();

    /// <summary>Maximum hit points as the rules work them out (null without hit point rules or a class).</summary>
    public HitPointSummary? HitPoints { get; set; }

    /// <summary>Armor class as the rules work it out (null without armor class rules).</summary>
    public ArmorClassSummary? ArmorClass { get; set; }

    /// <summary>What the sheet carries, in sheet order (empty without inventory rules).</summary>
    public List<InventoryItem> Inventory { get; } = new();

    /// <summary>What <see cref="Inventory"/> weighs, quantities counted.</summary>
    public double CarriedWeight { get; set; }

    /// <summary>False when the campaign switched the carried weight off (<see cref="HouseRules.CarriedWeight"/>): <see cref="CarriedWeight"/> and the limits are not worked out and
    /// nothing is shown. True otherwise.</summary>
    public bool TracksCarried { get; set; } = true;

    /// <summary>How much the character can carry, when the system says (<see cref="InventoryRules.Capacity"/>).</summary>
    public long? CarryingCapacity { get; set; }

    /// <summary>The greatest weight carried without the condition <see cref="InventoryRules.Encumbered"/> names, when the system says; null when it names none or the
    /// formula cannot be worked out.</summary>
    public long? EncumberedAbove { get; set; }

    /// <summary>Whether <see cref="CarriedWeight"/> is over <see cref="EncumberedAbove"/> (strictly: a load at the limit is not).</summary>
    public bool IsEncumbered => EncumberedAbove is { } above && CarriedWeight > above;

    /// <summary>Things worth a look that never stop a save (armor the class isn't trained in). A choice the player has not made is one:
    /// <see cref="SheetRuleEngine.ChoicePendingKey"/>.</summary>
    public List<RuleViolation> Warnings { get; } = new();

    /// <summary>The choices features leave to the player that are open: not made, made in part, or covered by the player's own ticks and not
    /// yet confirmed (<see cref="PendingChoice.Adopted"/>). Each is also a warning, never a violation, so a sheet with one can be saved.</summary>
    public List<PendingChoice> PendingChoices { get; } = new();

    /// <summary>The choices that are made, with their picks in <see cref="PendingChoice.Made"/>.</summary>
    public List<PendingChoice> MadeChoices { get; } = new();

    /// <summary>What each rank of the skills' and the saving throws' lists is worth now, whether a key holds it or not.</summary>
    public List<RankValue> RankValues { get; } = new();

    /// <summary>What features add to a check of each attribute on its own, by attribute key: the always-on numbers on <c>check</c> and
    /// <c>check.{attribute}</c> (<see cref="SheetRuleEngine.CheckSite"/>). An attribute with nothing added is not here. The attribute's own modifier
    /// is not in it: a check rolls the modifier and this.</summary>
    public Dictionary<string, int> CheckBonuses { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the roll targets' numbers came to for each attribute's check, and who gave them; see <see cref="CheckBonuses"/>.</summary>
    public Dictionary<string, IReadOnlyList<RollBonus>> CheckSources { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The numbers the always-on roll bonuses are worked out with (the derived values as they stand after the features), kept for the rolls
    /// worked out later in one evaluation.</summary>
    internal Dictionary<string, double>? SiteNumbers { get; set; }

    /// <summary>The features whose roll bonus could not be worked out, said once each.</summary>
    internal HashSet<string> SiteWarned { get; } = new(StringComparer.Ordinal);

    /// <summary>Each attribute's modifier as the rules work it out from its final score, by attribute key (what an attribute's check rolls, with
    /// <see cref="CheckBonuses"/>). Filled with the skills; an attribute whose system gives no modifier is 0.</summary>
    public Dictionary<string, int> AttributeModifiers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<SkillScore> SavingThrows { get; } = new();
    public List<SkillScore> Skills { get; } = new();

    /// <summary>The general ranked lists (<c>sheetRules.ranked</c>) by key, each key's score in declaration order. <see cref="SkillScore.RankBonus"/> is the
    /// rank's value without the attribute.</summary>
    public Dictionary<string, List<SkillScore>> Ranked { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sheet keys of the choices the general lists' pass used, so the skills' pass does not give two choices one key.</summary>
    internal HashSet<string> RankChoiceKeys { get; } = new(StringComparer.Ordinal);
    public List<PassiveScore> Passives { get; } = new();
    public List<SpellcastingScore> Spellcasting { get; } = new();

    /// <summary>What the sheet can cast and attack with (empty when the system names no action sources).</summary>
    public List<SheetAction> Actions { get; } = new();

    /// <summary>The sheet names a linked actor (<c>link__{key}</c>) but no <see cref="ILinkedSheets"/> was supplied, so what the link brings is not
    /// in this evaluation. Whatever a link feature would own (<c>uses_*</c> counters, <c>choice__</c> and <c>changes_on__</c> keys, the maximum of a track that
    /// reads modifiers) must then be left as stored, not swept, pruned or clamped (<see cref="SheetRuleEngine.ApplyCounters"/>).</summary>
    public bool LinksUnknown { get; set; }

    public bool HasViolations => Violations.Count > 0;

    /// <summary>The name of a skill's bonus in <see cref="WorkedOut"/>: <c>skills.</c> and the skill's key.</summary>
    public const string SkillsPrefix = "skills.";

    /// <summary>The root of the names <c>link()</c> reads a linked sheet's numbers by when they are worked out with no condition holding and no shield counted
    /// (<c>plain.saves.con</c>, <c>plain.armorClass</c>, <c>plain.perception</c>): a creature whose defences are its owner's before bonuses and penalties
    /// from conditions and effects. <see cref="SheetModel"/> works them out; <see cref="WorksOut"/> knows the root.</summary>
    public const string PlainRoot = "plain";

    /// <summary>The name of a saving throw's bonus in <see cref="WorkedOut"/>: <c>saves.</c> and the save's key.</summary>
    public const string SavesPrefix = "saves.";

    /// <summary>Whether a published score of <paramref name="list"/> is worth showing: always, unless the list hides what the sheet has no rank in.</summary>
    public bool Shows(RankedListRule list, string key) =>
        !list.HideUntrained || (Ranked.TryGetValue(list.Key, out var scores) && scores.Any(s => s.Key == key && (s.Printed || s.Rank > 0)));

    /// <summary>
    /// The numbers the rules worked out that a sheet does not store, by the name a <c>link()</c> in a formula reads them by (docs/COMPANIONS_DESIGN.md), and
    /// the names the system checker's expectations use: each derived number (<see cref="Derived"/>: the system's derived values, and the scores of a
    /// published ranked list such as Perception, a spell attack or a spell DC, under their own keys), <c>skills.{key}</c> (a skill's bonus) and
    /// <c>saves.{key}</c> (a saving throw's bonus). Values only; nothing here is written to a sheet.
    /// </summary>
    public IReadOnlyDictionary<string, double> WorkedOut()
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (key, value) in Derived)
        {
            if (value switch { long l => l, int i => i, double d => d, _ => (double?)null } is { } number) values[key] = number;
        }

        foreach (var skill in Skills) values[SkillsPrefix + skill.Key] = skill.Bonus;
        foreach (var save in SavingThrows) values[SavesPrefix + save.Key] = save.Bonus;
        return values;
    }
}

/// <summary>
/// Evaluates a system's <see cref="SheetRules"/> against a sheet. Pure and stateless: given the
/// definition, the sheet dictionary and a resolver for the entries it references, it produces
/// derived values, the options each picker may offer, and the list of violations. The UI filters
/// pickers with it; save uses it to enforce.
/// </summary>
public sealed partial class SheetRuleEngine(SystemDefinition system, IEntryResolver resolver)
{
    public const string MethodKey = "attrMethod";

    /// <summary>The scores are typed in; no point buy or array argues with them, but they stop at <c>sheetRules.attributes.max</c>.</summary>
    public const string ManualMethod = "manual";

    /// <summary>The scores are a stat block's, as printed (an imported or restatted creature): the totals are the base scores. No
    /// creation check, no <c>sheetRules.attributes.max</c> (that cap is character creation's, and a pit fiend prints Strength 26),
    /// and no background bonuses or increase picks added: a restatted character keeps their feats on the sheet, and the block's
    /// scores already are what the creature has. Picking another method brings the bonuses and picks back.</summary>
    public const string PrintedMethod = "printed";

    /// <summary>True on the sheet of a creature whose stat block prints modifiers, not scores (<see cref="ContentTypeDefinition.AttributesAreModifiers"/>).
    /// It counts only while the method is <see cref="PrintedMethod"/>: picking another method makes the numbers scores again.</summary>
    public const string PrintedModifiersKey = "attrPrintedModifiers";

    /// <summary>Whether the sheet's attributes are modifiers although the system's are scores (<see cref="PrintedModifiersKey"/>).</summary>
    public static bool PrintsModifiers(IReadOnlyDictionary<string, object> sheet) =>
        sheet.GetValueOrDefault(PrintedModifiersKey) is true
        && string.Equals(YamlValues.GetString(sheet, MethodKey), PrintedMethod, StringComparison.OrdinalIgnoreCase);

    /// <summary>The attribute on the scale this sheet has it: a score, or the modifier a stat block prints.</summary>
    public static AttributeDefinition OnSheet(AttributeDefinition attribute, IReadOnlyDictionary<string, object> sheet) =>
        PrintsModifiers(sheet) ? attribute.AsModifier() : attribute;

    /// <summary>The sheet's attribute method, lower case; the system's default when the sheet names none.</summary>
    private static string Method(IReadOnlyDictionary<string, object> sheet, AttributeRules rules) =>
        (YamlValues.GetString(sheet, MethodKey) ?? rules.Default).ToLowerInvariant();
    public const string BasePrefix = "base_";
    public const string BonusPrefix = "bonus_";

    private SheetRules? Rules => KindOnly ? null : system.SheetRules;

    /// <summary>This engine runs only the sheet kind's own model (values, tracks, lists, features), as for a system with no <c>sheetRules</c>. Set on the
    /// engine <see cref="Apart"/> hands out for a sheet of a kind the rules do not apply to (<see cref="SheetRules.Kinds"/>).</summary>
    private bool KindOnly { get; init; }

    private SheetRuleEngine? _kindOnly;

    /// <summary>Whether the system's <c>sheetRules</c> apply to a sheet of this kind: the system has them, and either its <c>kinds</c> list is empty (every kind) or
    /// names this one. A sheet has the kind <see cref="SheetLayout.KindOf"/> gives it, so a sheet with no stored kind key is the system's first kind, never "no kind".</summary>
    public static bool AppliesTo(SystemDefinition system, SheetKindDefinition? kind) =>
        system.SheetRules is { } rules && (rules.Kinds.Count == 0 || (kind != null && rules.Kinds.Contains(kind.Kind, StringComparer.OrdinalIgnoreCase)));

    /// <summary><see cref="AppliesTo(SystemDefinition, SheetKindDefinition?)"/> for a stored sheet, by its kind as <see cref="SheetLayout.KindOf"/> finds it.</summary>
    public static bool AppliesTo(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) =>
        system.SheetRules is { Kinds.Count: 0 } || AppliesTo(system, SheetLayout.KindOf(system, sheet));

    /// <summary>Whether <paramref name="name"/> (as <c>link('key', 'name')</c> reads it off a sheet) is one only the rules work out, which a sheet does not store, so
    /// <see cref="SheetEvaluation.WorkedOut"/> has it: a derived value, a published ranked key, <c>skills.*</c> or <c>saves.*</c> (when the rules have skills). Only the part
    /// before the first dot is looked at. A stored key (the level, the armor class the rules write back) is not one: it reads from the sheet.</summary>
    public static bool WorksOut(SystemDefinition system, string name)
    {
        if (system.SheetRules is not { } rules) return false;
        var root = name.Split('.')[0];
        if (root.Length == 0) return false;
        if (root is "skills" or "saves") return rules.Skills != null;
        if (root == SheetEvaluation.PlainRoot) return true;
        return rules.Derived.Any(d => d.Key == root) || rules.Ranked.Any(l => l.Key == root || l.Keys().Any(k => k.Key == root));
    }

    /// <summary>The engine to hand a sheet to when the rules do not apply to its kind (it runs only the kind's model), or null when this engine is the one:
    /// the system has no rules, this already is that engine, or the rules apply to the sheet's kind.</summary>
    private SheetRuleEngine? Apart(IReadOnlyDictionary<string, object> sheet) =>
        Rules == null || AppliesTo(system, sheet) ? null : _kindOnly ??= new SheetRuleEngine(system, resolver) { Options = Options, KindOnly = true };

    /// <summary>
    /// False for a caller that reads only the verdicts (the consistency checker's <c>sheet-rule</c>): <see cref="SheetEvaluation.AllowedOptions"/> and
    /// <see cref="SheetEvaluation.ListOptions"/>, what a picker may offer, are then left out, which is most of the work of an evaluation (every
    /// candidate of every list tested against the sheet). Nothing else reads them, so the violations, the warnings and the values written onto the
    /// sheet are the same. They are still worked out where working them out could fail (a rule condition with a missing name, a candidate without
    /// tags or properties, a list of candidates that cannot be read; <see cref="OptionsCannotFail"/>), so a sheet whose evaluation threw before still throws.
    /// </summary>
    public bool Options { get; init; } = true;

    private bool? optionsCannotFail;

    private bool SkipOptions => !Options && (optionsCannotFail ??= OptionsCannotFail());

    /// <summary>Whether testing the candidates against the rules' conditions, as the options do, cannot throw: every name a condition reads is there, and
    /// every candidate of the types the options read can be listed and has its tags and properties. Worked out once per engine.</summary>
    private bool OptionsCannotFail()
    {
        if (Rules == null) return true;
        static bool Safe(RuleCondition c) =>
            c != null && c.Property != null && (c.In == null || c.In.All(o => o != null)) && Field(c.EqualsPropertyOfField) && Field(c.ContainsPropertyOfField)
            && (c.LteLookup == null || c.LteLookup.Field != null && c.LteLookup.Table != null && c.LteLookup.ByField != null && c.LteLookup.RowKey != null && c.LteLookup.Column != null)
            && (c.Or == null || Safe(c.Or));
        static bool Field(FieldProperty? f) => f == null || f.Field != null && f.Property != null && Field(f.Or) && Field(f.Also);
        var types = new List<string>();
        foreach (var constraint in Rules.Constraints)
        {
            var field = system.ActorFields.FirstOrDefault(f => f.Key == constraint.Field);
            if (field?.TargetEntityType == null) continue;
            if (constraint.Where == null || !constraint.Where.All(Safe)) return false;
            types.Add(field.TargetEntityType);
        }

        foreach (var list in Rules.Lists)
        {
            if (list.Where == null || !list.Where.All(Safe) || list.TargetEntityType == null) return false;
            types.Add(list.TargetEntityType);
        }

        try
        {
            return types.All(t => resolver.Candidates(t).All(c => c != null && c.Tags != null && c.Properties != null));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    public static string EffectiveEnforcement(SystemDefinition? system, string? campaignOverride)
    {
        var value = string.IsNullOrWhiteSpace(campaignOverride) || campaignOverride == "inherit"
            ? system?.SheetRules?.Enforcement ?? "off"
            : campaignOverride;
        return value.ToLowerInvariant() is "strict" or "warn" ? value.ToLowerInvariant() : "off";
    }

    /// <summary>Seeds a brand-new sheet: default attribute method and base scores, and the modes that
    /// let hit points and armor class follow the rules.</summary>
    public void InitializeSheet(Dictionary<string, object> sheet)
    {
        if (Apart(sheet) is { } apart)
        {
            apart.InitializeSheet(sheet);
            return;
        }

        if (Rules?.HitPoints is { } hitPoints) sheet[hitPoints.ModeKey] = hitPoints.Default;
        if (Rules?.ArmorClass is { } armorClass) sheet[armorClass.ModeKey] = "auto";

        var attributes = Rules?.Attributes;
        if (attributes == null) return;
        var method = attributes.Default;
        sheet[MethodKey] = method;
        foreach (var attribute in system.Attributes)
        {
            var baseScore = method == "point-buy" && attributes.PointBuy != null ? attributes.PointBuy.Min : attribute.Default;
            sheet[BasePrefix + attribute.Key] = (long)baseScore;
            sheet[attribute.Key] = (long)baseScore;
        }
    }

    /// <summary>
    /// What the sheet page runs after every edit, in its order: values copied from a newly chosen entry, attribute totals, the
    /// evaluation, then the slot, hit point and armor class values written back onto <paramref name="sheet"/>. One place, so the
    /// page, the tests and the golden corpus (tests/Codex.Tests/Golden) all run the same sequence.
    /// </summary>
    public SheetEvaluation Recompute(Dictionary<string, object> sheet, ILinkedSheets? linked = null)
    {
        if (Apart(sheet) is { } apart) return apart.Recompute(sheet, linked);
        StripGranted(sheet);
        ApplyInherited(sheet);
        ApplyAttributeTotals(sheet);
        // What is carried may bring a condition (inventory.encumbered): worked out before what conditions grant, so the one recompute shows it everywhere. An attribute is
        // never a granted field (an actor field may not share its key), so the Strength it reads here is the one the grants leave alone.
        ApplyCarriedConditions(sheet);
        ApplyGranted(sheet);

        // The evaluation and the track maxima read the same links: what a linked sheet's rules work out is worked out once for both.
        var links = new SheetModel.LinkCache();
        var evaluation = Evaluate(sheet, linked, links);
        ApplyTracks(sheet, linked, links);
        ApplySlotPools(sheet, evaluation);
        ApplyCounters(sheet, evaluation);
        ApplyChoiceMoments(sheet, evaluation);
        ApplyHitPoints(sheet, evaluation);
        ApplyArmorClass(sheet, evaluation);
        return evaluation;
    }

    /// <param name="linked">Resolves the sheets this sheet's links point to (docs/CREW_LINKS_DESIGN.md). None: a link the sheet has is
    /// unknown, which <see cref="SheetEvaluation.LinksUnknown"/> records, and what the sweeps and clamps do about it is in <see cref="ApplyCounters"/>.</param>
    public SheetEvaluation Evaluate(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null) => Evaluate(sheet, linked, null);

    internal SheetEvaluation Evaluate(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked, SheetModel.LinkCache? links)
    {
        if (Apart(sheet) is { } apart) return apart.Evaluate(sheet, linked, links);
        var result = new SheetEvaluation();
        if (system.SheetKinds.Count > 0)
        {
            result.LinksUnknown = SheetLinks.AnyUnknown(SheetLayout.KindOf(system, sheet), sheet, linked);
            EvaluateModel(sheet, result, linked, links);
        }

        if (Rules == null)
        {
            // A sheet kind's own feature sources: counters, spenders and row choices, as for sheetRules (the model has the modifiers).
            if (SheetLayout.KindOf(system, sheet) is { Features.Count: > 0 }) EvaluateFeatures(sheet, result, linked);
            EvaluateImposed(result);
            // The kind's own actions (a companion's attacks), worked out from the values the model has just put in result.Derived.
            if (KindActionSources(sheet) is { Count: > 0 } kindActions) EvaluateActions(sheet, result, kindActions, linked, links);
            return result;
        }

        EvaluateAttributes(sheet, result);
        // What the worn items take from checks: read by every skill's roll site (SiteBonus), so it is worked out before the skills are.
        result.WornPenalties.AddRange(WornPenaltyFeatures(sheet, attribute => ModifierOf(sheet, result, attribute)));
        EvaluateDerived(sheet, result);
        var views = ClassViews(sheet, result.Classes);
        EvaluateMulticlass(sheet, result);
        EvaluateFeatures(sheet, result, linked);
        EvaluateRankedLists(sheet, result);
        EvaluateImposed(result);

        foreach (var constraint in Rules.Constraints)
        {
            var field = system.ActorFields.FirstOrDefault(f => f.Key == constraint.Field);
            if (field?.TargetEntityType == null) continue;
            if (!SkipOptions)
            {
                var allowed = resolver.Candidates(field.TargetEntityType).Where(c => constraint.Where.All(w => Holds(w, c, sheet))).ToList();
                if (IsSubclassField(constraint.Field) && result.Classes.FirstOrDefault(c => c.IsFirst) is { } firstClass && firstClass.Level < Rules.Multiclass!.SubclassLevel) allowed.Clear();
                result.AllowedOptions[constraint.Field] = allowed;
            }

            var chosen = YamlValues.GetString(sheet, constraint.Field);
            if (string.IsNullOrEmpty(chosen)) continue;
            var entry = resolver.Resolve(field.TargetEntityType, chosen);
            if (entry == null)
            {
                result.Violations.Add(new RuleViolation(constraint.Field, $"{field.Label}: \"{chosen}\" is not in the Library.", "Actor.Rule.NotInLibrary", new object?[] { field.Label, chosen }));
                continue;
            }

            foreach (var condition in constraint.Where.Where(w => !Holds(w, entry, sheet)))
            {
                result.Violations.Add(new RuleViolation(constraint.Field, $"{field.Label}: {condition.Message ?? "this choice is not allowed by the rules."}", "Actor.Rule.Choice", new object?[] { field.Label, condition.Message ?? "this choice is not allowed by the rules." }));
            }
        }

        // Before the lists: a trade of slots may give one of them more picks.
        EvaluateSlotPools(views, result);
        foreach (var list in Rules.Lists)
        {
            var picked = RawList(sheet, list.Key);
            var resolved = new List<SheetPick>();
            var missing = new List<MissingPick>();
            result.ListMissing[list.Key] = missing;
            for (var index = 0; index < picked.Count; index++)
            {
                var (id, choices) = ParsePick(picked[index]);
                var entry = resolver.Resolve(list.TargetEntityType, id);
                if (entry == null)
                {
                    result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: \"{id}\" is not in the Library.", "Actor.Rule.NotInLibrary", new object?[] { list.Label, id }));
                    missing.Add(new MissingPick(index, id));
                    continue;
                }

                resolved.Add(new SheetPick(index, picked[index], entry, choices));
                if (views.Any(v => list.Where.All(w => Holds(w, entry, v)))) continue;

                // No class allows it: report what the closest class objects to - fewest failures,
                // then the one that got furthest down the conditions (a priest spell is "too high"
                // for the priest, not "not on your list" for the mage).
                var failures = views
                    .Select(v => list.Where.Where(w => !Holds(w, entry, v)).ToList())
                    .OrderBy(f => f.Count)
                    .ThenByDescending(f => f.Count == 0 ? int.MaxValue : list.Where.IndexOf(f[0]))
                    .First();
                foreach (var condition in failures)
                {
                    result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: {entry.Name} - {condition.Message ?? "not allowed by the rules."}", "Actor.Rule.Pick", new object?[] { list.Label, entry, condition.Message ?? "not allowed by the rules." }));
                }
            }

            result.ListPicks[list.Key] = resolved;
            if (!SkipOptions)
            {
                var pickedIds = resolved.Select(p => p.Entry.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                result.ListOptions[list.Key] = resolver.Candidates(list.TargetEntityType)
                    .Where(c => !list.GrantedOnly && (!pickedIds.Contains(c.Id) || IsRepeatable(list, c)) && views.Any(v => list.Where.All(w => Holds(w, c, v))))
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            foreach (var duplicate in resolved.GroupBy(p => p.Entry.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 && !IsRepeatable(list, g.First().Entry)))
            {
                result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: {duplicate.First().Entry.Name} can only be taken once.", "Actor.Rule.Once", new object?[] { list.Label, duplicate.First().Entry }));
            }

            var limit = ResolveCount(list.MaxCount, views);
            if (list.Where.Any(c => c.LteSlotsOf is { } pools && HighestSlot(pools, views[0]) == 0)) limit = 0;
            if (limit.HasValue) limit += result.SlotPools.Where(p => p.Rule.Trade?.List == list.Key && p.Trades.Any(t => t is { Level: null, Given: not null })).Sum(p => p.Rule.Trade!.ListMore);
            result.ListLimits[list.Key] = limit;
            if (limit.HasValue && picked.Count > limit.Value)
            {
                result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: {picked.Count} picked, but only {limit.Value} allowed at this level.", "Actor.Rule.Limit", new object?[] { list.Label, picked.Count, limit.Value }));
            }
            else if (limit.HasValue && list.MaxCount is { Lookup: not null } countRule && views.Count > 1 && views.Count == result.Classes.Count)
            {
                CheckEachClassesShare(list, countRule, limit.Value, views, resolved, result);
            }
        }

        WarnOfCopies(result);
        EvaluateRepeatLimits(sheet, result);
        EvaluateArchetypes(sheet, result);
        EvaluateInventory(sheet, result);
        EvaluateHitPoints(sheet, result);
        EvaluateArmorClass(sheet, result);
        EvaluateSkills(sheet, result);
        EvaluateChecks(sheet, result);
        EvaluateSpellcasting(sheet, result);
        EvaluateProficiencies(sheet, result);
        EvaluatePreparedSlots(sheet, result);
        EvaluateActions(sheet, result);
        return result;
    }

    /// <summary>The key of the warning for an entry held in two lists where the second adds nothing (<see cref="ListRule.WarnIfAlsoIn"/>).</summary>
    public const string PickTwiceKey = "Actor.Rule.PickTwice";

    private void WarnOfCopies(SheetEvaluation result)
    {
        foreach (var list in Rules!.Lists.Where(l => l.WarnIfAlsoIn.Count > 0))
        {
            foreach (var other in Rules.Lists.Where(l => list.WarnIfAlsoIn.Contains(l.Key, StringComparer.OrdinalIgnoreCase) && l.TargetEntityType == list.TargetEntityType))
            {
                var there = result.ListPicks.GetValueOrDefault(other.Key) ?? new List<SheetPick>();
                foreach (var pick in (result.ListPicks.GetValueOrDefault(list.Key) ?? new List<SheetPick>()).Where(p => there.Any(t => t.Entry.Id.Equals(p.Entry.Id, StringComparison.OrdinalIgnoreCase)) && !IsRepeatable(list, p.Entry)))
                {
                    result.Warnings.Add(new RuleViolation(other.Key, $"{pick.Entry.Name}: it is in both {other.Label} and {list.Label}. The second one adds nothing, so you can pick something else.",
                        PickTwiceKey, new object?[] { pick.Entry, other.Label, list.Label }));
                }
            }
        }
    }

    private bool IsRepeatable(ListRule list, ContentEntry entry) =>
        (list.RepeatableProperty != null && entry.Properties.TryGetValue(list.RepeatableProperty, out var value) && value is true or "true" or "True")
        || (list.RepeatableWhen is { } byText && RepeatableByText(byText, entry));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex?> RepeatablePatterns = new(StringComparer.Ordinal);

    private static Regex? CompilePattern(string source)
    {
        try
        {
            return new Regex(source, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The text a repeatable rule reads from an entry: its property's text (a list's items joined by a space), the one the pattern and the limits are matched against.</summary>
    private static string? RepeatText(RepeatableWhen rule, ContentEntry entry)
    {
        var raw = CandidateValue(entry, rule.Property);
        return raw is IEnumerable<object> items ? string.Join(" ", items) : raw?.ToString();
    }

    /// <summary>Whether the text of the entry's property (<see cref="RepeatableWhen.Property"/>) matches the pattern; a missing property, or a pattern that is no regular expression, is no match.</summary>
    private static bool RepeatableByText(RepeatableWhen rule, ContentEntry entry)
    {
        if (string.IsNullOrWhiteSpace(rule.Property) || string.IsNullOrWhiteSpace(rule.Matches)) return false;
        var pattern = RepeatablePatterns.GetOrAdd(rule.Matches, CompilePattern);
        if (pattern == null) return false;
        var text = RepeatText(rule, entry);
        try
        {
            return !string.IsNullOrEmpty(text) && pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    // ---- Picks ----

    /// <summary>The raw strings stored in a list field.</summary>
    public static List<string> RawList(IReadOnlyDictionary<string, object> sheet, string key) =>
        sheet.TryGetValue(key, out var raw) && raw is not string and IEnumerable<object> items
            ? items.Select(i => i?.ToString() ?? string.Empty).Where(i => i.Length > 0).ToList()
            : new List<string>();

    /// <summary>Splits <c>"feat-id|str:1,dex:1"</c> into the entry id and the choices made for it.</summary>
    public static (string Id, Dictionary<string, int> Choices) ParsePick(string raw)
    {
        var choices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bar = raw.IndexOf('|');
        if (bar < 0) return (raw, choices);
        foreach (var part in raw[(bar + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(part[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount)) continue;
            var key = part[..colon];
            choices[key] = choices.GetValueOrDefault(key) + amount;
        }

        return (raw[..bar], choices);
    }

    public static string FormatPick(string id, IReadOnlyDictionary<string, int> choices)
    {
        var parts = choices.Where(c => c.Value != 0).Select(c => $"{c.Key}:{c.Value.ToString(CultureInfo.InvariantCulture)}").ToList();
        return parts.Count == 0 ? id : id + "|" + string.Join(",", parts);
    }

    // ---- Attributes ----

    private void EvaluateAttributes(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var rules = Rules!.Attributes;
        if (rules == null || system.Attributes.Count == 0) return;

        var method = Method(sheet, rules);
        var printed = method == PrintedMethod;
        var bases = new Dictionary<string, int>();
        var bonuses = new Dictionary<string, int>();
        foreach (var attribute in system.Attributes)
        {
            var baseScore = YamlValues.GetInt(sheet, BasePrefix + attribute.Key) ?? YamlValues.GetInt(sheet, attribute.Key) ?? attribute.Default;
            var bonus = printed ? 0 : YamlValues.GetInt(sheet, BonusPrefix + attribute.Key) ?? 0;
            bases[attribute.Key] = baseScore;
            if (bonus != 0) bonuses[attribute.Key] = bonus;
        }

        BoostSummary? boostSummary = null;
        if (method == BoostsMethod && rules.Boosts is { } boostRules)
        {
            var (deltas, summary) = EvaluateBoosts(boostRules, sheet, result.Violations, result.Warnings);
            foreach (var attribute in system.Attributes)
            {
                bases[attribute.Key] = attribute.Default;
                bonuses.Remove(attribute.Key);
                if (deltas[attribute.Key] != 0) bonuses[attribute.Key] = deltas[attribute.Key];
            }

            boostSummary = summary;
        }

        var spent = 0;
        int? budget = null;
        if (method == "point-buy" && rules.PointBuy is { } pointBuy)
        {
            budget = pointBuy.Budget;
            foreach (var attribute in system.Attributes)
            {
                var score = bases[attribute.Key];
                if (score < pointBuy.Min || score > pointBuy.Max)
                {
                    result.Violations.Add(new RuleViolation(attribute.Key, $"{attribute.Label}: point buy scores run from {pointBuy.Min} to {pointBuy.Max}.", "Actor.Rule.PointBuyRange", new object?[] { attribute.Label, pointBuy.Min, pointBuy.Max }));
                    continue;
                }

                spent += pointBuy.Costs.TryGetValue(score, out var cost) ? cost : score - pointBuy.Min;
            }

            if (spent > pointBuy.Budget)
            {
                result.Violations.Add(new RuleViolation(MethodKey, $"Point buy: {spent} of {pointBuy.Budget} points spent.", "Actor.Rule.PointBuySpent", new object?[] { spent, pointBuy.Budget }));
            }
        }
        else if (method == "standard-array" && rules.StandardArray.Count > 0)
        {
            var expected = rules.StandardArray.OrderBy(v => v).ToList();
            var actual = bases.Values.OrderBy(v => v).ToList();
            if (!expected.SequenceEqual(actual))
            {
                result.Violations.Add(new RuleViolation(MethodKey, $"Standard array: assign exactly {string.Join(", ", rules.StandardArray)}, one score per attribute.", "Actor.Rule.StandardArray", new object?[] { string.Join(", ", rules.StandardArray) }));
            }
        }
        else if (!rules.Methods.Contains(method, StringComparer.OrdinalIgnoreCase) && method is not (ManualMethod or PrintedMethod))
        {
            result.Violations.Add(new RuleViolation(MethodKey, $"Unknown attribute method \"{method}\"."));
        }

        var eligible = new List<string>();
        if (rules.Bonuses is { } bonusRules && !printed && method != BoostsMethod)
        {
            eligible = EligibleBonusAttributes(bonusRules, sheet);
            var allocation = bonuses.Values.Where(v => v > 0).OrderByDescending(v => v).ToList();
            if (bonuses.Count > 0)
            {
                foreach (var key in bonuses.Keys.Where(k => !eligible.Contains(k)))
                {
                    var label = system.Attributes.First(a => a.Key == key).Label;
                    result.Violations.Add(new RuleViolation(BonusPrefix + key, $"{bonusRules.Label}: {label} is not one of the eligible attributes.", "Actor.Rule.BonusNotEligible", new object?[] { bonusRules.Label, label }));
                }

                var allowed = bonusRules.Allocations.Any(a => a.OrderByDescending(v => v).SequenceEqual(allocation));
                if (!allowed)
                {
                    var options = string.Join(" or ", bonusRules.Allocations.Select(a => string.Join("/", a.Select(v => "+" + v))));
                    result.Violations.Add(new RuleViolation(MethodKey, $"{bonusRules.Label}: spread them as {options}, each on a different attribute.", "Actor.Rule.BonusSpread", new object?[] { bonusRules.Label, bonusRules.Allocations }));
                }
            }
        }

        // Increases from picks (Ability Score Improvement and the like), each with its own cap. A grant
        // is applied to the score as it stands when the player took it, in sheet order, so a Boon's
        // higher cap can't carry an earlier Ability Score Improvement past its own.
        var increases = new Dictionary<string, int>();
        var running = system.Attributes.ToDictionary(a => a.Key, a => bases[a.Key] + bonuses.GetValueOrDefault(a.Key));
        var scoreMax = printed ? null : rules.Max;
        foreach (var attribute in system.Attributes)
        {
            if (scoreMax.HasValue && running[attribute.Key] > scoreMax.Value)
            {
                result.Violations.Add(new RuleViolation(attribute.Key, $"{attribute.Label}: scores can't exceed {scoreMax.Value}.", "Actor.Rule.ScoreMax", new object?[] { attribute.Label, scoreMax.Value }));
            }
        }

        if (rules.Increases is { } increaseRules && !printed)
        {
            var overCap = new HashSet<string>();
            foreach (var grant in EvaluateIncreases(increaseRules, sheet, result))
            {
                foreach (var (key, amount) in grant.Pick.Choices)
                {
                    var attribute = MatchAttribute(key);
                    if (attribute == null) continue;
                    increases[attribute.Key] = increases.GetValueOrDefault(attribute.Key) + amount;
                    running[attribute.Key] += amount;
                    var cap = grant.Cap ?? scoreMax;
                    if (cap.HasValue && running[attribute.Key] > cap.Value && overCap.Add(attribute.Key))
                    {
                        result.Violations.Add(new RuleViolation(attribute.Key, $"{attribute.Label}: scores can't exceed {cap.Value} with {grant.Pick.Entry.Name}.", "Actor.Rule.ScoreCap", new object?[] { attribute.Label, cap.Value, grant.Pick.Entry }));
                    }
                }
            }
        }

        var totals = system.Attributes.ToDictionary(
            a => a.Key,
            a => bases[a.Key] + bonuses.GetValueOrDefault(a.Key) + increases.GetValueOrDefault(a.Key));

        result.Attributes = new AttributeSummary(method, spent, budget, eligible, bonuses, increases, totals, boostSummary);

        // The range of a modifier at the start of play (a warning: a table may allow more, and a sheet may be typed in before it is built). Read on the modifier scale; a creature that prints its numbers has none.
        if (rules.Range is { Min: { } min, Max: { } max } range && !printed && BoostLevel(sheet) <= range.Level)
        {
            foreach (var attribute in system.Attributes)
            {
                var modifier = attribute.ModifierFor(totals[attribute.Key]) ?? 0;
                if (modifier >= min && modifier <= max) continue;
                result.Warnings.Add(new RuleViolation(attribute.Key, $"{attribute.Label}: at level {range.Level}, a modifier runs from {SignedText(min)} to {SignedText(max)}, and this one is {SignedText(modifier)}.",
                    AttributeRangeKey, new object?[] { attribute.Label, range.Level, SignedText(min), SignedText(max), SignedText(modifier) }));
            }
        }
    }

    /// <summary>The key of the warning for a modifier outside <see cref="AttributeRules.Range"/>.</summary>
    public const string AttributeRangeKey = "Actor.Rule.AttributeRange";

    /// <summary>A modifier as it is printed: a sign on every number but zero, and the true minus sign (U+2212) for a negative one.</summary>
    private static string SignedText(int value) => value > 0 ? "+" + value.ToString(System.Globalization.CultureInfo.InvariantCulture) : value < 0 ? "−" + (-value).ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";

    private IEnumerable<IncreaseGrant> EvaluateIncreases(IncreaseRules rules, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        var list = Rules!.Lists.FirstOrDefault(l => l.Key.Equals(rules.FromList, StringComparison.OrdinalIgnoreCase));
        if (list == null) yield break;

        var raw = RawList(sheet, list.Key);
        for (var index = 0; index < raw.Count; index++)
        {
            var (id, choices) = ParsePick(raw[index]);
            var entry = resolver.Resolve(list.TargetEntityType, id);
            if (entry == null) continue;
            var pick = new SheetPick(index, raw[index], entry, choices);

            var points = (int)(ToDouble(entry.Properties.GetValueOrDefault(rules.Property)) ?? 0);
            if (points <= 0)
            {
                if (choices.Count > 0) result.Violations.Add(new RuleViolation(list.Key, $"{rules.Label}: {entry.Name} doesn't raise any score.", "Actor.Rule.IncNone", new object?[] { rules.Label, entry }));
                continue;
            }

            var options = AttributesNamedIn(entry.Properties.GetValueOrDefault(rules.OptionsProperty));
            if (options.Count == 0) options = system.Attributes.Select(a => a.Key).ToList();
            var capValue = ToDouble(entry.Properties.GetValueOrDefault(rules.CapProperty));
            var grant = new IncreaseGrant(pick, points, options, capValue.HasValue ? (int)capValue.Value : null);
            result.Increases.Add(grant);

            var spent = choices.Values.Sum();
            if (spent < points)
            {
                result.Violations.Add(new RuleViolation(list.Key, $"{rules.Label}: choose where {entry.Name}'s {points - spent} remaining point{(points - spent == 1 ? "" : "s")} go{(points - spent == 1 ? "es" : "")}.", "Actor.Rule.IncRemaining", new object?[] { rules.Label, entry, points - spent }));
            }
            else if (spent > points)
            {
                result.Violations.Add(new RuleViolation(list.Key, $"{rules.Label}: {entry.Name} grants {points} point{(points == 1 ? "" : "s")}, not {spent}.", "Actor.Rule.IncGrants", new object?[] { rules.Label, entry, points, spent }));
            }

            foreach (var key in choices.Keys)
            {
                var attribute = MatchAttribute(key);
                if (attribute == null || !options.Contains(attribute.Key))
                {
                    result.Violations.Add(new RuleViolation(list.Key, $"{rules.Label}: {entry.Name} can't raise {attribute?.Label ?? key}.", "Actor.Rule.IncCant", new object?[] { rules.Label, entry, attribute?.Label ?? key }));
                }
            }

            yield return grant;
        }
    }

    private AttributeDefinition? MatchAttribute(string name) =>
        system.Attributes.FirstOrDefault(a => name.Equals(a.Key, StringComparison.OrdinalIgnoreCase) || name.Equals(a.Abbreviation, StringComparison.OrdinalIgnoreCase) || name.Equals(a.Label, StringComparison.OrdinalIgnoreCase)
            || name.Equals(a.CanonicalAbbreviation, StringComparison.OrdinalIgnoreCase) || name.Equals(a.CanonicalLabel, StringComparison.OrdinalIgnoreCase));

    /// <summary>The attribute keys a property value names, by key, abbreviation or label.</summary>
    private List<string> AttributesNamedIn(object? listed)
    {
        if (listed == null) return new List<string>();
        var names = listed is not string and IEnumerable<object> list ? list.Select(o => o?.ToString() ?? "").ToList() : new List<string> { listed.ToString() ?? "" };
        return system.Attributes
            .Where(a => names.Any(n => n.Equals(a.Key, StringComparison.OrdinalIgnoreCase) || n.Equals(a.Abbreviation, StringComparison.OrdinalIgnoreCase) || n.Equals(a.Label, StringComparison.OrdinalIgnoreCase)
                                    || n.Equals(a.CanonicalAbbreviation, StringComparison.OrdinalIgnoreCase) || n.Equals(a.CanonicalLabel, StringComparison.OrdinalIgnoreCase)))
            .Select(a => a.Key)
            .ToList();
    }

    /// <summary>Attribute keys the bonus rule allows, matched by key, abbreviation or label.</summary>
    public List<string> EligibleBonusAttributes(BonusRules bonusRules, IReadOnlyDictionary<string, object> sheet)
    {
        var entry = ReferencedEntry(bonusRules.FromField, sheet);
        return entry == null ? new List<string>() : AttributesNamedIn(entry.Properties.GetValueOrDefault(bonusRules.Property));
    }

    /// <summary>Writes base + bonus + increases into each attribute's total key, so the ECS sees final scores.</summary>
    public void ApplyAttributeTotals(Dictionary<string, object> sheet)
    {
        if (Rules?.Attributes is not { } rules || Apart(sheet) != null) return;
        var printed = Method(sheet, rules) == PrintedMethod;
        var boosting = Method(sheet, rules) == BoostsMethod && rules.Boosts != null;
        if (boosting) PruneBoostChoices(rules.Boosts!, sheet);
        var boostDeltas = boosting ? EvaluateBoosts(rules.Boosts!, sheet, null).Deltas : null;
        var increases = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (rules.Increases is { } increaseRules && !printed)
        {
            foreach (var raw in RawList(sheet, increaseRules.FromList))
            {
                foreach (var (key, amount) in ParsePick(raw).Choices)
                {
                    if (MatchAttribute(key) is { } attribute) increases[attribute.Key] = increases.GetValueOrDefault(attribute.Key) + amount;
                }
            }
        }

        // Another background raises other abilities: what the old one gave to an ability the new one does not raise goes with it (it has no box left to take it back
        // in). While no background is known the bonuses stay as they are.
        if (rules.Bonuses is { } bonusRules && !printed && !boosting && EligibleBonusAttributes(bonusRules, sheet) is { Count: > 0 } eligible)
        {
            foreach (var attribute in system.Attributes.Where(a => !eligible.Contains(a.Key))) sheet.Remove(BonusPrefix + attribute.Key);
        }

        // A sheet that keeps base scores, missing one the system gained after it was made: that attribute starts at its default,
        // as on a new sheet, instead of never reaching the sheet (F24).
        var keepsBases = system.Attributes.Any(a => sheet.ContainsKey(BasePrefix + a.Key));
        foreach (var attribute in system.Attributes)
        {
            if (boostDeltas != null)
            {
                sheet[attribute.Key] = (long)(attribute.Default + boostDeltas[attribute.Key] + increases.GetValueOrDefault(attribute.Key));
                continue;
            }

            if (!sheet.ContainsKey(BasePrefix + attribute.Key))
            {
                if (!keepsBases || sheet.ContainsKey(attribute.Key)) continue;
                sheet[BasePrefix + attribute.Key] = (long)attribute.Default;
            }

            var baseScore = YamlValues.GetInt(sheet, BasePrefix + attribute.Key) ?? attribute.Default;
            var bonus = printed ? 0 : YamlValues.GetInt(sheet, BonusPrefix + attribute.Key) ?? 0;
            sheet[attribute.Key] = (long)(baseScore + bonus + increases.GetValueOrDefault(attribute.Key));
        }
    }

    // ---- Multiclass ----

    /// <summary>The other classes stored under the multiclass key: id, levels and optional subclass.</summary>
    public static List<OtherClass> ParseClassLevels(IReadOnlyDictionary<string, object> sheet, string key)
    {
        var result = new List<OtherClass>();
        foreach (var raw in RawList(sheet, key))
        {
            var parts = raw.Split(':', 3, StringSplitOptions.TrimEntries);
            var level = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 1;
            result.Add(new OtherClass(parts[0], level, parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null));
        }

        return result;
    }

    public static string FormatClassLevel(OtherClass other) =>
        $"{other.Id}:{other.Level.ToString(CultureInfo.InvariantCulture)}" + (string.IsNullOrEmpty(other.Subclass) ? "" : ":" + other.Subclass);

    /// <summary>The sheet as the first class sees it (its own level under <c>classLevelKey</c>), which is what the conditions on a pick are
    /// judged against; the sheet itself without multiclass rules.</summary>
    public IReadOnlyDictionary<string, object> FirstClassView(IReadOnlyDictionary<string, object> sheet) =>
        Rules?.Multiclass == null ? sheet : ClassViews(sheet, new List<ClassLevel>())[0];

    /// <summary>
    /// One view of the sheet per class: the same values, with the class field set to that class and
    /// the class-level key set to its levels. Lists and slots are evaluated against every view, so a
    /// fighter 2 / wizard 3 sees the wizard spell list at wizard level 3. Without multiclass rules
    /// there is a single view: the sheet itself.
    /// </summary>
    private List<IReadOnlyDictionary<string, object>> ClassViews(IReadOnlyDictionary<string, object> sheet, List<ClassLevel> classes)
    {
        if (Rules!.Multiclass is not { } rules) return new List<IReadOnlyDictionary<string, object>> { sheet };

        var total = TotalLevel(sheet, rules);
        var others = ParseClassLevels(sheet, rules.Key);
        var classType = ClassType(rules);
        var subclassType = rules.SubclassField == null ? null : system.ActorFields.FirstOrDefault(f => f.Key == rules.SubclassField)?.TargetEntityType;
        var firstId = YamlValues.GetString(sheet, rules.ClassField);
        var firstLevel = total - others.Sum(o => o.Level);
        var firstSubclass = rules.SubclassField == null ? null : YamlValues.GetString(sheet, rules.SubclassField);

        ContentEntry? Subclass(string? id) => string.IsNullOrEmpty(id) || subclassType == null ? null : resolver.Resolve(subclassType, id);

        var first = new Dictionary<string, object>(sheet) { [rules.ClassLevelKey] = (long)firstLevel };
        var views = new List<IReadOnlyDictionary<string, object>> { first };
        if (!string.IsNullOrEmpty(firstId))
        {
            classes.Add(new ClassLevel(firstId, classType == null ? null : resolver.Resolve(classType, firstId), firstLevel, true, firstSubclass, Subclass(firstSubclass)));
        }

        foreach (var other in others)
        {
            // Another class never inherits the first class's subclass.
            var view = new Dictionary<string, object>(sheet) { [rules.ClassField] = other.Id, [rules.ClassLevelKey] = (long)other.Level };
            if (rules.SubclassField != null)
            {
                if (string.IsNullOrEmpty(other.Subclass)) view.Remove(rules.SubclassField);
                else view[rules.SubclassField] = other.Subclass;
            }

            views.Add(view);
            classes.Add(new ClassLevel(other.Id, classType == null ? null : resolver.Resolve(classType, other.Id), other.Level, false, other.Subclass, Subclass(other.Subclass)));
        }

        return views;
    }

    private bool IsSubclassField(string key) => Rules?.Multiclass?.SubclassField is { } field && field.Equals(key, StringComparison.OrdinalIgnoreCase);

    private int TotalLevel(IReadOnlyDictionary<string, object> sheet, MulticlassRules rules)
    {
        var field = system.ActorFields.FirstOrDefault(f => f.Key == rules.LevelField);
        return YamlValues.GetInt(sheet, rules.LevelField) ?? (int)(ToDouble(field?.DefaultValue) ?? 1);
    }

    private string? ClassType(MulticlassRules rules) => system.ActorFields.FirstOrDefault(f => f.Key == rules.ClassField)?.TargetEntityType;

    private void EvaluateMulticlass(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules!.Multiclass is not { } rules) return;
        var classType = ClassType(rules);
        if (classType == null) return;

        var scores = result.Attributes?.Totals
            ?? system.Attributes.ToDictionary(a => a.Key, a => YamlValues.GetInt(sheet, a.Key) ?? a.Default);
        var others = result.Classes.Where(c => !c.IsFirst).ToList();
        var taken = result.Classes.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        result.MulticlassOptions = resolver.Candidates(classType)
            .Where(c => !taken.Contains(c.Id) && MeetsPrerequisites(c, rules, scores, out _))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        EvaluateSubclasses(rules, result);
        if (others.Count == 0) return;

        var first = result.Classes.FirstOrDefault(c => c.IsFirst);
        if (first == null)
        {
            result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: choose a first class before adding more."));
        }
        else if (first.Level < 1)
        {
            result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: the other classes take {others.Sum(o => o.Level)} levels, leaving none for {first.Entry?.Name ?? first.Id}. Raise the character level."));
        }

        foreach (var duplicate in result.Classes.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: {duplicate.First().Entry?.Name ?? duplicate.Key} is listed more than once."));
        }

        foreach (var cls in result.Classes)
        {
            if (cls.Entry == null)
            {
                result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: \"{cls.Id}\" is not in the Library."));
                continue;
            }

            if (!cls.IsFirst && cls.Level < 1)
            {
                result.Violations.Add(new RuleViolation(rules.Key, $"{rules.Label}: {cls.Entry.Name} needs at least 1 level."));
            }

            if ((cls.IsFirst && !rules.RequireForFirstClass) || MeetsPrerequisites(cls.Entry, rules, scores, out var needed)) continue;
            result.Violations.Add(new RuleViolation(rules.Key, cls.IsFirst
                ? $"{rules.Label}: to multiclass out of {cls.Entry.Name} you need {needed}."
                : $"{rules.Label}: {cls.Entry.Name} needs {needed}."));
        }
    }

    /// <summary>A subclass needs its class's level, belongs to that class, and each class has one.</summary>
    private void EvaluateSubclasses(MulticlassRules rules, SheetEvaluation result)
    {
        if (rules.SubclassField == null) return;
        var label = system.ActorFields.FirstOrDefault(f => f.Key == rules.SubclassField)?.Label ?? "Subclass";
        var constraint = Rules!.Constraints.FirstOrDefault(c => c.Field == rules.SubclassField);
        foreach (var cls in result.Classes)
        {
            if (string.IsNullOrEmpty(cls.SubclassId)) continue;
            var className = cls.Entry?.Name ?? cls.Id;
            // The first class's own subclass is already checked against the field's constraint.
            var key = cls.IsFirst ? rules.SubclassField : rules.Key;
            if (cls.Subclass == null)
            {
                if (!cls.IsFirst) result.Violations.Add(new RuleViolation(key, $"{label}: \"{cls.SubclassId}\" is not in the Library."));
            }
            else if (!cls.IsFirst)
            {
                var asClass = new Dictionary<string, object> { [rules.ClassField] = cls.Id };
                foreach (var condition in constraint?.Where.Where(w => !Holds(w, cls.Subclass, asClass)) ?? Enumerable.Empty<RuleCondition>())
                {
                    result.Violations.Add(new RuleViolation(key, $"{label}: {className}'s {cls.Subclass.Name} - {condition.Message ?? "this choice is not allowed by the rules."}"));
                }
            }

            if (cls.Level < rules.SubclassLevel)
            {
                result.Violations.Add(new RuleViolation(key, $"{label}: {className} gets a subclass at level {rules.SubclassLevel}, and you have {cls.Level}."));
            }
        }
    }

    private static readonly Regex Requirement = new(@"^\s*(?<attr>[A-Za-z][A-Za-z ]*?)\s+(?<min>\d+)\s*\+?\s*$", RegexOptions.Compiled);

    /// <summary>True when the class lists no prerequisites or the scores meet any one of its options;
    /// <paramref name="needed"/> describes the options for a message.</summary>
    public bool MeetsPrerequisites(ContentEntry cls, MulticlassRules rules, IReadOnlyDictionary<string, int> scores, out string needed)
    {
        var listed = cls.Properties.GetValueOrDefault(rules.PrerequisitesProperty);
        var options = listed is not string and IEnumerable<object> list ? list.Select(o => o?.ToString() ?? "").Where(o => o.Length > 0).ToList()
            : listed is string single && single.Length > 0 ? new List<string> { single } : new List<string>();
        needed = string.Join(" or ", options);
        if (options.Count == 0) return true;

        foreach (var option in options)
        {
            var met = true;
            foreach (var part in Regex.Split(option, @",|\band\b", RegexOptions.IgnoreCase).Where(p => p.Trim().Length > 0))
            {
                var match = Requirement.Match(part);
                if (!match.Success || MatchAttribute(match.Groups["attr"].Value.Trim()) is not { } attribute) continue; // unreadable: don't block
                if (scores.GetValueOrDefault(attribute.Key) < int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture)) met = false;
            }

            if (met) return true;
        }

        return false;
    }

    // ---- Slot pools ----

    private void EvaluateSlotPools(List<IReadOnlyDictionary<string, object>> views, SheetEvaluation result)
    {
        foreach (var rule in Rules!.SlotPools)
        {
            if (rule.Sources.Count > 0)
            {
                if (SourceSlots(rule, views[0]) is { Count: > 0 } given) result.SlotPools.Add(new SlotPool(rule, given, rule.Prepared?.Always == true));
                continue;
            }

            var contributions = new List<(string? CasterType, int Level, Dictionary<int, int> Slots)>();
            var prepares = false;
            foreach (var view in views)
            {
                var entry = ReferencedEntry(rule.Field, view);
                if (entry == null) continue;
                var casterType = entry.Properties.GetValueOrDefault(rule.CasterTypeProperty)?.ToString();
                if (rule.IncludeCasterTypes.Count > 0 && !rule.IncludeCasterTypes.Contains(casterType ?? "", StringComparer.OrdinalIgnoreCase)) continue;
                if (rule.ExcludeCasterTypes.Contains(casterType ?? "", StringComparer.OrdinalIgnoreCase)) continue;

                var level = ToDouble(view.GetValueOrDefault(rule.ByField));
                if (level is not > 0) continue;
                var row = LookupRow(entry, rule.Table, level.Value, "level");
                if (row == null) continue;
                var slotLevel = rule.SlotLevelColumn == null ? null : ToDouble(Cell(row, rule.SlotLevelColumn));
                var slots = ParseSlots(Cell(row, rule.Column), slotLevel.HasValue ? (int)slotLevel.Value : null);
                if (slots.Count == 0) continue;
                foreach (var more in rule.Also.Select(field => ReferencedEntry(field, view)).OfType<ContentEntry>().Select(other => LookupRow(other, rule.Table, level.Value, "level")).Where(r => r != null))
                {
                    foreach (var (rank, count) in ParseSlots(Cell(more!, rule.Column), slotLevel.HasValue ? (int)slotLevel.Value : null)) slots[rank] = slots.GetValueOrDefault(rank) + count;
                }

                contributions.Add((casterType, (int)level.Value, slots));
                if (rule.Prepared is { Property.Length: > 0 } prepared && entry.Properties.GetValueOrDefault(prepared.Property)?.ToString() is { } kind && kind.Equals(prepared.Equals, StringComparison.OrdinalIgnoreCase)) prepares = true;
            }

            if (contributions.Count == 0) continue;

            Dictionary<int, int> max;
            if (contributions.Count > 1 && rule.Combine is { Table.Count: > 0 } combine)
            {
                var casterLevel = Round(contributions.Sum(c => c.Level * combine.Weights.GetValueOrDefault(c.CasterType ?? "", 0)), combine.Rounding);
                max = casterLevel > 0 ? ParseSlots(combine.Table[Math.Min(casterLevel, combine.Table.Count) - 1], null) : new Dictionary<int, int>();
            }
            else
            {
                max = new Dictionary<int, int>();
                foreach (var (slotLevel, count) in contributions.SelectMany(c => c.Slots)) max[slotLevel] = max.GetValueOrDefault(slotLevel) + count;
            }

            if (max.Count == 0) continue;
            var trades = TradeSlots(rule, max, views[0], result);
            result.SlotPools.Add(new SlotPool(rule, max, prepares) { Trades = trades });
        }
    }

    /// <summary>Takes the trades the sheet has made (<see cref="SlotPoolRule.Trade"/>) out of <paramref name="max"/> and puts in what they give, and returns every trade that can be made. A stored trade the slots
    /// no longer allow is a violation and changes nothing.</summary>
    private static IReadOnlyList<SlotTrade> TradeSlots(SlotPoolRule rule, Dictionary<int, int> max, IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (rule.Trade is not { } trade) return Array.Empty<SlotTrade>();
        var allowed = trade.WhenChoice is { } gate ? ChoiceHolds(gate, trade.Feature, trade.Source, result) : result.Features.Any(f => IsNamedFeature(f, trade.Feature, trade.Source));
        if (!allowed) return Array.Empty<SlotTrade>();

        // Only the pool's own slots are given up, never one a trade gave.
        var left = max.Where(m => trade.Highest is not { } highest || m.Key <= highest).ToDictionary(m => m.Key, m => m.Value);
        var made = new List<(string Key, int? Level, int Give, int? Given)>();
        foreach (var level in left.Keys.Order().Select(l => (int?)l).Concat(trade.List == null ? Array.Empty<int?>() : new int?[] { null }))
        {
            var key = level is { } gained ? rule.TradeKeyFor(gained) : rule.TradeListKey;
            var give = level == null ? trade.ListGive : trade.Give;
            var given = YamlValues.GetInt(sheet, key);
            if (given is { } wanted)
            {
                if (Reaches(level, wanted) && left.GetValueOrDefault(wanted) >= give) left[wanted] -= give;
                else
                {
                    result.Violations.Add(new RuleViolation(key, $"{trade.Label}: there are not {give} slots of level {wanted} left to trade.", "Actor.Rule.SlotTrade", new object?[] { trade.Label, give, wanted }));
                    given = null;
                }
            }

            made.Add((key, level, give, given));
        }

        bool Reaches(int? level, int from) => level is not { } to || (from < to && to - from <= trade.UpTo);
        var trades = made
            .Select(t => new SlotTrade(t.Key, t.Level, t.Given, left.Keys.Order().Where(from => Reaches(t.Level, from) && left[from] + (t.Given == from ? t.Give : 0) >= t.Give).ToList()))
            .Where(t => t.Options.Count > 0).ToList();
        foreach (var (level, count) in left) max[level] = count;
        foreach (var gained in made.Where(t => t is { Level: not null, Given: not null })) max[gained.Level!.Value]++;
        foreach (var empty in max.Where(m => m.Value == 0).Select(m => m.Key).ToList()) max.Remove(empty);
        return trades;
    }

    /// <summary>The slots the sheet's picks give a pool with <see cref="SlotPoolRule.Sources"/>, by slot level. Read from the picks themselves, so a list's conditions can ask before the lists are evaluated.</summary>
    private static Dictionary<int, int> SourceSlots(SlotPoolRule rule, IReadOnlyDictionary<string, object> sheet)
    {
        var slots = new Dictionary<int, int>();
        if (ToDouble(sheet.GetValueOrDefault(rule.ByField)) is not { } level) return slots;
        var held = rule.Lists.SelectMany(list => RawList(sheet, list)).Select(raw => ParsePick(raw).Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var source in rule.Sources)
        {
            var own = source.Entries.Where(e => held.Contains(e.Key)).SelectMany(e => e.Value).Where(s => s.Key <= level)
                .GroupBy(s => s.Value).ToDictionary(g => g.Key, g => g.Count());
            var more = source.OneMore.Count(held.Contains);
            foreach (var lower in own.Keys.OrderDescending().Skip(source.ExceptTop).ToList()) own[lower] += more;
            foreach (var (slotLevel, count) in own) slots[slotLevel] = slots.GetValueOrDefault(slotLevel) + count;
        }

        return slots;
    }

    /// <summary>The highest slot level the sheet has in the pools a condition names (<see cref="RuleCondition.LteSlotsOf"/>); 0 with no slot.</summary>
    private int HighestSlot(List<string> pools, IReadOnlyDictionary<string, object> sheet) =>
        Rules!.SlotPools.Where(p => pools.Contains(p.Key)).SelectMany(p => SourceSlots(p, sheet).Keys).DefaultIfEmpty(0).Max();

    private static int Round(double value, string rounding) => rounding.ToLowerInvariant() switch
    {
        "up" => (int)Math.Ceiling(value - 1e-9),
        "nearest" => (int)Math.Round(value, MidpointRounding.AwayFromZero),
        _ => (int)Math.Floor(value + 1e-9)
    };

    /// <summary><c>"4/3/2"</c> → {1: 4, 2: 3, 3: 2}; a plain count with a slot level → {level: count}.</summary>
    public static Dictionary<int, int> ParseSlots(object? value, int? slotLevel)
    {
        var slots = new Dictionary<int, int>();
        var text = value switch { null => null, long l => l.ToString(CultureInfo.InvariantCulture), int i => i.ToString(CultureInfo.InvariantCulture), double d => d.ToString(CultureInfo.InvariantCulture), _ => value.ToString() };
        if (string.IsNullOrWhiteSpace(text)) return slots;

        if (slotLevel.HasValue)
        {
            if (slotLevel > 0 && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0) slots[slotLevel.Value] = count;
            return slots;
        }

        var parts = text.Split('/', StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0) slots[i + 1] = count;
        }

        return slots;
    }

    /// <summary>
    /// Brings the sheet's slot resources in line with the evaluation: sets each <c>_Max</c>, fills a
    /// new slot level, trims remaining slots above a lowered maximum and drops slot levels the
    /// character no longer has.
    /// </summary>
    public void ApplySlotPools(Dictionary<string, object> sheet, SheetEvaluation evaluation)
    {
        if (Rules == null || Apart(sheet) != null) return;
        foreach (var rule in Rules.SlotPools)
        {
            var pool = evaluation.SlotPools.FirstOrDefault(p => p.Rule == rule);
            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (level, max) in pool?.Max ?? new Dictionary<int, int>())
            {
                var key = rule.KeyFor(level);
                var maxKey = rule.MaxKeyFor(level);
                keep.Add(key);
                keep.Add(maxKey);
                var previousMax = YamlValues.GetInt(sheet, maxKey);
                var current = YamlValues.GetInt(sheet, key);
                sheet[maxKey] = (long)max;
                // A slot level that just appeared (or grew) starts with the new slots available.
                if (current == null) current = max;
                else if (previousMax.HasValue && max > previousMax.Value) current += max - previousMax.Value;
                sheet[key] = (long)Math.Clamp(current.Value, 0, max);

                // A preparing caster's slots each have their own counter (1 unspent, 0 spent; a new slot starts unspent) and the spell prepared in it, which stays while the slot does. The
                // level's own count then follows the counters, so what the daily count says never disagrees with what the slots say.
                if (pool?.Prepared != true) continue;
                // A character from before slots were kept one by one has no counters of its own yet: they start from what the level's count says (that many unspent, the rest spent), so
                // slots already spent today do not come back.
                var seeded = !Enumerable.Range(1, Math.Max(max, previousMax ?? 0)).Any(i => sheet.ContainsKey(rule.SpentKeyFor(level, i)));
                var left = Math.Clamp(current.Value, 0, max);
                var unspent = 0;
                for (var index = 1; index <= max; index++)
                {
                    var spent = rule.SpentKeyFor(level, index);
                    keep.Add(spent);
                    keep.Add(rule.SpentMaxKeyFor(level, index));
                    keep.Add(rule.SpellKeyFor(level, index));
                    sheet[rule.SpentMaxKeyFor(level, index)] = 1L;
                    sheet[spent] = seeded ? (index <= left ? 1L : 0L) : (long)Math.Clamp(YamlValues.GetInt(sheet, spent) ?? 1, 0, 1);
                    unspent += (int)(long)sheet[spent];
                }

                sheet[key] = (long)unspent;
            }

            // The spells prepared in the slots go with the slots that go, but only while the pool still prepares: a sheet whose class does not resolve for a moment (or changes) keeps them.
            var trimSpells = pool?.Prepared == true;
            foreach (var stale in sheet.Keys.Where(k => !keep.Contains(k) && (rule.Owns(k) || (trimSpells && rule.OwnsSpell(k)))).ToList()) sheet.Remove(stale);
        }
    }

    /// <summary>Rest names any slot pool recovers on, in declaration order (a declared moment a pool names is a moment, not a rest).</summary>
    public IReadOnlyList<string> RestNames() =>
        Rules?.SlotPools.SelectMany(p => p.RecoversOn).Where(rest => SystemMoments.IsRest(system, rest)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>();

    // ---- The primitives (sheet kinds) ----

    /// <summary>A system with sheet kinds: its values, keyed-list entries and rules (<see cref="SheetModel"/>). Numbers land in
    /// <see cref="SheetEvaluation.Derived"/> beside the <c>derived</c> ones, whole numbers as <c>long</c>.</summary>
    private void EvaluateModel(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, ILinkedSheets? linked = null, SheetModel.LinkCache? links = null)
    {
        var model = new SheetModel(system, resolver, sheet, linked, links ?? new SheetModel.LinkCache()).Evaluate();
        result.Model = model;
        foreach (var (key, value) in model.Values)
        {
            if (value is not double number) continue;
            result.Derived[key] = number == Math.Floor(number) ? (object)(long)number : number;
        }

        result.Violations.AddRange(model.Violations);
        result.Warnings.AddRange(model.Warnings);
    }

    /// <summary>A system with sheet kinds: each numeric track's maximum onto the sheet as <c>{key}_Max</c>, and its declared
    /// <c>start</c> where the sheet has no value yet. The live table reads both from the sheet (its pool mirrors them, see
    /// ActorSheetSync), since it has no library to work a formula out with. Slot tracks hold what the player writes, and tracks
    /// an <c>each</c> makes are slots; neither is written.</summary>
    /// <remarks>While a link is unknown (<paramref name="linked"/> is none and the sheet names a linked actor), the maximum of a track whose
    /// formula reads modifiers or a link is unknown too (<see cref="SheetTrack.Max"/> is null), so its <c>{key}_Max</c> is left as stored.</remarks>
    private void ApplyTracks(Dictionary<string, object> sheet, ILinkedSheets? linked = null, SheetModel.LinkCache? links = null)
    {
        if (system.SheetKinds.Count == 0) return;
        var model = new SheetModel(system, resolver, sheet, linked, links ?? new SheetModel.LinkCache());
        foreach (var key in model.TrackKeys())
        {
            if (model.TrackOf(key) is not { IsSlots: false, Definition.Each: null } track) continue;
            // A pool that starts full and is full stays full when its maximum grows (a first focus spell on a finished sheet); one the player has spent from keeps what is left.
            var grew = track.Max is { } now && track.Start == now && ToDouble(sheet.GetValueOrDefault(key + SheetModel.MaxSuffix)) is { } was && was < now && ToDouble(sheet.GetValueOrDefault(key)) is { } held && held >= was;
            if (track.Max is { } max) sheet[key + SheetModel.MaxSuffix] = Whole(max);
            if ((grew || !sheet.ContainsKey(key)) && track.Start is { } start) sheet[key] = Whole(start);
        }

        static object Whole(double value) => value == Math.Floor(value) && Math.Abs(value) < long.MaxValue ? (object)(long)value : value;
    }

    // ---- Derived ----

    private void EvaluateDerived(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules!.Derived.Count == 0) return;

        var values = FormulaContext(sheet);
        var creature = CreatureSheets.TypeOf(system, sheet);
        foreach (var derived in Rules.Derived)
        {
            try
            {
                // A creature's block may print the number (its proficiency bonus goes by its challenge, not by a level it does not have).
                var printed = creature?.Fields.Any(f => f.Key == derived.Key) == true ? YamlValues.GetInt(sheet, derived.Key) : null;
                var value = printed ?? EvaluateFormula(sheet, values, derived.Formula);
                result.Derived[derived.Key] = value;
                result.DerivedInputs[derived.Key] = SheetFormulas.For(system).Names(derived.Formula).Where(values.ContainsKey).ToDictionary(n => n, n => values[n]);
                // A later formula may use an earlier one ("pb" in "passive_perception").
                if (IsIdentifier(derived.Key)) values.TryAdd(derived.Key, value);
            }
            catch (Exception)
            {
                // The player can't fix the system's formula, so it never blocks a save, and the parser's text stays out of it.
                result.Warnings.Add(FormulaError(derived.Key, derived.Label));
            }
        }
    }

    private static RuleViolation FormulaError(string key, string label) =>
        new(key, $"{label}: the system's formula for this can't be worked out, so it is left out. The GM can check the system's rules.",
            "Actor.Rule.FormulaError", new object?[] { label });

    /// <summary>Works out a formula of <c>sheetRules</c> (a derived value, carrying capacity, unarmored armor class) on the same
    /// interpreter as the sheet kinds' (<see cref="SheetFormulas"/>): its names read <paramref name="values"/> first (the
    /// sheet's numbers with field defaults, and the derived values before it), then anything else the sheet has. Rounded down.</summary>
    private long EvaluateFormula(IReadOnlyDictionary<string, object> sheet, IReadOnlyDictionary<string, double> values, string formula)
    {
        var result = SheetFormulas.Number(new SheetModel(system, resolver, sheet).Formula(formula, values));
        // 10/(level-level) is infinity, and a cast would make it long.MinValue without a word.
        if (!double.IsFinite(result) || Math.Abs(result) > 1e15) throw new FormulaException("not a number a sheet can hold");
        return (long)Math.Floor(result);
    }

    /// <summary>The highest value of the valued condition <paramref name="condition"/> on <paramref name="sheet"/> (the live view, so a formula reads what the
    /// table holds now): its <c>value.max</c>, a number or a formula, rounded down. Null when the condition has no value, no maximum, or a maximum that
    /// cannot be worked out here (the loader has already checked it reads).</summary>
    public int? ConditionMax(string condition, IReadOnlyDictionary<string, object> sheet)
    {
        if (SheetConditions.EffectOf(system, condition)?.Effect.Value?.Max is not { Length: > 0 } max) return null;
        if (double.TryParse(max, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            return double.IsFinite(number) ? (int)Math.Clamp(Math.Floor(number), 0, int.MaxValue) : null;
        }

        try
        {
            return (int)Math.Clamp(EvaluateFormula(sheet, FormulaContext(sheet), max), 0, int.MaxValue);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The sheet's numbers by name, for formulas (attribute scores, numeric fields).</summary>
    private Dictionary<string, double> FormulaContext(IReadOnlyDictionary<string, object> sheet)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (key, value) in sheet)
        {
            if (!IsIdentifier(key)) continue;
            var number = YamlValues.ToNumber(value);
            if (number.HasValue) values[key] = number.Value;
        }

        foreach (var attribute in system.Attributes)
        {
            values.TryAdd(attribute.Key, attribute.Default);
        }

        // A numeric field the sheet hasn't set yet counts as its declared default (level 1), or 0.
        foreach (var field in system.ActorFields.Where(f => f.Type == FieldType.Number && IsIdentifier(f.Key)))
        {
            values.TryAdd(field.Key, ToDouble(field.DefaultValue) ?? 0d);
        }

        return values;
    }

    private static bool IsIdentifier(string key) =>
        key.Length > 0 && (char.IsLetter(key[0]) || key[0] == '_') && key.All(c => char.IsLetterOrDigit(c) || c == '_');

    // ---- Conditions ----

    /// <summary>Whether a candidate meets a condition on this sheet. <paramref name="choices"/> are the picks of the other choices of the feature copy an
    /// entry choice belongs to (choice id to picks), which <c>containsChoice</c> and <c>equalsChoice</c> read; without them those fail.</summary>
    public bool Holds(RuleCondition condition, ContentEntry candidate, IReadOnlyDictionary<string, object> sheet, IReadOnlyDictionary<string, IReadOnlyList<string>>? choices = null) =>
        HoldsOwn(condition, candidate, sheet, choices) || (condition.Or != null && Holds(condition.Or, candidate, sheet, choices));

    private bool HoldsOwn(RuleCondition condition, ContentEntry candidate, IReadOnlyDictionary<string, object> sheet, IReadOnlyDictionary<string, IReadOnlyList<string>>? choices)
    {
        var value = CandidateValue(candidate, condition.Property);

        if (condition.Present.HasValue) return HasValue(value) == condition.Present.Value;
        if (condition.Contains != null) return NamesIn(value).Any(n => n.Equals(condition.Contains, StringComparison.OrdinalIgnoreCase));
        if (condition.ContainsChoice != null)
        {
            return choices != null && choices.TryGetValue(condition.ContainsChoice, out var picks) && picks.Count > 0
                && NamesIn(value).Any(n => picks.Contains(n, StringComparer.OrdinalIgnoreCase));
        }

        if (condition.ContainsPickOf is { } pick)
        {
            var words = RawList(sheet, ChoiceKey(pick.Entry, 1, pick.Choice));
            return NamesIn(value).Any(n => words.Contains(n, StringComparer.OrdinalIgnoreCase));
        }

        if (condition.EqualsChoice != null)
        {
            return choices != null && choices.TryGetValue(condition.EqualsChoice, out var picks) && picks.Count > 0
                && picks.Contains(value?.ToString() ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        }

        if (condition.Equals != null)
        {
            return ValuesEqual(value, condition.Equals);
        }

        if (condition.In != null)
        {
            var text = value?.ToString();
            return text != null && condition.In.Any(option => option.Equals(text, StringComparison.OrdinalIgnoreCase));
        }

        if (condition.Gte.HasValue || condition.Lte.HasValue)
        {
            var number = ToDouble(value);
            if (number == null) return false;
            return (!condition.Gte.HasValue || number >= condition.Gte) && (!condition.Lte.HasValue || number <= condition.Lte);
        }

        if (condition.EqualsField != null)
        {
            if (condition.OrEmpty && (value == null || (value is string blank && string.IsNullOrWhiteSpace(blank))))
            {
                return true;
            }

            var sheetValue = sheet.TryGetValue(condition.EqualsField, out var sv) ? sv : null;
            return sheetValue != null && ValuesEqual(value, sheetValue);
        }

        if (condition.EqualsPropertyOfField is { } fieldProperty)
        {
            var referenced = ReferencedEntry(fieldProperty.Field, sheet);
            if (referenced == null) return true; // nothing chosen yet: no constraint to apply
            return referenced.Properties.TryGetValue(fieldProperty.Property, out var expected) && ValuesEqual(value, expected);
        }

        if (condition.ContainsNameOfField != null)
        {
            var referenced = ReferencedEntry(condition.ContainsNameOfField, sheet);
            if (referenced == null) return false;
            var names = value is IEnumerable<object> list ? list.Select(o => o?.ToString() ?? "") : new[] { value?.ToString() ?? "" };
            return names.Any(n => n.Equals(referenced.Name, StringComparison.OrdinalIgnoreCase) || n.Equals(referenced.Id, StringComparison.OrdinalIgnoreCase));
        }

        if (condition.ContainsPropertyOfField is { } containsProperty)
        {
            // The value comes from the entry the field names; when that entry has none, from the entry of the fallback field (a witch's tradition is her patron's, not her class's).
            List<string> Wanted(FieldProperty source) =>
                WantedNames(ReferencedEntry(source.Field, sheet) is { } named ? CandidateValue(named, source.Property) : null)
                    .Select(n => !string.IsNullOrEmpty(containsProperty.StripSuffix) && n.EndsWith(containsProperty.StripSuffix, StringComparison.OrdinalIgnoreCase) ? n[..^containsProperty.StripSuffix.Length] : n).ToList();

            var wanted = Wanted(containsProperty);
            if (wanted.Count == 0 && containsProperty.Or is { } fallback)
            {
                wanted = Wanted(fallback);
            }

            // What a second entry names counts as well (a heritage's granted traits beside the ancestry's own).
            if (containsProperty.Also is { } also)
            {
                wanted = wanted.Concat(Wanted(also)).ToList();
            }

            if (containsProperty.Except.Count > 0) wanted = wanted.Where(n => !containsProperty.Except.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            return wanted.Count > 0 && NamesIn(value).Any(n => wanted.Contains(n, StringComparer.OrdinalIgnoreCase));
        }

        if (condition.LteField != null || condition.GteField != null)
        {
            var number = ToDouble(value);
            if (number == null) return true; // the candidate doesn't say: don't block
            if (condition.LteField != null)
            {
                var bound = ToDouble(sheet.GetValueOrDefault(condition.LteField)) / condition.FieldDividedBy;
                if (bound == null || number > bound) return false;
            }

            if (condition.GteField != null)
            {
                var bound = ToDouble(sheet.GetValueOrDefault(condition.GteField)) / condition.FieldDividedBy;
                if (bound == null || number < bound) return false;
            }

            return true;
        }

        if (condition.LteSlotsOf is { } slotPools) return ToDouble(value) is not { } slotLevel || slotLevel <= HighestSlot(slotPools, sheet);

        if (condition.LteLookup is { } lookup)
        {
            var number = ToDouble(value);
            if (number == null) return true;
            var bound = Lookup(lookup, sheet);
            return bound.HasValue && number <= bound.Value;
        }

        return true;
    }

    /// <summary>Whether a candidate's value is there: not absent, null or blank text, and not a list with no words in it.</summary>
    private static bool HasValue(object? value) =>
        value is not string && value is IEnumerable<object> list ? list.Any(o => !string.IsNullOrWhiteSpace(o?.ToString())) : !string.IsNullOrWhiteSpace(value?.ToString());

    /// <summary>The names a candidate's value holds: each element of a list, or the value itself.</summary>
    private static IEnumerable<string> NamesIn(object? value) =>
        value is not string && value is IEnumerable<object> list ? list.Select(o => o?.ToString() ?? string.Empty) : new[] { value?.ToString() ?? string.Empty };

    /// <summary>The names an entry's property holds, to look for in a candidate: the words of a list, or the one word of a text; none for a missing or blank value.</summary>
    private static List<string> WantedNames(object? value) =>
        value == null ? new List<string>() : NamesIn(value).Where(n => n.Length > 0).ToList();

    private static object? CandidateValue(ContentEntry candidate, string property) => property.ToLowerInvariant() switch
    {
        "id" => candidate.Id,
        "name" => candidate.Name,
        "type" => candidate.Type,
        "tags" => candidate.Tags.Cast<object>().ToList(),
        "packid" => candidate.PackId,
        _ => candidate.Properties.GetValueOrDefault(property)
    };

    private ContentEntry? ReferencedEntry(string fieldKey, IReadOnlyDictionary<string, object> sheet)
    {
        var field = system.ActorFields.FirstOrDefault(f => f.Key == fieldKey);
        var id = YamlValues.GetString(sheet, fieldKey);
        return field?.TargetEntityType == null || string.IsNullOrEmpty(id) ? null : resolver.Resolve(field.TargetEntityType, id);
    }

    /// <summary>The number a <see cref="LookupRule"/> resolves to for this sheet, or null when the
    /// referenced entry, table, row or column is missing.</summary>
    public double? Lookup(LookupRule lookup, IReadOnlyDictionary<string, object> sheet)
    {
        var entry = ReferencedEntry(lookup.Field, sheet);
        var key = ToDouble(sheet.GetValueOrDefault(lookup.ByField));
        if (entry == null || key == null) return null;
        var row = LookupRow(entry, lookup.Table, key.Value, lookup.RowKey);
        return row == null ? null : ToDouble(Cell(row, lookup.Column));
    }

    private static object? Cell(IDictionary<string, object> row, string key) => row.TryGetValue(key, out var value) ? value : null;

    /// <summary>The row of an entry's table whose key equals <paramref name="key"/>, or the highest row below it.</summary>
    private static IDictionary<string, object>? LookupRow(ContentEntry entry, string table, double key, string rowKey)
    {
        if (!entry.Properties.TryGetValue(table, out var raw) || raw is not IEnumerable<object> rows) return null;

        IDictionary<string, object>? best = null;
        var bestKey = double.MinValue;
        foreach (var row in rows.OfType<IDictionary<string, object>>())
        {
            var value = ToDouble(row.TryGetValue(rowKey, out var rk) ? rk : null);
            if (value == null || value > key || value < bestKey) continue;
            bestKey = value.Value;
            best = row;
        }

        return best;
    }

    /// <summary>
    /// A table limit is each class's own (F24): pooled, a cleric 1 / wizard 5 could prepare the cleric's share as wizard
    /// spells. The picks are matched to the classes that allow them so that as many as possible fit a class's own share
    /// (a spell two classes allow goes wherever it lets the others fit); the part of the limit no table gives (a constant, a
    /// species' number) takes what is left. Only when no arrangement fits is a class reported by name, one the pick needs.
    /// </summary>
    private void CheckEachClassesShare(ListRule list, CountRule rule, int limit, IReadOnlyList<IReadOnlyDictionary<string, object>> views, List<SheetPick> picks, SheetEvaluation result)
    {
        var own = views.Select(v => ResolveCount(new CountRule { Lookup = rule.Lookup, Also = rule.Also }, new[] { v }) ?? 0).ToArray();
        var eligible = picks.Select(p => Enumerable.Range(0, views.Count).Where(i => list.Where.All(w => Holds(w, p.Entry, views[i]))).ToList())
            .Where(classes => classes.Count > 0) // a pick no class allows is reported already
            .ToList();
        var over = OverEachShare(eligible, own, Math.Max(0, limit - own.Sum()));

        for (var i = 0; i < views.Count; i++)
        {
            if (over[i] == 0) continue;
            var name = result.Classes[i].Entry?.Name ?? result.Classes[i].Id;
            result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: {own[i] + over[i]} for {name}, but {name} allows only {own[i]} at this level.",
                "Actor.Rule.LimitForClass", new object?[] { list.Label, own[i] + over[i], (object?)result.Classes[i].Entry ?? name, own[i] }));
        }
    }

    /// <summary>How many picks each class is over its <paramref name="own"/> share, given the classes each pick may count for
    /// (<paramref name="eligible"/>) and a <paramref name="shared"/> part of the limit any pick may use. One seat per pick a
    /// class's table allows; each pick takes a seat, moving earlier picks to other seats they may take when that frees one
    /// (augmenting paths), so the greatest number of picks is seated. A pick left over uses the shared part, else counts
    /// against the first class it may count for.</summary>
    internal static int[] OverEachShare(IReadOnlyList<IReadOnlyList<int>> eligible, IReadOnlyList<int> own, int shared)
    {
        var over = new int[own.Count];
        var seats = Enumerable.Range(0, own.Count).SelectMany(i => Enumerable.Repeat(i, Math.Max(0, own[i]))).ToArray();
        var seatedPick = Enumerable.Repeat(-1, seats.Length).ToArray();
        bool Seat(int pick, bool[] tried)
        {
            for (var s = 0; s < seats.Length; s++)
            {
                if (tried[s] || !eligible[pick].Contains(seats[s])) continue;
                tried[s] = true;
                if (seatedPick[s] < 0 || Seat(seatedPick[s], tried))
                {
                    seatedPick[s] = pick;
                    return true;
                }
            }

            return false;
        }

        for (var pick = 0; pick < eligible.Count; pick++)
        {
            if (Seat(pick, new bool[seats.Length])) continue;
            if (shared > 0) shared--;
            else over[eligible[pick][0]]++;
        }

        return over;
    }

    /// <summary>A list's limit across every class view: table lookups are added up per class (a
    /// wizard 3 / cleric 2 prepares both classes' spells), a constant counts once.</summary>
    private int? ResolveCount(CountRule? rule, IReadOnlyList<IReadOnlyDictionary<string, object>> views)
    {
        if (rule == null) return null;
        var property = 0d;
        var hasProperty = false;
        if (rule.FromField is { } source && ReferencedEntry(source.Field, views[0]) is { } entry)
        {
            property = ToDouble(entry.Properties.GetValueOrDefault(source.Property)) ?? 0;
            hasProperty = true;
        }

        if (rule.Lookup == null)
        {
            if (rule.Value.HasValue) return rule.Value.Value + rule.Plus + (int)property;
            return hasProperty ? rule.Plus + (int)property : null;
        }

        double total = 0;
        var known = false;
        foreach (var view in views)
        {
            foreach (var lookup in rule.Also.Prepend(rule.Lookup))
            {
                if (Lookup(lookup, view) is { } value)
                {
                    total += value;
                    known = true;
                }
                // An entry that exists but has no such table (a fighter and "spellcasting") gets 0: the
                // class simply doesn't grant any. No referenced entry yet (no class chosen): unknown.
                else if (ReferencedEntry(lookup.Field, view) != null)
                {
                    known = true;
                }
            }
        }

        return known || hasProperty ? (int)(total + property) + rule.Plus : null;
    }

    private static bool ValuesEqual(object? a, object? b)
    {
        if (a == null || b == null) return a == null && b == null;
        var na = ToDouble(a);
        var nb = ToDouble(b);
        if (na.HasValue && nb.HasValue) return Math.Abs(na.Value - nb.Value) < 0.0001;
        return string.Equals(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static double? ToDouble(object? value) => YamlValues.ToNumber(value);
}
