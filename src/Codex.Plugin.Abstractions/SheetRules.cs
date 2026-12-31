using System.Collections.Generic;
using System.Globalization;

namespace Codex.Plugin.Abstractions;

/// <summary>
/// The rules a system applies to a character sheet, declared in <c>system.yaml</c> so a homebrew
/// system can have its own (or none). Everything here is evaluated by the core's sheet rule engine
/// against the sheet's field values and the content entries they reference; nothing is specific
/// to any one game.
/// </summary>
public class SheetRules
{
    /// <summary>"strict": players can't save a sheet that breaks a rule (the DM always can);
    /// "warn": violations are shown but saving is allowed; "off": rules are not evaluated.
    /// A campaign can override this (house rules).</summary>
    public string Enforcement { get; set; } = "strict";

    /// <summary>The sheet kinds these rules apply to (docs/COMPANIONS_DESIGN.md). Left out, they apply to every kind. A sheet of another kind
    /// runs only its kind's own model, as a system with no <c>sheetRules</c> does. Each name must be one of the system's <c>sheetKinds</c>.</summary>
    public List<string> Kinds { get; set; } = new();

    /// <summary>How scores are generated (point buy, standard array, typed in), capped and raised. Null: scores are typed in,
    /// kept within each attribute's <c>min</c> and <c>max</c>.</summary>
    public AttributeRules? Attributes { get; set; }

    /// <summary>Read-only fields computed from the sheet (proficiency bonus from level, ...).</summary>
    public List<DerivedField> Derived { get; set; } = new();

    /// <summary>Conditions a single-pick reference field's chosen entry must satisfy.</summary>
    public List<FieldConstraint> Constraints { get; set; } = new();

    /// <summary>Multi-pick lists of entries on the sheet (spells, feats, knacks...). A sheet kind's formulas read each one as a list of its picks
    /// (<c>count(focusSpells, s => s.kind == "focus")</c>, entries granted by a feature included), so a list's key may not be a value or a list of a kind.</summary>
    public List<ListRule> Lists { get; set; } = new();

    /// <summary>General ranked lists (a Perception that is trained or expert, armor and weapon training, a class DC), beside the
    /// <see cref="Skills"/> and the saves. See <see cref="RankedListRule"/>.</summary>
    public List<RankedListRule> Ranked { get; set; } = new();

    /// <summary>The numbers a printed creature (a sheet whose <c>attrMethod</c> is <c>printed</c>) carries as the stat block prints them, and which target the
    /// conditions' modifiers reach them by, so a condition lowers a printed armor class, save or Strike. See <see cref="PrintedNumberDefinition"/>.</summary>
    public List<PrintedNumberDefinition> Printed { get; set; } = new();

    /// <summary>The ranks of a general list: its own <see cref="RankedListRule.Ranks"/>, or those of the list <see cref="RankedListRule.RanksOf"/>
    /// names (the skills, the saves or another ranked list that has ranks of its own). Always new copies, never the source's objects, so a list
    /// sharing a source (or a YAML alias) cannot alter another. A rank's sheet key is the one given, or <see cref="RankedListRule.DefaultSheetKey"/>
    /// (<c>perceptionTrained</c>): a copy never takes the source's own sheet key, which the source's list owns.</summary>
    public IReadOnlyList<RankDefinition> RanksFor(RankedListRule list)
    {
        IEnumerable<RankDefinition> source = list.Ranks;
        if (list.Ranks.Count == 0 && !string.IsNullOrEmpty(list.RanksOf))
        {
            if (Skills != null && list.RanksOf.Equals("skills", StringComparison.OrdinalIgnoreCase)) source = Skills.SkillRanks();
            else if (Skills != null && list.RanksOf.Equals("saves", StringComparison.OrdinalIgnoreCase)) source = Skills.SaveRanks();
            else source = Ranked.FirstOrDefault(o => o != list && o.Key.Equals(list.RanksOf, StringComparison.OrdinalIgnoreCase) && o.Ranks.Count > 0)?.Ranks ?? new List<RankDefinition>();
        }

        var own = list.Ranks.Count > 0;
        return source.Where(r => !string.IsNullOrEmpty(r.Key)).Select(r => new RankDefinition
        {
            Key = r.Key,
            Label = r.Label,
            Value = r.Value,
            SheetKey = own && !string.IsNullOrEmpty(r.SheetKey) ? r.SheetKey : RankedListRule.DefaultSheetKey(list.Key, r.Key)
        }).ToList();
    }

    /// <summary>Levels split across more than one class. Null: one class only.</summary>
    public MulticlassRules? Multiclass { get; set; }

    /// <summary>Expendable slot pools (spell slots, pact slots...) computed from class tables and
    /// tracked during play as resources.</summary>
    public List<SlotPoolRule> SlotPools { get; set; } = new();

    /// <summary>A note for whoever writes homebrew, on each pool worth building on: its key (a feature's <c>uses.key</c>, or a slot pool's <c>key</c>) and a
    /// sentence or two on what it is for, what one point of it usually buys and what a new ability should mind. The world builder's AI reads them beside
    /// the pool's numbers. In your own words, not a book's.</summary>
    public Dictionary<string, string> PoolNotes { get; set; } = new();

    /// <summary>What a use may cost of a turn, in the system's words (<c>[Action, Bonus Action, Reaction]</c>): a feature names one in its <c>takes</c>, and an action's own time
    /// (<see cref="ActionSource.TimeProperty"/>) is read by them. Shown beside the button; nothing counts them.</summary>
    public List<string> ActionCosts { get; set; } = new();

    /// <summary>Maximum hit points computed from class hit dice and Constitution. Null: hit points are typed in.</summary>
    public HitPointRules? HitPoints { get; set; }

    /// <summary>Armor class computed from equipment, class features and bonuses. Null: typed in.</summary>
    public ArmorClassRules? ArmorClass { get; set; }

    /// <summary>What a character carries and wears. Null: no inventory.</summary>
    public InventoryRules? Inventory { get; set; }

    /// <summary>Saving throws, skills and passive scores. Null: the sheet has none.</summary>
    public SkillRules? Skills { get; set; }

    /// <summary>Spell save DC and spell attack bonus per spellcasting class. Null: not shown.</summary>
    public SpellcastingRules? Spellcasting { get; set; }

    /// <summary>Armor and weapon training, checked against what the sheet equips. Null: no warnings.</summary>
    public ProficiencyRules? Proficiencies { get; set; }

    /// <summary>Values copied from a referenced entry onto the sheet when the reference changes
    /// (a species' speed and size). Null: nothing is copied.</summary>
    public List<InheritRule> Inherits { get; set; } = new();

    /// <summary>Where a sheet's features come from (a class's and a subclass's feature rows, a species' traits, the feats
    /// picked), so what a feature says it grants reaches the sheet: numbers it changes, entries it adds to a list, and a
    /// counter of its uses. Empty: features are text only.</summary>
    public List<FeatureSource> Features { get; set; } = new();

    /// <summary>Numbers and ranks the system gives to features whose entries say them only in words (<c>Toughness</c>: "Increase your maximum Hit Points by your level"),
    /// for a pack that is generated or not yours to edit. Each names its feature as the other blocks do; what the entry itself carries still counts.</summary>
    public List<FeatureGrant> Grants { get; set; } = new();

    /// <summary>What a sheet can do with a roll: casting what it picked, attacking with what it holds. Each source names
    /// where the entries are and how their attack bonus, save DC and dice are worked out. Empty: the sheet has no actions.</summary>
    public List<ActionSource> Actions { get; set; } = new();

    /// <summary>The penalty on each attack of a turn after the first. Null: every attack has the same bonus.</summary>
    public MultipleAttackRules? MultipleAttack { get; set; }

    /// <summary>How many feats and skill increases a character has earned by its level, and the checks on them (<see cref="ProgressionRules"/>). Null: nothing is counted.</summary>
    public ProgressionRules? Progression { get; set; }

    /// <summary>Archetypes: groups of feats, one of them the archetype's dedication, that a character takes in place of its class's own feats (<see cref="ArchetypeRules"/>). Null: no feat belongs to an archetype as far as the rules know.</summary>
    public ArchetypeRules? Archetypes { get; set; }

    /// <summary>Features of generated content that leave the player a pick among a short list of words the system gives (<see cref="FeatureValueChoice"/>): the content's own row cannot carry the pick, so the system names the
    /// feature and says what is offered. Empty: no feature asks for such a pick.</summary>
    public List<FeatureValueChoice> FeatureChoices { get; set; } = new();
}

/// <summary>
/// A pick among fixed words that a feature asks for (<c>sheetRules.featureChoices</c>): the system names a feature the sheet has (a class row at its level, a feat) and the words the player picks one of. It is a choice of a value like
/// any other (stored as <c>choice__{entry id}__{choice}</c>, a warning until made, a violation when the stored word is no longer offered, radio buttons in the choice picker), and other rules read it:
/// a <see cref="DamageDiceRule.WhenChoice"/> offers its dice only for one of the words.
/// </summary>
public class FeatureValueChoice
{
    /// <summary>Required: the name of a feature the sheet has now, matched exactly like <see cref="DamageDiceRule.Feature"/>.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature, as <see cref="DamageDiceRule.Source"/>; left out: any entry with a feature of that name. The pick is stored under it.</summary>
    public string? Source { get; set; }

    /// <summary>Required: the choice's name within its entry (no <c>__</c>); the sheet stores the pick under <c>choice__{entry id}__{choice}</c>.</summary>
    public string Choice { get; set; } = string.Empty;

    /// <summary>What the choice picks, as a lower-case noun the picker's title uses (<c>hunter's edge</c>); translated like any system word. Left out: the choice's id read as words.</summary>
    public string? Label { get; set; }

    /// <summary>Required, at least two: the words offered. The word is what is stored and what <see cref="ChoiceGate.Is"/> compares (ignoring case); each is translated like any system word.</summary>
    public List<string> Options { get; set; } = new();
}

/// <summary>A condition on the pick of a <see cref="FeatureValueChoice"/>: it holds when the sheet's pick of that choice is <see cref="Is"/>.</summary>
public class ChoiceGate
{
    /// <summary>The feature that carries the choice, as written in <c>featureChoices</c>; left out: the feature of the rule the gate is on.</summary>
    public string? Feature { get; set; }

    /// <summary>The id of the entry that carries it, as written in <c>featureChoices</c>; left out: the source of the rule the gate is on.</summary>
    public string? Source { get; set; }

    /// <summary>Required: the choice's id in <c>featureChoices</c>.</summary>
    public string Choice { get; set; } = string.Empty;

    /// <summary>Required: the word the pick must be (one of the choice's options, ignoring case).</summary>
    public string Is { get; set; } = string.Empty;
}

/// <summary>
/// Archetypes (<c>sheetRules.archetypes</c>): feats that name an archetype entry (<see cref="Field"/>), one of which is the archetype's dedication feat. A character may take an archetype's other feats only once it holds that
/// dedication; may not take the dedication of the archetype of a class it already is; and may not take a further dedication until the dedications it holds are complete (<see cref="CompleteAfter"/> other feats of each). Which slots take
/// the feats is the lists' business (a list's <c>where</c> may let an archetype feat in, beside the class's own); this block adds the three rules over the picks held in a list and the lists that narrow it, and takes the feats the
/// rules refuse out of what the picker offers. The three are warnings on the sheet, never a block, as the other checks on feats are.
/// </summary>
public class ArchetypeRules
{
    /// <summary>Required: the key of the widest feat list (the one the others narrow with <c>within</c>). The feats held in it and in the lists that narrow it are the feats the character has, and its entry type is the one that carries <see cref="Field"/>.</summary>
    public string List { get; set; } = string.Empty;

    /// <summary>The property of a feat that names its archetype's entry (an EntityReference field of the list's entry type). A feat that has none belongs to no archetype. Default <c>archetype</c>.</summary>
    public string Field { get; set; } = "archetype";

    /// <summary>The feat property that holds its traits, a list of words. Default <c>traits</c>.</summary>
    public string TraitsProperty { get; set; } = "traits";

    /// <summary>Required: the trait that marks an archetype's dedication feat (<c>dedication</c>). Each archetype has one such feat; a feat of the archetype without it is one of the archetype's other feats.</summary>
    public string DedicationTrait { get; set; } = string.Empty;

    /// <summary>The property of an archetype entry that names the class it trains the specialties of (an EntityReference field of the archetype's entry type). A character of that class may not take its dedication feat. Default <c>class</c>. An archetype that names none is open to every class.</summary>
    public string ClassProperty { get; set; } = "class";

    /// <summary>The actor field that names the character's class (an EntityReference field). Default <c>class</c>. The classes of a multiclass sheet count as well.</summary>
    public string CharacterClassField { get; set; } = "class";

    /// <summary>How many of an archetype's other feats the character must hold before it may take a further dedication. Default 2; 0 turns the rule off.</summary>
    public int CompleteAfter { get; set; } = 2;
}

/// <summary>
/// What a level gives (<c>sheetRules.progression</c>): the <see cref="Slots"/> a character has earned by its level (feats of a list, or skill increases), and the checks the
/// sheet makes against them. All of it is a warning, never a block: a table may house-rule more, and the sheet does not know the level each pick was made at.
/// </summary>
public class ProgressionRules
{
    /// <summary>The sheet field naming the class whose levels the slots follow, and whose entry id keys a slot's <see cref="SlotRule.Overrides"/>. Default <c>class</c>. The first class counts.</summary>
    public string ClassField { get; set; } = "class";

    /// <summary>The sheet field naming the class's subclass (a rogue's racket), whose entry id keys <see cref="FirstLevelSkills.PlusBySubclass"/>. Null: none.</summary>
    public string? SubclassField { get; set; }

    /// <summary>The sheet value that is the character's level. Default <c>level</c>.</summary>
    public string LevelField { get; set; } = "level";

    /// <summary>The entry property holding a feat's own level (<c>level</c>). A feat picked in a slot's list whose level is above the character's is a warning. Default <c>level</c>.</summary>
    public string EntryLevelProperty { get; set; } = "level";

    /// <summary>The slots, one for each list or for skill increases. A slot's levels may be given as a list and a regular run together (a class feat at 1st level, then every second one).</summary>
    public List<SlotRule> Slots { get; set; } = new();

    /// <summary>The level a skill rank may first be reached at through a skill increase: <c>{ rank: master, level: 7 }</c>. A rank above that of the character's level is a warning.</summary>
    public List<RankGate> RankGates { get; set; } = new();

    /// <summary>The entry property holding a feat's prerequisites as text (<c>prerequisites</c>). When set, text of the form "trained in Athletics" or "expert in Arcana, Nature, or Religion" (a rank word of the
    /// skills' ranks, "in", then skills; a word <c>X Lore</c> or <c>Lore</c> is an open skill's subject) is checked against the character's ranks for each feat picked in a slot list, as a warning. Text of
    /// another shape is ignored. Null: no prerequisites are read.</summary>
    public string? PrerequisitesProperty { get; set; }
}

/// <summary>The levels a slot is earned at: <see cref="At"/> lists them, and <see cref="From"/> with <see cref="Every"/> adds <c>From</c>, <c>From + Every</c>, and so on. Both may be given.</summary>
public class SlotLevels
{
    /// <summary>Levels listed one by one (<c>[1]</c>).</summary>
    public List<int> At { get; set; } = new();

    /// <summary>The first level of a regular run, with <see cref="Every"/>.</summary>
    public int? From { get; set; }

    /// <summary>The distance between levels of the run. Needs <see cref="From"/>.</summary>
    public int? Every { get; set; }

    /// <summary>How many slots a character of <paramref name="level"/> has earned.</summary>
    public int CountAt(int level)
    {
        var count = At.Count(l => l <= level);
        if (From is { } from && Every is > 0 and var every && level >= from) count += (level - from) / every + 1;
        return count;
    }
}

/// <summary>One kind of slot (<c>sheetRules.progression.slots[]</c>): a feat of <see cref="List"/> a character earns at the levels it names, or a skill increase.</summary>
public class SlotRule : SlotLevels
{
    /// <summary>Required, unique: names the slot.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The slot's name as the sheet shows it and its warnings start with ("Skill feats").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The list whose picks the slot is for: one of <c>sheetRules.lists</c>. Exclusive with <see cref="SkillIncreases"/>.</summary>
    public string? List { get; set; }

    /// <summary>The slot is a skill increase: one step up for one skill, counted against the ranks the character holds above its first level's.</summary>
    public bool SkillIncreases { get; set; }

    /// <summary>Other lists whose picks count against this slot, filling it when its own list is full. A skill feat is a general feat as well: the general feats slot lists the skill feats here.</summary>
    public List<string> AlsoLists { get; set; } = new();

    /// <summary>Levels for a class that earns them differently, keyed by the class entry's id. The override replaces <see cref="SlotLevels.At"/>, <c>From</c> and <c>Every</c> whole.</summary>
    public Dictionary<string, SlotLevels> Overrides { get; set; } = new();

    /// <summary>Slots a feature gives in its own text: one more for each entry named here that the character holds. Only for a list slot.</summary>
    public List<ExtraSlotSource> ExtraFrom { get; set; } = new();

    /// <summary>For a skill increase: how many skills the character may be trained in by its first level without spending one (the class's own number and the attribute's modifier).</summary>
    public FirstLevelSkills? FirstLevel { get; set; }
}

/// <summary>The skills a character is trained in before any skill increase (<see cref="SlotRule.FirstLevel"/>): the class entry's <see cref="Property"/> (a number), plus the modifier of
/// <see cref="Attribute"/> when it is positive, plus <see cref="Plus"/> and the class's own <see cref="PlusByClass"/>. A skill a source trains (the background, a feature) is not counted: it is the source's.</summary>
public class FirstLevelSkills
{
    /// <summary>The class entry property holding the number of extra skills. Required.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>The attribute whose positive modifier adds to it. Required.</summary>
    public string Attribute { get; set; } = string.Empty;

    /// <summary>A number added for every class.</summary>
    public int Plus { get; set; }

    /// <summary>A number added for one class, keyed by the class entry's id (a class that also picks one skill among two).</summary>
    public Dictionary<string, int> PlusByClass { get; set; } = new();

    /// <summary>A number added for one subclass (a rogue's racket that trains one skill of the player's choice), keyed by the subclass entry's id. Needs <c>progression.subclassField</c>.</summary>
    public Dictionary<string, int> PlusBySubclass { get; set; } = new();
}

/// <summary>A feat slot a feature gives in its text ("gain a general feat"): one more slot for each of the entries the character holds. Read from a field's value (a heritage) or from the picks of a list
/// (an ancestry feat); <see cref="Entries"/> are the ids of the entries that give the slot.</summary>
public class ExtraSlotSource
{
    /// <summary>The actor field whose entry's id is looked for. Exclusive with <see cref="List"/>.</summary>
    public string? Field { get; set; }

    /// <summary>The list whose picks' ids are looked for. Exclusive with <see cref="Field"/>.</summary>
    public string? List { get; set; }

    /// <summary>The entry ids that give a slot each.</summary>
    public List<string> Entries { get; set; } = new();
}

/// <summary>A rank that a skill increase may reach only from a level on (<see cref="ProgressionRules.RankGates"/>).</summary>
public class RankGate
{
    /// <summary>Required: a key of the skills' ranks.</summary>
    public string Rank { get; set; } = string.Empty;

    /// <summary>The first level at which a skill may be at that rank.</summary>
    public int Level { get; set; }
}

/// <summary>
/// The multiple attack penalty (<c>sheetRules.multipleAttack</c>): <see cref="Penalties"/> is what the 1st, 2nd and 3rd and later attack of a
/// turn add to the attack bonus (<c>[0, -5, -10]</c>; the last holds for every later attack). A weapon whose property <c>property</c> lists
/// <c>has</c> (a trait) uses that variant's numbers instead, so a trait can lower it. The Actions panel passes the attack number, and a roll
/// definition reads the same table with <c>attackPenalty(attackNumber)</c>.
/// </summary>
public class MultipleAttackRules
{
    public List<int> Penalties { get; set; } = new();

    public List<MultipleAttackVariant> Variants { get; set; } = new();

    /// <summary>The name of an attack made outside the creature's own turn (a reaction), which takes no penalty and does not count as one of the turn's attacks:
    /// the choice of the attack number offers it last. Left out: not offered.</summary>
    public string? OutOfTurn { get; set; }
}

/// <summary>
/// A variant of the multiple attack penalty. Without <see cref="OptIn"/> it is a weapon trait that changes the penalty: the first variant whose weapon has it wins, always.
/// With <see cref="OptIn"/> it is a tick box on the Strike that the player ticks when it holds (a hunted prey): while ticked, the penalties of the variants that apply to that Strike are used in place of the normal ones where they are better,
/// the most favourable per attack number. It applies when the sheet has <see cref="Feature"/> (if given), the pick named by <see cref="WhenChoice"/> (if given), the Strike's own rank is at least
/// <see cref="MinRank"/> (if given), and the weapon has the trait <see cref="Has"/> (if given). Only the Actions panel offers it; a named roll's <c>attackPenalty()</c> never reads it.
/// </summary>
public class MultipleAttackVariant
{
    /// <summary>The weapon's property that holds its traits (a list, or one word). Left out only on an opt-in variant that names no trait.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>The trait that selects this variant. Left out only on an opt-in variant that names no trait: it then fits every weapon.</summary>
    public string Has { get; set; } = string.Empty;

    public List<int> Penalties { get; set; } = new();

    /// <summary>Makes the variant a tick box: its <c>label</c> (translated like any system text). It cannot spend or end a condition. While ticked, each attack number takes the better of the variant's penalty and the
    /// weapon's own (the table's, or its always-on trait variant), so ticking never makes a penalty worse; the roll's label says the variant was used.</summary>
    public OptInDefinition? OptIn { get; set; }

    /// <summary>Opt-in only: the name of a feature the sheet must have now, matched exactly like <see cref="DamageDiceRule.Feature"/>. Left out: no feature needed.</summary>
    public string? Feature { get; set; }

    /// <summary>Opt-in only: the id of the entry that carries <see cref="Feature"/>. Left out: any entry with a feature of that name.</summary>
    public string? Source { get; set; }

    /// <summary>Opt-in only: the sheet's pick of a <see cref="FeatureValueChoice"/> must be the word given; its feature and source default to this variant's.</summary>
    public ChoiceGate? WhenChoice { get; set; }

    /// <summary>Opt-in only: the rank the Strike works out for the weapon (see <see cref="RankLookup"/>) must be this one or higher, by the key of the action's rank list (<c>master</c>).</summary>
    public string? MinRank { get; set; }
}

/// <summary>
/// One kind of action and the entries that give it: the entries picked in <see cref="Lists"/>, or the items carried
/// (<see cref="Inventory"/>). What an entry rolls is the map under its <see cref="Property"/>:
/// <list type="bullet">
/// <item><c>attack</c>: <c>melee</c> or <c>ranged</c>: the action starts with an attack roll (<see cref="AttackBonus"/>).</item>
/// <item><c>abilities</c>: the attributes the attack may use; the best one is <c>abilityMod</c> in the formulas.</item>
/// <item><c>save</c>: the attribute of the saving throw it asks for, against <see cref="SaveDc"/>.</item>
/// <item><c>damage</c>: the dice (<c>8d6</c>, <c>1d4+1</c>), <c>damageType</c> their kind, <c>heals: true</c> when they heal. Damage of several types names the type of each part in square brackets
/// (<c>"1d12[electricity]+1d4[sonic]"</c>, in quotes), and each part meets the target's resistances by itself; <c>perSlot</c> and <c>alternatives</c> may do the same.</item>
/// <item><c>addAbility: true</c>: the dice add <see cref="AbilityBonus"/>.</item>
/// <item><c>perSlot</c>: dice added for each slot level above the entry's own (<c>slotStep: 2</c>: for every two of them); <c>atLevels</c>: <c>{ 5: 2d10 }</c>, the dice
/// from that value of <see cref="ScaleBy"/> on; <c>alternatives</c>: <c>{ two-handed: 1d10 }</c>, other dice it may roll, and
/// <c>alternativesPerSlot</c> what each of those gains. An entry that is paid for and has alternatives rolls nothing by itself: the player picks which. In an entry that heals, an alternative
/// whose dice name a type is damage (<c>{ Undead target: "1d8[vitality]" }</c>).</item>
/// <item><c>atSlots</c>: <c>{ 8: { damage: 1d10, alternatives: { ... } } }</c>, what stands in for <c>damage</c> and <c>alternatives</c> from that slot level on, for an entry that grows only at some of them.</item>
/// <item><c>timesAtLevels</c>: <c>{ 5: 2, 11: 3 }</c>, how many separate attacks one use makes from that value of <see cref="ScaleBy"/> on, each rolled by itself.</item>
/// </list>
/// The formulas read the sheet's numbers and derived values, and names of their own: <c>abilityMod</c>, <c>trained</c>
/// (1 when the first class is trained with the item, see <see cref="ProficiencyRules"/>), and <c>castAttack</c>,
/// <c>castSave</c> and <c>castMod</c> (the best of the sheet's casting classes, see <see cref="SpellcastingRules"/>).
/// </summary>
public class ActionSource
{
    /// <summary>Required, unique.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The verb on the button ("Cast", "Attack").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Keys of lists in <c>lists</c> whose picked entries are actions of this kind.</summary>
    public List<string> Lists { get; set; } = new();

    /// <summary>Or the inventory: <c>equipped</c> for what is worn or wielded, <c>carried</c> for everything.</summary>
    public string? Inventory { get; set; }

    /// <summary>With <c>inventory</c>: the entries offered while nothing the sheet holds gives this action, as <c>type/id</c> (<c>weapon/fist</c>, an unarmed Strike).</summary>
    public List<string> Otherwise { get; set; } = new();

    /// <summary>Only inventory items with this tag (<c>weapons</c>). None: every item that has <see cref="Property"/>.</summary>
    public string? Tag { get; set; }

    /// <summary>The entry property holding what it rolls. Default <c>use</c>. A picked entry without it is still listed
    /// (casting it spends a slot and rolls nothing); an item without it is not.</summary>
    public string Property { get; set; } = "use";

    /// <summary>The entry property with its level; an entry of level 1 or more spends a slot of <see cref="Spends"/>.</summary>
    public string? LevelProperty { get; set; }

    /// <summary>The entry property that says how long using it takes (<c>castingTime</c>), shown beside it: one of <see cref="SheetRules.ActionCosts"/> when it starts with one, else its text
    /// up to the first comma.</summary>
    public string? TimeProperty { get; set; }

    /// <summary>Keys of the <c>slotPools</c> an action may spend from: one slot of the entry's level or higher.</summary>
    public List<string> Spends { get; set; } = new();

    /// <summary>Formula for the number added to the attack roll.</summary>
    public string? AttackBonus { get; set; }

    /// <summary>Formula for the DC of the saving throw.</summary>
    public string? SaveDc { get; set; }

    /// <summary>Formula for a number added to every entry's dice.</summary>
    public string? DamageBonus { get; set; }

    /// <summary>Formula for the number added to the dice of an entry that says <c>addAbility</c>.</summary>
    public string? AbilityBonus { get; set; }

    /// <summary>The sheet value an entry's <c>atLevels</c> and <c>timesAtLevels</c> are read by. Default: the system's level field.</summary>
    public string? ScaleBy { get; set; }

    /// <summary>A derived value or formula for how many of this action a turn allows (<c>attacks</c>). The Actions panel shows
    /// "×N" when it works out to more than one. Null: not shown. The formulas read the same names as <see cref="AttackBonus"/>.</summary>
    public string? Count { get; set; }

    /// <summary>Reads a rank for each entry: the rank value of the entry's <see cref="RankLookup.Property"/> key in a <c>sheetRules.ranked</c> list
    /// (a weapon's category), as the name <c>rankValue</c> in this source's formulas (0 when the key has no rank).</summary>
    public RankLookup? Rank { get; set; }

    /// <summary>A derived value or formula for the lowest die face of the system's check die (<c>dice.check</c>) that is a
    /// critical hit (<c>critFrom</c>). The panel shows "crit 19–20" only when it is below the die's top face. Null: not shown.
    /// A critical's extra dice are not rolled.</summary>
    public string? Critical { get; set; }

    /// <summary>Only entries that meet every one of these conditions (read on the entry's own properties) are actions of this source: a
    /// system with one spell list and several ways to cast (a cantrip spends nothing, a ranked spell a slot, a focus spell a focus point) gives each way its own source and
    /// says which entries it takes here.</summary>
    public List<RuleCondition> Where { get; set; } = new();

    /// <summary>Reads what an entry is cast against from a text property of the entry, when its <c>use</c> map names no attack and no save.</summary>
    public ActionDefense? Defense { get; set; }

    /// <summary>The word the system uses for the entry's level (<c>Rank</c>), shown in place of "Level" on the action's line; translated like any system text. Null: "Level".</summary>
    public string? LevelLabel { get; set; }

    /// <summary>Only a character whose class (the entry the sheet field names) has this property value may spend a slot higher than the entry's own level (a spontaneous caster); any other
    /// character spends a slot of the entry's own level only. Null: a higher slot always works.</summary>
    public HigherSlotRule? HigherSlots { get; set; }

    /// <summary>The level an entry that takes no slot is used at, when that grows with the character (a cantrip): its dice gain <c>perSlot</c> for each level above the entry's own. Null: the entry's own.</summary>
    public AutoLevel? AutoLevel { get; set; }

    /// <summary>One other pool (a track of the sheet, a focus pool) this source spends from, beside the slot pools in <see cref="Spends"/>, whatever the entry's level:
    /// the action then costs <see cref="PoolSpend.Amount"/> of it.</summary>
    public PoolSpend? SpendsPool { get; set; }

    /// <summary>The first of these that fits the entry replaces <see cref="DamageBonus"/> for it (a weapon's attribute to damage depends on its range and traits).</summary>
    public List<DamageVariant> DamageVariants { get; set; } = new();

    /// <summary>The first of these that fits the entry replaces <see cref="AttackBonus"/> for it, as <see cref="DamageVariants"/> do for the damage (a finesse attack takes the better attribute). Each
    /// <c>bonus</c> is a formula read like <see cref="AttackBonus"/>.</summary>
    public List<DamageVariant> AttackVariants { get; set; } = new();

    /// <summary>Other ways to attack with an entry, each a row of its own beside it (<see cref="ActionWay"/>).</summary>
    public List<ActionWay> Ways { get; set; } = new();

    /// <summary>A formula for how many dice the entry rolls: it replaces the count in front of the entry's first die (<c>1d8</c> is <c>2d8</c> for 2), the rest of the dice kept. A plain number is left alone. Null: the
    /// entry's own count.</summary>
    public string? DiceCount { get; set; }

    /// <summary>Makes each row of a collection property of the entry an action of its own, instead of the entry (a creature type's attack rows). See <see cref="ActionRows"/>. Null: the entry is the action.</summary>
    public ActionRows? Rows { get; set; }

    /// <summary>Each of these that fits the sheet adds to the damage on top of the bonus above.</summary>
    public List<DamageAddition> DamageAdditions { get; set; } = new();

    /// <summary>What lets the entry's own damage dice count for no less than a number, while the sheet has the feature. The highest that fits counts; dice a feature adds to the roll are not the entry's.</summary>
    public List<LeastDiceRule> LeastDice { get; set; } = new();

    /// <summary>Extra damage dice the roller ticks on the damage roll of the entries they fit, while the sheet has a named feature (a precision die that needs a condition on the
    /// target). Each is a tick box on that entry's damage roll (target <c>damage.entry.{entry id}</c>), never part of the always-on damage; unticked, nothing is added. The dice take
    /// the damage type of the roll they join. Not offered on the attack roll, nor for an entry that heals.</summary>
    public List<DamageDiceRule> DamageDice { get; set; } = new();

    /// <summary>An effect the action may add on a critical success (a weapon group's critical specialization), worked out per entry from the sheet: see <see cref="CriticalEffectRules"/>. It is
    /// shown on the action's card and said in the roll's result when an attack roll graded against a number is a critical success; nothing is applied to the sheet. Off when not given.</summary>
    public CriticalEffectRules? CriticalEffects { get; set; }

    /// <summary>What the character may do with an entry they have learned to use fully (a mastered weapon's property), shown on its action. Null: nothing.</summary>
    public EntryTechnique? Technique { get; set; }
}

/// <summary>
/// The effect an action's entry has on a critical success (<see cref="ActionSource.CriticalEffects"/>), and who gets it. The effect is a line of a content entry (<see cref="Text"/>): its description holds
/// one <c>Label: text</c> line per value of the entry's <see cref="Property"/> (<c>Sword: ...</c> for a weapon of group <c>sword</c>); the line whose label equals the entry's value (ignoring case) is the
/// effect, and an entry whose value has no line has none. The text is read from the entry at run time, never copied into the system.
/// <para>A <see cref="From"/> item is a way to have the effect, tried for each of the action's entries: the sheet must have its feature, and the entry must fit it (see
/// <see cref="CriticalEffectGrant"/>). Any one item that holds gives the effect. An item with a <see cref="CriticalEffectGrant.When"/> gives it only on that condition, which the sheet cannot know: it
/// is shown with the effect. When several items give an effect, it is one effect: no condition is shown when any of them has none, otherwise the conditions of all of them, each once.</para>
/// </summary>
public class CriticalEffectRules
{
    /// <summary>Required: the entry property whose value picks the effect (<c>group</c>), compared with each line's label ignoring case.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: the content entry whose description holds the lines, as <c>{ type: rule, id: critical-specialization }</c>. The type is one of the system's entity types.</summary>
    public CriticalEffectText Text { get; set; } = new();

    /// <summary>Required, at least one: who gets the effect.</summary>
    public List<CriticalEffectGrant> From { get; set; } = new();
}

/// <summary>
/// A special use some entries have, for a character who picked the entry in a list (<see cref="ActionSource.Technique"/>): the word in the entry's <see cref="Property"/> names it (<c>mastery: Topple</c>),
/// and a content entry of its own says what it does. The action shows the name and folds the text out; what it does to a target is for the players and the GM to apply.
/// </summary>
public class EntryTechnique
{
    /// <summary>Required: what the technique is called in front of its name (<c>Weapon Mastery</c>). Translated like any system text.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Required: the key of the <c>lists</c> list that holds the entries the character may use it with.</summary>
    public string List { get; set; } = string.Empty;

    /// <summary>Required: the entry property that names the technique.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: where its text is, as <c>{ type: rule, idPrefix: weapon-mastery- }</c>.</summary>
    public TechniqueText Text { get; set; } = new();

    /// <summary>The numbers some techniques work with, worked out for the character. The first that fits is shown.</summary>
    public List<TechniqueNumber> Numbers { get; set; } = new();
}

/// <summary>The content entry that says what a technique does (<see cref="EntryTechnique.Text"/>): its id is <see cref="IdPrefix"/> and the technique's word in lower case, with dashes for spaces.</summary>
public class TechniqueText
{
    /// <summary>Required: the entry's entity type.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>What the id starts with. Default: nothing.</summary>
    public string IdPrefix { get; set; } = string.Empty;
}

/// <summary>A number of one technique (<see cref="EntryTechnique.Numbers"/>), as <c>{ value: Topple, label: save DC, formula: 8 + abilityMod + proficiencyBonus }</c>.</summary>
public class TechniqueNumber
{
    /// <summary>Required: the technique's word, ignoring case.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Required: what the number is. Translated like any system text.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Required: read with the same names as <see cref="ActionSource.AttackBonus"/>.</summary>
    public string Formula { get; set; } = string.Empty;
}

/// <summary>The content entry whose description holds the lines of an effect (<see cref="CriticalEffectRules.Text"/>).</summary>
public class CriticalEffectText
{
    /// <summary>Required: the entry's entity type.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Required: the entry's id.</summary>
    public string Id { get; set; } = string.Empty;
}

/// <summary>
/// One way to have a critical effect (<see cref="CriticalEffectRules.From"/>). It gives the effect to an entry when the sheet has <see cref="Feature"/>, every restriction below that is given holds
/// (<see cref="MinLevel"/>, <see cref="MinRank"/>), and the entry is selected: by one of <see cref="Fits"/>, <see cref="Entries"/>, <see cref="Favored"/> or <see cref="WidenedBy"/> (any one of those
/// that are given), or by none of them being given, which selects every entry.
/// </summary>
public class CriticalEffectGrant
{
    /// <summary>Required: the name of a feature the sheet has now (a class row at its level, or a picked feat), matched exactly like <see cref="DamageDiceRule.Feature"/>.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature (a class, a subclass, a feat); left out: any entry with a feature of that name.</summary>
    public string? Source { get; set; }

    /// <summary>The sheet's level (the system's level field) must be at least this, for a feature that says "from 5th level" in its own text and whose row is lower (a feat). Left out: no limit.</summary>
    public int? MinLevel { get; set; }

    /// <summary>The rank the action works out for the entry (its category's, raised by a weapon group or a favored entry: see <see cref="RankLookup"/>) must be this one or higher, by the key of the
    /// action's rank list (<c>master</c>). Needs the action's <c>rank</c>. Left out: any rank.</summary>
    public string? MinRank { get; set; }

    /// <summary>Selects the entries that fit any one of these, each read like <see cref="DamageDiceRule.Fits"/> (an attack kind, a trait of a property; its <c>bonus</c> is not used).</summary>
    public List<DamageVariant> Fits { get; set; } = new();

    /// <summary>Selects the entries with one of these ids.</summary>
    public List<string> Entries { get; set; } = new();

    /// <summary>Selects the one entry the action's <c>rank.byEntry</c> names (a deity's favored weapon). Needs it.</summary>
    public bool Favored { get; set; }

    /// <summary>Selects the entries a <see cref="DamageDiceRule.Widen"/> item of the action reaches: its feature (and source) as written there. The widening counts only while the sheet has it and the rule's own
    /// feature, and within its die limit, so the limits are written once, in <c>damageDice</c>.</summary>
    public CriticalEffectWidening? WidenedBy { get; set; }

    /// <summary>What the player must make true for the effect to apply, when the sheet cannot know (<c>Target is off-guard</c>): shown with the effect, in the system's language (a system word). Left out: the effect is unconditional.</summary>
    public string? When { get; set; }
}

/// <summary>The feature of a <see cref="DamageDiceRule.Widen"/> item a critical effect follows (<see cref="CriticalEffectGrant.WidenedBy"/>).</summary>
public class CriticalEffectWidening
{
    /// <summary>Required: the widening's feature, as written in <c>damageDice[].widen[].feature</c>.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The widening's source, as written there; left out: any widening of that feature.</summary>
    public string? Source { get; set; }
}

/// <summary>Extra damage dice an action source offers as a tick box (<see cref="ActionSource.DamageDice"/>): <c>{count}d{die}</c> on the damage roll of an entry that
/// <see cref="Fits"/> (or that a held <see cref="Widen"/> feature lets through), while the sheet has the feature <see cref="Feature"/>.</summary>
public class DamageDiceRule
{
    /// <summary>Required: the name of a feature the sheet has now (a class feature at its level, or a feat), matched exactly like <see cref="DamageAddition.Feature"/>. It is also the tick box's source.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature (a class, a subclass, a feat), as <c>rank.byGroup</c>'s <c>source</c>; left out: any entry with a feature of that name.</summary>
    public string? Source { get; set; }

    /// <summary>How many dice: a formula over the sheet's numbers (<c>level</c>), rounded down. Default 1. Nothing is offered when it comes to less than 1.</summary>
    public string Count { get; set; } = "1";

    /// <summary>Required: the number of faces of each die, a formula over the sheet's numbers (<c>level >= 6 ? 6 : 4</c>). Nothing is offered when it comes to less than 1.</summary>
    public string Die { get; set; } = string.Empty;

    /// <summary>The tick box: its <c>label</c> (the feature's name when left out; translated like any system text). It cannot spend or end a condition.</summary>
    public OptInDefinition? OptIn { get; set; }

    /// <summary>Required: the entries the dice fit; any one of these suffices, and each is read like a <see cref="DamageVariant"/> (its attack kind and its trait), all of its parts holding. Its <c>bonus</c> is not used.</summary>
    public List<DamageVariant> Fits { get; set; } = new();

    /// <summary>While the sheet also has another feature, entries that do not <see cref="Fits"/> may still get the dice, within a limit on the weapon's die.</summary>
    public List<DamageDiceWidening> Widen { get; set; } = new();

    /// <summary>The dice are offered only while the sheet's pick of a <see cref="FeatureValueChoice"/> is the word given (a hunter's edge): with no pick, or another one, nothing is offered. Left out: no condition.</summary>
    public ChoiceGate? WhenChoice { get; set; }
}

/// <summary>A feature that lets <see cref="DamageDiceRule"/> dice reach entries beyond the ones it names (<see cref="DamageDiceRule.Widen"/>): any entry whose die is no larger than the limit for its category.</summary>
public class DamageDiceWidening
{
    /// <summary>Required: the name of a feature the sheet has now.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature, as <see cref="DamageDiceRule.Source"/>.</summary>
    public string? Source { get; set; }

    /// <summary>Required: the entry property that holds the category (<c>weaponCategory</c>), read as text.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>The largest die (its number of faces) an entry of each category may have; the die is the one the Strike really rolls, after the rune dice, so only its size counts. The widening reaches only the categories listed: an entry of another category (or with none) is not widened, though it may still fit on its own (<see cref="DamageDiceRule.Fits"/>). The limit applies only to entries that fit through the widening, never to ones that fit on their own.</summary>
    public Dictionary<string, int> MaxDie { get; set; } = new();
}

/// <summary>Where an action source reads the defense an entry is cast against: <see cref="Property"/> is a text property (<c>Reflex</c>, <c>AC</c>, <c>basic Will</c>); a word listed in
/// <see cref="Attack"/> makes the action an attack roll, the first word that is a key of <see cref="Saves"/> asks for that saving throw (the attribute it names).</summary>
public class ActionDefense
{
    /// <summary>Required: the entry property holding the defense text.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Words (ignoring case) that mean an attack roll against armor class.</summary>
    public List<string> Attack { get; set; } = new();

    /// <summary>Words (ignoring case) that name a saving throw, each with the attribute the sheet saves with.</summary>
    public Dictionary<string, string> Saves { get; set; } = new();
}

/// <summary>The level an entry is used at without a slot (see <see cref="ActionSource.AutoLevel"/>): <c>autoLevel: { property: rank, formula: "floor((level + 1) / 2)" }</c>.</summary>
public class AutoLevel
{
    /// <summary>Required: the entry property with its own level.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: a formula for the level it is used at, read like <see cref="ActionSource.AttackBonus"/>. Never below the entry's own.</summary>
    public string Formula { get; set; } = string.Empty;
}

/// <summary>A pool an action spends from besides slots: the sheet's number under <see cref="Key"/>, up to the number under <see cref="MaxKey"/> (default <c>{key}_Max</c>).</summary>
public class PoolSpend
{
    /// <summary>Required: the sheet key of the pool.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Default <c>{key}_Max</c>.</summary>
    public string? MaxKey { get; set; }

    /// <summary>How much one use spends. Default 1.</summary>
    public int Amount { get; set; } = 1;

    /// <summary>The pool's name as the system says it (translated like any system text).</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>A class property that decides whether a slot above the entry's level may be spent: the entry the sheet field <see cref="Field"/> names must have <see cref="Equals"/> as its <see cref="Property"/>.</summary>
public class HigherSlotRule
{
    /// <summary>Required: the sheet field naming the class.</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>Required: the class entry's property.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: the value (ignoring case) that allows a higher slot.</summary>
    public new string Equals { get; set; } = string.Empty;
}

/// <summary>
/// An action source whose actions are the rows of a collection property of each entry (<see cref="ActionSource.Rows"/>): a companion type's attack rows. Each row becomes one action, as if it were an entry
/// with a <c>use</c> map built from the row's own fields: the fields below name which of the row's fields say what, and a row without one rolls without it (no <see cref="Attack"/>: no attack roll; no
/// <see cref="Damage"/>: no damage). The action's name is the row's <see cref="Name"/>, its id the entry's id and the row's place (<c>ape-0</c>), and the row's other fields (<c>traits</c>) stay on it, so a variant
/// that reads a trait of the entry reads the row's.
/// </summary>
public class ActionRows
{
    /// <summary>Required: the entry property holding the rows (a Collection field).</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>The row field that names the action. Default <c>name</c>.</summary>
    public string Name { get; set; } = "name";

    /// <summary>The row field that says the kind of attack (<c>melee</c> or <c>ranged</c>), like a <c>use</c> map's <c>attack</c>. Default <c>attack</c>.</summary>
    public string Attack { get; set; } = "attack";

    /// <summary>The row field with the damage dice. Default <c>damage</c>.</summary>
    public string Damage { get; set; } = "damage";

    /// <summary>The row field with the damage type. Default <c>damageType</c>.</summary>
    public string DamageType { get; set; } = "damageType";

    /// <summary>The row field with a line of text the action shows beside its numbers (what a hit adds that the numbers do not hold). Default <c>note</c>.</summary>
    public string Note { get; set; } = "note";
}

/// <summary>A damage bonus for the entries it fits: <see cref="Attack"/> is the entry's <c>use.attack</c> (<c>melee</c>), and <see cref="Property"/> with <see cref="Has"/> a trait of the entry's property.
/// Both given: both must hold. <see cref="Bonus"/> is a formula, read like <see cref="ActionSource.DamageBonus"/>.</summary>
public class DamageVariant
{
    /// <summary>The kind of attack the entry's <c>use.attack</c> must be (<c>melee</c> or <c>ranged</c>). Left out: any.</summary>
    public string? Attack { get; set; }

    /// <summary>The entry property that lists traits (<c>traits</c>), read with <see cref="Has"/>.</summary>
    public string? Property { get; set; }

    /// <summary>A trait that the entry's <see cref="Property"/> must list (ignoring case). Left out: no trait is needed.</summary>
    public string? Has { get; set; }

    /// <summary>Required.</summary>
    public string Bonus { get; set; } = string.Empty;

    /// <summary>A damage variant only: the attribute this damage runs on (<c>str</c>), so the roll also reads <c>damage.str</c> and what weakens that attribute reaches it. Left out: none.</summary>
    public string? Attribute { get; set; }
}

/// <summary>A feature that lets the entry's own damage dice count for no less than a number: <c>{ feature: Great Weapon Fighting, least: 3, attack: melee, property: properties, has: Two-Handed }</c>.</summary>
public class LeastDiceRule
{
    /// <summary>Required: the name of the feature the sheet must have.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>Required: a die that shows less counts as this.</summary>
    public int Least { get; set; }

    /// <summary>The kind of attack the entry's <c>use.attack</c> must be. Left out: any.</summary>
    public string? Attack { get; set; }

    /// <summary>The entry property that lists traits, read with <see cref="Has"/>.</summary>
    public string? Property { get; set; }

    /// <summary>A trait the entry must list. Left out: no trait is needed.</summary>
    public string? Has { get; set; }

    /// <summary>The key of the entry's other dice this counts for (<c>two-handed</c>, a weapon held another way). Left out: the entry's own dice.</summary>
    public string? Alternative { get; set; }
}

/// <summary>Another way to make an action's attack with an entry it fits (a hatchet that can also be thrown): a row of its own beside the entry's own, the same in all but
/// what this names. <c>ways: [{ label: thrown, attack: melee, property: traits, has: thrown, as: ranged, abilities: [dex] }]</c>.</summary>
public class ActionWay
{
    /// <summary>Required: what the row says beside the entry's name (<c>thrown</c>), translated like any system word.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The kind of attack the entry's own <c>use.attack</c> must be. Left out: any.</summary>
    public string? Attack { get; set; }

    /// <summary>The entry property that lists traits, read with <see cref="Has"/>.</summary>
    public string? Property { get; set; }

    /// <summary>The trait the entry must list for this way to be offered.</summary>
    public string? Has { get; set; }

    /// <summary>The kind of attack made this way (<c>ranged</c>), in place of the entry's <c>use.attack</c>. Left out: the entry's own.</summary>
    public string? As { get; set; }

    /// <summary>The attributes the attack is made with this way, in place of the entry's <c>use.abilities</c>. Empty: the entry's own.</summary>
    public List<string> Abilities { get; set; } = new();
}

/// <summary>A number added to the damage while the sheet has a feature of that name (<see cref="Feature"/>, matched exactly: feature rows have no key to match by). The formula also reads <c>rankIndex</c>, the number of the rank the
/// entry's category holds (0 none, 1 the first rank of the list), for an action with a <c>rank</c> lookup.</summary>
public class DamageAddition
{
    /// <summary>Required: the name of a feature the sheet has now (a class feature at its level).</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of a choice of that feature over Library entries (<c>adds: [{ choice: cantrip, fromList: cantrips }]</c>): only the entry picked there gets the bonus. Empty: every entry of the action.</summary>
    public string? Choice { get; set; }

    /// <summary>Required.</summary>
    public string Bonus { get; set; } = string.Empty;
}

/// <summary>What <c>sheetRules.grants</c> gives one feature: <c>{ feature, source, modifiers, adds, attributes }</c>.</summary>
public class FeatureGrant
{
    /// <summary>Required: the feature's exact name, as the sheet has it (a feat, a class row at its level).</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature. Empty: any entry.</summary>
    public string? Source { get; set; }

    /// <summary>Only while the sheet's pick of a <see cref="FeatureValueChoice"/> of this same feature is this word (<c>{ choice: arcane-thesis, is: Staff Nexus }</c>). Null: whatever was picked.</summary>
    public ChoiceGate? WhenChoice { get; set; }

    /// <summary>The numbers it changes, as a feature's own <c>modifiers</c>: <c>{ target, amount, type, when }</c>. The target may also be a value of the sheet's kind (a speed).</summary>
    public List<ModifierDefinition> Modifiers { get; set; } = new();

    /// <summary>The ranks it gives, as a feature's own <c>adds</c> on a ranked list: <c>{ to, entries, rank }</c>; or the entries it puts in one of the sheet's <c>lists</c> (a spell a heritage gives):
    /// <c>{ to: grantedSpells, entries: [detect-magic] }</c>, or a choice of them, <c>{ to: grantedSpells, choice: cantrip, choose: 1, where: [...] }</c>.</summary>
    public List<GrantedRank> Adds { get; set; } = new();

    /// <summary>The attribute a <c>ranked</c> list uses because of this feature, by the list's key (<c>spellDc: wis</c>), when nothing but such grants gives the
    /// list a rank: an archetype's casting runs on its own attribute, and a class that casts keeps its own. The highest modifier counts when several do.</summary>
    public Dictionary<string, string> Attributes { get; set; } = new();
}

/// <summary>A rank, or entries of a list, a <see cref="FeatureGrant"/> gives.</summary>
public class GrantedRank
{
    /// <summary>Required, but for a choice with <see cref="From"/>: <c>skills</c>, <c>saves</c>, the key of a <c>ranked</c> list or the key of one of the <c>lists</c>.</summary>
    public string To { get; set; } = string.Empty;

    /// <summary>The keys of the list that get the rank. Empty: the list has one key, its own.</summary>
    public List<string> Entries { get; set; } = new();

    /// <summary>The rank, by its key. None: the first.</summary>
    public string? Rank { get; set; }

    /// <summary>The character level from which it is given. None: from the start.</summary>
    public int? Level { get; set; }

    /// <summary>Leaves the entries to the player: the id the pick is stored by, unique in the feature.</summary>
    public string? Choice { get; set; }

    /// <summary>With <see cref="Choice"/>: how many to pick. Default 1.</summary>
    public int Choose { get; set; } = 1;

    /// <summary>With <see cref="Choice"/> and no <see cref="To"/>: the words to pick from (<c>[arcane, divine, occult]</c>), which a later choice's <c>containsChoice</c> reads.</summary>
    public List<string> From { get; set; } = new();

    /// <summary>With <see cref="Choice"/> and a list: the conditions an entry must meet to be offered. Required for a choice over a list.</summary>
    public List<RuleCondition> Where { get; set; } = new();
}

/// <summary>
/// One place features come from. Either <see cref="Field"/> (the entry a reference field names) or <see cref="List"/> (every
/// entry picked in a list). With <see cref="Property"/> the features are that property's rows (<c>name</c>, <c>description</c>,
/// and <see cref="LevelColumn"/>); without it the entry itself is one feature. A feature, row or entry, may carry:
/// <list type="bullet">
/// <item><c>modifiers</c>: <c>[{ target, amount, type, when }]</c>, as everywhere else. <c>target</c> is the armor class or
/// hit point key, a derived value, or a Number actor field; <c>amount</c> is a number or a formula; a <c>type</c> the system
/// stacks as <c>max</c> (or <c>best</c>) sets a floor ("at least 120"), as <c>min</c> a ceiling ("at most 18"), instead of adding;
/// <c>highest</c> and <c>lowest</c> add only the largest or smallest bonus of the type. The rule is declared in the system's
/// <c>modifierTypes</c>; a type it does not name, or none, adds.</item>
/// <item><c>modifiers</c> on a roll: a <c>target</c> may also name a roll the sheet makes, and the bonus counts where that roll is made. Each roll
/// reads the targets listed, from general to narrow. A weapon attack (an action that reads the inventory) reads <c>attack</c>, <c>attack.weapon</c>,
/// <c>attack.melee</c> or <c>attack.ranged</c> (the action's <c>use.attack</c>), <c>attack.weapon.melee</c> or <c>attack.weapon.ranged</c>, and
/// <c>attack.entry.{entry id}</c>. A spell attack (an action that reads lists) reads the same with <c>spell</c> for <c>weapon</c>. Damage reads
/// <c>damage</c>, <c>damage.weapon</c> or <c>damage.spell</c>, <c>damage.melee</c> or <c>damage.ranged</c>, and <c>damage.entry.{entry id}</c>; the
/// dice of healing are not damage. A saving throw reads <c>save</c> and <c>save.{attribute}</c>. An ability check reads <c>check</c> and
/// <c>check.{attribute}</c>; a skill check reads <c>check</c>, <c>check.{the skill's attribute}</c> and <c>check.skill.{skill key}</c>. A number on
/// such a target is added where the number is worked out: the action's attack bonus and damage (each slot's too), the skill's, the saving throw's
/// and the attribute check's bonus. An <c>amount</c> written as dice (<c>1d4</c>, <c>-1d4</c>) is never folded into a number: it waits for the roll,
/// which appends it to its expression. A modifier with <c>optIn</c> never counts on the sheet: it is a tick box the roll offers (see
/// <see cref="ModifierDefinition.OptIn"/>), with the id <c>{entry id}#{index}</c>, the index counting every modifier of the entry. A target that
/// names none of these and no sheet value is a warning.</item>
/// <item><c>adds</c>: <c>[{ to, entries, level }]</c>: entries put on a pick list (by id or name) or values on a tag list,
/// from <c>level</c> on. They leave again when the feature does. On a ranked list (<c>to: skills</c> or <c>to: saves</c>, or a <c>ranked</c> list's key, or a rank's own
/// sheet list; see <see cref="SkillRules.Ranks"/>) an item takes more: <c>rank</c> (a rank key or number; none means the first rank) puts
/// the entries at that rank, locked, with the feature as its source; <c>raise: 1</c> moves them that many ranks up, stopping at the top
/// (<c>rank</c> and <c>raise</c> exclude each other). Such grants are worked out in the evaluation and never written to the sheet. Instead of
/// <c>entries</c>, an item may leave the choice to the player: <c>{ to, choice, choose, from, minRank, maxRank, rank | raise }</c>.
/// <c>choice</c> names the choice within its entry (required; it must be unique there, and the sheet stores the picks under
/// <c>choice__{entryId}__{choice}</c>, <c>choice__{entryId}#2__{choice}</c> for the second copy of a repeatable feat);
/// <c>choose</c> is how many keys; <c>from</c> is a list of keys, <c>any</c> (the default) or a filter on a key's own fields
/// (<c>{ attribute: [str, dex] }</c>); <c>minRank</c> and <c>maxRank</c> are the ranks a key must already hold to be offered ("a skill you are
/// proficient in"), checked against the ranks the sheet has so far without this choice's own picks. A choice not yet made is a warning, never a
/// violation; a pick that no longer fits is a violation that says to choose again. On an item to a list of Library entries (the granted spells),
/// <c>free</c> lets the character cast each spell without a slot: <c>free: atWill</c>, or a counter of uses written as <c>uses</c> is
/// (<c>{ max, recoversOn, recovers, regain, key, label }</c>). Each spell gets its own counter, <c>free-{spell id}</c> (the <c>key</c> makes
/// one shared counter instead), and the spell's action gets one more way to pay, after its slots, at the spell's own level.</item>
/// <item><c>uses</c>: <c>{ max, key, recoversOn, recovers, regain }</c>: a counter of uses, <c>max</c> a number or a formula, refilled by
/// the rests named in <c>recoversOn</c> (a full refill on each). <c>key</c> names the pool, so features that name one share it: the
/// highest maximum wins and the sheet warns. <c>recovers</c> is <c>[{ on, amount, when }]</c>: <c>on</c> a moment (a rest, a moment the system declares in
/// <c>moments</c>, <c>initiative</c> or <c>dawn</c>) or <c>manual</c>; <c>amount</c> is <c>all</c>, a number, a formula or dice; <c>when</c> is <c>empty</c> or a formula.
/// <c>regain: gm</c> lets only the GM add a use back by hand. <c>label</c> names the counter on the sheet, the Table and the log when
/// that is not the feature's own name (a Breath Weapon shared by ten lineage rows).</item>
/// <item><c>spends</c>: <c>{ key, amount }</c>: the feature gets a Use button that spends <c>amount</c> (a number, a formula, or
/// <c>ask</c> for the player to choose) from the pool <c>key</c>, a feature counter's <c>key</c> or a pool's own sheet key.</item>
/// <item><c>options</c> and <c>choose</c> ("choose one of the following"): <c>options: [{ name, description, and any key above }]</c> with
/// <c>choose: { id, count, onChange, changesOn }</c> (see <see cref="RowChoose"/>; <c>id</c> is required). Only the options picked become
/// features, named "{feature}: {option}". The pick is stored as <c>choice__{entryId}__{id}</c>; a choice inside a picked row is stored under
/// the parent's id first, <c>choice__{entryId}__{parentId}__{id}</c>. The same shape, one level up, is <see cref="FeatureSource.Choose"/>.</item>
/// </list>
/// </summary>
public class FeatureSource
{
    /// <summary>The EntityReference actor field whose entry carries the features (<c>class</c>, <c>subclass</c>, <c>species</c>).
    /// With multiclass rules, the class and subclass fields are read once per class.</summary>
    public string? Field { get; set; }

    /// <summary>Or: the key of a list in <c>lists</c> whose picked entries carry them (<c>feats</c>). On a sheet kind (<c>sheetKinds[].features</c>) a
    /// source is this alone, with <c>property</c>, <c>entries</c>, <c>choose</c> and <c>levelColumn</c>: <c>list</c> names a list of the kind's own
    /// <c>lists</c>; <c>field</c> and <c>byField</c> are refused.</summary>
    public string? List { get; set; }

    /// <summary>On a sheet kind only: the key of one of the kind's <c>links</c>. The source then reads the picks of <see cref="List"/> on the
    /// <b>linked</b> sheet (a list of the linked kind), and each pick's entry <see cref="Property"/>, which is required, is one grant map
    /// (<c>modifiers</c>, <c>adds</c>, <c>uses</c>, <c>options</c>) that becomes one feature of the linking sheet, named "{entry} ({link label})".
    /// Choices it asks for are stored on the linking sheet, scoped by the entry's id. The linked sheet is read as stored, one step deep: its own links
    /// are not followed. No link, or a linked actor that is gone, gives no features.</summary>
    public string? Link { get; set; }

    /// <summary>The entry property holding feature rows (<c>features</c>, <c>traits</c>). None: the entry is one feature and
    /// carries <c>modifiers</c>, <c>adds</c> and <c>uses</c> among its own properties. With <see cref="Link"/>: the entry property that holds the
    /// one grant map given to the linking sheet.</summary>
    public string? Property { get; set; }

    /// <summary>A row's column saying from which level it applies. Default <c>level</c>; a row without it always applies.</summary>
    public string LevelColumn { get; set; } = "level";

    /// <summary>With <see cref="Field"/> on a source read once per class (<c>class</c>, <c>subclass</c> under multiclass rules): read for the first
    /// class only. A grant on the class entry itself (the skills its first level gives, which a second class does not repeat) is such a source.</summary>
    public bool FirstOnly { get; set; }

    /// <summary>The name of the feature an entry becomes when the source has no <see cref="Property"/> (the entry is one feature). Default: the entry's own name.
    /// A class entry that carries a grant of its own is not best named "Rogue" in "Rogue (Rogue): choose 4 more skills".</summary>
    public string? Label { get; set; }

    /// <summary>The sheet value a row's level is compared with (<c>classLevel</c>, <c>level</c>). None: rows are not gated.</summary>
    public string? ByField { get; set; }

    /// <summary>Only the entries with these ids carry features through this source. Empty: every entry the source reaches. Lets a
    /// <see cref="Choose"/> apply to one species and not the others whose entries have the same property.</summary>
    public List<string> Entries { get; set; } = new();

    /// <summary>Makes the player pick one row (or <c>count</c> rows) of the entry's <see cref="Property"/>: only the rows picked become
    /// features, the others give nothing, counters included. Needs a <see cref="Property"/> and a <see cref="Field"/>. Written
    /// <c>choose: { id, label, count, onChange, changesOn }</c> or, for the id alone, <c>choose: lineage</c>. The pick is stored on the sheet as
    /// <c>choice__{entryId}__{id}</c>, a list holding the rows' names as written in the entry's own language.</summary>
    public RowChoose? Choose { get; set; }

    /// <summary>With <see cref="Field"/>: where an entry says what this source's own choices of a value come to, a map of the choice's id to its value. A background that gives
    /// "Magic Initiate (Cleric)" holds <c>featChoices: { spell-list: Cleric }</c>, so the feat it gives does not ask for the spell list, while the same feat taken elsewhere does.</summary>
    public FieldProperty? FixedChoices { get; set; }
}

/// <summary>
/// How the player picks among rows: of a feature source's property (<see cref="FeatureSource.Choose"/>) or of a feature row's own
/// <c>options</c> (<c>choose: { id, count, onChange, changesOn }</c> beside <c>options</c>). <see cref="Id"/> names the choice within its
/// entry (required; unique there); a choice nested in a chosen row is stored under <c>{parentId}__{id}</c>.
/// </summary>
public class RowChoose
{
    /// <summary>The pick keeps the spent state of counters whose key is in both the old and the new row; counters only the new row has start full.</summary>
    public const string Keep = "keep";

    /// <summary>The new row's counters start full.</summary>
    public const string Refill = "refill";

    /// <summary>The new row's counters start at 0.</summary>
    public const string Empty = "empty";

    /// <summary>Required: the choice's name within its entry. The sheet stores the pick under <c>choice__{entryId}__{id}</c>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>What the picker calls the choice ("Lineage"). Default: the feature's or the entry's name.</summary>
    public string? Label { get; set; }

    /// <summary>How many rows the player picks. Default 1.</summary>
    public int Count { get; set; } = 1;

    /// <summary>What happens to counters when the pick changes: <c>keep</c> (default), <c>refill</c> or <c>empty</c>. A change is never
    /// blocked, and is logged at a live table.</summary>
    public string OnChange { get; set; } = Keep;

    /// <summary>Moments (a rest, a moment the system declares in <c>moments</c>, <c>initiative</c> or <c>dawn</c>) at which the pick is usually changed. The picker
    /// says so, and the rest flow offers the change after that rest. Never a limit.</summary>
    public List<string> ChangesOn { get; set; } = new();
}

/// <summary>
/// Copies properties of the entry <see cref="Field"/> names onto sheet keys the moment the player
/// picks a different entry, then leaves them alone so a hand-edited speed survives later saves.
/// <see cref="AppliedKey"/> remembers which entry was last copied from.
/// </summary>
public class InheritRule
{
    /// <summary>Required: the EntityReference actor field whose chosen entry the values are copied from (<c>species</c>).</summary>
    public string Field { get; set; } = string.Empty;
    /// <summary>Required: a sheet key, not an actor field, where the id of the entry last copied from is kept
    /// (<c>speciesApplied</c>).</summary>
    public string AppliedKey { get; set; } = string.Empty;

    /// <summary>Entry property → sheet key.</summary>
    public Dictionary<string, string> Copy { get; set; } = new();
}

/// <summary>One skill: the attribute whose modifier it uses.</summary>
public class SkillDefinition
{
    /// <summary>Required, unique: the skill's key (<c>athletics</c>). Sheets and entries may name a skill by its key or its
    /// label.</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The skill's name as the sheet shows it ("Athletics").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The label as system.yaml wrote it. Sheets and backgrounds list skills by it ("Athletics"), so the rules
    /// match on it even when a localized copy shows <see cref="Label"/> in another language.</summary>
    public string? CanonicalLabel { get; set; }
    /// <summary>Required: the attribute key whose modifier the skill adds (<c>str</c>).</summary>
    public string Attribute { get; set; } = string.Empty;
}

/// <summary>A score of the form base + a skill's bonus (passive Perception is 10 + Perception).</summary>
public class PassiveRule
{
    /// <summary>The passive score's key (<c>passivePerception</c>).</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>Its name as the sheet shows it ("Passive Perception").</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>Required: the key of the skill in <c>list</c> whose bonus is added.</summary>
    public string Skill { get; set; } = string.Empty;
    /// <summary>The number the skill's bonus is added to. Default 10.</summary>
    public int Base { get; set; } = 10;
}

/// <summary>
/// Saving throws and skills, as ranked lists. A skill's rank is the highest of: the sheet list that holds it (<see cref="Ranks"/>; by default
/// <see cref="ProficienciesKey"/> is rank 1 and <see cref="ExpertiseKey"/> rank 2), the <see cref="BackgroundProperty"/> of the entry
/// <see cref="BackgroundField"/> names (rank 1), a feature's grant, and the player's choices. Saving throws are ranked the same way, over the
/// attributes: the first class's <see cref="SavingThrowsProperty"/> puts each at rank 1. What a rank adds is its <see cref="RankDefinition.Value"/>
/// (by default the derived field <see cref="BonusKey"/>, twice it for rank 2).
/// </summary>
/// <summary>
/// One rank a ranked list can hold (skills trained, expert, master...). A system lists its ranks in order, lowest first; rank 0 is
/// "none" and is not listed. A key's own rank is the highest list holding it, so a higher list need not hold the key in the lower ones.
/// </summary>
public class RankDefinition
{
    /// <summary>Required, unique within the list: the rank's key (<c>proficient</c>, <c>expert</c>). A grant names a rank by it, or by its
    /// number (1 is the first rank listed).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The rank's name as the sheet shows it ("Expert"). Default: the key.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Required (optional on a <c>ranked</c> list: default list key + rank key), unique across every ranked list: the sheet list holding the keys the player set at this rank
    /// (<c>skillExpertise</c>).</summary>
    public string SheetKey { get; set; } = string.Empty;

    /// <summary>What a key at this rank adds to its check: a formula over the sheet's numbers and derived values (<c>proficiencyBonus * 2</c>,
    /// <c>level + 4</c>). Empty: the rank is worth its number (1 for the first rank), which a roll formula can read.</summary>
    public string? Value { get; set; }
}

/// <summary>
/// A general ranked list (<c>sheetRules.ranked</c>): a set of keys that each hold one rank, as the skills do. Grants reach it as they reach
/// the skills: <c>adds: [{ to: armor, entries: [light], rank: trained }]</c>, <c>{ to: perceptionExpert, entries: [perception] }</c> (the
/// rank's sheet key), <c>{ to: perception, raise: 1 }</c>, or a choice. On a list of one key, <c>entries</c> may be left out.
/// A list with <see cref="Publish"/> works out each key's score (<see cref="Base"/> + the attribute's modifier + the rank's value) and
/// publishes it as a derived value under the key, where formulas, modifiers and conditions can reach it.
/// Known limit: a published value is worked out after the features and the derived values, so a feature's amount or <c>when</c>, and a <c>derived</c> formula, that names one cannot read it (and the writer's guide does not offer it).
/// </summary>
public class RankedListRule
{
    /// <summary>Required, unique: the list's key, and the <c>to</c> of a grant. With no <see cref="List"/>, also the one key's.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The list's name on the sheet. Default: the key.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The list's own ranks, lowest first (a rank's <see cref="RankDefinition.SheetKey"/> is optional here: default
    /// <see cref="DefaultSheetKey"/>). Or name <see cref="RanksOf"/>, not both.</summary>
    public List<RankDefinition> Ranks { get; set; } = new();

    /// <summary>Use the ranks of another list: <c>skills</c>, <c>saves</c> or a ranked list with ranks of its own.</summary>
    public string? RanksOf { get; set; }

    /// <summary>The keys the list ranks. Empty: one key, <see cref="Key"/> itself.</summary>
    public List<RankedKeyDefinition> List { get; set; } = new();

    /// <summary>The attribute whose modifier a published score adds; a key's own <see cref="RankedKeyDefinition.Attribute"/> overrides it.</summary>
    public string? Attribute { get; set; }

    /// <summary>The attribute named by a property of a referenced entry (the class's key attribute), when no fixed one is given.</summary>
    public FieldProperty? AttributeFrom { get; set; }

    /// <summary>A number added to every published score (10 for a DC).</summary>
    public int Base { get; set; }

    /// <summary>Each key's score becomes a derived value under the key.</summary>
    public bool Publish { get; set; }

    /// <summary>A published score is shown only once the sheet has a rank in it (a spell DC, which a character who casts nothing has no use for).</summary>
    public bool HideUntrained { get; set; }

    /// <summary>The list's keys: <see cref="List"/>, or the one key a list without any stands for.</summary>
    public IReadOnlyList<RankedKeyDefinition> Keys() =>
        List.Count > 0 ? List : new[] { new RankedKeyDefinition { Key = Key, Label = string.IsNullOrEmpty(Label) ? Key : Label } };

    /// <summary>The sheet key a rank gets when none is given: the list's key and the rank's, joined (<c>wardcraftNovice</c>).</summary>
    public static string DefaultSheetKey(string list, string rank) => rank.Length == 0 ? list : list + char.ToUpperInvariant(rank[0]) + rank[1..];
}

/// <summary>One key of a <see cref="RankedListRule"/>.</summary>
public class RankedKeyDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    /// <summary>The English name, when <see cref="Label"/> is translated.</summary>
    public string? CanonicalLabel { get; set; }
    /// <summary>The attribute this key adds; overrides the list's.</summary>
    public string? Attribute { get; set; }
}

/// <summary>Reads a rank value from a ranked list by a property of an entry: the worn body armor's category for armor class, a weapon's
/// category for an attack.</summary>
public class RankLookup
{
    /// <summary>Required: the key of a <c>sheetRules.ranked</c> list.</summary>
    public string List { get; set; } = string.Empty;
    /// <summary>Required: the entry property naming the key (<c>armorCategory</c>).</summary>
    public string Property { get; set; } = string.Empty;
    /// <summary>Armor class only: the key that counts when no body armor is worn.</summary>
    public string? Unarmored { get; set; }

    /// <summary>An action's rank only: features that let the player pick one group of the entries (a weapon group) and raise the rank of that group's
    /// entries. An entry in the picked group uses the higher of its own key's rank and the group rank for its key. Off when not given.</summary>
    public RankByGroup? ByGroup { get; set; }

    /// <summary>An action's rank only: features that raise the rank of the one entry a referenced entry names (a faith's favored weapon). The entry uses the
    /// higher of its own key's rank and that rank. Off when not given.</summary>
    public RankByEntry? ByEntry { get; set; }

    /// <summary>An action's rank only: features that let an entry count as one of another category, for its rank (a weapon "treated as" a simple or martial one, for proficiency). The entry
    /// uses the higher of its own category's rank and the other category's, and the group and favored-entry raises are tried for each of the categories it counts as. Off when not given.</summary>
    public List<RankAsCategory> AsCategory { get; set; } = new();
}

/// <summary>
/// A feature that makes some entries count as another category for an action's rank (<see cref="RankLookup.AsCategory"/>): the weapons of an ancestry's familiarity feat, or the advanced weapons
/// of a group the player picked. The sheet must have the feature (a class feature at its level, or a picked feat). An entry whose own category is a key of <see cref="Map"/> also counts as the
/// category it maps to, once: a martial weapon treated as simple does not go on to count as unarmed, and a weapon treated as martial by one feature is not treated as simple by another's map.
/// The entry then uses the higher of its own rank and each such category's, never lower. Which entries: the ones in the group the player picks for <see cref="Choice"/> (needs the rank's
/// <c>byGroup</c>, which names the groups), or the ones that fit <see cref="Fits"/> or are listed in <see cref="Entries"/>.
/// </summary>
public class RankAsCategory
{
    /// <summary>Required: the feature's name, matched exactly (feature rows have no key); the sheet must have it.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature (a feat), for a name two entries share. Empty: any entry.</summary>
    public string? Source { get; set; }

    /// <summary>A group pick: the id of the choice within the feature's entry; the player picks one group (as <c>byGroup</c>'s items do, stored under <c>choice__{entryId}__{choice}</c>, warned about until
    /// made) and the entries of that group are the ones this reaches. Unique among the group picks, no <c>__</c>. Needs the rank's <c>byGroup</c>. Left out: <see cref="Fits"/> and <see cref="Entries"/> pick the entries.</summary>
    public string? Choice { get; set; }

    /// <summary>Selects the entries that fit any one of these, each read like <see cref="DamageDiceRule.Fits"/> (an attack kind, a trait of a property; its <c>bonus</c> is not used).</summary>
    public List<DamageVariant> Fits { get; set; } = new();

    /// <summary>Selects the entries with one of these ids; an entry that fits any one of <see cref="Fits"/> or is listed here is reached.</summary>
    public List<string> Entries { get; set; } = new();

    /// <summary>Required: the category an entry also counts as, by the key of its own category (<c>{ martial: simple, advanced: martial }</c>), both keys of the rank's list. A category left out is not changed.</summary>
    public Dictionary<string, string> Map { get; set; } = new();
}

/// <summary>
/// Group picks that raise an action's rank (<see cref="RankLookup.ByGroup"/>). Each <see cref="From"/> item names a feature the sheet has (a class feature at
/// its level); once the sheet has it, the player picks one value of <see cref="Property"/> (a weapon group) for it, stored as <c>choice__{entryId}__{choice}</c>
/// and warned about until made. The entries whose <see cref="Property"/> equals the pick take the item's rank for their key, when that is higher than the
/// rank they already hold. Nothing is added to a rank the feature's own <c>adds</c> already give: the higher of the two counts.
/// </summary>
public class RankByGroup
{
    /// <summary>Required: the entry property that names the group (<c>group</c>).</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: the entity type whose entries' values of <see cref="Property"/> are the groups on offer (<c>weapon</c>); homebrew entries count.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>What the pick is called in the warning ("choose 1 more weapon group"); translated as a system word. Default: <see cref="Property"/>.</summary>
    public string? Label { get; set; }

    /// <summary>The features that ask for a pick. Needs at least one.</summary>
    public List<GroupRankGrant> From { get; set; } = new();
}

/// <summary>One feature that asks for a group pick and what the pick is worth (<see cref="RankByGroup.From"/>).</summary>
public class GroupRankGrant
{
    /// <summary>Required: the feature's name, matched exactly (feature rows have no key); the sheet must have it (a class feature at its level).</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature (<c>fighter-class</c>), for a name two entries share. Empty: any entry.</summary>
    public string? Source { get; set; }

    /// <summary>Required, unique among the grants: the choice's id within its entry; the pick is stored under <c>choice__{entryId}__{choice}</c>. It may not contain <c>__</c>.</summary>
    public string Choice { get; set; } = string.Empty;

    /// <summary>Required: the rank an entry of the picked group gets, by the key the list ranks (a weapon's category): <c>{ simple: master, advanced: expert }</c>. A key left out gets nothing.</summary>
    public Dictionary<string, string> Ranks { get; set; } = new();
}

/// <summary>Ranks for the one entry a referenced entry names (<see cref="RankLookup.ByEntry"/>): the weapon a faith's entry names as its favored one.</summary>
public class RankByEntry
{
    /// <summary>Required: the EntityReference actor field whose entry names the entry (<c>faith</c>).</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>Required: the property of that entry that holds the id of the favored entry (<c>favoredWeapon</c>).</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>The features that give the rank. Needs at least one.</summary>
    public List<EntryRankGrant> From { get; set; } = new();
}

/// <summary>One feature that gives the named entry a rank (<see cref="RankByEntry.From"/>).</summary>
public class EntryRankGrant
{
    /// <summary>Required: the feature's name, matched exactly; the sheet must have it (a feature at its level).</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature, for a name two entries share (a doctrine's "Third Doctrine"). Empty: any entry.</summary>
    public string? Source { get; set; }

    /// <summary>Required: the rank the entry gets, whatever its key, by the rank's key.</summary>
    public string Rank { get; set; } = string.Empty;
}

/// <summary>Saving throws as a ranked list over the system's attributes (the first class's <c>savingThrows</c> put each of its attributes at the
/// first rank). Without it a saving throw has one rank, <c>proficient</c>, kept in the sheet list <c>saveProficiencies</c> and worth the skills'
/// <c>bonusKey</c>.</summary>
public class SaveRules
{
    /// <summary>The ranks a saving throw can hold, lowest first.</summary>
    public List<RankDefinition> Ranks { get; set; } = new();
}

public class SkillRules
{
    /// <summary>What the sheet calls the skills, and the word its messages about them start with. Default "Skills".</summary>
    public string Label { get; set; } = "Skills";

    /// <summary>The derived value skill and save bonuses add (5e: "proficiencyBonus"). Required unless <see cref="Ranks"/> and
    /// <c>saves.ranks</c> are both named, since it is what a default rank is worth.</summary>
    public string BonusKey { get; set; } = string.Empty;
    /// <summary>The sheet list of skills the player marked proficient, by key or label. Default <c>skillProficiencies</c>.</summary>
    public string ProficienciesKey { get; set; } = "skillProficiencies";
    /// <summary>The sheet list of skills with expertise (the bonus counted twice); expertise without proficiency is a warning.
    /// Default <c>skillExpertise</c>.</summary>
    public string ExpertiseKey { get; set; } = "skillExpertise";
    /// <summary>The sheet field naming the first class, whose saving throws and skill choices count. Default <c>class</c>.</summary>
    public string ClassField { get; set; } = "class";
    /// <summary>The class entry property listing the attributes (keys, abbreviations or labels) whose saving throws are
    /// proficient. Default <c>savingThrows</c>.</summary>
    public string SavingThrowsProperty { get; set; } = "savingThrows";
    /// <summary>The sheet field naming the entry that grants skills on its own (a background). Default <c>background</c>.</summary>
    public string BackgroundField { get; set; } = "background";
    /// <summary>The property on that entry listing the skills it grants. Default <c>skillProficiencies</c>.</summary>
    public string BackgroundProperty { get; set; } = "skillProficiencies";

    /// <summary>Whether a word of that list written <c>a|b</c> (or <c>a|b|c</c>) is a choice among those skills, left to the player as a pick of the first rank
    /// (stored as the choices of a feature are: <c>choice__{entryId}__background-skills</c>, with <c>-2</c>, <c>-3</c> for a second and third such word). Off by
    /// default, and then a word that names no skill grants nothing. A skill the entry or the first class already trains (a fixed grant read before the pick) is not offered.</summary>
    public bool BackgroundChoices { get; set; }

    /// <summary>Whether a skill that two sources both make trained is a warning on the sheet. The book's rule gives the second source's training to another skill
    /// of the player's choice instead; the sheet has no shape for moving it, so it says so and the player ticks the other skill themself. The sources that count
    /// are the background, a feature's fixed grant and a choice, each at the first rank; a rank step up (a raise) does not. Off by default.</summary>
    public bool WarnRepeatedTraining { get; set; }

    /// <summary>Open-ended skills (a Lore: each subject, a trade or a place or a kind of creature, is a skill of its own, with its own rank). A rank list may then hold
    /// <c>{key}:{subject}</c> (<c>lore:scribing</c>) beside the fixed <see cref="List"/>; each subject held at any rank is a skill row of the sheet. Empty (the default): the
    /// skills are the fixed list and nothing else, and a key that is none of them is a warning.</summary>
    public List<OpenSkillDefinition> Open { get; set; } = new();

    /// <summary>A feat the background grants (<see cref="BackgroundFeatRule"/>): the entry property that names it and the list it goes into. Null: none.</summary>
    public BackgroundFeatRule? BackgroundFeat { get; set; }

    /// <summary>The open skill a rank list name belongs to (<c>lore:scribing</c>) and the subject, normalized (<see cref="NormalizeSubject"/>); null when the name is no
    /// such key, or names no subject.</summary>
    public (OpenSkillDefinition Skill, string Subject)? OpenOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || Open.Count == 0) return null;
        var colon = name.IndexOf(OpenSeparator);
        if (colon <= 0) return null;
        var head = name[..colon].Trim();
        var skill = Open.FirstOrDefault(o => o.Key.Equals(head, StringComparison.OrdinalIgnoreCase));
        if (skill == null) return null;
        var subject = NormalizeSubject(name[(colon + 1)..], skill);
        return subject.Length == 0 ? null : (skill, subject);
    }

    /// <summary>The separator between an open skill's key and its subject: <c>lore:scribing</c>.</summary>
    public const char OpenSeparator = ':';

    /// <summary>A subject as the sheet keeps it: lower case, trimmed, runs of spaces turned into one hyphen, and the skill's own word at the end left off (so "Scribing Lore" and
    /// "scribing" are one subject).</summary>
    public static string NormalizeSubject(string? text, OpenSkillDefinition? skill = null)
    {
        // Direction marks and other invisible format characters are dropped; every kind of white space (a no-break space too) and the underscore separate words.
        var clean = new string((text ?? string.Empty).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray()).ToLowerInvariant();
        var words = clean.Split(new[] { '_' }.Concat(clean.Where(char.IsWhiteSpace).Distinct()).ToArray(), StringSplitOptions.RemoveEmptyEntries).ToList();
        if (skill != null)
        {
            // A leading "lore:" is the key itself; the family word ("Lore", or its translation, or the English one) at either end names the family, not the subject.
            if (words.Count > 0 && words[0].StartsWith(skill.Key.ToLowerInvariant() + OpenSeparator, StringComparison.Ordinal)) words[0] = words[0][(skill.Key.Length + 1)..];
            words.RemoveAll(w => w.Length == 0);
            var family = new[] { skill.Label, skill.CanonicalLabel, skill.Key }.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            if (words.Count > 0 && family.Contains(words[^1])) words.RemoveAt(words.Count - 1);
            if (words.Count > 0 && family.Contains(words[0])) words.RemoveAt(0);
        }

        return string.Join('-', words).Trim('-', ':');
    }

    /// <summary>The key a subject has among the rank lists' names: <c>lore:scribing</c>.</summary>
    public static string OpenKey(OpenSkillDefinition skill, string subject) => skill.Key + OpenSeparator + subject;

    /// <summary>The first class's property saying how many skills it lets a character choose: a number, or text whose first
    /// number is it ("Choose 2: Acrobatics, …"). More chosen than that (beyond the background's) is a warning, since a
    /// species or feat may grant more.</summary>
    public string ClassChoicesProperty { get; set; } = "skillChoices";
    /// <summary>The skills, in the order the sheet shows them.</summary>
    public List<SkillDefinition> List { get; set; } = new();
    /// <summary>Scores worked out from a skill's bonus (passive Perception).</summary>
    public List<PassiveRule> Passives { get; set; } = new();

    /// <summary>
    /// The ranks a skill can hold, lowest first, each with the sheet list that holds the skills the player set at it and what it is worth.
    /// A skill's rank is the highest list that holds it, or that a feature, the background or a choice gives. Left out, the ranks are the
    /// two lists above: <c>proficient</c> (<see cref="ProficienciesKey"/>, worth <see cref="BonusKey"/>) and <c>expert</c>
    /// (<see cref="ExpertiseKey"/>, worth twice it). Naming ranks makes <see cref="ProficienciesKey"/> and <see cref="ExpertiseKey"/> unused.
    /// </summary>
    public List<RankDefinition> Ranks { get; set; } = new();

    /// <summary>Saving throws as a ranked list over the attributes; see <see cref="SaveRules"/>. Left out: one rank, as described there.</summary>
    public SaveRules? Saves { get; set; }

    /// <summary>The sheet list the first saving throw rank defaults to.</summary>
    public const string DefaultSaveKey = "saveProficiencies";

    /// <summary>The skills' ranks: <see cref="Ranks"/>, or the two the sheet keys and the bonus describe.</summary>
    public IReadOnlyList<RankDefinition> SkillRanks() => Ranks.Count > 0 ? Ranks : new[]
    {
        new RankDefinition { Key = "proficient", Label = "Proficient", SheetKey = ProficienciesKey, Value = BonusKey },
        new RankDefinition { Key = "expert", Label = "Expert", SheetKey = ExpertiseKey, Value = BonusKey + " * 2" }
    };

    /// <summary>The saving throws' ranks: <c>saves.ranks</c>, or one rank worth <see cref="BonusKey"/>.</summary>
    public IReadOnlyList<RankDefinition> SaveRanks() => Saves is { Ranks.Count: > 0 } ? Saves.Ranks : new[]
    {
        new RankDefinition { Key = "proficient", Label = "Proficient", SheetKey = DefaultSaveKey, Value = BonusKey }
    };
}

/// <summary>An open-ended skill (<see cref="SkillRules.Open"/>): the family a subject belongs to. Its subjects are written <c>{Key}:{subject}</c> in the rank lists, rank as the fixed skills do.</summary>
public class OpenSkillDefinition
{
    /// <summary>Required: the word before the colon in a rank list name (<c>lore</c>). No fixed skill may share it.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The family's name as the sheet shows it ("Lore").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The family's name in the system's own language, set when a translation changes <see cref="Label"/>: a subject typed with either word is the same subject.</summary>
    public string? CanonicalLabel { get; set; }

    /// <summary>The attribute every subject's bonus adds. Required: the key of one of the system's attributes.</summary>
    public string Attribute { get; set; } = string.Empty;

    /// <summary>How a subject's row is named: <c>{0}</c> is the subject, capitalized ("Scribing"). Default: the subject, a space, then <see cref="Label"/> ("Scribing Lore").
    /// A translation words it in its own order.</summary>
    public string? Format { get; set; }

    /// <summary>The property of the background entry (the skills' <see cref="SkillRules.BackgroundField"/>) that names a subject the background trains, as text. A single word, or two
    /// joined by <c>or</c>, names the subject (or a choice between the two); any longer text is a description the player turns into a subject, which the sheet asks for. Null: the background grants none.</summary>
    public string? BackgroundProperty { get; set; }

    /// <summary>The name a subject's row shows: the subject as words, in <see cref="Format"/>.</summary>
    public string LabelOf(string subject)
    {
        var words = string.Join(' ', subject.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, string.IsNullOrWhiteSpace(Format) ? "{0} " + Label : Format, words);
    }
}

/// <summary>A feat a background grants beside its skills (<see cref="SkillRules.BackgroundFeat"/>): the background entry's <see cref="Property"/> is a list of feat ids (a reference list): one id, or two when
/// the skill the player picks decides which (the n-th id goes with the n-th option of the background's <c>a|b</c> skill word). A single id as text, or two joined by <c>|</c>, is read the same way.
/// The feat goes into <see cref="List"/> as a grant, which takes no slot.</summary>
public class BackgroundFeatRule
{
    /// <summary>Required: the background entry's property holding the feat ids (a list, one id, or ids joined by <c>|</c>).</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: the key of the list the feat is put in; one of <c>sheetRules.lists</c>.</summary>
    public string List { get; set; } = string.Empty;
}

/// <summary>
/// Each class that has a <see cref="AbilityProperty"/> casts with that attribute: save DC is
/// <see cref="SaveBase"/> + the derived <see cref="BonusKey"/> + the modifier, the attack bonus is the
/// bonus + the modifier.
/// </summary>
public class SpellcastingRules
{
    /// <summary>The class entry property naming the attribute it casts with (key, abbreviation or label). A class without it
    /// does not cast. Default <c>spellcastingAbility</c>.</summary>
    public string AbilityProperty { get; set; } = "spellcastingAbility";

    /// <summary>Required: the derived value save DCs and attack bonuses add (5e: "proficiencyBonus").</summary>
    public string BonusKey { get; set; } = string.Empty;
    /// <summary>The number a spell save DC starts from. Default 8.</summary>
    public int SaveBase { get; set; } = 8;
}

/// <summary>
/// Warnings (never violations: a feat or feature may grant what the class lacks) for equipped armor and
/// weapons the first class's training doesn't cover, plus the armor's Strength minimum and stealth penalty.
/// Class training is a list of names such as "Light Armor", "Shields", "Martial Weapons" or "All armor".
/// </summary>
public class ProficiencyRules
{
    /// <summary>The class entry property listing its armor training. Default <c>armorProficiencies</c>.</summary>
    public string ArmorProperty { get; set; } = "armorProficiencies";
    /// <summary>The class entry property listing its weapon training, by weapon tag or name. Default
    /// <c>weaponProficiencies</c>.</summary>
    public string WeaponProperty { get; set; } = "weaponProficiencies";
    /// <summary>The sheet field naming the first class, whose training counts. Default <c>class</c>.</summary>
    public string ClassField { get; set; } = "class";
    /// <summary>Optional: an actor field (a TagList) with armor and weapon training beyond the class's, by the same names. The player writes in it, and a feature
    /// adds to it (<c>adds: [{ to: &lt;field&gt;, entries: [Martial Weapons] }]</c>).</summary>
    public string? ExtraField { get; set; }

    /// <summary>Equipment property → the training name that covers it: "light" → "Light Armor".</summary>
    public Dictionary<string, string> ArmorTraining { get; set; } = new();

    /// <summary>Item property holding the Strength an armor needs, and the one flagging Stealth disadvantage.</summary>
    public string StrengthProperty { get; set; } = "strength";
    /// <summary>The attribute an armor's Strength minimum is checked against (5e: "str"). No default: a system without
    /// strength minimums leaves it out and none is checked.</summary>
    public string? StrengthAttribute { get; set; }
    /// <summary>The armor property that, when true, brings a warning of disadvantage on Stealth. Default <c>stealth</c>.</summary>
    public string StealthProperty { get; set; } = "stealth";

    /// <summary>Equipment tags that mark a weapon.</summary>
    public string WeaponTag { get; set; } = "weapons";

    /// <summary>A class's armor training that covers every armor but shields ("All armor"), matched at the start of the
    /// training's name; null when the system has none.</summary>
    public string? AllArmor { get; set; }

    /// <summary>The plural ending dropped when a weapon is matched to a class's weapon training by name, so "Longswords"
    /// covers a Longsword ("s" in English); null to match names as they are.</summary>
    public string? PluralSuffix { get; set; }
}

/// <summary>
/// Maximum hit points from the sheet's classes. Levels are taken first class first, then the other
/// classes in order. The very first level gives what <see cref="FirstLevel"/> says (the full hit die by default), every
/// later level the die's <see cref="Average"/> (or the player's roll in "rolled" mode), plus the <see cref="Attribute"/> modifier, never less than
/// <see cref="MinimumPerLevel"/>. Because the modifier is read from the final score, raising
/// Constitution raises maximum hit points for every level at once. The result is written to
/// <see cref="Key"/> only while the sheet's <see cref="ModeKey"/> is not "manual" (a sheet without the
/// key is manual, so existing characters and imported creatures keep their numbers).
/// </summary>
public class HitPointRules
{
    /// <summary>Sheet key that receives the maximum (the primary resource's max key).</summary>
    public string Key { get; set; } = "HP_Max";

    /// <summary>Sheet key of current hit points: it follows the maximum when it was at full health.</summary>
    public string CurrentKey { get; set; } = "HP";

    /// <summary>Must be an EntityReference actor field: the first class, whose entry has the hit die. Default <c>class</c>.</summary>
    public string ClassField { get; set; } = "class";
    /// <summary>Must be an actor field: the character's total level. Default <c>level</c>.</summary>
    public string LevelField { get; set; } = "level";

    /// <summary>Class entry property holding the hit die, like "d10".</summary>
    public string DieProperty { get; set; } = "hitDie";

    /// <summary>Required: the attribute whose modifier is added per level (5e: "con").</summary>
    public string Attribute { get; set; } = string.Empty;

    /// <summary>The least a level gives once the modifier is added. Default 1.</summary>
    public int MinimumPerLevel { get; set; } = 1;

    public const string FullDie = "full-die";
    public const string HalfPlusOne = "half-plus-one";
    public const string Half = "half";

    /// <summary>What the character's very first level gives: <see cref="FullDie"/>, or "average" for the die's average.</summary>
    public string FirstLevel { get; set; } = FullDie;

    /// <summary>The gain a level takes in place of a roll: <see cref="HalfPlusOne"/> (a d10 gives 6) or <see cref="Half"/> (a d10
    /// gives 5).</summary>
    public string Average { get; set; } = HalfPlusOne;

    /// <summary>The die's average by <see cref="Average"/>.</summary>
    public int AverageOf(int die) => Average == Half ? die / 2 : die / 2 + 1;

    /// <summary>What the character's first level gives for a die.</summary>
    public int FirstLevelGain(int die) => FirstLevel == FullDie ? die : AverageOf(die);

    /// <summary>"average", "rolled" or "manual".</summary>
    public List<string> Modes { get; set; } = new() { "average", "rolled", "manual" };
    /// <summary>The mode a new sheet starts in, and the one used when a sheet names a mode not in <c>modes</c>; must be one of
    /// <c>modes</c>. Default <c>average</c>.</summary>
    public string Default { get; set; } = "average";
    /// <summary>The sheet key holding the sheet's mode; must not be an actor field. Default <c>hpMode</c>.</summary>
    public string ModeKey { get; set; } = "hpMode";

    /// <summary>Sheet key holding the player's rolls for levels 2 and up, in level order.</summary>
    public string RollsKey { get; set; } = "hpRolls";

    /// <summary>Entries whose number adds to every level's gain (Dwarven Toughness): the sheet field that
    /// names the entry and the property holding the bonus.</summary>
    public FieldProperty? PerLevelBonus { get; set; }

    /// <summary>A class entry property holding the hit points a level gives, in place of a hit die (no rolls): every level, the first too,
    /// gives that number plus the <see cref="Attribute"/> modifier (never less than <see cref="MinimumPerLevel"/>). Null: hit dice, as above.
    /// Cannot be combined with <see cref="FirstLevel"/> or <see cref="Average"/> written out. A sheet without a mode follows the rules
    /// (the <see cref="Default"/> mode), where a die-based sheet is manual.</summary>
    public string? FlatProperty { get; set; }

    /// <summary>With <see cref="FlatProperty"/>: the hit points an entry adds once, whatever the level (an ancestry's): the sheet field that names
    /// the entry and the property holding the number.</summary>
    public FieldProperty? Once { get; set; }
}

/// <summary>
/// Armor class. With body armor worn: its base plus the Dexterity modifier (limited by the armor's cap,
/// none for a cap of 0). Without: the best of <see cref="Unarmored"/> and the classes' own formulas
/// (<see cref="ClassFormulaProperty"/>, such as 10 + Dex + Con). Then every equipped item's bonus, the
/// bonus of picks in <see cref="BonusLists"/> and the sheet's <see cref="MiscField"/> are added. Written
/// to <see cref="Key"/> while <see cref="ModeKey"/> is "auto"; a sheet without that key is manual.
/// </summary>
public class ArmorClassRules
{
    /// <summary>The sheet key that receives the armor class. Default <c>armorClass</c>.</summary>
    public string Key { get; set; } = "armorClass";
    /// <summary>The sheet key holding <c>auto</c> or <c>manual</c>: new sheets start <c>auto</c>; must not be an actor field.
    /// Default <c>acMode</c>.</summary>
    public string ModeKey { get; set; } = "acMode";

    /// <summary>Required: the formula over the sheet's numbers when nothing is worn and no class formula is better
    /// (5e: "10 + mod(dex)").</summary>
    public string Unarmored { get; set; } = string.Empty;

    /// <summary>Required: the attribute added to body armor's base, up to its cap (5e: "dex").</summary>
    public string DexAttribute { get; set; } = string.Empty;

    /// <summary>Class entry property with an unarmored formula, and the one saying a shield is still allowed.</summary>
    public string ClassFormulaProperty { get; set; } = "unarmoredDefense";
    /// <summary>Default <c>unarmoredDefenseShield</c>: a class entry property that, when false, means the class's unarmored
    /// formula does not count while a shield is carried. Absent: it does.</summary>
    public string ClassShieldProperty { get; set; } = "unarmoredDefenseShield";

    /// <summary>Item properties: the armor type ("light", "medium", "heavy", "shield"), the base AC of body
    /// armor, its Dexterity cap (absent: uncapped; 0: no Dexterity), and the flat bonus any item gives.</summary>
    public string TypeProperty { get; set; } = "armorType";
    /// <summary>The item property with body armor's base armor class; an item that has it is body armor. Default
    /// <c>armorBase</c>.</summary>
    public string BaseProperty { get; set; } = "armorBase";
    /// <summary>The item property capping the Dexterity added to body armor (absent: no cap; 0: none added). Default
    /// <c>armorDexCap</c>.</summary>
    public string DexCapProperty { get; set; } = "armorDexCap";

    /// <summary>True when the cap is a maximum of the Dexterity bonus only: a cap of 0 lets a negative modifier through (the armor
    /// does not hide a clumsy wearer's penalty). False (the default): a cap of 0 or less adds no Dexterity either way.</summary>
    public bool DexCapLimitsOnlyBonus { get; set; }
    /// <summary>The property with a flat bonus, on any equipped item (a shield, a ring) or on a pick in <c>bonusLists</c>.
    /// Default <c>armorClassBonus</c>.</summary>
    public string BonusProperty { get; set; } = "armorClassBonus";

    /// <summary>The <see cref="TypeProperty"/> value that marks a shield.</summary>
    public string ShieldType { get; set; } = "shield";

    /// <summary>Lists whose picks may add <see cref="BonusProperty"/> (a fighting style feat), and the pick
    /// property that limits the bonus to wearers of body armor.</summary>
    public List<string> BonusLists { get; set; } = new();
    /// <summary>The pick property that, when true, gives its bonus only while body armor is worn. Default
    /// <c>armorClassRequiresArmor</c>.</summary>
    public string RequiresArmorProperty { get; set; } = "armorClassRequiresArmor";

    /// <summary>Numeric sheet field for everything else (a spell, a magic effect).</summary>
    public string MiscField { get; set; } = "armorClassMisc";

    /// <summary>Adds the rank value of the worn body armor's category (its <see cref="RankLookup.Property"/>), or of
    /// <see cref="RankLookup.Unarmored"/> when none is worn, from a <c>sheetRules.ranked</c> list. An untrained or unlisted key adds nothing.</summary>
    public RankLookup? Rank { get; set; }

    /// <summary>The effect (a name in the system's <c>effects</c> or <c>conditions</c>) that must be held for an equipped shield's bonus to count. A
    /// shield raised at the table is that effect on the creature. The effect has no modifiers of its own: the engine adds the shield's own number
    /// while the effect is held. When the effect is not held the breakdown still lists what raising the shield would give, as a line that does not
    /// count toward the total. Unset (the default): an equipped shield always counts.</summary>
    public string? ShieldRaisedEffect { get; set; }

    /// <summary>The modifier type of an equipped shield's bonus (<c>modifierTypes</c>), so that it stacks with other bonuses of that type by the
    /// system's rule for it (a type that keeps the highest never adds to another of its type). Unset (the default): untyped, which adds up.</summary>
    public string? ShieldBonusType { get; set; }

    /// <summary>A table button that puts <see cref="ShieldRaisedEffect"/> on the creature that wears the shield. Needs <see cref="ShieldRaisedEffect"/>.
    /// Unset (the default): no button.</summary>
    public RaiseShieldRules? Raise { get; set; }

    /// <summary>What a raised shield takes from a blow, and how it wears out. Needs <see cref="ShieldRaisedEffect"/> and an inventory. Unset (the default): shields
    /// have no hit points and block nothing.</summary>
    public ShieldBlockRules? Block { get; set; }

    /// <summary>Penalties the worn armor and shield put on checks and on Speed, and how a high enough attribute removes or eases them. Unset (the
    /// default): worn items add no such penalties.</summary>
    public ArmorPenaltyRules? Penalties { get; set; }
}

/// <summary>The table's way of raising a shield (<see cref="ArmorClassRules.Raise"/>): one button that gives the creature
/// <see cref="ArmorClassRules.ShieldRaisedEffect"/> for a number of turns.</summary>
public class RaiseShieldRules
{
    /// <summary>Required: the button's words, translated like the system's other words ("Raise a Shield").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>How many of the creature's own turn boundaries the effect lasts before it ends. Default 1.</summary>
    public int Rounds { get; set; } = 1;

    /// <summary>Which of the creature's turn boundaries counts down: <c>startOfTurn</c> (the effect ends when the creature's next turn starts) or
    /// <c>endOfTurn</c>. Default <c>startOfTurn</c>.</summary>
    public string Expiry { get; set; } = "startOfTurn";
}

/// <summary>Blocking a blow with a raised shield (<see cref="ArmorClassRules.Block"/>). The shield takes its hardness off the damage; what is left hurts both the
/// creature and the shield. A shield at or under its broken threshold gives no armor class and blocks nothing until it is repaired; at 0 it is destroyed.
/// The hit points lost are kept on the inventory line of the shield.</summary>
public class ShieldBlockRules
{
    /// <summary>Required: the words of the tick box on the damage, translated like the system's other words ("Shield Block").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The shield's property with the damage it takes off a blow. Default <c>hardness</c>.</summary>
    public string HardnessProperty { get; set; } = "hardness";

    /// <summary>The shield's property with its hit points; a shield without them never wears out. Default <c>hp</c>.</summary>
    public string HitPointsProperty { get; set; } = "hp";

    /// <summary>The shield's property with the hit points at or under which it is broken. Default <c>brokenThreshold</c>.</summary>
    public string BrokenProperty { get; set; } = "brokenThreshold";

    /// <summary>The damage types that can be blocked, from <c>vitals.damage.types</c>. Empty (the default): all of them. Damage of no named type is the GM's to judge.</summary>
    public List<string> DamageTypes { get; set; } = new();

    /// <summary>Who can block: any one of these features. Empty (the default): whoever has a shield raised.</summary>
    public List<FeatureReference> From { get; set; } = new();
}

/// <summary>A feature the sheet has now (a class row at its level, a picked feat), by its name.</summary>
public class FeatureReference
{
    /// <summary>Required: the feature's name.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature (a class, a subclass, a feat); left out: any entry with a feature of that name.</summary>
    public string? Source { get; set; }
}

/// <summary>
/// Penalties of worn items (<see cref="ArmorClassRules.Penalties"/>): an item's check penalty reaches the checks of the skills that read
/// <see cref="CheckTargets"/>, its speed penalty reaches <see cref="SpeedTarget"/>. Only equipped items count, body armor and shields alike. The
/// penalties are untyped modifiers named for the item, so they show in the breakdown of what they reach. An item whose <see cref="StrengthProperty"/>
/// the wearer's <see cref="StrengthAttribute"/> modifier meets loses its check penalty and has its speed penalty eased by <see cref="SpeedEase"/>
/// (never past none); an item with no such property is never eased.
/// </summary>
public class ArmorPenaltyRules
{
    /// <summary>The item property with the penalty to checks, as a negative number. Default <c>checkPenalty</c>.</summary>
    public string CheckProperty { get; set; } = "checkPenalty";

    /// <summary>The item property with the penalty to speed, as a negative number. Default <c>speedPenalty</c>.</summary>
    public string SpeedProperty { get; set; } = "speedPenalty";

    /// <summary>The item property with the attribute modifier that removes the check penalty and eases the speed penalty. Default <c>strength</c>.</summary>
    public string StrengthProperty { get; set; } = "strength";

    /// <summary>Required: the attribute whose modifier is compared with <see cref="StrengthProperty"/>.</summary>
    public string StrengthAttribute { get; set; } = string.Empty;

    /// <summary>The roll targets the check penalty reaches (<c>check.str</c>, <c>check.dex</c>). The penalty is put on each skill that reads one
    /// of them, as a modifier of that skill alone (<c>check.skill.{key}</c>), so a trait can leave a skill out and an attribute check is untouched.</summary>
    public List<string> CheckTargets { get; set; } = new();

    /// <summary>The modifier target the speed penalty reaches (a sheet kind's value, such as <c>speed</c>). Empty: no speed penalty.</summary>
    public string? SpeedTarget { get; set; }

    /// <summary>How much meeting the strength requirement lowers the speed penalty, in the same unit as the penalty. Default 0: it never does.</summary>
    public int SpeedEase { get; set; }

    /// <summary>The item property with the list of trait keys. Default <c>traits</c>.</summary>
    public string TraitsProperty { get; set; } = "traits";

    /// <summary>Traits whose holders do not take the check penalty on the named targets (<c>check.skill.{key}</c>), whatever the attribute: trait key to targets.</summary>
    public Dictionary<string, List<string>> SkipTraits { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Traits whose holders keep the check penalty on the named targets (<c>check.skill.{key}</c>) even when the strength requirement is met: trait key to targets.</summary>
    public Dictionary<string, List<string>> KeepTraits { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The items a sheet carries, stored under <see cref="Key"/> as <c>"item-id|qty:2,equipped:1"</c>. Items
/// may come from any of <see cref="Types"/>. At most one suit of armor and one shield may be equipped.
/// </summary>
public class InventoryRules
{
    /// <summary>The sheet key the items are stored under; must not be an actor field. Default <c>inventory</c>.</summary>
    public string Key { get; set; } = "inventory";
    /// <summary>What the sheet calls the inventory, and the word its messages start with. Default "Equipment".</summary>
    public string Label { get; set; } = "Equipment";
    /// <summary>The entity types items may be of; each must be one the system declares. Default <c>[equipment]</c>.</summary>
    public List<string> Types { get; set; } = new() { "equipment" };
    /// <summary>The name the item's quantity is stored under after its id (<c>qty:2</c>); none stored is 1. Default <c>qty</c>.</summary>
    public string QuantityChoice { get; set; } = "qty";
    /// <summary>The name that marks an item worn or wielded (<c>equipped:1</c>). Default <c>equipped</c>.</summary>
    public string EquippedChoice { get; set; } = "equipped";

    /// <summary>The item property holding one item's weight; the sheet adds them up, times their quantities.</summary>
    public string WeightProperty { get; set; } = "weight";

    /// <summary>How the weight of an item is read when the item property is text (a printed Bulk: <c>2</c>, <c>L</c>, <c>-</c>) rather than a number. None (the default):
    /// <see cref="WeightProperty"/> is a number and the sheet adds it up, as before. When set, it replaces <see cref="WeightProperty"/>.</summary>
    public InventoryWeightRules? Weight { get; set; }

    /// <summary>The word the total is shown with ("lb"), translated like the system's other words. None shows the number alone.</summary>
    public string? WeightUnit { get; set; }

    /// <summary>A formula for how much a character can carry ("str * 15"); it may read derived values, so a feature can change it. Carrying more is a warning. None: no limit.</summary>
    public string? Capacity { get; set; }

    /// <summary>A limit under <see cref="Capacity"/>: while the carried weight is above it, a condition of the system holds by itself, and goes when the weight is
    /// at or below it. None: nothing is derived from what is carried.</summary>
    public InventoryEncumbrance? Encumbered { get; set; }

    /// <summary>The money a sheet keeps, as number fields: the inventory shows them as a purse, they can be handed over like items, and they weigh something when carried. None (the default): the system keeps no money.</summary>
    public InventoryCoins? Coins { get; set; }

    /// <summary>How the size of the character changes what is carried: the limits are scaled and some items count as lighter. Needs <see cref="Weight"/> (it converts the weights that
    /// item properties print as text). None (the default): every character carries by the same numbers.</summary>
    public InventorySizes? Sizes { get; set; }

    /// <summary>The entity type of the runes an item may carry (docs/ITEM_RUNES_DESIGN.md). A rune is attached to an inventory pick as the
    /// choice <c>rune.{id}</c> (<c>"ledge-axe|equipped:1,rune.edge-1:1"</c>). While the item is equipped, the rune's <c>modifiers</c> reach the sheet
    /// as typed modifiers (on a weapon, <c>attack</c> and <c>damage</c> reach that weapon alone), its <c>extraDice</c> add copies of the weapon's
    /// damage dice, and its <c>slots</c>, <c>group</c> and <c>appliesTo</c> are checked. None: the item carries no runes.</summary>
    public string? RuneType { get; set; }

    /// <summary>Where the starting gear is printed as lettered options (<c>(a) Chain Mail, 8 Javelins, and 4 GP; or (b) 155 GP</c>): the guided creation offers each option as a kit to take
    /// with one press. Only names that match an item of <see cref="Types"/> are added. Empty (the default): the text is only shown.</summary>
    public List<InventoryKitSource> Kits { get; set; } = new();
}

/// <summary>An entry's text that prints starting gear (<see cref="InventoryRules.Kits"/>).</summary>
public class InventoryKitSource
{
    /// <summary>Required: the sheet field that references the entry (<c>class</c>, <c>background</c>).</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>Required: the entry's property that holds the text (<c>startingEquipment</c>).</summary>
    public string Property { get; set; } = string.Empty;
}

/// <summary>
/// How a weight that an item prints as text counts toward what is carried (<see cref="InventoryRules.Weight"/>). A number is that much. The light word counts
/// as a light item, and <see cref="InventoryLight.Per"/> light items make 1 (the light items of the whole load are counted, then divided, and the remainder is
/// dropped). A negligible word counts nothing, and so does an empty or missing value. A value that is none of these is reported once, by item, and counts nothing.
/// Each item's weight is for one of it; its quantity multiplies it.
/// </summary>
public class InventoryWeightRules
{
    /// <summary>The item property holding the weight as text. Default <c>weight</c>.</summary>
    public string Property { get; set; } = "weight";

    /// <summary>The word for a light item, and how many make 1. None: no word means light.</summary>
    public InventoryLight? Light { get; set; }

    /// <summary>Words that count for nothing (a dash for an item that weighs next to nothing). Compared without regard to case.</summary>
    public List<string> Negligible { get; set; } = new();
}

/// <summary>The light item of <see cref="InventoryWeightRules"/>: its word, and how many of them make 1.</summary>
public class InventoryLight
{
    /// <summary>The word an item prints for light (<c>L</c>). Compared without regard to case.</summary>
    public string Value { get; set; } = "L";

    /// <summary>How many light items make 1; 1 or more. Default 10.</summary>
    public int Per { get; set; } = 10;
}

/// <summary>
/// The weight of coins (<see cref="InventoryRules.Coins"/>). The coins of every field in <see cref="Fields"/> are added up whatever the denomination, divided by <see cref="Per"/> and
/// rounded down, and that many whole units are added to what is carried. Coins are not items: they never join the light-item pool and size does not convert them.
/// </summary>
public class InventoryCoins
{
    /// <summary>The keys of the actor fields (Number) that hold a count of coins.</summary>
    public List<string> Fields { get; set; } = new();

    /// <summary>How many coins make 1 unit of weight; 1 or more. Default 1000.</summary>
    public int Per { get; set; } = 1000;
}

/// <summary>
/// How a character's size changes what it carries (<see cref="InventoryRules.Sizes"/>). The size is the text of the actor field <see cref="Field"/>; a value that is empty, is not
/// a key of <see cref="By"/> or no field holds is the standard size, which changes nothing and is never a problem.
/// </summary>
public class InventorySizes
{
    /// <summary>The key of the actor field that holds the size (a dropdown, stored as the option name).</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>The conversions by size name, compared without regard to case.</summary>
    public Dictionary<string, InventorySize> By { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// What one size changes. Thresholds are ordered, not exact: an item whose printed weight is at or below <see cref="Negligible"/> counts nothing; above that and at or below
/// <see cref="Light"/> it counts as one light item; above <see cref="Light"/> it counts as printed. A threshold is a number or the light word (below every number). All of it is
/// done for each item before the light items are divided, so converted items join the light pool.
/// </summary>
public class InventorySize
{
    /// <summary>What the encumbrance limit and the carrying capacity are multiplied by (0.5, 2, 4). The result is rounded down to a whole number. Default 1.</summary>
    public double Limit { get; set; } = 1;

    /// <summary>The greatest printed weight that counts as one light item. None: no item is converted to light by its number.</summary>
    public string? Light { get; set; }

    /// <summary>The greatest printed weight that counts as nothing. None: no number counts as nothing.</summary>
    public string? Negligible { get; set; }

    /// <summary>The weight words that count for nothing at the standard size (the dash) count as one light item instead. An empty or missing weight still counts nothing.</summary>
    public bool NegligibleAsLight { get; set; }
}

/// <summary>A limit on what is carried that brings a condition (<see cref="InventoryRules.Encumbered"/>).</summary>
public class InventoryEncumbrance
{
    /// <summary>A formula for the greatest weight carried without the condition ("5 + mod(str)"); carrying more brings it. A load of exactly this is not over it.
    /// Attribute scores in the formula are the character's totals.</summary>
    public string Above { get; set; } = string.Empty;

    /// <summary>The condition that holds while the load is over the limit, as the system's <c>conditions</c> name it. Its modifiers and what it implies apply
    /// wherever conditions do; it is never stored, so it cannot be removed by hand, and a GM who also lists it by hand has it once.</summary>
    public string Condition { get; set; } = string.Empty;
}

/// <summary>How ability scores are generated and adjusted.</summary>
public class AttributeRules
{
    /// <summary>Methods a player may choose from: "point-buy", "standard-array", "manual". The DM can always use "manual" (typed in,
    /// capped at <see cref="Max"/>) and "printed" (a stat block's scores as the block prints them: no cap, no bonuses or increases added); imported creatures get
    /// "printed".</summary>
    public List<string> Methods { get; set; } = new() { "manual" };

    /// <summary>The method a new sheet starts with, and the one a sheet that names none uses. Default <c>manual</c>.</summary>
    public string Default { get; set; } = "manual";

    /// <summary>Upper bound on a final score (base plus bonuses), except on a "printed" sheet.</summary>
    public int? Max { get; set; }

    /// <summary>The budget and costs for <c>point-buy</c>; required when <c>methods</c> offers it.</summary>
    public PointBuyRules? PointBuy { get; set; }

    /// <summary>The fixed set of scores to assign, one per attribute, for "standard-array".</summary>
    public List<int> StandardArray { get; set; } = new();

    /// <summary>Bonuses granted by a referenced entry (a background's "+2/+1 among these abilities").</summary>
    public BonusRules? Bonuses { get; set; }

    /// <summary>Score increases granted by entries picked in a list (an Ability Score Improvement feat).</summary>
    public IncreaseRules? Increases { get; set; }

    /// <summary>The rules of the "boosts" method; required when <c>methods</c> offers it.</summary>
    public BoostRules? Boosts { get; set; }

    /// <summary>A range the character's modifiers should stay in while the character is at the given level: one outside it is a warning, never a block. Not set: no range is checked.</summary>
    public AttributeRange? Range { get; set; }
}

/// <summary>The range of an attribute modifier at the start of play (<c>sheetRules.attributes.range</c>): at <see cref="Level"/> or below, a modifier lower than <see cref="Min"/> or higher
/// than <see cref="Max"/> is a warning. Read on the modifier scale whatever the system's attributes are (a score is turned into its modifier), and not on a creature that prints its numbers.</summary>
public class AttributeRange
{
    /// <summary>The highest level the range holds at. Default 1.</summary>
    public int Level { get; set; } = 1;

    /// <summary>The lowest modifier. Required.</summary>
    public int? Min { get; set; }

    /// <summary>The highest modifier. Required.</summary>
    public int? Max { get; set; }
}

/// <summary>
/// Score increases that come from picks in a <see cref="ListRule"/>: each picked entry whose
/// <see cref="Property"/> is a positive number grants that many points, spread by the player over
/// the attributes its <see cref="OptionsProperty"/> lists (any attribute when it lists none), and
/// can raise a score no higher than its <see cref="CapProperty"/> (or <see cref="AttributeRules.Max"/>).
/// The player's choice is stored on the pick itself: <c>"feat-id|str:1,dex:1"</c>.
/// </summary>
public class IncreaseRules
{
    /// <summary>What the sheet calls these increases, and the word its messages about them start with. Default "Score
    /// increases".</summary>
    public string Label { get; set; } = "Score increases";

    /// <summary>The <see cref="ListRule.Key"/> whose picks can grant increases.</summary>
    public string FromList { get; set; } = string.Empty;

    /// <summary>Entry property holding how many points the entry grants.</summary>
    public string Property { get; set; } = "abilityIncrease";

    /// <summary>Entry property listing the attributes (keys, abbreviations or labels) the points may go to.</summary>
    public string OptionsProperty { get; set; } = "abilityIncreaseOptions";

    /// <summary>Entry property holding the highest score the increase may reach.</summary>
    public string CapProperty { get; set; } = "abilityIncreaseCap";
}

/// <summary>
/// Multiclassing: the sheet's <see cref="ClassField"/> is the first class, <see cref="Key"/> holds
/// the others as <c>"class-id:levels"</c>, and <see cref="LevelField"/> stays the total character
/// level. Every class gets its own <see cref="ClassLevelKey"/> value, so table lookups written with
/// <c>byField: classLevel</c> read the right row for each class; list limits are summed across
/// classes and a list entry is allowed when any one class allows it.
/// </summary>
public class MulticlassRules
{
    /// <summary>The sheet key holding the classes after the first, each as <c>"class-id:levels"</c>; must not be an actor
    /// field. Default <c>multiclass</c>.</summary>
    public string Key { get; set; } = "multiclass";
    /// <summary>What the sheet calls the other classes, and the word its messages about them start with. Default "Additional
    /// classes".</summary>
    public string Label { get; set; } = "Additional classes";
    /// <summary>Must be an EntityReference actor field: the first class. Default <c>class</c>.</summary>
    public string ClassField { get; set; } = "class";
    /// <summary>Must be an actor field: the total character level, which the other classes' levels come out of. Default
    /// <c>level</c>.</summary>
    public string LevelField { get; set; } = "level";
    /// <summary>The name each class's own level goes by in table lookups (<c>byField: classLevel</c>); must not be an actor
    /// field. Default <c>classLevel</c>.</summary>
    public string ClassLevelKey { get; set; } = "classLevel";

    /// <summary>Class entry property listing prerequisite options, each like <c>"STR 13+"</c> or
    /// <c>"DEX 13+, WIS 13+"</c> (all of these). Any one option is enough.</summary>
    public string PrerequisitesProperty { get; set; } = "multiclassPrerequisites";

    /// <summary>Whether the first class must also meet its own prerequisites once you multiclass.</summary>
    public bool RequireForFirstClass { get; set; } = true;

    /// <summary>The sheet field naming the first class's subclass. Each other class stores its own
    /// after its levels: <c>"class-id:levels:subclass-id"</c>. Null: subclasses are not tracked per class.</summary>
    public string? SubclassField { get; set; }

    /// <summary>The subclass entry's property naming the class it belongs to; the sheet offers a class only its own subclasses.</summary>
    public string SubclassClassProperty { get; set; } = "class";

    /// <summary>The class level at which a subclass can be chosen; a subclass before it is a violation.</summary>
    public int SubclassLevel { get; set; } = 1;
}

/// <summary>
/// One pool of expendable slots. For each of the sheet's classes, the class entry's
/// <see cref="Table"/> row at that class's level supplies <see cref="Column"/>: either
/// <c>"4/3/2"</c> (slots per slot level from 1 up) or, when <see cref="SlotLevelColumn"/> is set, a
/// count of slots that are all of the level in that column. Classes are filtered by their
/// <see cref="CasterTypeProperty"/>. When two or more classes contribute and <see cref="Combine"/> is
/// set, their weighted levels are added up and looked up in the combined table instead.
/// During play each slot level is a resource: <c>{Key}_{level}</c> (remaining) and
/// <c>{Key}_{level}_Max</c>.
/// </summary>
public class SlotPoolRule
{
    /// <summary>Required, unique: the prefix of the pool's sheet keys (<c>slots_1</c>, <c>slots_1_Max</c>). Default
    /// <c>slots</c>.</summary>
    public string Key { get; set; } = "slots";
    /// <summary>The pool's name as the sheet and the table show it. Default "Spell slots".</summary>
    public string Label { get; set; } = "Spell slots";

    /// <summary>One slot, as a button's label and the table log name it ("spell slot": "Use a level 3 spell slot"). The
    /// pool's label when not set. Translated through the system's values, like the label.</summary>
    public string? Unit { get; set; }

    public string UnitName => Unit ?? Label;

    /// <summary>The word the system uses for a slot's level (<c>Rank</c>), shown before the number on the slot rows, in the cast picker and in
    /// the table log ("Rank 2") in place of "Level 2"; translated like any system text. Null: "Level".</summary>
    public string? LevelLabel { get; set; }

    /// <summary>The sheet field naming the class entry, and the sheet value whose row is read
    /// (with multiclass rules, use their <see cref="MulticlassRules.ClassLevelKey"/>).</summary>
    public string Field { get; set; } = "class";
    /// <summary>The sheet value whose row of the table is read. Default <c>level</c>.</summary>
    public string ByField { get; set; } = "level";

    /// <summary>More sheet fields whose entries may add slots to the class's: an entry with the same table, by the same level, gives its row's slots besides the class's own (a wizard's school, with one more slot
    /// of each rank). An entry without the table adds none.</summary>
    public List<string> Also { get; set; } = new();

    /// <summary>Required: the class entry property holding the table, one row per level (each row's <c>level</c> is its key).
    /// Default <c>spellcasting</c>.</summary>
    public string Table { get; set; } = "spellcasting";
    /// <summary>Required: the row's column with the slots. Default <c>slots</c>.</summary>
    public string Column { get; set; } = "slots";
    /// <summary>When set, the row's column giving the level of every slot, and <c>column</c> is then a plain count (pact
    /// magic). None: <c>column</c> reads <c>"4/3/2"</c>.</summary>
    public string? SlotLevelColumn { get; set; }
    /// <summary>The class entry property with its caster type, which <c>includeCasterTypes</c>, <c>excludeCasterTypes</c> and
    /// <c>combine.weights</c> read. Default <c>casterType</c>.</summary>
    public string CasterTypeProperty { get; set; } = "casterType";

    /// <summary>Only classes with one of these caster types count (empty: any).</summary>
    public List<string> IncludeCasterTypes { get; set; } = new();
    /// <summary>Classes with one of these caster types do not count.</summary>
    public List<string> ExcludeCasterTypes { get; set; } = new();

    /// <summary>How two or more contributing classes combine into one table. Null: each class's slots are added up level by
    /// level.</summary>
    public SlotCombineRule? Combine { get; set; }

    /// <summary>Rest names that refill this pool ("Short Rest", "Long Rest"); the table offers one button per name. A name may also be a moment
    /// the system declares in <c>moments</c>: the table's moment command and the sheet's moments panel then refill the pool, and no rest button is
    /// named after the moment. <c>dawn</c> refills it at the table only (the sheet's panel offers declared moments).</summary>
    public List<string> RecoversOn { get; set; } = new();

    /// <summary>Opt-in: a class (any one of the pool's own classes) whose <c>prepared.property</c> equals <c>prepared.equals</c> prepares a spell into each slot
    /// at its daily preparations, and casts from the slot it prepared the spell in. The sheet then keeps, for each slot, the spell in it (<c>{key}_{level}_s{i}_Spell</c>) and whether it is
    /// spent (<c>{key}_{level}_s{i}</c>, a counter of 1 that this pool's moments refill), and an action that spends the pool offers only the unspent slots holding its spell. Null (or no class
    /// that matches): the pool counts its slots of each level and any slot of the spell's level or higher (<c>higherSlots</c> of the action) pays.</summary>
    public PreparedSlotsRule? Prepared { get; set; }

    /// <summary>Slots that entries the character holds give, in place of a class's table (an archetype's spellcasting feats): each source is one way of casting with the entries that give its slots.
    /// Set, the pool reads no class (<see cref="Field"/>, <see cref="Table"/> and the caster types are not used). Empty (the default): the class's table.</summary>
    public List<SlotSourceRule> Sources { get; set; } = new();

    /// <summary>With <see cref="Sources"/>, required: the lists whose picks give the slots (<c>[feats, classFeats]</c>).</summary>
    public List<string> Lists { get; set; } = new();

    /// <summary>Opt-in: slots of this pool the player may trade for others at the daily preparations, while a feature allows it. Null: none.</summary>
    public SlotTradeRule? Trade { get; set; }

    /// <summary>The sheet value naming the level of the slots given up for one more slot of <paramref name="slotLevel"/> (<see cref="Trade"/>); absent: no trade.</summary>
    public string TradeKeyFor(int slotLevel) => $"{Key}_trade_{slotLevel}";

    /// <summary>The sheet value naming the level of the slots given up for more picks of a list (<see cref="SlotTradeRule.List"/>).</summary>
    public string TradeListKey => $"{Key}_trade_list";

    public string KeyFor(int slotLevel) => $"{Key}_{slotLevel}";
    public string MaxKeyFor(int slotLevel) => $"{Key}_{slotLevel}_Max";

    /// <summary>The counter of one prepared slot (the <paramref name="index"/>th, from 1, of its level): 1 while the slot is unspent, 0 once cast from.</summary>
    public string SpentKeyFor(int slotLevel, int index) => $"{Key}_{slotLevel}_s{index}";
    public string SpentMaxKeyFor(int slotLevel, int index) => $"{SpentKeyFor(slotLevel, index)}_Max";

    /// <summary>The sheet value naming the spell (its entry id) prepared in one slot; absent while the slot is empty.</summary>
    public string SpellKeyFor(int slotLevel, int index) => $"{SpentKeyFor(slotLevel, index)}_Spell";

    /// <summary>True for a slot level's own keys ("{Key}_{n}", "{Key}_{n}_Max"), which the daily count and the Use and Regain buttons act on.</summary>
    public bool OwnsLevel(string sheetKey) => Split(sheetKey, out var rest) && int.TryParse(rest, out _);

    /// <summary>True for a prepared slot's counter ("{Key}_{n}_s{i}", "{Key}_{n}_s{i}_Max"); not the spell kept beside it (<see cref="OwnsSpell"/>).</summary>
    public bool OwnsPrepared(string sheetKey) => Split(sheetKey, out var rest) && TryPreparedRest(rest, out _, out _);

    /// <summary>True for the sheet value holding the spell prepared in a slot ("{Key}_{n}_s{i}_Spell").</summary>
    public bool OwnsSpell(string sheetKey) =>
        sheetKey.Length > Key.Length + 1 + "_Spell".Length && sheetKey.EndsWith("_Spell", System.StringComparison.Ordinal) && sheetKey.StartsWith(Key + "_", System.StringComparison.Ordinal)
        && TryPreparedRest(sheetKey.Substring(Key.Length + 1, sheetKey.Length - Key.Length - 1 - "_Spell".Length), out _, out _);

    /// <summary>For a slot level's own key ("{Key}_{n}" or its maximum): the level.</summary>
    public bool TryLevel(string sheetKey, out int level)
    {
        level = 0;
        return Split(sheetKey, out var rest) && int.TryParse(rest, out level);
    }

    /// <summary>For a prepared slot's counter ("{Key}_{n}_s{i}" or its maximum): the slot's level and place.</summary>
    public bool TryPrepared(string sheetKey, out int level, out int index)
    {
        level = 0;
        index = 0;
        return Split(sheetKey, out var rest) && TryPreparedRest(rest, out level, out index);
    }

    /// <summary>The level of any of this pool's keys (a level's own or a prepared slot's, with or without its maximum).</summary>
    public bool TryAnyLevel(string sheetKey, out int level) => TryLevel(sheetKey, out level) || TryPrepared(sheetKey, out level, out _);

    /// <summary>True for a slot level's keys and a prepared slot's counters: "{Key}_{n}", "{Key}_{n}_Max", "{Key}_{n}_s{i}" and "{Key}_{n}_s{i}_Max".</summary>
    public bool Owns(string sheetKey) => Split(sheetKey, out var rest) && (int.TryParse(rest, out _) || TryPreparedRest(rest, out _, out _));

    // The part after "{Key}_" without a trailing "_Max".
    private bool Split(string sheetKey, out string rest)
    {
        rest = string.Empty;
        if (!sheetKey.StartsWith(Key + "_", System.StringComparison.Ordinal)) return false;
        rest = sheetKey.Substring(Key.Length + 1);
        if (rest.EndsWith("_Max", System.StringComparison.Ordinal)) rest = rest.Substring(0, rest.Length - 4);
        return rest.Length > 0;
    }

    private static bool TryPreparedRest(string rest, out int level, out int index)
    {
        level = 0;
        index = 0;
        var at = rest.IndexOf("_s", System.StringComparison.Ordinal);
        return at > 0 && int.TryParse(rest.Substring(0, at), out level) && int.TryParse(rest.Substring(at + 2), out index) && index > 0;
    }
}

/// <summary>Slots traded for others (<see cref="SlotPoolRule.Trade"/>): <see cref="Give"/> slots of one level for one more slot up to <see cref="UpTo"/> levels higher, once for each level gained and only of a level the
/// pool already has; and, with <see cref="List"/>, slots given up for more picks of a list. The slots a trade gives are not traded again. The sheet keeps the level given up (<c>{key}_trade_{level}</c>, <c>{key}_trade_list</c>).</summary>
public class SlotTradeRule
{
    /// <summary>Required: the name of the feature that allows the trade, matched like <see cref="DamageDiceRule.Feature"/>.</summary>
    public string Feature { get; set; } = string.Empty;

    /// <summary>The id of the entry that carries the feature. Empty: any entry.</summary>
    public string? Source { get; set; }

    /// <summary>Only while the sheet's pick of a <see cref="FeatureValueChoice"/> is this word. Null: whatever was picked.</summary>
    public ChoiceGate? WhenChoice { get; set; }

    /// <summary>Required: the heading over the trades on the sheet; translated like any system word.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>How many slots of one level a trade takes. Default 2.</summary>
    public int Give { get; set; } = 2;

    /// <summary>How many levels above the slots given up the new slot may be. Default 2.</summary>
    public int UpTo { get; set; } = 2;

    /// <summary>The highest slot level that takes part, given or gained. Null: every level.</summary>
    public int? Highest { get; set; }

    /// <summary>The key of a list with a <c>maxCount</c> that slots may be traded for more picks of (<c>cantrips</c>). Null: only slots for slots.</summary>
    public string? List { get; set; }

    /// <summary>With <see cref="List"/>: how many slots of one level that trade takes. Default 1.</summary>
    public int ListGive { get; set; } = 1;

    /// <summary>With <see cref="List"/>: how many more picks the trade gives. Default 2.</summary>
    public int ListMore { get; set; } = 2;
}

/// <summary>When a slot pool's classes prepare a spell into each slot (<see cref="SlotPoolRule.Prepared"/>): the class entry's <see cref="Property"/> holds <see cref="Equals"/> (ignoring case).</summary>
public class PreparedSlotsRule
{
    /// <summary>For a pool with <see cref="SlotPoolRule.Sources"/>, which has no class to ask: every slot of it is prepared. <see cref="Property"/> and <see cref="Equals"/> are then not needed.</summary>
    public bool Always { get; set; }

    /// <summary>Required (unless <see cref="Always"/>): the property of the class entry (the pool's own <c>field</c>) that tells a preparing caster from another (<c>casting</c>).</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required (unless <see cref="Always"/>): the value of that property that means the class prepares (<c>prepared</c>).</summary>
    public new string Equals { get; set; } = string.Empty;
}

/// <summary>One way of casting whose slots come from entries the character holds (<see cref="SlotPoolRule.Sources"/>), such as one archetype's spellcasting feats.</summary>
public class SlotSourceRule
{
    /// <summary>Required: each entry's id, and the slots it gives: the level reached (the pool's <c>byField</c>) and the level of the one slot it then gives
    /// (<c>{ basic-wizard-spellcasting: { 4: 1, 6: 2, 8: 3 } }</c>: a slot of the 1st rank at level 4, of the 2nd at 6 and of the 3rd at 8).</summary>
    public Dictionary<string, Dictionary<int, int>> Entries { get; set; } = new();

    /// <summary>The ids of entries that give one more slot of each level this source has, except the highest <see cref="ExceptTop"/> of them.</summary>
    public List<string> OneMore { get; set; } = new();

    /// <summary>How many of the source's highest slot levels <see cref="OneMore"/> leaves as they are. Default 2.</summary>
    public int ExceptTop { get; set; } = 2;
}

/// <summary>How several classes' slots combine: each class adds its level times its caster type's
/// weight (rounded per <see cref="Rounding"/>), and the sum picks a row of <see cref="Table"/>
/// (row 1 is caster level 1).</summary>
public class SlotCombineRule
{
    /// <summary>Caster type -> how much each of its class levels counts (<c>full: 1, half: 0.5</c>); a type not listed counts
    /// 0.</summary>
    public Dictionary<string, double> Weights { get; set; } = new();

    /// <summary>"up", "down" or "nearest", applied once to the weighted sum of every class's levels.</summary>
    public string Rounding { get; set; } = "down";

    /// <summary>Slots per caster level, each like <c>"4/3/2"</c>.</summary>
    public List<string> Table { get; set; } = new();
}

/// <summary>Point buy (<c>sheetRules.attributes.pointBuy</c>): scores bought from a budget at a cost each.</summary>
public class PointBuyRules
{
    /// <summary>The points to spend; spending more is a violation. Default 27.</summary>
    public int Budget { get; set; } = 27;
    /// <summary>The lowest score that may be bought, and where each score of a new point-buy sheet starts. Default 8.</summary>
    public int Min { get; set; } = 8;
    /// <summary>The highest score that may be bought, before bonuses. Default 15.</summary>
    public int Max { get; set; } = 15;

    /// <summary>Cost of each score from <see cref="Min"/> to <see cref="Max"/>.</summary>
    public Dictionary<int, int> Costs { get; set; } = new();
}

/// <summary>Bonuses a referenced entry lets the player spread over attributes (<c>sheetRules.attributes.bonuses</c>), such as a
/// background's +2/+1.</summary>
public class BonusRules
{
    /// <summary>What the sheet calls these bonuses, and the word its messages about them start with. Default "Bonuses".</summary>
    public string Label { get; set; } = "Bonuses";

    /// <summary>The sheet field whose referenced entry lists the eligible attributes.</summary>
    public string FromField { get; set; } = string.Empty;

    /// <summary>The property on that entry holding the eligible attribute keys, abbreviations or labels.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Allowed distributions, e.g. [[2, 1], [1, 1, 1]]: one bonus per distinct attribute.</summary>
    public List<List<int>> Allocations { get; set; } = new();
}

/// <summary>
/// The <c>boosts</c> attribute method (<c>sheetRules.attributes.boosts</c>): every attribute starts at its default (a modifier of 0)
/// and sources (an ancestry, a background, a class, a level milestone) each give boosts. A boost adds a full step (+1 to the
/// modifier, 2 score points); at <see cref="PartialFrom"/> or above it adds half a step, and two halves make one. A flaw takes a full step
/// away. The attributes must use the <c>half-minus-five</c> modifier and default 10 (a step is two score points), or the <c>value</c>
/// modifier and default 0 (the attributes are modifiers: a step is 1, and a boost at <see cref="PartialFrom"/> or above is a pending
/// partial boost that the next such boost turns into +1).
/// A referenced entry lists its boosts in its <see cref="Property"/>: <c>str</c> (fixed), <c>free</c> (any attribute),
/// <c>dex|wis</c> (one of those) and <c>-con</c> (a flaw).
/// </summary>
public class BoostRules
{
    /// <summary>What the sheet calls the boosts, and the word its messages about them start with. Default "Boosts".</summary>
    public string Label { get; set; } = "Boosts";

    /// <summary>The entry property holding a source's boosts, a list of words as described on this class. Default <c>boosts</c>.</summary>
    public string Property { get; set; } = "boosts";

    /// <summary>The modifier at which a boost becomes a half step. Default 4.</summary>
    public int PartialFrom { get; set; } = 4;

    /// <summary>The sources, applied in this order (it only matters for the half steps).</summary>
    public List<BoostSource> Sources { get; set; } = new();
}

/// <summary>One source of boosts: the entry a sheet field refers to, or a level milestone with free boosts. A source's boosts all go
/// to different attributes (a flaw is not a boost).</summary>
public class BoostSource
{
    /// <summary>Required, unique: names the source in the sheet's stored choices (<c>boost__{key}__{slot}</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The source's name as the sheet shows it, and the word its messages start with.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>An EntityReference actor field whose entry lists the boosts. Give this or <see cref="Level"/>.</summary>
    public string? Field { get; set; }

    /// <summary>A level milestone: from this level the source gives <see cref="Free"/> free boosts.</summary>
    public int? Level { get; set; }

    /// <summary>How many free boosts a milestone gives. Default 0.</summary>
    public int Free { get; set; }

    /// <summary>Optional: the player may give up some of the source's fixed boosts for free ones.</summary>
    public BoostTrade? Trade { get; set; }

    /// <summary>Optional, field sources only: the player may add flaws of their own on top of the entry's. They are stored beside the
    /// source's other choices (<c>boost__{key}__{entryId}.flaws</c>, one attribute each), lower that attribute, and give nothing back.
    /// No attribute takes two flaws from the source, the entry's own included. Default false.</summary>
    public bool VoluntaryFlaws { get; set; }

    /// <summary>Optional, field sources only: another entry may add attributes to the source's key boost. <c>{ field: subclass, property: keyAttribute }</c>: the boost word of this source's entry that
    /// equals its own <c>keyAttribute</c> (the same <see cref="FieldProperty.Property"/> read on the entry the source's <see cref="Field"/> names; a class's boost <c>dex</c> beside its key
    /// attribute <c>dex</c>, or <c>str|dex</c> beside <c>str|dex</c>) becomes a choice that also offers the attributes the other entry's property names (a rogue's racket that allows Strength).
    /// While the other entry names none, the boost is as it was. Only one word is widened, the first that matches; a stored pick that the new options leave out is a violation, as any pick is.</summary>
    public FieldProperty? KeyAlso { get; set; }
}

/// <summary>The trade a source allows: give up <see cref="Fixed"/> of its fixed boosts, get <see cref="Free"/> free ones.</summary>
public class BoostTrade
{
    /// <summary>How many fixed boosts are given up. Default 2.</summary>
    public int Fixed { get; set; } = 2;

    /// <summary>How many free boosts come back. Default 1.</summary>
    public int Free { get; set; } = 1;

    /// <summary>What happens to the source's flaws once the trade is made: <c>keep</c> (they still apply) or <c>drop</c> (the trade
    /// replaces the boosts and the flaws both). Default <c>keep</c>.</summary>
    public string Flaws { get; set; } = KeepFlaws;

    public const string KeepFlaws = "keep";
    public const string DropFlaws = "drop";
}

/// <summary>A read-only number worked out from the sheet (<c>sheetRules.derived</c>): proficiency bonus, initiative.</summary>
public class DerivedField
{
    /// <summary>Required: the name formulas and other rules read the value by (<c>proficiencyBonus</c>); must not be an actor
    /// field.</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The value's name as the sheet shows it.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>One sentence on what the value is for, shown in its tooltip on the sheet and the table above how it was worked
    /// out.</summary>
    public string? Description { get; set; }

    /// <summary>A C#-style expression over the sheet's numeric fields and attribute scores, e.g.
    /// <c>2 + (level - 1) / 4</c>. Integer arithmetic; <c>floor</c>, <c>ceil</c>, <c>max</c>, <c>min</c>
    /// and <c>mod(key)</c> (an attribute's modifier) are available.</summary>
    public string Formula { get; set; } = string.Empty;

    /// <summary>A group heading for the value. Translated with the system's other headings, but this version does not group
    /// derived values by it.</summary>
    public string? Category { get; set; }

    /// <summary>Whether the sheet shows the value with its sign, as a bonus (<c>+2</c>). Default true; false for a count or a
    /// threshold that is not added to anything (attacks per action <c>2</c>, critical hit from <c>19</c>).</summary>
    public bool Signed { get; set; } = true;

    /// <summary>Whether the sheet and the table leave the value out of what they show. Formulas, rules, modifiers aimed at it and a <c>link()</c> read
    /// from another sheet still see it: a number that only feeds another sheet (a familiar's extra abilities) need not be on every character.</summary>
    public bool Hidden { get; set; }
}

/// <summary>Conditions the entry chosen in a single-pick reference field must meet (<c>sheetRules.constraints</c>); the field's
/// picker offers only entries that do.</summary>
public class FieldConstraint
{
    /// <summary>Required: the EntityReference actor field the rule is on (<c>subclass</c>).</summary>
    public string Field { get; set; } = string.Empty;
    /// <summary>The conditions; each one that fails is a violation with its <c>message</c>.</summary>
    public List<RuleCondition> Where { get; set; } = new();
}

/// <summary>A list of entries picked on the sheet (<c>sheetRules.lists</c>): spells, feats, fighting styles. The sheet stores
/// the picks under <see cref="Key"/>.</summary>
public class ListRule
{
    /// <summary>Required, unique: the sheet key the picks are stored under, and the name other rules use for the list; must not
    /// be an actor field.</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The list's name as the sheet shows it, and the word its messages start with.</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>A line of help the sheet shows with the list.</summary>
    public string? Description { get; set; }
    /// <summary>Required: the entity type the picks are of; one the system declares.</summary>
    public string TargetEntityType { get; set; } = string.Empty;
    /// <summary>Conditions every pick must meet. With several classes, a pick is allowed when it meets them for any one class.</summary>
    public List<RuleCondition> Where { get; set; } = new();
    /// <summary>How many may be picked. Null: any number.</summary>
    public CountRule? MaxCount { get; set; }
    /// <summary>A group heading for the list. Translated with the system's other headings, but this version does not group
    /// lists by it.</summary>
    public string? Category { get; set; }

    /// <summary>Candidate property that, when true, lets the same entry be picked more than once.</summary>
    public string? RepeatableProperty { get; set; }

    /// <summary>For a pack that says a feat may be taken again only in its text: an entry is repeatable when this property's text matches the pattern (<c>{ property: special, matches: "more than once|multiple times" }</c>).
    /// Read besides <see cref="RepeatableProperty"/>; either one makes an entry repeatable. Null (the default): no entry is repeatable by its text.</summary>
    public RepeatableWhen? RepeatableWhen { get; set; }

    /// <summary>The key of another list of the same entry type whose picks this list narrows (an ancestry feats list is a narrower picker over the feats list): an entry picked in both gives
    /// its features once, from the other list, not as a second copy; a repeatable entry (<see cref="RepeatableProperty"/>, <see cref="RepeatableWhen"/>) is not merged: a pick of it in either list is a copy of its own. Null (the default): a feat in two lists is two copies, as it always was.</summary>
    public string? Within { get; set; }

    /// <summary>Only features fill the list (<see cref="FeatureGrant.Adds"/>, an entry's <c>adds</c>): the player is offered nothing to add, and the sheet shows it only once something is in it. Default false.</summary>
    public bool GrantedOnly { get; set; }

    /// <summary>The keys of other lists of the same entry type where holding an entry of this list a second time adds nothing (a cantrip a feat grants and one picked for the class): an entry
    /// in both is a warning on the sheet, so the player can pick another. A repeatable entry is never warned about. Empty (the default): nothing is said.</summary>
    public List<string> WarnIfAlsoIn { get; set; } = new();
}

/// <summary>A repeatable entry read from its text (<see cref="ListRule.RepeatableWhen"/>).</summary>
public class RepeatableWhen
{
    /// <summary>Required: the candidate's property whose text is read (<c>special</c>); <c>id</c>, <c>name</c> and <c>tags</c> may be read too.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Required: a regular expression, matched anywhere in the text without regard to case (<c>more than once|multiple times</c>). A pattern that is not valid makes no entry repeatable and is reported when the system loads.</summary>
    public string Matches { get; set; } = string.Empty;

    /// <summary>Caps on the copies, read from the same text (<see cref="Property"/>) the pattern is matched against. None (the default): a repeatable entry has no cap, as before. Each limit is a pattern with named groups
    /// (see <see cref="RepeatLimit"/>); the entry's cap is the lowest of what its text says.</summary>
    public List<RepeatLimit> Limits { get; set; } = new();

    /// <summary>The words a limit's <c>count</c> and <c>ordinal</c> groups may capture, with the number each stands for (<c>{ two: 2, three: 3, second: 2, third: 3 }</c>), without regard to case. A digit needs no entry.
    /// A captured word that is not here (and no number) makes that limit unreadable, so it is ignored. Empty (the default): only digits are read.</summary>
    public Dictionary<string, int> Numbers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A cap on the copies of a repeatable entry (<see cref="RepeatableWhen.Limits"/>): a regular expression matched anywhere in the text without regard to case, with one of two shapes of named groups.
/// <c>count</c>: at most that many copies (<c>up to (?&lt;count&gt;\w+) times</c>). <c>ordinal</c> and <c>level</c>: that copy (<c>second</c> is the 2nd) needs at least that character level; every match of the pattern in the text is one such gate,
/// and the highest copy a text names is also the most copies there are.</summary>
public class RepeatLimit
{
    /// <summary>Required: the pattern, with a <c>count</c> group, or an <c>ordinal</c> and a <c>level</c> group.</summary>
    public string Matches { get; set; } = string.Empty;
}

/// <summary>
/// One condition on a candidate entry. Exactly one comparison is set; <see cref="Property"/> names
/// the candidate's property ("level", "classes", "category"...), or "id"/"name"/"tags".
/// </summary>
public class RuleCondition
{
    /// <summary>Required: the candidate's property the comparison reads.</summary>
    public string Property { get; set; } = string.Empty;

    /// <summary>Candidate value equals this constant.</summary>
    public new object? Equals { get; set; }

    /// <summary>Candidate value is one of these.</summary>
    public List<string>? In { get; set; }

    /// <summary>Candidate numeric value &gt;= / &lt;= a constant.</summary>
    public double? Gte { get; set; }
    /// <summary>Candidate numeric value &lt;= this constant (with <c>gte</c>, both must hold).</summary>
    public double? Lte { get; set; }

    /// <summary>Candidate value equals the raw value of this sheet field (an entry id, say).</summary>
    public string? EqualsField { get; set; }

    /// <summary>With <see cref="EqualsField"/>: a candidate whose property is empty (absent, null or blank text; an empty list is not read as empty) is allowed too, so an entry that names no owner is open to every owner (a heritage with no ancestry).</summary>
    public bool OrEmpty { get; set; }

    /// <summary>Candidate value equals a property of the entry a sheet field references
    /// (e.g. the feat named by the chosen background).</summary>
    public FieldProperty? EqualsPropertyOfField { get; set; }

    /// <summary>Candidate list property contains the display name of the entry a sheet field references.</summary>
    public string? ContainsNameOfField { get; set; }

    /// <summary>Candidate list property contains the value of a property of the entry a sheet field references, by name or id, ignoring case
    /// (a spell whose <c>traditions</c> hold the <c>tradition</c> of the chosen class). Fails while nothing is chosen. The property read may hold a list: any of its names will do,
    /// and a <see cref="FieldProperty.Also"/> adds the names of a second entry's property (a feat whose <c>traits</c> hold one of the chosen ancestry's <c>traits</c> or one of the chosen
    /// heritage's <c>grantsTraits</c>).</summary>
    public FieldProperty? ContainsPropertyOfField { get; set; }

    /// <summary>Candidate list property contains this constant (<c>classes</c> contains <c>Warlock</c>), by name or id, ignoring case.
    /// <see cref="ContainsNameOfField"/> does the same with the name of the entry a sheet field references.</summary>
    public string? Contains { get; set; }

    /// <summary>Candidate list property contains a value picked in another choice of the same feature (an entry choice's <c>where</c>:
    /// the spell list a Magic Initiate picked). Fails while that choice has no pick, so what depends on it offers nothing yet.</summary>
    public string? ContainsChoice { get; set; }

    /// <summary>Candidate list property contains a value picked in a choice of an entry the sheet holds, for a condition outside that entry (a list of spells of the tradition a feat's choice picked). Fails while there is no pick.</summary>
    public EntryPick? ContainsPickOf { get; set; }

    /// <summary>Candidate value equals a value picked in another choice of the same feature. Fails while that choice has no pick.</summary>
    public string? EqualsChoice { get; set; }

    /// <summary>Candidate numeric value &lt;= / &gt;= a numeric sheet field.</summary>
    public string? LteField { get; set; }
    /// <summary>Candidate numeric value &gt;= this numeric sheet field. A candidate without the property passes.</summary>
    public string? GteField { get; set; }

    /// <summary>With <see cref="LteField"/> or <see cref="GteField"/>: the sheet field's value is divided by this before it is compared ("no more than half your level": <c>{ lteField: level, fieldDividedBy: 2 }</c>). Default 1.</summary>
    public double FieldDividedBy { get; set; } = 1;

    /// <summary>Candidate numeric value &lt;= a value looked up in a referenced entry's table.</summary>
    public LookupRule? LteLookup { get; set; }

    /// <summary>Candidate numeric value &lt;= the highest slot level the sheet has in any of these slot pools, each one with <see cref="SlotPoolRule.Sources"/>
    /// (a spell of an archetype is no higher than its slots). A list with this condition is closed while the sheet has no such slot.</summary>
    public List<string>? LteSlotsOf { get; set; }

    /// <summary>Candidate property has a value (<c>true</c>: it is not absent, null or blank text, and not an empty list) or has none (<c>false</c>). A feat whose <c>archetype</c> is present belongs to an archetype.</summary>
    public bool? Present { get; set; }

    /// <summary>An alternative: the condition holds when the comparison above holds or this one does (a class's own feats, or an archetype's). One level only; the alternative carries a property of its own and no message
    /// (this condition's is shown when neither holds). A condition with no comparison of its own holds whatever the alternative says.</summary>
    public RuleCondition? Or { get; set; }

    /// <summary>Shown when the condition fails.</summary>
    public string? Message { get; set; }
}

/// <summary>A choice of one entry, for <see cref="RuleCondition.ContainsPickOf"/>: <c>{ entry: witch-dedication, choice: archetype-tradition }</c>.</summary>
public class EntryPick
{
    /// <summary>Required: the id of the entry that asks for the choice.</summary>
    public string Entry { get; set; } = string.Empty;

    /// <summary>Required: the choice's name within the entry.</summary>
    public string Choice { get; set; } = string.Empty;
}

/// <summary>A property of the entry a sheet field references: <c>{ field: background, property: feat }</c>.</summary>
public class FieldProperty
{
    /// <summary>The EntityReference actor field naming the entry.</summary>
    public string Field { get; set; } = string.Empty;
    /// <summary>The property read from that entry.</summary>
    public string Property { get; set; } = string.Empty;
    /// <summary>Optional fallback, read only by <c>containsPropertyOfField</c>: when the entry above has no value for its property, this field and property are read instead
    /// (a witch's spells are of her patron's tradition, a spellcaster's of her class's).</summary>
    public FieldProperty? Or { get; set; }

    /// <summary>Optional addition, read by <c>containsPropertyOfField</c>, <c>ranked[].attributeFrom</c> and a boost source's <c>keyAlso</c>: the names this field and property hold are
    /// joined to the first's (not read instead, as <see cref="Or"/> is). A property may hold one word or a list of words (and, for the two attribute readers, a word written <c>a|b</c> is two attributes). A feat of a
    /// character whose ancestry holds <c>traits: [dwarf]</c> and whose heritage holds <c>grantsTraits: [elf]</c> is of the ancestry by either; a rogue's racket that allows a second
    /// key attribute adds it to the class's.</summary>
    public FieldProperty? Also { get; set; }

    /// <summary>Optional, read by <c>containsPropertyOfField</c> only: words of the property that do not count (an ancestry's creature types, <c>humanoid</c> and <c>plant</c>, are traits that
    /// say what it is, not which ancestry a feat belongs to). Compared without regard to case.</summary>
    public List<string> Except { get; set; } = new();

    /// <summary>Optional, read by <c>containsPropertyOfField</c> only: an ending taken off each word read, so an entry's <c>id</c> (<c>fighter-class</c>, with <c>property: id</c>) names the word a
    /// candidate carries (<c>fighter</c>, in a class feat's traits). <c>id</c> and <c>name</c> may be read as a property here, as a condition's own property may. Compared without regard to case.</summary>
    public string? StripSuffix { get; set; }
}

/// <summary>
/// Reads a value out of a row table on a referenced entry: the sheet's <see cref="Field"/> names an
/// entry; that entry's <see cref="Table"/> property is a list of rows; the row whose
/// <see cref="RowKey"/> equals the sheet's <see cref="ByField"/> value (or the highest row not above
/// it) supplies <see cref="Column"/>.
/// </summary>
public class LookupRule
{
    /// <summary>Required: the EntityReference actor field naming the entry whose table is read.</summary>
    public string Field { get; set; } = string.Empty;
    /// <summary>Required: the entry property holding the table, a list of rows.</summary>
    public string Table { get; set; } = string.Empty;
    /// <summary>The sheet value the row is chosen by (with multiclass rules, their <c>classLevelKey</c>). Default <c>level</c>.</summary>
    public string ByField { get; set; } = "level";
    /// <summary>The column each row is keyed by. Default <c>level</c>.</summary>
    public string RowKey { get; set; } = "level";
    /// <summary>Required: the column whose number is read.</summary>
    public string Column { get; set; } = string.Empty;
}

/// <summary>A limit on a list (<c>maxCount</c>): a constant, a table lookup per class, or both, plus a number from a referenced
/// entry.</summary>
public class CountRule
{
    /// <summary>A fixed limit, counted once however many classes the sheet has.</summary>
    public int? Value { get; set; }
    /// <summary>A limit read from each class's table and added up across classes. Unknown (no limit) until an entry is chosen.</summary>
    public LookupRule? Lookup { get; set; }
    /// <summary>A number added to the limit. Default 0.</summary>
    public int Plus { get; set; }

    /// <summary>More tables added to <see cref="Lookup"/> for every class (a subclass's own grants).</summary>
    public List<LookupRule> Also { get; set; } = new();

    /// <summary>A number on the entry a sheet field references, added once (a species' extra feat).</summary>
    public FieldProperty? FromField { get; set; }
}

/// <summary>One printed number of a printed creature (<c>sheetRules.printed</c>): either <c>{ from, target }</c>, a sheet key holding the printed number and the
/// target the condition modifiers aim at it by, <c>{ list, bonus, range, name }</c>, a list of Strikes on the sheet, or <c>{ list, bonus, skill }</c>, a list of
/// printed skill bonuses, each aimed at its skill's check.</summary>
public sealed class PrintedNumberDefinition
{
    /// <summary>The sheet key that holds the printed number (the armor class key, a derived value, a Number field).</summary>
    public string? From { get; set; }

    /// <summary>What the number answers to: the armor class key, a derived value, a Number field, <c>save.&lt;attribute&gt;</c> or <c>check.skill.&lt;key&gt;</c>.</summary>
    public string? Target { get; set; }

    /// <summary>The sheet list of Strikes, each row an attack: read by <see cref="Bonus"/>, <see cref="Range"/> and <see cref="Name"/>. With <see cref="Skill"/>, a list of
    /// skills instead.</summary>
    public string? List { get; set; }

    /// <summary>For a list: the key of each row's printed bonus. Required.</summary>
    public string? Bonus { get; set; }

    /// <summary>For a list of Strikes: the key of each row's range, <c>melee</c> or <c>ranged</c>. A row without one is a melee Strike.</summary>
    public string? Range { get; set; }

    /// <summary>For a list of Strikes: the key of each row's name.</summary>
    public string? Name { get; set; }

    /// <summary>Makes the list a list of skills, not Strikes: the key of each row's skill, a skill key of <c>sheetRules.skills</c> or an open subject
    /// (<c>lore:&lt;subject&gt;</c>). Each row's bonus then answers to <c>check.skill.&lt;key&gt;</c>. None: the list is Strikes.</summary>
    public string? Skill { get; set; }
}
