using System.Collections.Generic;

namespace Codex.Plugin.Abstractions;

/// <summary>
/// Licence and attribution metadata for a system or a content pack. Content under CC-BY (the 5E
/// SRD), ORC, or similar must be displayed with its attribution wherever it is used, so this
/// travels with the data rather than living in a README nobody at the table ever sees.
/// </summary>
public class LicenseInfo
{
    /// <summary>Short licence identifier, e.g. "CC-BY-4.0", "ORC", "MIT", "All rights reserved".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Link to the licence's legal text.</summary>
    public string? Url { get; set; }

    /// <summary>The verbatim attribution statement the licensor requires, if any.</summary>
    public string? Attribution { get; set; }

    /// <summary>Where the material came from (the SRD page, the upstream repository, ...).</summary>
    public string? SourceUrl { get; set; }

    /// <summary>CC-BY §3(a)(1)(B): say so if the material was changed on the way in.</summary>
    public bool Modified { get; set; }

    /// <summary>Free text for additional notices (e.g. an upstream MIT notice for a data transcription).</summary>
    public List<string> Notices { get; set; } = new();
}

/// <summary>A character attribute (ability score, characteristic, stat) the system tracks per actor.</summary>
public class AttributeDefinition
{
    /// <summary>Required, unique: the key the sheet stores the score under and formulas name it by (<c>str</c>, as in
    /// <c>mod(str)</c>).</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The attribute's name as the sheet shows it ("Strength").</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>A short name ("STR") the sheet shows in place of the label. Text that names attributes (a background's eligible
    /// scores, <c>"STR 13+"</c>) may use the key, this or the label.</summary>
    public string? Abbreviation { get; set; }

    /// <summary>The label and abbreviation as system.yaml wrote them. A localized copy shows translated text in
    /// <see cref="Label"/>, but sheet data and pack entries refer to the original words ("STR 13+", "Strength"),
    /// so rules match on these as well.</summary>
    public string? CanonicalLabel { get; set; }
    /// <summary>The abbreviation as system.yaml wrote it (see <c>canonicalLabel</c>). Normally left out: a localized copy fills
    /// it in from <c>abbreviation</c>.</summary>
    public string? CanonicalAbbreviation { get; set; }

    /// <summary>What the system calls the saving throw this attribute makes, when it has a name of its own ("Fortitude" for Constitution): the sheet,
    /// the table and the log say it in place of the attribute. As soon as one attribute has it, the attributes without it make no saving throw.
    /// Rules and packs still name a save by its attribute (<c>save.con</c>). None: a saving throw is called by its attribute, and every attribute has one.</summary>
    public string? Save { get; set; }

    /// <summary>The saving throw's name to show: <see cref="Save"/>, else the attribute's label.</summary>
    [NotInYaml]
    public string SaveLabel => string.IsNullOrWhiteSpace(Save) ? Label : Save;

    /// <summary><see cref="SaveLabel"/> where space is tight: <see cref="Save"/>, else the attribute's abbreviation.</summary>
    [NotInYaml]
    public string SaveShortLabel => string.IsNullOrWhiteSpace(Save) ? Abbreviation ?? Label : Save;

    /// <summary>The score a sheet has until one is entered. Default 10.</summary>
    public int Default { get; set; } = 10;
    /// <summary>The lowest score that can be typed in on a sheet when the system has no <c>sheetRules.attributes</c>; also
    /// given to the AI as the attribute's range. None: no floor.</summary>
    public int? Min { get; set; }
    /// <summary>The highest score that can be typed in on a sheet when the system has no <c>sheetRules.attributes</c> (which
    /// caps scores with its own <c>max</c>); also given to the AI as the attribute's range. None: no cap.</summary>
    public int? Max { get; set; }

    /// <summary>
    /// Optional derived-modifier rule. Supported: <c>"half-minus-five"</c> (floor((v-10)/2), the d20
    /// family), <c>"value"</c> (the attribute is the modifier: default 0, min and max on the modifier scale, <c>mod(x)</c> is x, and the
    /// sheet shows no score; every attribute of a system must use it, or none) or <c>"none"</c>.
    /// Systems that need anything else define a derived field instead.
    /// </summary>
    public string Modifier { get; set; } = "none";

    public const string HalfMinusFiveRule = "half-minus-five";

    /// <summary>The other supported rule, <c>"value"</c>: the attribute IS its modifier (default 0, min, max and boosts all on the
    /// modifier scale), so <c>mod(x)</c> is the value itself and the sheet shows no score. Every attribute of a system uses the same rule.</summary>
    public const string ValueRule = "value";

    /// <summary>True when the attribute is stored and shown as a modifier (<see cref="ValueRule"/>).</summary>
    public bool IsModifier => Modifier == ValueRule;

    /// <summary>The modifier <see cref="Modifier"/> gives <paramref name="score"/>, or null when the attribute has none.
    /// The one place the rule is worked out: the sheet, the table and the formulas' <c>mod()</c> all come here.</summary>
    public int? ModifierFor(int score) => Modifier switch { HalfMinusFiveRule => HalfMinusFive(score), ValueRule => score, _ => null };

    /// <summary>This attribute as a creature that prints modifiers has it (<see cref="ContentTypeDefinition.AttributesAreModifiers"/>): the same
    /// key and names on the <see cref="ValueRule"/> scale, with no range, since the attribute's own is for scores.</summary>
    public AttributeDefinition AsModifier() => IsModifier || Modifier != HalfMinusFiveRule ? this : new AttributeDefinition
    {
        Key = Key, Label = Label, Abbreviation = Abbreviation, CanonicalLabel = CanonicalLabel, CanonicalAbbreviation = CanonicalAbbreviation, Save = Save, Default = 0, Modifier = ValueRule
    };

    /// <summary>floor((score - 10) / 2): the d20 family's modifier.</summary>
    public static int HalfMinusFive(int score) => (int)Math.Floor((score - 10) / 2.0);
}

/// <summary>A depletable pool (hit points, mana, strain, luck) on an actor.</summary>
public class ResourceDefinition
{
    /// <summary>Required, unique: the key the current value is kept under on the sheet and in the table's pools ("HP").</summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>The pool's name as the sheet shows it ("Hit Points").</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>A short name for where space is tight, the number badge on a table card ("20/20 HP"). The label when unset, then the key.</summary>
    public string? Abbreviation { get; set; }

    /// <summary>Pool key that holds the maximum, e.g. "HP_Max". Null for pools without a cap.</summary>
    public string? MaxKey { get; set; }

    /// <summary>The value a new sheet starts with, for the pool and for its maximum. Default 0.</summary>
    public int Default { get; set; }

    /// <summary>True for the pool damage/healing target by default (usually hit points).</summary>
    public bool IsPrimary { get; set; }
}

/// <summary>
/// One kind of content a system's packs can carry (class, feat, spell, monster, item, ...), with the
/// field schema the Library browser and homebrew editor render it with.
/// </summary>
public class ContentTypeDefinition
{
    /// <summary>Stable key, singular, lower-case: "spell".</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The type's name, singular, as the Library and editors show it ("Spell").</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>The plural name ("Spells"); <c>label</c> when unset.</summary>
    public string? PluralLabel { get; set; }

    /// <summary>Pack folder holding entries of this type; defaults to <see cref="Type"/>.</summary>
    public string? Folder { get; set; }

    /// <summary>An icon name for the type. Reserved; not read by this version (the Library picks its own icon by the type key).</summary>
    public string? Icon { get; set; }
    /// <summary>A line of help the homebrew editor shows when this type is chosen.</summary>
    public string? Description { get; set; }

    /// <summary>The properties an entry of this type carries, in the order the editor and the entry's page show them.</summary>
    public List<FieldDefinition> Fields { get; set; } = new();

    /// <summary>
    /// The fields an editor for this type offers: <see cref="Fields"/>, then the lore every entry can carry
    /// (<see cref="ContentEntry.FlavorKeys"/>) unless the system declares the key itself, so a table's own
    /// entries can have flavor text and art prompts like the shipped ones. Creature types also get a
    /// habitat and a behavior line.
    /// </summary>
    public List<FieldDefinition> EditorFields()
    {
        const string group = "Lore";
        var lore = new List<FieldDefinition>
        {
            new("flavor", "Flavor", FieldType.LongText, description: "A few sentences of lore, shown as a quote above the rules text.", category: group),
            new("imagePrompt", "Art prompt", FieldType.LongText, description: "One visual sentence describing it, used when generating art.", category: group)
        };

        if (ActorBlueprint)
        {
            lore.Insert(1, new FieldDefinition("habitat", "Habitat", FieldType.Text, description: "Where it lives.", category: group));
            lore.Insert(2, new FieldDefinition("behavior", "Behavior", FieldType.Text, description: "How it acts.", category: group));
        }

        return Fields.Concat(lore.Where(l => !Fields.Any(f => string.Equals(f.Key, l.Key, System.StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    /// <summary>Property keys shown in list rows next to the name (e.g. level, school for spells).</summary>
    public List<string> SummaryFields { get; set; } = new();

    /// <summary>Property keys offered as facet filters in the browser (e.g. level, school, class).</summary>
    public List<string> FilterFields { get; set; } = new();

    /// <summary>
    /// True when entries of this type describe creatures the DM can drop into an encounter. They are
    /// registered as actor blueprints as well as library entries. A system with no such type gets a plain one from the app
    /// (Codex.Rules.Systems.DefaultCreatureType), so every game can have homebrew creatures.
    /// </summary>
    public bool ActorBlueprint { get; set; }

    /// <summary>For actor blueprints: the property holding starting hit points (default "hitPoints").</summary>
    public string? HitPointsProperty { get; set; }

    /// <summary>For actor blueprints: the Text field printing the creature's skill bonuses ("History +12, Perception +10"). The table reads a
    /// check's bonus off it only as a suggestion the GM confirms. Left out, none is offered.</summary>
    public string? PrintedSkills { get; set; }

    /// <summary>For actor blueprints: the Text field printing the creature's saving throw bonuses ("DEX +3, WIS +2"); read as <see cref="PrintedSkills"/> is.</summary>
    public string? PrintedSaves { get; set; }

    /// <summary>For actor blueprints: property -> attribute key map (e.g. "strength" -> "str").</summary>
    public Dictionary<string, string> AttributeProperties { get; set; } = new();

    /// <summary>For actor blueprints: the properties <see cref="AttributeProperties"/> names hold modifiers ("+5"), not scores, although the
    /// system's characters have scores. The creature's sheet and card then show the modifier alone. Off: they hold what the attribute holds.</summary>
    public bool AttributesAreModifiers { get; set; }

    /// <summary>True for types a player may pick on their own sheet (class, species, background...).</summary>
    public bool PlayerFacing { get; set; } = true;

    /// <summary>Makes this type a hazard (a trap, an environmental danger, a haunt): says which of its fields hold each part of a hazard.
    /// A hazard type may not also be an actor blueprint. None: entries of this type are not hazards.</summary>
    public HazardDefinition? Hazard { get; set; }

    /// <summary>Makes a campaign's own entries of this type its conditions (docs/CAMPAIGN_CONDITIONS_DESIGN.md): a homebrew entry of this type is a condition
    /// of the campaign, with its <c>modifiers</c>, <c>value</c>, <c>implies</c> and <c>ends</c> read from the entry's properties, so those four keys may not be
    /// fields of the type. A pack entry of the type stays the book condition's text. At most one type has it, and it is neither an actor blueprint nor a
    /// hazard. Off: a campaign of this system has no conditions of its own.</summary>
    public bool CampaignConditions { get; set; }

    public string FolderOrType => string.IsNullOrWhiteSpace(Folder) ? Type : Folder;
    public string PluralOrLabel => string.IsNullOrWhiteSpace(PluralLabel) ? Label : PluralLabel;
}

/// <summary>
/// Maps the parts every hazard can have onto the fields of one entity type. Every member names a field of that type
/// (or, inside a group, the group's own members name fields), so the engine never reads a hard-coded property. Every part is optional.
/// </summary>
public class HazardDefinition
{
    /// <summary>How the hazard is spotted: the DC, the check, and whether a passive score may be used.</summary>
    public HazardNotice? Notice { get; set; }

    /// <summary>How the hazard is made safe: the DC, the check, the successes needed.</summary>
    public HazardDisable? Disable { get; set; }

    /// <summary>The field holding what sets the hazard off (text).</summary>
    public string? Trigger { get; set; }

    /// <summary>What the hazard does to those it catches: numbers the table can roll, and the rest as text.</summary>
    public HazardEffect? Effect { get; set; }

    /// <summary>The fields holding what it takes to break the hazard. Any subset.</summary>
    public HazardDurability? Durability { get; set; }

    /// <summary>The field holding how long the effect lasts once set off (text).</summary>
    public string? Duration { get; set; }

    /// <summary>The Number field holding a complex hazard's Initiative bonus.</summary>
    public string? Initiative { get; set; }

    /// <summary>The field holding how and when the hazard re-arms (text). Empty: inert after it goes off.</summary>
    public string? Reset { get; set; }

    /// <summary>The field holding what a complex hazard does each round, a collection of <c>{ name, description, strikes }</c>. <c>strikes: true</c> marks the one row that applies the hazard's effect to the creatures the table names; every other row is a note. Only for systems with hazards that act in initiative.</summary>
    public string? Routine { get; set; }

    /// <summary>A Boolean field: when true on an entry, the entry is a complex hazard that takes a turn in initiative.</summary>
    public string? Complex { get; set; }

    /// <summary>The field holding what scaling and the world builder read: a number, or a range of levels (<c>1-4</c>) where the system prints ranges.</summary>
    public string? Level { get; set; }

    /// <summary>The field holding the system's own words for how dangerous the hazard is (Nuisance, Deadly). <c>hazards.scaling</c> rows with the same word apply to it; a band of <c>higherLevels</c> may change it.</summary>
    public string? Severity { get; set; }

    /// <summary>The field holding the entry's own scaled versions: a collection of <c>{ levels, ...changed fields }</c>. A row names only the fields it changes; the others keep the base value.</summary>
    public string? HigherLevels { get; set; }

    /// <summary>The field holding extra ways to deal with the hazard beyond notice and disable, a collection of <c>{ name, check, dc, text }</c>. Each is a button at the table.</summary>
    public string? Methods { get; set; }
}

/// <summary>The fields that say how a hazard is noticed.</summary>
public class HazardNotice
{
    /// <summary>The Collection field of detect routes. Each row is <c>{ id, name, action, check, dc, needs, after, rank, passive, text }</c>: a way to find the hazard
    /// (a check and DC, or what it takes instead). The keys are fixed engine words, as in the <c>methods</c> rows.</summary>
    public string? Routes { get; set; }

    /// <summary>True when a character's passive score for a route's check may be compared with the DC without a roll (a route can opt out with <c>passive: false</c>).</summary>
    public bool Passive { get; set; }
}

/// <summary>The fields that say how a hazard is disabled.</summary>
public class HazardDisable
{
    /// <summary>The Collection field of disarm routes, in the same row shape as the notice routes, plus <c>successes</c> and <c>triggersOn</c> (the outcome keys
    /// that set the hazard off). A row with no <c>check</c> needs no roll: it names what it takes in <c>needs</c> or <c>text</c>.</summary>
    public string? Routes { get; set; }
}

/// <summary>The fields that say what a hazard does to those it catches.</summary>
public class HazardEffect
{
    /// <summary>The field holding the attack bonus (a number), for a hazard that makes an attack.</summary>
    public string? Attack { get; set; }

    /// <summary>The field holding the attribute of the saving throw (text).</summary>
    public string? Save { get; set; }

    /// <summary>The field holding the saving throw's DC (a number).</summary>
    public string? SaveDc { get; set; }

    /// <summary>The field holding what a passed save does to the damage: <c>half</c> or <c>none</c> (text or a Dropdown).</summary>
    public string? OnSave { get; set; }

    /// <summary>The Collection field of damage parts, each <c>{ dice, type, count }</c>. <c>count</c> is dice or a whole number (how many times the part hits), default 1.</summary>
    public string? Damage { get; set; }

    /// <summary>The Collection field of conditions, each <c>{ name, lasts }</c>. They apply on a failed save, or always when the hazard has no save.</summary>
    public string? Conditions { get; set; }

    /// <summary>The field holding the area (text, <c>15-foot Cone</c>).</summary>
    public string? Area { get; set; }

    /// <summary>The field holding everything the numbers do not say (text), such as conditions the game master adds by hand.</summary>
    public string? Text { get; set; }
}

/// <summary>The fields that say what it takes to break a hazard apart. Each names a number field.</summary>
public class HazardDurability
{
    /// <summary>The field holding its armor class.</summary>
    public string? ArmorClass { get; set; }

    /// <summary>The field holding its hardness: damage taken off every hit.</summary>
    public string? Hardness { get; set; }

    /// <summary>The field holding its hit points.</summary>
    public string? HitPoints { get; set; }

    /// <summary>The field holding the hit points at which it breaks.</summary>
    public string? BrokenThreshold { get; set; }

    /// <summary>The field holding its damage threshold: a hit that deals less than this does nothing (not hardness, not the broken threshold).</summary>
    public string? DamageThreshold { get; set; }

    /// <summary>The TagList field holding the damage types and conditions it is immune to.</summary>
    public string? Immunities { get; set; }
}

/// <summary>A system's guidance for how hard a hazard of each level is, for the homebrew wizard and the world builder's checks.</summary>
public class HazardRules
{
    /// <summary>Rows by level, and by severity where the system has one: each is <c>{ level: 5, severity: Deadly, saveDc: 13-15, damage: 14-24 }</c>.
    /// <c>level</c> (a whole number) and <c>severity</c> (the system's own word, matched against the field the hazard type's <c>severity</c> names,
    /// ignoring case) are row keys; every other key names a field of the hazard type, and its value is a whole number, dice, or a range <c>low-high</c>
    /// (whole numbers for a Number field, averages for the damage field). A hazard reads the rows of its own severity, or the rows with no severity when
    /// it has none or a word no row uses; the row with the highest level not above the hazard's applies. The homebrew wizard fills a new hazard's numbers
    /// from it, and the world builder warns the game master when a proposed hazard's numbers are more than one row away from its level
    /// (<c>HazardNumbers.ScalingProblems</c>). Guidance only; nothing is refused.</summary>
    public List<Dictionary<string, string>> Scaling { get; set; } = new();
}

/// <summary>A weapon trait that names a die (<c>deadly d10</c>): <c>{ trait, alternative | critical, growsWithDice }</c>. The die is read from the trait (<c>deadly-d10</c>) or, when the
/// weapon's traits hold the bare word, from its text.</summary>
public class TraitDieRule
{
    public const string Add = "add";
    public const string Replace = "replace";

    /// <summary>Required: the trait's word (<c>deadly</c>, <c>two-hand</c>).</summary>
    public string Trait { get; set; } = string.Empty;

    /// <summary>The weapon may be rolled with this die instead of its own: the name of that way of using it (<c>two-handed</c>), as the button shows it.</summary>
    public string? Alternative { get; set; }

    /// <summary>On a critical hit: <c>add</c>, one die of the named size beside the doubled damage; <c>replace</c>, the weapon's own dice become that size as well.</summary>
    public string? Critical { get; set; }

    /// <summary>With <see cref="Critical"/>: one die fewer than the weapon rolls, and at least one, in place of a single die (a rapier with three dice adds two).</summary>
    public bool GrowsWithDice { get; set; }
}

/// <summary>Dice conventions the runtime uses when it needs to roll something for a system.</summary>
public class DiceConventions
{
    /// <summary>The dice the combat console rolls for initiative. Default <c>1d20</c>.</summary>
    public string Initiative { get; set; } = "1d20";
    /// <summary>The dice for an ordinary check. The sheet's check buttons roll a d20; the Actions panel reads this die's top face
    /// to decide whether an action's <c>critical</c> face is worth showing.</summary>
    public string Check { get; set; } = "1d20";

    /// <summary>The key of a <c>rolls:</c> entry that grades a check against a DC (its inputs <c>bonus</c> and <c>target</c>): the outcome its
    /// <c>outcomes</c> reach for the total and the natural die is the check's degree (<c>criticalSuccess</c>, <c>success</c>...). Null: a check
    /// has no degree, and a roll against a DC is only a pass or a miss.</summary>
    public string? CheckRoll { get; set; }

    /// <summary>What a critical hit multiplies the damage by when the table rolls the damage itself (a hazard's attack), as a whole number of 2 or more (<c>2</c>: double
    /// damage). A hit is critical when the outcome of <see cref="CheckRoll"/> it reached is marked <c>critical</c>. Null: the table leaves the damage as rolled and only tells
    /// the system's damaged handler that the hit was critical. Has no effect without <see cref="CheckRoll"/>.</summary>
    public int? CriticalDamage { get; set; }

    /// <summary>For a system whose critical hit rolls more dice instead of multiplying the damage: how many times the dice are rolled (<c>2</c>: every die twice, the numbers
    /// added once). A whole number of 2 or more; not together with <see cref="CriticalDamage"/>. Used where a player says the damage they roll is a critical hit's.</summary>
    public int? CriticalDice { get; set; }

    /// <summary>What part of the damage a creature takes when a save halves it, by the outcome of its save (<see cref="CheckRoll"/>): <c>{ criticalSuccess: 0, success: 0.5,
    /// criticalFailure: 2 }</c>. An outcome left out takes half when it is a pass, and all of it otherwise, so a system with only success and failure needs none of this.</summary>
    public Dictionary<string, double> SaveDamage { get; set; } = new();

    /// <summary>Traits of a weapon that name a die: another one to roll with (two hands), or what a critical hit adds. See <see cref="TraitDieRule"/>.</summary>
    public List<TraitDieRule> TraitDice { get; set; } = new();

    /// <summary>The top face of <see cref="Check"/> (20 for <c>1d20</c>), or null when it is not written as dice (<c>NdS</c>).</summary>
    public int? CheckTopFace() =>
        System.Text.RegularExpressions.Regex.Match(Check ?? string.Empty, @"^\s*\d*[dD](?<faces>\d+)").Groups["faces"] is { Success: true } faces
        && int.TryParse(faces.Value, out var top) && top > 0 ? top : null;

    /// <summary>The derived field (see <c>sheetRules.derived</c>) added to an initiative roll, e.g.
    /// an <c>initiative</c> field with the formula <c>mod(dex)</c>, or the key of a published <c>sheetRules.ranked</c> score (<c>perception</c>).
    /// A creature whose stat block prints that number (<c>sheetRules.printed</c>) rolls with the printed one. Null: the bare die.</summary>
    public string? InitiativeBonus { get; set; }

    /// <summary>A second derived field added to <see cref="InitiativeBonus"/>: what changes initiative and not the score it is rolled with (a feat's "+2 to initiative
    /// rolls" beside a Perception). Features aim their modifiers at it. Null: none.</summary>
    public string? InitiativeExtra { get; set; }

    /// <summary>Attribute whose score breaks initiative ties (higher first). Null: ties fall to actor id.</summary>
    public string? InitiativeTieBreak { get; set; }
}

/// <summary>
/// What happens to a creature's vitals at the table (<c>vitals:</c> in system.yaml): dropping to zero,
/// death saves, damage types, exhaustion, hit dice and rests. Every part is optional; a system that
/// leaves one out gets the plain behaviour (damage stops at zero, rests refill only what slot pools say).
/// </summary>
public class VitalsRules
{
    /// <summary>Resource that absorbs damage before the primary one ("TempHP"); granted as "take the higher".</summary>
    public string? TemporaryResource { get; set; }

    /// <summary>What reaching zero on the primary resource does. Null: damage stops at zero and nothing else happens.</summary>
    public DownRules? Down { get; set; }

    /// <summary>Death saves for a creature at zero. Null: none.</summary>
    public DeathSaveRules? DeathSaves { get; set; }

    /// <summary>Damage types, and the sheet lists that resist, ignore or double them. Null: damage has no type.</summary>
    public DamageTypeRules? Damage { get; set; }

    /// <summary>Exhaustion as a level counter. Null: none (an exhaustion condition, if listed, is an ordinary condition).</summary>
    public ExhaustionRules? Exhaustion { get; set; }

    /// <summary>A pool of hit dice spent to heal during a rest. Null: none.</summary>
    public HitDiceRules? HitDice { get; set; }

    /// <summary>Concentration: a condition a creature keeps while it holds an effect up, a save when it is hurt, and the
    /// held effects ending with it. Null: the table has no concentration.</summary>
    public ConcentrationRules? Concentration { get; set; }

    /// <summary>Nonlethal damage: the table's damage input offers a Nonlethal tick, the damaged event carries it (<c>ev.nonlethal</c>), and a creature brought to zero by a
    /// nonlethal blow is knocked out instead of dying (it gets <see cref="DownRules.Condition"/> even when it would die at zero). Null: no such option.</summary>
    public NonlethalRules? Nonlethal { get; set; }

    /// <summary>Rests the table offers, by name; a slot pool's <c>recoversOn</c> names one of these.</summary>
    public List<RestRule> Rests { get; set; } = new();

    public RestRule? FindRest(string name) =>
        Rests.Find(r => string.Equals(r.Name, name, System.StringComparison.OrdinalIgnoreCase));
}

/// <summary>A place a blow can land (<c>damageLocations</c>), for a system whose armor or wounds differ by it.</summary>
public sealed class DamageLocationDefinition
{
    /// <summary>Required, unique: what the <c>damage</c> and <c>damaged</c> events carry as <c>ev.location</c> (<c>head</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The place's name as the table's damage input shows it; <c>key</c> when empty.</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>Nonlethal damage (<c>vitals.nonlethal</c>).</summary>
public class NonlethalRules
{
    /// <summary>The trait (a weapon's <c>traits</c> entry, any case) that makes a Strike nonlethal. The Nonlethal tick of the damage input starts ticked after a Strike
    /// with such a weapon. Empty: no weapon does, and the tick is only the game master's.</summary>
    public string? Trait { get; set; }

    /// <summary>The weapon property that lists its traits (a list, or text split at commas). Default <c>traits</c>.</summary>
    public string Property { get; set; } = "traits";

    /// <summary>Whether a weapon with these properties has the nonlethal <see cref="Trait"/>.</summary>
    public bool Marks(IReadOnlyDictionary<string, object>? properties)
    {
        if (string.IsNullOrWhiteSpace(Trait) || properties == null || !properties.TryGetValue(Property, out var held)) return false;
        var words = held switch
        {
            string text => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            System.Collections.IEnumerable items => items.Cast<object?>().Select(i => i?.ToString()?.Trim() ?? string.Empty).Where(w => w.Length > 0).ToArray(),
            _ => Array.Empty<string>()
        };
        return words.Contains(Trait.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>What reaching zero on the primary resource does.</summary>
public class DownRules
{
    /// <summary>Condition applied to a player character at zero ("Unconscious").</summary>
    public string Condition { get; set; } = "Unconscious";

    /// <summary>Condition that marks a dead creature; monsters and NPCs get it straight away at zero.</summary>
    public string DeadCondition { get; set; } = "Dead";

    /// <summary>Condition for a creature at zero that is no longer making death saves.</summary>
    public string StableCondition { get; set; } = "Stable";

    /// <summary>When the damage left over after reaching zero is at least the maximum, the creature dies outright.</summary>
    public bool InstantDeathAtMax { get; set; } = true;

    /// <summary>Non-player creatures die at zero instead of falling unconscious.</summary>
    public bool NonPlayersDieAtZero { get; set; } = true;
}

/// <summary>Holding an effect up by concentrating (most 5e spells with a duration).</summary>
public class ConcentrationRules
{
    /// <summary>The condition a concentrating creature carries.</summary>
    public string Condition { get; set; } = "Concentrating";

    /// <summary>Required: the attribute whose save keeps concentration when the creature takes damage (5e: "con").</summary>
    public string SaveAttribute { get; set; } = string.Empty;

    /// <summary>The save's difficulty: half the damage taken, never below <see cref="MinimumDc"/> or above <see cref="MaximumDc"/>.</summary>
    public int MinimumDc { get; set; } = 10;
    /// <summary>The highest the save's difficulty goes, however much damage was taken. Default 30.</summary>
    public int MaximumDc { get; set; } = 30;

    public int DcFor(int damage) => System.Math.Clamp(damage / 2, MinimumDc, MaximumDc);
}

/// <summary>Death saves for a creature at zero on the primary resource (<c>vitals.deathSaves</c>). They need <c>vitals.down</c>
/// as well; without this block a creature at zero simply stays down.</summary>
public class DeathSaveRules
{
    /// <summary>The dice a death save rolls. Default <c>1d20</c>.</summary>
    public string Die { get; set; } = "1d20";
    /// <summary>The lowest roll that is a success. Default 10.</summary>
    public int SuccessOn { get; set; } = 10;
    /// <summary>Successes that make the creature stable. Default 3.</summary>
    public int SuccessesToStabilize { get; set; } = 3;
    /// <summary>Failures that kill it (a hit while down counts as one, a critical hit as two). Default 3.</summary>
    public int FailuresToDie { get; set; } = 3;

    /// <summary>A natural roll this high regains one hit point. Null: no critical success.</summary>
    public int? CriticalSuccess { get; set; } = 20;

    /// <summary>A natural roll this low counts as two failures. Null: no critical failure.</summary>
    public int? CriticalFailure { get; set; } = 1;

    /// <summary>Pool keys the running tally is kept in.</summary>
    public string SuccessesKey { get; set; } = "DeathSaveSuccesses";
    /// <summary>The pool key the failures are counted in. Default <c>DeathSaveFailures</c>.</summary>
    public string FailuresKey { get; set; } = "DeathSaveFailures";
}

/// <summary>Damage types and the sheet lists that halve, cancel or double them.</summary>
public class DamageTypeRules
{
    /// <summary>The damage types the table offers when it deals damage ("fire", "slashing"). Empty: the table offers none.</summary>
    public List<string> Types { get; set; } = new();
    /// <summary>The sheet field listing the types the creature resists: that damage is halved, rounded down. Default
    /// <c>resistances</c>.</summary>
    public string ResistancesField { get; set; } = "resistances";
    /// <summary>The sheet field listing the types the creature is immune to: that damage does nothing. Default
    /// <c>immunities</c>.</summary>
    public string ImmunitiesField { get; set; } = "immunities";
    /// <summary>The sheet field listing the types the creature is vulnerable to: that damage is doubled. Default
    /// <c>vulnerabilities</c>.</summary>
    public string VulnerabilitiesField { get; set; } = "vulnerabilities";
    /// <summary>The three fields hold rows of <c>type</c>, <c>value</c> and <c>exception</c>: a vulnerability adds its value to the damage and a resistance takes its value off (never below
    /// 0), the highest of each when several rows name the type. A row with an exception, or one that names no type of damage (a material), is the GM's: the table offers it as a tick
    /// where damage is dealt, and leaves it out of damage it deals by itself. Default false: lists of types, that halve and double.</summary>
    public bool Flat { get; set; }

    /// <summary>With <see cref="Flat"/>: words a row may use for several types at once, each with its types (<c>physical: [bludgeoning, piercing, slashing]</c>).</summary>
    public Dictionary<string, List<string>> Groups { get; set; } = new();
}

/// <summary>Exhaustion as a level counter kept in a pool, not a timed condition.</summary>
public class ExhaustionRules
{
    /// <summary>The pool key the level is kept in. Default <c>Exhaustion</c>.</summary>
    public string Key { get; set; } = "Exhaustion";
    /// <summary>The highest level; reaching it kills the creature when the system has <c>vitals.down</c>. Default 6.</summary>
    public int MaxLevel { get; set; } = 6;

    /// <summary>The condition name in <see cref="SystemDefinition.Conditions"/> this replaces in the picker.</summary>
    public string? Condition { get; set; } = "Exhaustion";
}

/// <summary>A pool of hit dice: one per level for characters, the stat block's count for creatures.</summary>
public class HitDiceRules
{
    /// <summary>The pool key the remaining dice are kept in; the total is kept under the same key plus <c>_Max</c>. Default
    /// <c>HitDice</c>.</summary>
    public string Key { get; set; } = "HitDice";
    /// <summary>The sheet field whose number is a character's count of hit dice. Default <c>level</c>.</summary>
    public string LevelField { get; set; } = "level";
    /// <summary>The sheet field naming the class whose die a character spends. Default <c>class</c>.</summary>
    public string ClassField { get; set; } = "class";

    /// <summary>Class entry property with the die ("d10").</summary>
    public string DieProperty { get; set; } = "hitDie";

    /// <summary>Creature property with the dice expression ("2d6") that gives count and die.</summary>
    public string? CreatureDiceProperty { get; set; } = "hitDice";

    /// <summary>Required: the attribute whose modifier is added to each die spent (5e: "con").</summary>
    public string Attribute { get; set; } = string.Empty;

    public string MaxKey => Key + "_Max";
}

/// <summary>A rest the table offers (<c>vitals.rests</c>): what it refills, clears and lifts.</summary>
public class RestRule
{
    /// <summary>The rest's name, as the table's button shows it and a slot pool's <c>recoversOn</c> names it ("Long Rest").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Resources refilled to their maximum ("HP").</summary>
    public List<string> Restores { get; set; } = new();

    /// <summary>Resources set to zero ("TempHP").</summary>
    public List<string> Clears { get; set; } = new();

    /// <summary>Hit dice regained: "all", "half" (rounded down, at least one) or "none".</summary>
    public string HitDiceRegain { get; set; } = "none";

    /// <summary>Whether the table offers spending hit dice during this rest.</summary>
    public bool SpendHitDice { get; set; }

    /// <summary>Change to the exhaustion level (-1 for a long rest).</summary>
    public int ExhaustionDelta { get; set; }

    /// <summary>Conditions removed by the rest.</summary>
    public List<string> ClearsConditions { get; set; } = new();
}

/// <summary>
/// The words and hints the AI features take from a system instead of assuming one game (<c>ai:</c> in system.yaml). Every part
/// is optional; a system that says nothing gets neutral wording, so a game with no levels, classes or hit points still reads right.
/// </summary>
public class AiVocabulary
{
    /// <summary>What the game calls a creature with a stat block, singular and lower-case ("monster", "foe"). Null: "creature".</summary>
    public string? Creature { get; set; }

    /// <summary>Plain roles whose stat blocks suit an ordinary person ("guard", "priest"), offered to the model as examples. Null: a neutral few.</summary>
    public List<string> CreatureExamples { get; set; } = new();

    /// <summary>Decisions a character makes on advancing ("subclass", "feats", "spells"), listed for the level-up advice.</summary>
    public List<string> AdvancementChoices { get; set; } = new();

    /// <summary>Numbers that change on advancing ("hit points", "proficiency bonus"), listed for the level-up advice.</summary>
    public List<string> AdvancementChanges { get; set; } = new();

    /// <summary>What a starting value of the primary resource should depend on ("the level, class and constitution"). Null: the sheet as a whole.</summary>
    public string? PrimaryResourceBasis { get; set; }

    /// <summary>How this game's own published books read, for the campaign book's AI edits to take after (docs/BOOK_EXPORT.md 41.4): their
    /// chapters, their furniture (read-aloud boxes, sidebars, stat blocks) and their voice, finishing the sentence "The book should read like
    /// this game's own published books, which are …". Shape and voice only: no book's title, words or trademarks. Null: neutral words.</summary>
    public string? BookShape { get; set; }

    /// <summary>The same for the books the players read (the party edition, docs/BOOK_EXPORT.md 42): a player's guide or a gazetteer, in the
    /// world's voice, with nothing addressed to the GM. Null: neutral words for a players' book, never <see cref="BookShape"/>.</summary>
    public string? PlayerBookShape { get; set; }
}

/// <summary>
/// What kind of world a system's play assumes, in general terms (<c>setting:</c> in system.yaml): genre, tone, the kinds of
/// factions and places it is built for. It is for systems that ship no setting content of their own, or whose rules
/// presume one, so a GM (and the AI features) can homebrew in its spirit. A system without a <see cref="Summary"/> or <see cref="Enemies"/> still
/// loads, with a load problem that says so. Write genre words, never a published setting's
/// names or text: "criminal crews in a haunted industrial city", not the city's name.
/// </summary>
public class SystemSetting
{
    /// <summary>One short paragraph: the world the game is built to be played in.</summary>
    public string? Summary { get; set; }

    /// <summary>Genre words ("heist", "gothic horror", "industrial fantasy").</summary>
    public List<string> Genres { get; set; } = new();

    /// <summary>How play should feel ("grim", "desperate", "darkly funny").</summary>
    public List<string> Tone { get; set; } = new();

    /// <summary>What stories in it tend to be about ("ambition and its cost", "loyalty under pressure").</summary>
    public List<string> Themes { get; set; } = new();

    /// <summary>How advanced the world is ("early industrial: rail, gas light, black powder").</summary>
    public string? Technology { get; set; }

    /// <summary>Magic, psionics, ghosts, gods: what exists beyond the ordinary, and how common it is.</summary>
    public string? Supernatural { get; set; }

    /// <summary>Kinds of factions, never named ones ("criminal gangs", "a decadent nobility", "a magocracy").</summary>
    public List<string> Factions { get; set; } = new();

    /// <summary>Kinds of places ("a crowded port city", "slums along the canals").</summary>
    public List<string> Places { get; set; } = new();

    /// <summary>Kinds of enemies, never named ones ("a constable", "a gang enforcer", "a security drone"): what a homebrew creature of this game may be.</summary>
    public List<string> Enemies { get; set; } = new();

    /// <summary>What play looks like ("a crew takes jobs, then deals with the fallout").</summary>
    public List<string> Play { get; set; } = new();

    /// <summary>What does not belong ("high-tech gadgets", "noble, untroubled heroes").</summary>
    public List<string> Avoid { get; set; } = new();

    /// <summary>Anything else a GM homebrewing for the system should know.</summary>
    public string? Notes { get; set; }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Summary) && string.IsNullOrWhiteSpace(Technology) && string.IsNullOrWhiteSpace(Supernatural)
        && string.IsNullOrWhiteSpace(Notes) && Genres.Count + Tone.Count + Themes.Count + Factions.Count + Places.Count + Enemies.Count + Play.Count + Avoid.Count == 0;
}

/// <summary>A moment the system declares: a named time at which feature counters refill (<c>recovers: [{ on: downtime }]</c>) and
/// the system's <c>events:</c> handler of the same name runs.</summary>
public sealed class MomentDefinition
{
    /// <summary>Required: the moment's name. It may not repeat a rest's name, <c>initiative</c>, <c>dawn</c> or <c>manual</c>, nor
    /// another moment's.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The moment's name as the app shows it; <c>key</c> when empty.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The key of an <c>input</c> value of a sheet kind. Setting that value on the sheet fires the moment.</summary>
    public string? OnSet { get; set; }

    /// <summary><c>party</c> (the default): a time of the table, offered to the whole party on the console and on each sheet. <c>actor</c>: one
    /// creature's own act (a button on its sheet), never on the party bar, and no time a counter refills or a condition drops at. <c>offer</c>: a choice a script
    /// puts to the creature's owner and the GM, in place of what an event just did to it (the handler returns <c>offer: { moment }</c>): its button is on the creature's
    /// table card, and only while that change is still the creature's last. Pressing it undoes the handler's own changes (not the damage that came before), then runs
    /// the <c>events:</c> handler of the same name. It has no button on the sheet, and is no time of the table.</summary>
    public string Scope { get; set; } = "party";

    /// <summary>A condition of the system: the button shows only while it holds on the sheet. Empty: always.</summary>
    public string? While { get; set; }

    /// <summary>A short line shown beside the moment's button on the sheet, for what it does that the engine cannot read from its handler (a
    /// script). Shown through the system's own translations (<c>values</c>).</summary>
    public string? Note { get; set; }

    /// <summary>Whether this moment is one creature's own act (<see cref="Scope"/> is <c>actor</c>).</summary>
    public bool IsActorScoped => string.Equals(Scope, "actor", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this moment is a choice a script offers after an event (<see cref="Scope"/> is <c>offer</c>).</summary>
    public bool IsOffer => string.Equals(Scope, "offer", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One way to spend on a roll already made (<c>rollSpends:</c>): what it is called and what it costs. With <c>add</c> it raises the roll's total and grades it
/// again; without, the roll is made again. Names no game: a system says whether it is a point, a fate token or anything else its sheet tracks.</summary>
public sealed class RollSpendDefinition
{
    /// <summary>Required, unique: the spend's name, which the roll log keeps for a roll made again by it.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The spend's name as the app shows it ("Hero Point reroll"), through the system's own translations; the key when empty.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>What the actor pays. Required.</summary>
    public RollSpendCost? Spend { get; set; }

    /// <summary><c>spent</c>: each point paid adds 1 to the roll's total. The natural die stays as it fell, so adding never makes a critical hit of a roll whose outcomes
    /// read <c>natural</c>. Empty: the roll is made again instead.</summary>
    public string? Add { get; set; }

    /// <summary>For a roll made again: <c>new</c> (the default), the second roll stands, whatever it comes to; <c>higher</c>, the higher total of the two stands.</summary>
    public string Keep { get; set; } = "new";

    /// <summary>Whether the higher of the two rolls stands (<see cref="Keep"/> is <c>higher</c>).</summary>
    [NotInYaml]
    public bool KeepsHigher => string.Equals(Keep, "higher", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether it adds to the roll (<see cref="Add"/>) rather than making it again.</summary>
    [NotInYaml]
    public bool Adds => !string.IsNullOrWhiteSpace(Add);
}

/// <summary><c>{ track: heroPoints, by: 1 }</c>: a numeric track of a sheet kind, and how much of it is taken. Refused when the track holds less.</summary>
public sealed class RollSpendCost
{
    /// <summary>Required: the key of a numeric track on a sheet kind of the system.</summary>
    public string Track { get; set; } = string.Empty;

    /// <summary>How much to take: a whole number of at least 1 (the default), or <c>ask</c>: the player picks how much, with <c>add: spent</c>.</summary>
    public string By { get; set; } = "1";

    /// <summary>Whether the player picks the amount (<see cref="By"/> is <c>ask</c>).</summary>
    [NotInYaml]
    public bool Asks => string.Equals(By, "ask", StringComparison.OrdinalIgnoreCase);

    /// <summary>The amount taken; the least one can take when the player picks (1), and 0 when <see cref="By"/> is no whole number.</summary>
    [NotInYaml]
    public int Amount => Asks ? 1 : int.TryParse(By, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var by) ? by : 0;
}

/// <summary>
/// A whole game system described as data (<c>system.yaml</c>). This is what lets a homebrew system
/// exist without compiling a plugin: attributes, resources, the actor sheet, the content types its
/// packs may contain, conditions, and the licence the rules text is under.
/// </summary>
public class SystemDefinition
{
    /// <summary>Required: the system's key, lower-case letters, digits, <c>-</c> or <c>_</c>, starting with a letter or digit.
    /// Campaigns and packs name the system by it, so it should not change.</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>Required: the system's name as the app shows it.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>A paragraph about the system, shown on the About page.</summary>
    public string? Description { get; set; }
    /// <summary>The system's version. A campaign records the version it plays under and says when it changes. Default
    /// <c>1.0.0</c>.</summary>
    public string Version { get; set; } = "1.0.0";

    /// <summary>What the system may call itself in relation to a trademarked product, e.g. "5E compatible".</summary>
    public string? Compatibility { get; set; }

    /// <summary>The licence the system's rules text is under, shown with its attribution on the About page. None: no licence is
    /// shown.</summary>
    public LicenseInfo? License { get; set; }

    /// <summary>The attributes every actor has (ability scores, characteristics), in the order the sheet shows them.</summary>
    public List<AttributeDefinition> Attributes { get; set; } = new();
    /// <summary>The pools every actor has (hit points, mana). The one marked <c>isPrimary</c>, else the first, is the one
    /// damage and healing reach.</summary>
    public List<ResourceDefinition> Resources { get; set; } = new();

    /// <summary>Extra sheet fields beyond attributes and resources (level, class, alignment, speed...).</summary>
    public List<FieldDefinition> ActorFields { get; set; } = new();

    /// <summary>Which of the <see cref="ActorFields"/> the app reads for what, outside the rules engine.</summary>
    public FieldRoles FieldRoles { get; set; } = new();

    /// <summary>The kinds of content the system's packs may carry (class, spell, monster), each with its own fields and pack
    /// folder.</summary>
    public List<ContentTypeDefinition> EntityTypes { get; set; } = new();

    /// <summary>Condition names the combat console offers in its picker.</summary>
    public List<string> Conditions { get; set; } = new();

    /// <summary>Spell effects (Bless, Bane, Guided): names the table can put on a creature beside the <see cref="Conditions"/>, with
    /// what they do in <see cref="ConditionEffects"/>. Translated like a condition (<c>conditions</c> of a translation file).</summary>
    public List<string> Effects { get; set; } = new();

    /// <summary>The dice the table rolls for initiative, and how initiative ties are broken.</summary>
    public DiceConventions Dice { get; set; } = new();

    /// <summary>How the system's own words are put to AI models, so prompts carry no assumptions about any one game.</summary>
    public AiVocabulary Ai { get; set; } = new();

    /// <summary>The kind of world play assumes, in general terms. Null: none (the campaign's own description is the world).</summary>
    public SystemSetting? Setting { get; set; }

    /// <summary>Table rules for hit points, death, damage types, exhaustion, hit dice and rests. Null: none.</summary>
    public VitalsRules? Vitals { get; set; }

    /// <summary>Character-sheet rules (attribute generation, pick constraints, lists, derived
    /// fields). Null means "no rules": any value goes, which is what a loose homebrew wants.</summary>
    public SheetRules? SheetRules { get; set; }

    // ---- The primitives (docs/SYSTEM_IMPLEMENTATION_OVERHAUL.md, section 3); see SheetKinds.cs ----

    /// <summary>The kinds of sheet the system has, each with its own values, modifiers, lists and keyed lists. Empty for a
    /// system that only has <see cref="SheetRules"/>.</summary>
    public List<SheetKindDefinition> SheetKinds { get; set; } = new();

    /// <summary>The sheet's layout for a system with no <see cref="SheetKinds"/> (each kind has its own). Empty: the host's
    /// built-in widgets, in the order the sheet has always had them (Codex.Rules.SheetLayout).</summary>
    public List<LayoutSection> Layout { get; set; } = new();

    /// <summary>The steps that build a new player character, in order, for a system with no <see cref="SheetKinds"/> (each kind has its own).
    /// Each is a section with a <c>hint</c>, made of the sheet's own widgets, so the rules that limit a pick on the sheet limit it here; the
    /// host adds the review at the end. Empty: the steps are worked out from the <c>sheetRules</c>, and a system without those has no guided creation (Codex.Rules.CharacterCreation).</summary>
    public List<LayoutSection> Creation { get; set; } = new();

    /// <summary>State the campaign owns rather than a sheet: clocks and tables (faction status, a party treasure). Null: none.
    /// The state itself is the campaign's (Codex.Rules.CampaignObjects).</summary>
    public CampaignObjectsDefinition? Campaign { get; set; }

    /// <summary>How bonuses of one type combine on one target.</summary>
    public ModifierTypesDefinition ModifierTypes { get; set; } = new();

    /// <summary>Named per-level formulas (<c>bab.good: "level"</c>), read by <c>progression(name, level)</c>.</summary>
    public Dictionary<string, string> Progressions { get; set; } = new();

    /// <summary>Named functions, callable from any formula by name.</summary>
    public Dictionary<string, FunctionDefinition> Functions { get; set; } = new();

    /// <summary>Checks this system adds to the consistency checker (docs/WORLD_BUILDER.md, 9): rules over the sheet's own keys (<c>rule</c>), or
    /// compiled code (<c>type</c>), each with a severity and a message. They run beside the app's own checks, are listed to the game master and the
    /// model with the others, and cannot break the run. See <see cref="IssueCheckDefinition"/>.</summary>
    public List<IssueCheckDefinition> IssueChecks { get; set; } = new();

    /// <summary>Widgets a DLL supplies (<c>{ type: "Acme.Street.Implants, Acme.Street" }</c>), placed by name in a layout like
    /// the host's own (<c>{ widget: implants }</c>).</summary>
    public Dictionary<string, WidgetDefinition> Widgets { get; set; } = new();

    /// <summary>What a condition or a spell effect does while it holds, by its name in <see cref="Conditions"/> or <see cref="Effects"/>.</summary>
    public Dictionary<string, ConditionEffectDefinition> ConditionEffects { get; set; } = new();

    /// <summary>The conditions a campaign wrote itself (docs/CAMPAIGN_CONDITIONS_DESIGN.md): empty as loaded, filled only on a copy made by
    /// <see cref="WithCampaignConditions"/>. Each one's effect is in <see cref="ConditionEffects"/> under its name, like a book condition's;
    /// this list says which names are the campaign's, and what else the condition is (its entry, its text, its default ending).
    /// <see cref="Conditions"/> and <see cref="Effects"/> stay the book's lists.</summary>
    [NotInYaml]
    public List<CampaignConditionDefinition> CampaignConditions { get; set; } = new();

    /// <summary>The campaign's own condition of this name (without regard to case), or null: the one place a name is looked up among <see cref="CampaignConditions"/>.</summary>
    public CampaignConditionDefinition? FindCampaignCondition(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : CampaignConditions.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the system says about hazards beyond the type's own fields: how hard a hazard of each level is. Absent on a system with no hazard type.</summary>
    public HazardRules? Hazards { get; set; }

    /// <summary>What the system says about encounters: how hard a lineup is for the party. Absent: the encounter builder shows no difficulty readout.</summary>
    public EncounterRules? Encounters { get; set; }

    /// <summary>Named rolls with inputs and outcomes (see Rolls.cs).</summary>
    public List<RollDefinition> Rolls { get; set; } = new();

    /// <summary>The system's own moments (<c>downtime</c>, <c>loadChosen</c>): named times at which counters refill and an
    /// <c>events:</c> handler of the same name runs. Rests (<c>vitals.rests</c>), <c>initiative</c> and <c>dawn</c> are moments
    /// too and need no declaring.</summary>
    public List<MomentDefinition> Moments { get; set; } = new();

    /// <summary>Places a blow can land (<c>{ key: head, label: Head }</c>). The table's damage input offers them, and the <c>damage</c> and
    /// <c>damaged</c> events carry the one chosen as <c>ev.location</c>. The first is where a blow lands when nobody says. Empty: the table does not ask,
    /// and the events carry none.</summary>
    public List<DamageLocationDefinition> DamageLocations { get; set; } = new();

    /// <summary>The key of the declared location a blow lands on: the one named (without regard to case), else the first; null when the system declares none.</summary>
    public string? DamageLocationOf(string? named) =>
        (DamageLocations.Find(l => string.Equals(l.Key, named, StringComparison.OrdinalIgnoreCase)) ?? DamageLocations.FirstOrDefault())?.Key;

    /// <summary>Ways to spend on a roll already made: <c>{ key, label, spend: { track, by }, add, keep }</c> adds to it, or makes it again. The table offers each on a roll
    /// an actor made with a check die, to the actor's owner and the GM, while the actor can pay. A roll is made again once, and a second roll is never made again.</summary>
    public List<RollSpendDefinition> RollSpends { get; set; } = new();

    /// <summary>Event handlers by event name (<c>damage</c>, <c>turnStart</c>, <c>rolled</c>): <c>{ builtin: name, ...options }</c>,
    /// <c>{ script: file#export }</c>, or a list of <c>{ when, intents }</c> lines. <c>damaged</c> and <c>healed</c> are raised after the table's own
    /// damage and healing, with what the vitals rules did (<c>dealt</c>, <c>before</c>, <c>after</c>, <c>max</c>); <c>damage</c> and <c>heal</c> replace
    /// that built-in path. <c>rolled</c> is raised after an actor's attack, save, check or death save was graded, never for a secret roll: <c>kind</c> (<c>attack</c>, <c>save</c>,
    /// <c>check</c>, <c>deathSave</c>, or the key of a named roll), <c>name</c>, <c>total</c>, <c>natural</c>, <c>dc</c>, <c>outcome</c>, <c>passed</c>, <c>again</c> (the roll was made
    /// again), <c>changedThisTurn</c> (an earlier roll of the same turn already changed this sheet this way) and <c>inputs</c> (a named roll's inputs by key, defaults included). Spending on the roll takes back what the event gave, and
    /// raises it for the new result. A script handler's <c>about</c> says in a sentence or two what the script does, for the World Builder's AI: give it whenever the script changes a sheet. Read as YAML gives it, and parsed by
    /// Codex.Rules.SheetEvents, since a handler is written in either shape.</summary>
    public Dictionary<string, object> Events { get; set; } = new();

    /// <summary>Translations by language tag ("ru"), filled by the loader from <c>system.&lt;locale&gt;.yaml</c> files.</summary>
    [NotInYaml]
    public Dictionary<string, SystemTranslation> Translations { get; set; } = new();

    private readonly Dictionary<string, string> _scripts = new(System.StringComparer.Ordinal);

    /// <summary>The system's script files (overhaul step 8) by file name (<c>rules.js</c>), as the loader read them from the
    /// system's folder: the sources of <c>{ script: rules.js#export }</c>. Not part of system.yaml; a localized copy shares
    /// them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string> Scripts => _scripts;

    /// <summary>Adds a script file's source, under the name <c>{ script: file#export }</c> uses.</summary>
    public void AddScript(string file, string source) => _scripts[file] = source;

    /// <summary>The script references (<c>rules.js#onTurnStart</c>) the loader left out because the server has scripts turned off: an event
    /// handler that was one has none now, and a function that was one gives 0. Empty for a system that runs its scripts. Not part of system.yaml.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> ScriptsLeftOut { get; private set; } = System.Array.Empty<string>();

    /// <summary>Records what the loader left out (<see cref="ScriptsLeftOut"/>).</summary>
    public void SetScriptsLeftOut(IReadOnlyList<string> references) => ScriptsLeftOut = references;

    /// <summary>Whether the scripts abilities carry (<c>script</c> on a feature of a homebrew entry) run: false when the server has scripts turned off.
    /// Not part of system.yaml; a localized copy shares it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AbilityScriptsOff { get; private set; }

    /// <summary>Turns the scripts abilities carry off (<see cref="AbilityScriptsOff"/>): the loader's, on a server with scripts turned off.</summary>
    public void TurnAbilityScriptsOff() => AbilityScriptsOff = true;

    private readonly Dictionary<string, CompiledSupplier> _compiled = new(System.StringComparer.Ordinal);

    /// <summary>The compiled types the system names (overhaul step 9), by the name system.yaml gives (<c>"Acme.Street.HitPoints,
    /// Acme.Street"</c>), as the loader found them in the DLLs beside system.yaml: each an instance, or why there is none. Not part
    /// of system.yaml; a localized copy shares them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, CompiledSupplier> Compiled => _compiled;

    /// <summary>Adds what a compiled type name came to.</summary>
    public void AddCompiled(string typeName, CompiledSupplier supplier) => _compiled[typeName] = supplier;

    /// <summary>The version and file hashes the loader found (overhaul step 10), or null for a definition that was only parsed.
    /// Not part of system.yaml; a localized copy shares it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SystemFingerprint? Fingerprint => _fingerprint;

    private SystemFingerprint? _fingerprint;

    /// <summary>Sets what <see cref="Fingerprint"/> gives: the loader's, once it has read every file.</summary>
    public void SetFingerprint(SystemFingerprint fingerprint) => _fingerprint = fingerprint;

    // Not readonly: a copy made by WithCampaignConditions gets a cache of its own (a shallow copy would hand back the book-only translation).
    private System.Collections.Concurrent.ConcurrentDictionary<string, SystemDefinition> _localized = new();
    private SystemDefinition? _canonical;

    /// <summary>
    /// A shallow copy with <paramref name="conditions"/> added as the campaign's own: a <b>new</b> <see cref="ConditionEffects"/> dictionary (the book's
    /// entries shared, each campaign condition added under its name), a new <see cref="CampaignConditions"/> list, and a fresh cache of
    /// <see cref="Localize"/>d copies, so <c>Localize</c> of the copy holds the campaign's conditions. A condition already in the campaign list with the
    /// same <see cref="CampaignConditionDefinition.EntryId"/> is replaced. Nothing of this definition is changed. Call it on the canonical definition:
    /// the copy keeps the original's <c>_canonical</c> link, so called on the canonical definition the copy is its own <see cref="Canonical"/> (the merged
    /// one), and called on a localized copy its <see cref="Canonical"/> is still that copy's book-only original.
    /// </summary>
    public SystemDefinition WithCampaignConditions(IEnumerable<(CampaignConditionDefinition Definition, ConditionEffectDefinition Effect)> conditions)
    {
        var added = conditions.ToList();
        var replaced = new HashSet<string>(added.Select(a => a.Definition.EntryId), System.StringComparer.Ordinal);
        var copy = (SystemDefinition)MemberwiseClone();
        copy._localized = new();
        copy.CampaignConditions = CampaignConditions.Where(c => !replaced.Contains(c.EntryId)).Concat(added.Select(a => a.Definition)).ToList();
        var effects = new Dictionary<string, ConditionEffectDefinition>(ConditionEffects, ConditionEffects.Comparer);
        foreach (var gone in CampaignConditions.Where(c => replaced.Contains(c.EntryId))) effects.Remove(gone.Name);
        foreach (var (definition, effect) in added) effects[definition.Name] = effect;
        copy.ConditionEffects = effects;
        return copy;
    }

    /// <summary>The definition as system.yaml wrote it: this one, or the original a localized copy was made from. Prompts for AI
    /// models and images take their wording from here, so they stay in one language whatever the reader's.</summary>
    public SystemDefinition Canonical => _canonical ?? this;

    private static string LanguageOf(string? culture)
    {
        var language = (culture ?? "").Trim().Split('-', '_')[0].ToLowerInvariant();
        return language switch { "en" => "", "iw" => "he", _ => language };
    }

    private SystemTranslation? TranslationFor(string? culture) =>
        Translations.TryGetValue(LanguageOf(culture), out var t) ? t : null;

    /// <summary>
    /// A copy whose labels, descriptions and categories are shown in <paramref name="culture"/>; the original when the system
    /// has no translation for it. Keys, field types, options and every rule are untouched, so the copy is for display only:
    /// run the rules engine on the original.
    /// </summary>
    public SystemDefinition Localize(string? culture)
    {
        var language = LanguageOf(culture);
        if (language.Length == 0 || !Translations.TryGetValue(language, out var t)) return this;
        return _localized.GetOrAdd(language, _ => Apply(t));
    }

    /// <summary>The text to show for a dropdown/tag value such as "Evocation"; the value itself when untranslated.</summary>
    public string DisplayOption(string? culture, string fieldKey, string value)
    {
        var t = TranslationFor(culture);
        if (t == null) return value;
        foreach (var fields in new[] { t.ActorFields }.Concat(t.EntityTypes.Values.Select(x => x.Fields)))
        {
            if (fields.TryGetValue(fieldKey, out var f) && f.Options.TryGetValue(value, out var shown)) return shown;
        }

        return Lookup(t.Values, value) ?? value;
    }

    /// <summary>The text to show for a condition name ("Poisoned"); the name itself when untranslated.</summary>
    public string DisplayCondition(string? culture, string condition) =>
        TranslationFor(culture) is { } t ? Lookup(t.Conditions, condition) ?? condition : condition;

    /// <summary>The reverse of <see cref="DisplayOption"/>: the stored value whose translation is <paramref name="shown"/>
    /// ("Воплощение" -> "Evocation"), or <paramref name="shown"/> itself when no translation matches. For text written in the
    /// reader's language (an AI draft) that has to be stored the way the rules compare it.</summary>
    public string CanonicalOption(string? culture, string fieldKey, string shown)
    {
        var t = TranslationFor(culture);
        if (t == null) return shown;
        foreach (var fields in new[] { t.ActorFields }.Concat(t.EntityTypes.Values.Select(x => x.Fields)))
        {
            if (fields.TryGetValue(fieldKey, out var f) && ReverseLookup(f.Options, shown) is { } stored) return stored;
        }

        return ReverseLookup(t.Values, shown) ?? ReverseLookup(t.Conditions, shown) ?? shown;
    }

    private static string? ReverseLookup(Dictionary<string, string> map, string shown)
    {
        foreach (var (k, v) in map)
        {
            if (string.Equals(v, shown, System.StringComparison.CurrentCultureIgnoreCase)) return k;
        }

        return null;
    }

    // Stored values and the translation's keys differ in case ("poisoned" typed at the table, "fire" vs "Fire").
    private static string? Lookup(Dictionary<string, string> map, string key)
    {
        if (map.TryGetValue(key, out var hit)) return hit;
        foreach (var (k, v) in map)
        {
            if (string.Equals(k, key, System.StringComparison.OrdinalIgnoreCase)) return v;
        }

        return null;
    }

    private SystemDefinition Apply(SystemTranslation t)
    {
        FieldDefinition Field(FieldDefinition f, LabelTranslation? x) => new()
        {
            Key = f.Key,
            Label = x?.Label ?? f.Label,
            Type = f.Type,
            Description = x?.Description ?? f.Description,
            Options = f.Options,
            DefaultValue = f.DefaultValue,
            IsRequired = f.IsRequired,
            TargetEntityType = f.TargetEntityType,
            Multiple = f.Multiple,
            CountFrom = f.CountFrom,
            Category = x?.Category ?? (f.Category != null && t.Categories.TryGetValue(f.Category, out var group) ? group : f.Category),
            Min = f.Min,
            Max = f.Max,
            // A translated label with no short form or unit of its own is shown whole and bare, not with the English "AC" or "ft".
            Abbreviation = x?.Abbreviation ?? (x?.Label == null ? f.Abbreviation : null),
            Unit = x?.Unit ?? (x?.Label == null ? f.Unit : null),
            OptionLabels = OptionLabelsFor(t, x),
            SkillKeys = f.SkillKeys,
            ValueLabels = ValueLabelsFor(f, x),
            Columns = f.Columns?.Select(c => Field(c, x == null ? null : Find(x.Columns, c.Key))).ToList()
        };

        static LabelTranslation? Find(Dictionary<string, LabelTranslation> map, string key) =>
            map.TryGetValue(key, out var hit) ? hit : null;

        var copy = (SystemDefinition)MemberwiseClone();
        copy._canonical = Canonical;
        copy.Name = t.Name ?? Name;
        copy.Description = t.Description ?? Description;
        copy.Compatibility = t.Compatibility ?? Compatibility;
        // A translated setting replaces the whole block: its parts read as one text, so they are not mixed across languages.
        copy.Setting = t.Setting ?? Setting;
        copy.Attributes = Attributes.Select(a => new AttributeDefinition
        {
            Key = a.Key, Default = a.Default, Min = a.Min, Max = a.Max, Modifier = a.Modifier,
            Label = Find(t.Attributes, a.Key)?.Label ?? a.Label,
            Abbreviation = Find(t.Attributes, a.Key)?.Abbreviation ?? a.Abbreviation,
            CanonicalLabel = a.CanonicalLabel ?? a.Label,
            CanonicalAbbreviation = a.CanonicalAbbreviation ?? a.Abbreviation,
            Save = a.Save == null ? null : Find(t.Attributes, a.Key)?.Save ?? a.Save
        }).ToList();
        copy.Resources = Resources.Select(r => new ResourceDefinition
        {
            Key = r.Key, MaxKey = r.MaxKey, Default = r.Default, IsPrimary = r.IsPrimary,
            Label = Find(t.Resources, r.Key)?.Label ?? r.Label,
            // As for a field: a translated label with no short form of its own is shown whole, not with the English "HP".
            Abbreviation = Find(t.Resources, r.Key) is { } shown ? shown.Abbreviation ?? (shown.Label == null ? r.Abbreviation : null) : r.Abbreviation
        }).ToList();
        copy.ActorFields = ActorFields.Select(f => Field(f, Find(t.ActorFields, f.Key))).ToList();
        copy.EntityTypes = EntityTypes.Select(e =>
        {
            t.EntityTypes.TryGetValue(e.Type, out var et);
            return new ContentTypeDefinition
            {
                Type = e.Type, Folder = e.Folder, Icon = e.Icon,
                Label = et?.Label ?? e.Label,
                PluralLabel = et?.PluralLabel ?? e.PluralLabel,
                Description = et?.Description ?? e.Description,
                Fields = e.Fields.Select(f => Field(f, et == null ? null : Find(et.Fields, f.Key))).ToList(),
                SummaryFields = e.SummaryFields, FilterFields = e.FilterFields, ActorBlueprint = e.ActorBlueprint,
                HitPointsProperty = e.HitPointsProperty, PrintedSkills = e.PrintedSkills, PrintedSaves = e.PrintedSaves, AttributeProperties = e.AttributeProperties, AttributesAreModifiers = e.AttributesAreModifiers, PlayerFacing = e.PlayerFacing, Hazard = e.Hazard,
                CampaignConditions = e.CampaignConditions
            };
        }).ToList();
        copy.Moments = Moments.Select(m => new MomentDefinition { Key = m.Key, OnSet = m.OnSet, Scope = m.Scope, While = m.While, Note = m.Note, Label = t.Moments.TryGetValue(m.Key, out var shown) ? shown : m.Label }).ToList();
        copy.DamageLocations = DamageLocations.Select(l => new DamageLocationDefinition { Key = l.Key, Label = t.DamageLocations.TryGetValue(l.Key, out var shown) ? shown : l.Label }).ToList();
        copy.SheetRules = SheetRules == null ? null : ApplyRuleLabels(SheetRules, t.SheetRules, t.Categories);
        copy.LabelSkillKeys();
        if (Encounters?.Difficulty != null)
        {
            copy.Encounters = Copy(Encounters);
            copy.Encounters.Difficulty = ApplyDifficultyLabels(Encounters.Difficulty, t.Encounters.Difficulty);
        }
        copy.Translations = Translations;
        copy.ConditionLabels = new Dictionary<string, string>(t.Conditions);
        // The states the vitals rules set (Dead, Stable, Concentrating) are worded among the plain values, but shown wherever a condition is.
        foreach (var state in new[] { Vitals?.Down?.DeadCondition, Vitals?.Down?.StableCondition, Vitals?.Concentration?.Condition })
        {
            if (state != null && t.Values.TryGetValue(state, out var shown)) copy.ConditionLabels.TryAdd(state, shown);
        }
        copy.CategoryLabels = new Dictionary<string, string>(t.Categories);
        copy.MessageLabels = new Dictionary<string, string>(t.SheetRules.Messages);
        copy.MaxSuffix = t.MaxSuffix;
        copy.ValueLabels = new Dictionary<string, string>(t.Values);
        return copy;
    }

    private static readonly System.Reflection.MethodInfo ShallowCopy =
        typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    private static T Copy<T>(T value) where T : class => (T)ShallowCopy.Invoke(value, null)!;

    private static string? Group(Dictionary<string, string> categories, string? category) =>
        category != null && categories.TryGetValue(category, out var shown) && !string.IsNullOrWhiteSpace(shown) ? shown : category;

    private static string Pick(Dictionary<string, string> map, string key, string original) =>
        map.TryGetValue(key, out var shown) && !string.IsNullOrWhiteSpace(shown) ? shown : original;

    /// <summary>The readout with its band labels and unit worded in the reader's language. A copy: the original, which the rules read, is untouched; keys, budgets and values are shared.</summary>
    private static DifficultyRules ApplyDifficultyLabels(DifficultyRules rules, DifficultyTranslation t)
    {
        var copy = Copy(rules);
        copy.Bands = rules.Bands.Select(b => { var band = Copy(b); band.Label = Pick(t.Bands, b.Key, b.Label); return band; }).ToList();
        copy.Unit = string.IsNullOrWhiteSpace(t.Unit) ? rules.Unit : t.Unit;
        copy.Note = string.IsNullOrWhiteSpace(t.Note) ? rules.Note : t.Note;
        return copy;
    }

    /// <summary>The rules with their labels translated. Only the label-bearing objects on the way down are copied; every
    /// formula, condition and key is shared with the original.</summary>
    private static SheetRules ApplyRuleLabels(SheetRules rules, SheetRulesTranslation t, Dictionary<string, string> categories)
    {
        var copy = Copy(rules);
        copy.Derived = rules.Derived.Select(d => { var c = Copy(d); c.Label = Pick(t.Derived, d.Key, d.Label); if (d.Description != null) c.Description = Pick(t.DerivedDescriptions, d.Key, d.Description); c.Category = Group(categories, d.Category); return c; }).ToList();
        copy.Lists = rules.Lists.Select(l =>
        {
            var c = Copy(l);
            c.Label = Pick(t.Lists, l.Key, l.Label);
            if (l.Description != null) c.Description = Pick(t.ListDescriptions, l.Key, l.Description);
            c.Category = Group(categories, l.Category);
            return c;
        }).ToList();
        if (rules.Attributes != null)
        {
            copy.Attributes = Copy(rules.Attributes);
            if (rules.Attributes.Bonuses != null)
            {
                copy.Attributes.Bonuses = Copy(rules.Attributes.Bonuses);
                copy.Attributes.Bonuses.Label = t.BonusesLabel ?? rules.Attributes.Bonuses.Label;
            }

            if (rules.Attributes.Boosts != null)
            {
                copy.Attributes.Boosts = Copy(rules.Attributes.Boosts);
                copy.Attributes.Boosts.Label = t.BoostsLabel ?? rules.Attributes.Boosts.Label;
                copy.Attributes.Boosts.Sources = rules.Attributes.Boosts.Sources.Select(s => { var c = Copy(s); c.Label = Pick(t.BoostSources, s.Key, s.Label); return c; }).ToList();
            }

            if (rules.Attributes.Increases != null)
            {
                copy.Attributes.Increases = Copy(rules.Attributes.Increases);
                copy.Attributes.Increases.Label = t.IncreasesLabel ?? rules.Attributes.Increases.Label;
            }
        }
        copy.SlotPools = rules.SlotPools.Select(p => { var c = Copy(p); c.Label = Pick(t.SlotPools, p.Key, p.Label); return c; }).ToList();
        if (rules.Inventory != null)
        {
            copy.Inventory = Copy(rules.Inventory);
            copy.Inventory.Label = t.InventoryLabel ?? rules.Inventory.Label;
        }
        if (rules.Multiclass != null)
        {
            copy.Multiclass = Copy(rules.Multiclass);
            copy.Multiclass.Label = t.MulticlassLabel ?? rules.Multiclass.Label;
        }
        if (rules.Skills != null)
        {
            var skills = Copy(rules.Skills);
            skills.Label = t.SkillsLabel ?? rules.Skills.Label;
            skills.List = rules.Skills.List.Select(s => { var c = Copy(s); c.CanonicalLabel = s.CanonicalLabel ?? s.Label; c.Label = Pick(t.Skills, s.Key, s.Label); return c; }).ToList();
            skills.Passives = rules.Skills.Passives.Select(p => { var c = Copy(p); c.Label = Pick(t.Passives, p.Key, p.Label); return c; }).ToList();
            skills.Open = rules.Skills.Open.Select(o =>
            {
                var c = Copy(o);
                c.CanonicalLabel = o.CanonicalLabel ?? o.Label;
                c.Label = Pick(t.OpenSkillLabels, o.Key, o.Label);
                c.Format = t.OpenSkills.TryGetValue(o.Key, out var format) && !string.IsNullOrWhiteSpace(format) ? format : o.Format;
                return c;
            }).ToList();
            // Rank labels: the ranks written out (the two defaults too, so they can be worded in this language) with their labels translated.
            if (t.Ranks.Count > 0)
            {
                RankDefinition Rank(RankDefinition r) { var c = Copy(r); c.Label = Pick(t.Ranks, r.Key, r.Label); return c; }
                skills.Ranks = rules.Skills.SkillRanks().Select(Rank).ToList();
                skills.Saves = new SaveRules { Ranks = rules.Skills.SaveRanks().Select(Rank).ToList() };
            }
            copy.Skills = skills;
        }
        if (rules.Progression != null)
        {
            var progression = Copy(rules.Progression);
            progression.Slots = rules.Progression.Slots.Select(s => { var c = Copy(s); c.Label = Pick(t.Slots, s.Key, s.Label); return c; }).ToList();
            copy.Progression = progression;
        }
        // The general lists' own ranks, worded the same way (a list that takes the skills' ranks gets them translated through copy.Skills). The lists' labels stay as written.
        if (t.Ranks.Count > 0 && rules.Ranked.Any(l => l.Ranks.Count > 0))
        {
            copy.Ranked = rules.Ranked.Select(l =>
            {
                if (l.Ranks.Count == 0) return l;
                var c = Copy(l);
                c.Ranks = l.Ranks.Select(r => { var rank = Copy(r); rank.Label = Pick(t.Ranks, r.Key, r.Label); return rank; }).ToList();
                return c;
            }).ToList();
        }
        // The label of a pick among an entry's rows (a feature source's choose), by the choice's id.
        if (t.Choices.Count > 0)
        {
            copy.Features = rules.Features.Select(f =>
            {
                if (f.Choose is not { Id.Length: > 0 } choose || !t.Choices.TryGetValue(choose.Id, out var shown) || string.IsNullOrWhiteSpace(shown)) return f;
                var source = Copy(f);
                source.Choose = Copy(choose);
                source.Choose.Label = shown;
                return source;
            }).ToList();
        }
        return copy;
    }

    /// <summary>The field's named values, each replaced whole by the translation's when it words that value.</summary>
    private static Dictionary<string, ValueLabel>? ValueLabelsFor(FieldDefinition field, LabelTranslation? translated)
    {
        if (field.ValueLabels == null) return null;
        var labels = new Dictionary<string, ValueLabel>(field.ValueLabels);
        if (translated != null)
        {
            foreach (var (value, shown) in translated.ValueLabels)
            {
                if (labels.ContainsKey(value) && !string.IsNullOrWhiteSpace(shown.Label)) labels[value] = shown;
            }
        }

        return labels;
    }

    /// <summary>Words the values of the fields that hold skill keys (<see cref="FieldDefinition.SkillKeys"/>) by the skills' labels.</summary>
    public void LabelSkillKeys()
    {
        if (SheetRules?.Skills?.List is not { Count: > 0 } skills) return;
        foreach (var field in EntityTypes.SelectMany(e => e.Fields).Where(f => f.SkillKeys))
        {
            field.OptionLabels = new Dictionary<string, string>(field.OptionLabels ?? new());
            foreach (var skill in skills) field.OptionLabels[skill.Key] = skill.Label;
        }
    }

    /// <summary>The conditions, then the shared values, then this field's own options, so a field can word a value differently.</summary>
    private static Dictionary<string, string>? OptionLabelsFor(SystemTranslation t, LabelTranslation? field)
    {
        if (t.Values.Count == 0 && t.Conditions.Count == 0 && (field == null || field.Options.Count == 0)) return null;
        var labels = new Dictionary<string, string>(t.Conditions);
        foreach (var (value, shown) in t.Values) labels[value] = shown;
        if (field != null) foreach (var (value, shown) in field.Options) labels[value] = shown;
        return labels;
    }

    /// <summary>Set on a localized copy: condition name as the rules know it -> name to show.</summary>
    [NotInYaml]
    public Dictionary<string, string>? ConditionLabels { get; set; }

    /// <summary>Set on a localized copy: shared word (a rest, a damage type, a school) as the rules know it -> text to show.</summary>
    [NotInYaml]
    public Dictionary<string, string>? ValueLabels { get; set; }

    /// <summary>Set on a localized copy: group heading as the system names it ("Combat") -> heading to show.</summary>
    [NotInYaml]
    public Dictionary<string, string>? CategoryLabels { get; set; }

    /// <summary>Set on a localized copy: rule-condition message as system.yaml words it -> text to show.</summary>
    [NotInYaml]
    public Dictionary<string, string>? MessageLabels { get; set; }

    /// <summary>Set on a localized copy: the word after a resource's label in its maximum field ("(max)").</summary>
    [NotInYaml]
    public string? MaxSuffix { get; set; }

    /// <summary>The heading to show for a group of fields; the name itself when this copy has no translation.</summary>
    public string DisplayCategory(string category) =>
        CategoryLabels != null && CategoryLabels.TryGetValue(category, out var shown) && !string.IsNullOrWhiteSpace(shown) ? shown : category;

    /// <summary>The text to show for a rule condition's message; the message itself when untranslated.</summary>
    public string DisplayRuleMessage(string message) =>
        MessageLabels != null && MessageLabels.TryGetValue(message, out var shown) && !string.IsNullOrWhiteSpace(shown) ? shown : message;

    /// <summary>The text to show for one of the system's own words ("Long Rest"); the word itself when this copy has no translation.</summary>
    public string DisplayValue(string value) =>
        ValueLabels != null && Lookup(ValueLabels, value) is { } shown ? shown : value;

    /// <summary>The name to show for a condition ("Poisoned"); the name itself when this copy has no translation for it.</summary>
    public string DisplayCondition(string condition) =>
        ConditionLabels != null && ConditionLabels.TryGetValue(condition, out var shown) ? shown : condition;

    public ContentTypeDefinition? FindType(string typeOrFolder)
    {
        foreach (var type in EntityTypes)
        {
            if (string.Equals(type.Type, typeOrFolder, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(type.FolderOrType, typeOrFolder, System.StringComparison.OrdinalIgnoreCase))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>The pool that holds <paramref name="key"/>'s maximum: the resource's own <c>maxKey</c>, else "{key}_Max".
    /// Every rule that clamps or refills a pool asks here, so a homebrew <c>{ key: Wounds, maxKey: WoundCap }</c> is capped
    /// the same way by damage, healing, slots and rests (R9).</summary>
    public string MaxKeyOf(string key) => Resources.Find(r => r.Key == key)?.MaxKey ?? key + "_Max";

    // The table's keys when a system leaves them out, or when there is no system. The runtime's rules and the table's
    // console both ask here, so the two never disagree about which pool is the creature's life.

    /// <summary>The primary pool's key, "HP" when the system has no resources.</summary>
    public static string PrimaryKeyOf(SystemDefinition? system) => system?.PrimaryResource?.Key ?? "HP";

    /// <summary>What a table badge calls the primary pool: its abbreviation, else its label, else its key ("HP" when the system has no resources).</summary>
    public static string PrimaryShortNameOf(SystemDefinition? system) =>
        system?.PrimaryResource is { } primary
            ? !string.IsNullOrWhiteSpace(primary.Abbreviation) ? primary.Abbreviation : !string.IsNullOrWhiteSpace(primary.Label) ? primary.Label : primary.Key
            : "HP";

    /// <summary>Whether the system has a life track at all: a primary resource, or no sheet kinds to say otherwise (a system
    /// with no resources keeps the default "HP"). A kind-based system that declares no resource, like Blades in the Dark, has
    /// no hit points, so the table shows none and nobody is ever "down" at zero of them.</summary>
    public static bool HasLifeTrack(SystemDefinition? system) => system is null || system.PrimaryResource != null || system.SheetKinds.Count == 0;

    /// <summary>The pool that soaks damage first, "TempHP" when the system does not name one.</summary>
    public static string TemporaryKeyOf(SystemDefinition? system) => system?.Vitals?.TemporaryResource ?? "TempHP";

    /// <summary><see cref="MaxKeyOf(string)"/>, with no system as well.</summary>
    public static string PoolMaxKey(SystemDefinition? system, string key) => system?.MaxKeyOf(key) ?? key + "_Max";

    public ResourceDefinition? PrimaryResource
    {
        get
        {
            foreach (var resource in Resources)
            {
                if (resource.IsPrimary) return resource;
            }

            return Resources.Count > 0 ? Resources[0] : null;
        }
    }
}

/// <summary>A property the app sets rather than the author (a translation read from its own file, a label set on a localized
/// copy): system.yaml has no such key. The schema leaves it out, and the loader reports it as a key this version does not read.</summary>
[System.AttributeUsage(System.AttributeTargets.Property)]
public sealed class NotInYamlAttribute : System.Attribute;
