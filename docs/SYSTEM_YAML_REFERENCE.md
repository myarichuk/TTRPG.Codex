# system.yaml reference

Generated from the app's `SystemDefinition` by `Codex.SystemCheck --schema`; do not edit by hand. The same model is the
JSON schema beside it ([schema/system.schema.json](schema/system.schema.json)), which an editor can check a system.yaml against as you
type: put this first line in the file:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/myarichuk/TTRPG.Codex/main/docs/schema/system.schema.json
```

How the pieces fit together is in [CONTENT_PACKS.md](CONTENT_PACKS.md) and the worked systems under
`tests/Codex.Tests/Fixtures/reference`. `id` and `name` are required; everything else has a default. A key this
version does not read is ignored, and the loader says so.

## system.yaml

A whole game system described as data (`system.yaml`). This is what lets a homebrew system exist without compiling a plugin: attributes, resources, the actor sheet, the content types its packs may contain, conditions, and the licence the rules text is under.

| Key | Type | What it is |
|---|---|---|
| `id` | text (a number is text too) | Required: the system's key, lower-case letters, digits, `-` or `_`, starting with a letter or digit. Campaigns and packs name the system by it, so it should not change. |
| `name` | text (a number is text too) | Required: the system's name as the app shows it. |
| `description` | text (a number is text too) | A paragraph about the system, shown on the About page. |
| `version` | text (a number is text too) | The system's version. A campaign records the version it plays under and says when it changes. Default `1.0.0`. |
| `compatibility` | text (a number is text too) | What the system may call itself in relation to a trademarked product, e.g. "5E compatible". |
| `license` | [LicenseInfo](#licenseinfo) | The licence the system's rules text is under, shown with its attribution on the About page. None: no licence is shown. |
| `attributes` | list of [AttributeDefinition](#attributedefinition) | The attributes every actor has (ability scores, characteristics), in the order the sheet shows them. |
| `resources` | list of [ResourceDefinition](#resourcedefinition) | The pools every actor has (hit points, mana). The one marked `isPrimary`, else the first, is the one damage and healing reach. |
| `actorFields` | list of [FieldDefinition](#fielddefinition) | Extra sheet fields beyond attributes and resources (level, class, alignment, speed...). |
| `fieldRoles` | [FieldRoles](#fieldroles) | Which of the ActorFields the app reads for what, outside the rules engine. |
| `entityTypes` | list of [ContentTypeDefinition](#contenttypedefinition) | The kinds of content the system's packs may carry (class, spell, monster), each with its own fields and pack folder. |
| `conditions` | list of text (a number is text too) | Condition names the combat console offers in its picker. |
| `effects` | list of text (a number is text too) | Spell effects (Bless, Bane, Guided): names the table can put on a creature beside the Conditions, with what they do in ConditionEffects. Translated like a condition (`conditions` of a translation file). |
| `dice` | [DiceConventions](#diceconventions) | The dice the table rolls for initiative, and how initiative ties are broken. |
| `ai` | [AiVocabulary](#aivocabulary) | How the system's own words are put to AI models, so prompts carry no assumptions about any one game. |
| `setting` | [SystemSetting](#systemsetting) | The kind of world play assumes, in general terms. Null: none (the campaign's own description is the world). |
| `vitals` | [VitalsRules](#vitalsrules) | Table rules for hit points, death, damage types, exhaustion, hit dice and rests. Null: none. |
| `sheetRules` | [SheetRules](#sheetrules) | Character-sheet rules (attribute generation, pick constraints, lists, derived fields). Null means "no rules": any value goes, which is what a loose homebrew wants. |
| `sheetKinds` | list of [SheetKindDefinition](#sheetkinddefinition) | The kinds of sheet the system has, each with its own values, modifiers, lists and keyed lists. Empty for a system that only has SheetRules. |
| `layout` | list of [LayoutSection](#layoutsection) | The sheet's layout for a system with no SheetKinds (each kind has its own). Empty: the host's built-in widgets, in the order the sheet has always had them (Codex.Rules.SheetLayout). |
| `creation` | list of [LayoutSection](#layoutsection) | The steps that build a new player character, in order, for a system with no SheetKinds (each kind has its own). Each is a section with a `hint`, made of the sheet's own widgets, so the rules that limit a pick on the sheet limit it here; the host adds the review at the end. Empty: the steps are worked out from the `sheetRules`, and a system without those has no guided creation (Codex.Rules.CharacterCreation). |
| `campaign` | [CampaignObjectsDefinition](#campaignobjectsdefinition) | State the campaign owns rather than a sheet: clocks and tables (faction status, a party treasure). Null: none. The state itself is the campaign's (Codex.Rules.CampaignObjects). |
| `modifierTypes` | [ModifierTypesDefinition](#modifiertypesdefinition) | How bonuses of one type combine on one target. |
| `progressions` | map of text (a number is text too) | Named per-level formulas (`bab.good: "level"`), read by `progression(name, level)`. |
| `functions` | map of [FunctionDefinition](#functiondefinition) | Named functions, callable from any formula by name. |
| `issueChecks` | list of [IssueCheckDefinition](#issuecheckdefinition) | Checks this system adds to the consistency checker (docs/WORLD_BUILDER.md, 9): rules over the sheet's own keys (`rule`), or compiled code (`type`), each with a severity and a message. They run beside the app's own checks, are listed to the game master and the model with the others, and cannot break the run. See IssueCheckDefinition. |
| `widgets` | map of [WidgetDefinition](#widgetdefinition) | Widgets a DLL supplies (`{ type: "Acme.Street.Implants, Acme.Street" }`), placed by name in a layout like the host's own (`{ widget: implants }`). |
| `conditionEffects` | map of [ConditionEffectDefinition](#conditioneffectdefinition) | What a condition or a spell effect does while it holds, by its name in Conditions or Effects. |
| `hazards` | [HazardRules](#hazardrules) | What the system says about hazards beyond the type's own fields: how hard a hazard of each level is. Absent on a system with no hazard type. |
| `encounters` | [EncounterRules](#encounterrules) | What the system says about encounters: how hard a lineup is for the party. Absent: the encounter builder shows no difficulty readout. |
| `rolls` | list of [RollDefinition](#rolldefinition) | Named rolls with inputs and outcomes (see Rolls.cs). |
| `moments` | list of [MomentDefinition](#momentdefinition) | The system's own moments (`downtime`, `loadChosen`): named times at which counters refill and an `events:` handler of the same name runs. Rests (`vitals.rests`), `initiative` and `dawn` are moments too and need no declaring. |
| `damageLocations` | list of [DamageLocationDefinition](#damagelocationdefinition) | Places a blow can land (`{ key: head, label: Head }`). The table's damage input offers them, and the `damage` and `damaged` events carry the one chosen as `ev.location`. The first is where a blow lands when nobody says. Empty: the table does not ask, and the events carry none. |
| `rollSpends` | list of [RollSpendDefinition](#rollspenddefinition) | Ways to spend on a roll already made: `{ key, label, spend: { track, by }, add, keep }` adds to it, or makes it again. The table offers each on a roll an actor made with a check die, to the actor's owner and the GM, while the actor can pay. A roll is made again once, and a second roll is never made again. |
| `events` | map of any | Event handlers by event name (`damage`, `turnStart`, `rolled`): `{ builtin: name, ...options }`, `{ script: file#export }`, or a list of `{ when, intents }` lines. `damaged` and `healed` are raised after the table's own damage and healing, with what the vitals rules did (`dealt`, `before`, `after`, `max`); `damage` and `heal` replace that built-in path. `rolled` is raised after an actor's attack, save, check or death save was graded, never for a secret roll: `kind` (`attack`, `save`, `check`, `deathSave`, or the key of a named roll), `name`, `total`, `natural`, `dc`, `outcome`, `passed`, `again` (the roll was made again), `changedThisTurn` (an earlier roll of the same turn already changed this sheet this way) and `inputs` (a named roll's inputs by key, defaults included). Spending on the roll takes back what the event gave, and raises it for the new result. A script handler's `about` says in a sentence or two what the script does, for the World Builder's AI: give it whenever the script changes a sheet. Read as YAML gives it, and parsed by Codex.Rules.SheetEvents, since a handler is written in either shape. |

## LicenseInfo

Licence and attribution metadata for a system or a content pack. Content under CC-BY (the 5E SRD), ORC, or similar must be displayed with its attribution wherever it is used, so this travels with the data rather than living in a README nobody at the table ever sees.

| Key | Type | What it is |
|---|---|---|
| `name` | text (a number is text too) | Short licence identifier, e.g. "CC-BY-4.0", "ORC", "MIT", "All rights reserved". |
| `url` | text (a number is text too) | Link to the licence's legal text. |
| `attribution` | text (a number is text too) | The verbatim attribution statement the licensor requires, if any. |
| `sourceUrl` | text (a number is text too) | Where the material came from (the SRD page, the upstream repository, ...). |
| `modified` | true or false | CC-BY §3(a)(1)(B): say so if the material was changed on the way in. |
| `notices` | list of text (a number is text too) | Free text for additional notices (e.g. an upstream MIT notice for a data transcription). |

## AttributeDefinition

A character attribute (ability score, characteristic, stat) the system tracks per actor.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the key the sheet stores the score under and formulas name it by (`str`, as in `mod(str)`). |
| `label` | text (a number is text too) | The attribute's name as the sheet shows it ("Strength"). |
| `abbreviation` | text (a number is text too) | A short name ("STR") the sheet shows in place of the label. Text that names attributes (a background's eligible scores, `"STR 13+"`) may use the key, this or the label. |
| `canonicalLabel` | text (a number is text too) | The label and abbreviation as system.yaml wrote them. A localized copy shows translated text in Label, but sheet data and pack entries refer to the original words ("STR 13+", "Strength"), so rules match on these as well. |
| `canonicalAbbreviation` | text (a number is text too) | The abbreviation as system.yaml wrote it (see `canonicalLabel`). Normally left out: a localized copy fills it in from `abbreviation`. |
| `save` | text (a number is text too) | What the system calls the saving throw this attribute makes, when it has a name of its own ("Fortitude" for Constitution): the sheet, the table and the log say it in place of the attribute. As soon as one attribute has it, the attributes without it make no saving throw. Rules and packs still name a save by its attribute (`save.con`). None: a saving throw is called by its attribute, and every attribute has one. |
| `default` | whole number | The score a sheet has until one is entered. Default 10. |
| `min` | whole number | The lowest score that can be typed in on a sheet when the system has no `sheetRules.attributes`; also given to the AI as the attribute's range. None: no floor. |
| `max` | whole number | The highest score that can be typed in on a sheet when the system has no `sheetRules.attributes` (which caps scores with its own `max`); also given to the AI as the attribute's range. None: no cap. |
| `modifier` | text (a number is text too) | Optional derived-modifier rule. Supported: `"half-minus-five"` (floor((v-10)/2), the d20 family), `"value"` (the attribute is the modifier: default 0, min and max on the modifier scale, `mod(x)` is x, and the sheet shows no score; every attribute of a system must use it, or none) or `"none"`. Systems that need anything else define a derived field instead. |

## ResourceDefinition

A depletable pool (hit points, mana, strain, luck) on an actor.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the key the current value is kept under on the sheet and in the table's pools ("HP"). |
| `label` | text (a number is text too) | The pool's name as the sheet shows it ("Hit Points"). |
| `abbreviation` | text (a number is text too) | A short name for where space is tight, the number badge on a table card ("20/20 HP"). The label when unset, then the key. |
| `maxKey` | text (a number is text too) | Pool key that holds the maximum, e.g. "HP_Max". Null for pools without a cap. |
| `default` | whole number | The value a new sheet starts with, for the pool and for its maximum. Default 0. |
| `isPrimary` | true or false | True for the pool damage/healing target by default (usually hit points). |

## FieldDefinition

One field of a schema-driven form. A plain class (not a positional record) so it can be read straight out of `system.yaml`; the positional constructor is kept for code that builds schemas by hand.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique within its list: the key the value is stored under on the sheet or entry. |
| `label` | text (a number is text too) | The field's name as the form shows it. |
| `type` | one of: `Text`, `LongText`, `Number`, `Boolean`, `Dropdown`, `TagList`, `ImagePicker`, `EntityReference`, `Collection` | How the value is entered and kept. Default `Text`; an `EntityReference` needs `targetEntityType`. |
| `description` | text (a number is text too) | A line of help the form shows under the field. |
| `options` | list of text (a number is text too) | The choices of a `Dropdown`. |
| `defaultValue` | any | The value the form shows until one is set; for an actor field, also the value a new character starts with. |
| `isRequired` | true or false | Marks the field as required in the form. Only a mark: nothing refuses an empty value. |
| `targetEntityType` | text (a number is text too) | For EntityReference: the content type the field points at. |
| `multiple` | true or false | For EntityReference: the field holds a list of references (a background's two feats), not one. The editor then shows the chosen entries, each with a remove button, and a select to add one. |
| `countFrom` | text (a number is text too) | For an actor field with Multiple: the key of the `sheetRules.derived` value that says how many entries the character may choose (`languagesToChoose`). The form counts them and the guided creation asks for the rest; nothing refuses more or fewer. |
| `columns` | list of [FieldDefinition](#fielddefinition) | For a Collection whose rows are not a name and a description: the fields of one row, written as any other field is (a creature's weakness has `type`, `value` and `exception`). The form then asks for these in every row, and leaves a key it does not list as it was. Without it a row is a `name` and a `description`. |
| `category` | text (a number is text too) | Grouping heading in the rendered form. |
| `min` | number | Lower bound for Number. |
| `max` | number | Upper bound for Number. |
| `abbreviation` | text (a number is text too) | A short name where space is tight (the sheet's plate): "AC" for Armor Class. The label when unset. |
| `unit` | text (a number is text too) | The unit a number is measured in ("ft"), written after it where it stands alone. |
| `skillKeys` | true or false | For a TagList whose values are skill keys (`arcana`): each is shown by the skill's label in `sheetRules.skills`, in the reader's language. |
| `valueLabels` | map of [ValueLabel](#valuelabel) | Names for particular stored values of a `Number` or `Dropdown` field, keyed by the value as text ("0"): a spell level of 0 is a "Cantrip", and a choice of two of them reads "choose 2 cantrips". A value with no entry is shown as it is. A Number's keys must be numbers and a Dropdown's must be among its options. The system's translation files can word each value (`fields: level: valueLabels: "0": { label, pluralLabel }`). |

## ValueLabel

A name for one stored value of a field: `Label` alone ("Cantrip"), and `PluralLabel` where a count goes with it ("Cantrips").

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: the name of the value ("Cantrip"). |
| `pluralLabel` | text (a number is text too) | The name where a count other than one goes with it ("Cantrips"); the label when unset. |

## FieldRoles

The actor fields the app reads by what they mean rather than by name, so a system calls them what it likes. A role left empty turns off what reads it: without Level there is no level up, without Speed the sheet's plate shows no speed. Each names a key of ActorFields.

| Key | Type | What it is |
|---|---|---|
| `level` | text (a number is text too) | The character's level: the level up, the AI's level-up suggestion, Cast's summary. |
| `class` | text (a number is text too) | The character's (first) class and its subclass, for the AI's level-up suggestion and the table's hit dice. |
| `subclass` | text (a number is text too) | The character's subclass, for the AI's level-up suggestion, which also lists the subclasses its class offers. None: the suggestion knows of no subclass. |
| `speed` | text (a number is text too) | Shown on the sheet's plate beside the derived numbers. |
| `summary` | list of text (a number is text too) | The fields Cast's one-line summary of a character lists, in order. Level reads "Level 3"; a reference field reads its entry's name. |

## ContentTypeDefinition

One kind of content a system's packs can carry (class, feat, spell, monster, item, ...), with the field schema the Library browser and homebrew editor render it with.

| Key | Type | What it is |
|---|---|---|
| `type` | text (a number is text too) | Stable key, singular, lower-case: "spell". |
| `label` | text (a number is text too) | The type's name, singular, as the Library and editors show it ("Spell"). |
| `pluralLabel` | text (a number is text too) | The plural name ("Spells"); `label` when unset. |
| `folder` | text (a number is text too) | Pack folder holding entries of this type; defaults to Type. |
| `icon` | text (a number is text too) | An icon name for the type. Reserved; not read by this version (the Library picks its own icon by the type key). |
| `description` | text (a number is text too) | A line of help the homebrew editor shows when this type is chosen. |
| `fields` | list of [FieldDefinition](#fielddefinition) | The properties an entry of this type carries, in the order the editor and the entry's page show them. |
| `summaryFields` | list of text (a number is text too) | Property keys shown in list rows next to the name (e.g. level, school for spells). |
| `filterFields` | list of text (a number is text too) | Property keys offered as facet filters in the browser (e.g. level, school, class). |
| `actorBlueprint` | true or false | True when entries of this type describe creatures the DM can drop into an encounter. They are registered as actor blueprints as well as library entries. A system with no such type gets a plain one from the app (Codex.Rules.Systems.DefaultCreatureType), so every game can have homebrew creatures. |
| `hitPointsProperty` | text (a number is text too) | For actor blueprints: the property holding starting hit points (default "hitPoints"). |
| `printedSkills` | text (a number is text too) | For actor blueprints: the Text field printing the creature's skill bonuses ("History +12, Perception +10"). The table reads a check's bonus off it only as a suggestion the GM confirms. Left out, none is offered. |
| `printedSaves` | text (a number is text too) | For actor blueprints: the Text field printing the creature's saving throw bonuses ("DEX +3, WIS +2"); read as PrintedSkills is. |
| `attributeProperties` | map of text (a number is text too) | For actor blueprints: property -> attribute key map (e.g. "strength" -> "str"). |
| `attributesAreModifiers` | true or false | For actor blueprints: the properties AttributeProperties names hold modifiers ("+5"), not scores, although the system's characters have scores. The creature's sheet and card then show the modifier alone. Off: they hold what the attribute holds. |
| `playerFacing` | true or false | True for types a player may pick on their own sheet (class, species, background...). |
| `hazard` | [HazardDefinition](#hazarddefinition) | Makes this type a hazard (a trap, an environmental danger, a haunt): says which of its fields hold each part of a hazard. A hazard type may not also be an actor blueprint. None: entries of this type are not hazards. |
| `campaignConditions` | true or false | Makes a campaign's own entries of this type its conditions (docs/CAMPAIGN_CONDITIONS_DESIGN.md): a homebrew entry of this type is a condition of the campaign, with its `modifiers`, `value`, `implies` and `ends` read from the entry's properties, so those four keys may not be fields of the type. A pack entry of the type stays the book condition's text. At most one type has it, and it is neither an actor blueprint nor a hazard. Off: a campaign of this system has no conditions of its own. |

## HazardDefinition

Maps the parts every hazard can have onto the fields of one entity type. Every member names a field of that type (or, inside a group, the group's own members name fields), so the engine never reads a hard-coded property. Every part is optional.

| Key | Type | What it is |
|---|---|---|
| `notice` | [HazardNotice](#hazardnotice) | How the hazard is spotted: the DC, the check, and whether a passive score may be used. |
| `disable` | [HazardDisable](#hazarddisable) | How the hazard is made safe: the DC, the check, the successes needed. |
| `trigger` | text (a number is text too) | The field holding what sets the hazard off (text). |
| `effect` | [HazardEffect](#hazardeffect) | What the hazard does to those it catches: numbers the table can roll, and the rest as text. |
| `durability` | [HazardDurability](#hazarddurability) | The fields holding what it takes to break the hazard. Any subset. |
| `duration` | text (a number is text too) | The field holding how long the effect lasts once set off (text). |
| `initiative` | text (a number is text too) | The Number field holding a complex hazard's Initiative bonus. |
| `reset` | text (a number is text too) | The field holding how and when the hazard re-arms (text). Empty: inert after it goes off. |
| `routine` | text (a number is text too) | The field holding what a complex hazard does each round, a collection of `{ name, description, strikes }`. `strikes: true` marks the one row that applies the hazard's effect to the creatures the table names; every other row is a note. Only for systems with hazards that act in initiative. |
| `complex` | text (a number is text too) | A Boolean field: when true on an entry, the entry is a complex hazard that takes a turn in initiative. |
| `level` | text (a number is text too) | The field holding what scaling and the world builder read: a number, or a range of levels (`1-4`) where the system prints ranges. |
| `severity` | text (a number is text too) | The field holding the system's own words for how dangerous the hazard is (Nuisance, Deadly). `hazards.scaling` rows with the same word apply to it; a band of `higherLevels` may change it. |
| `higherLevels` | text (a number is text too) | The field holding the entry's own scaled versions: a collection of `{ levels, ...changed fields }`. A row names only the fields it changes; the others keep the base value. |
| `methods` | text (a number is text too) | The field holding extra ways to deal with the hazard beyond notice and disable, a collection of `{ name, check, dc, text }`. Each is a button at the table. |

## HazardNotice

The fields that say how a hazard is noticed.

| Key | Type | What it is |
|---|---|---|
| `routes` | text (a number is text too) | The Collection field of detect routes. Each row is `{ id, name, action, check, dc, needs, after, rank, passive, text }`: a way to find the hazard (a check and DC, or what it takes instead). The keys are fixed engine words, as in the `methods` rows. |
| `passive` | true or false | True when a character's passive score for a route's check may be compared with the DC without a roll (a route can opt out with `passive: false`). |

## HazardDisable

The fields that say how a hazard is disabled.

| Key | Type | What it is |
|---|---|---|
| `routes` | text (a number is text too) | The Collection field of disarm routes, in the same row shape as the notice routes, plus `successes` and `triggersOn` (the outcome keys that set the hazard off). A row with no `check` needs no roll: it names what it takes in `needs` or `text`. |

## HazardEffect

The fields that say what a hazard does to those it catches.

| Key | Type | What it is |
|---|---|---|
| `attack` | text (a number is text too) | The field holding the attack bonus (a number), for a hazard that makes an attack. |
| `save` | text (a number is text too) | The field holding the attribute of the saving throw (text). |
| `saveDc` | text (a number is text too) | The field holding the saving throw's DC (a number). |
| `onSave` | text (a number is text too) | The field holding what a passed save does to the damage: `half` or `none` (text or a Dropdown). |
| `damage` | text (a number is text too) | The Collection field of damage parts, each `{ dice, type, count }`. `count` is dice or a whole number (how many times the part hits), default 1. |
| `conditions` | text (a number is text too) | The Collection field of conditions, each `{ name, lasts }`. They apply on a failed save, or always when the hazard has no save. |
| `area` | text (a number is text too) | The field holding the area (text, `15-foot Cone`). |
| `text` | text (a number is text too) | The field holding everything the numbers do not say (text), such as conditions the game master adds by hand. |

## HazardDurability

The fields that say what it takes to break a hazard apart. Each names a number field.

| Key | Type | What it is |
|---|---|---|
| `armorClass` | text (a number is text too) | The field holding its armor class. |
| `hardness` | text (a number is text too) | The field holding its hardness: damage taken off every hit. |
| `hitPoints` | text (a number is text too) | The field holding its hit points. |
| `brokenThreshold` | text (a number is text too) | The field holding the hit points at which it breaks. |
| `damageThreshold` | text (a number is text too) | The field holding its damage threshold: a hit that deals less than this does nothing (not hardness, not the broken threshold). |
| `immunities` | text (a number is text too) | The TagList field holding the damage types and conditions it is immune to. |

## DiceConventions

Dice conventions the runtime uses when it needs to roll something for a system.

| Key | Type | What it is |
|---|---|---|
| `initiative` | text (a number is text too) | The dice the combat console rolls for initiative. Default `1d20`. |
| `check` | text (a number is text too) | The dice for an ordinary check. The sheet's check buttons roll a d20; the Actions panel reads this die's top face to decide whether an action's `critical` face is worth showing. |
| `checkRoll` | text (a number is text too) | The key of a `rolls:` entry that grades a check against a DC (its inputs `bonus` and `target`): the outcome its `outcomes` reach for the total and the natural die is the check's degree (`criticalSuccess`, `success`...). Null: a check has no degree, and a roll against a DC is only a pass or a miss. |
| `criticalDamage` | whole number | What a critical hit multiplies the damage by when the table rolls the damage itself (a hazard's attack), as a whole number of 2 or more (`2`: double damage). A hit is critical when the outcome of CheckRoll it reached is marked `critical`. Null: the table leaves the damage as rolled and only tells the system's damaged handler that the hit was critical. Has no effect without CheckRoll. |
| `criticalDice` | whole number | For a system whose critical hit rolls more dice instead of multiplying the damage: how many times the dice are rolled (`2`: every die twice, the numbers added once). A whole number of 2 or more; not together with CriticalDamage. Used where a player says the damage they roll is a critical hit's. |
| `saveDamage` | map of number | What part of the damage a creature takes when a save halves it, by the outcome of its save (CheckRoll): `{ criticalSuccess: 0, success: 0.5, criticalFailure: 2 }`. An outcome left out takes half when it is a pass, and all of it otherwise, so a system with only success and failure needs none of this. |
| `traitDice` | list of [TraitDieRule](#traitdierule) | Traits of a weapon that name a die: another one to roll with (two hands), or what a critical hit adds. See TraitDieRule. |
| `initiativeBonus` | text (a number is text too) | The derived field (see `sheetRules.derived`) added to an initiative roll, e.g. an `initiative` field with the formula `mod(dex)`, or the key of a published `sheetRules.ranked` score (`perception`). A creature whose stat block prints that number (`sheetRules.printed`) rolls with the printed one. Null: the bare die. |
| `initiativeExtra` | text (a number is text too) | A second derived field added to InitiativeBonus: what changes initiative and not the score it is rolled with (a feat's "+2 to initiative rolls" beside a Perception). Features aim their modifiers at it. Null: none. |
| `initiativeTieBreak` | text (a number is text too) | Attribute whose score breaks initiative ties (higher first). Null: ties fall to actor id. |

## TraitDieRule

A weapon trait that names a die (`deadly d10`): `{ trait, alternative | critical, growsWithDice }`. The die is read from the trait (`deadly-d10`) or, when the weapon's traits hold the bare word, from its text.

| Key | Type | What it is |
|---|---|---|
| `trait` | text (a number is text too) | Required: the trait's word (`deadly`, `two-hand`). |
| `alternative` | text (a number is text too) | The weapon may be rolled with this die instead of its own: the name of that way of using it (`two-handed`), as the button shows it. |
| `critical` | text (a number is text too) | On a critical hit: `add`, one die of the named size beside the doubled damage; `replace`, the weapon's own dice become that size as well. |
| `growsWithDice` | true or false | With Critical: one die fewer than the weapon rolls, and at least one, in place of a single die (a rapier with three dice adds two). |

## AiVocabulary

The words and hints the AI features take from a system instead of assuming one game (`ai:` in system.yaml). Every part is optional; a system that says nothing gets neutral wording, so a game with no levels, classes or hit points still reads right.

| Key | Type | What it is |
|---|---|---|
| `creature` | text (a number is text too) | What the game calls a creature with a stat block, singular and lower-case ("monster", "foe"). Null: "creature". |
| `creatureExamples` | list of text (a number is text too) | Plain roles whose stat blocks suit an ordinary person ("guard", "priest"), offered to the model as examples. Null: a neutral few. |
| `advancementChoices` | list of text (a number is text too) | Decisions a character makes on advancing ("subclass", "feats", "spells"), listed for the level-up advice. |
| `advancementChanges` | list of text (a number is text too) | Numbers that change on advancing ("hit points", "proficiency bonus"), listed for the level-up advice. |
| `primaryResourceBasis` | text (a number is text too) | What a starting value of the primary resource should depend on ("the level, class and constitution"). Null: the sheet as a whole. |
| `bookShape` | text (a number is text too) | How this game's own published books read, for the campaign book's AI edits to take after (docs/BOOK_EXPORT.md 41.4): their chapters, their furniture (read-aloud boxes, sidebars, stat blocks) and their voice, finishing the sentence "The book should read like this game's own published books, which are …". Shape and voice only: no book's title, words or trademarks. Null: neutral words. |
| `playerBookShape` | text (a number is text too) | The same for the books the players read (the party edition, docs/BOOK_EXPORT.md 42): a player's guide or a gazetteer, in the world's voice, with nothing addressed to the GM. Null: neutral words for a players' book, never BookShape. |

## SystemSetting

What kind of world a system's play assumes, in general terms (`setting:` in system.yaml): genre, tone, the kinds of factions and places it is built for. It is for systems that ship no setting content of their own, or whose rules presume one, so a GM (and the AI features) can homebrew in its spirit. A system without a Summary or Enemies still loads, with a load problem that says so. Write genre words, never a published setting's names or text: "criminal crews in a haunted industrial city", not the city's name.

| Key | Type | What it is |
|---|---|---|
| `summary` | text (a number is text too) | One short paragraph: the world the game is built to be played in. |
| `genres` | list of text (a number is text too) | Genre words ("heist", "gothic horror", "industrial fantasy"). |
| `tone` | list of text (a number is text too) | How play should feel ("grim", "desperate", "darkly funny"). |
| `themes` | list of text (a number is text too) | What stories in it tend to be about ("ambition and its cost", "loyalty under pressure"). |
| `technology` | text (a number is text too) | How advanced the world is ("early industrial: rail, gas light, black powder"). |
| `supernatural` | text (a number is text too) | Magic, psionics, ghosts, gods: what exists beyond the ordinary, and how common it is. |
| `factions` | list of text (a number is text too) | Kinds of factions, never named ones ("criminal gangs", "a decadent nobility", "a magocracy"). |
| `places` | list of text (a number is text too) | Kinds of places ("a crowded port city", "slums along the canals"). |
| `enemies` | list of text (a number is text too) | Kinds of enemies, never named ones ("a constable", "a gang enforcer", "a security drone"): what a homebrew creature of this game may be. |
| `play` | list of text (a number is text too) | What play looks like ("a crew takes jobs, then deals with the fallout"). |
| `avoid` | list of text (a number is text too) | What does not belong ("high-tech gadgets", "noble, untroubled heroes"). |
| `notes` | text (a number is text too) | Anything else a GM homebrewing for the system should know. |

## VitalsRules

What happens to a creature's vitals at the table (`vitals:` in system.yaml): dropping to zero, death saves, damage types, exhaustion, hit dice and rests. Every part is optional; a system that leaves one out gets the plain behaviour (damage stops at zero, rests refill only what slot pools say).

| Key | Type | What it is |
|---|---|---|
| `temporaryResource` | text (a number is text too) | Resource that absorbs damage before the primary one ("TempHP"); granted as "take the higher". |
| `down` | [DownRules](#downrules) | What reaching zero on the primary resource does. Null: damage stops at zero and nothing else happens. |
| `deathSaves` | [DeathSaveRules](#deathsaverules) | Death saves for a creature at zero. Null: none. |
| `damage` | [DamageTypeRules](#damagetyperules) | Damage types, and the sheet lists that resist, ignore or double them. Null: damage has no type. |
| `exhaustion` | [ExhaustionRules](#exhaustionrules) | Exhaustion as a level counter. Null: none (an exhaustion condition, if listed, is an ordinary condition). |
| `hitDice` | [HitDiceRules](#hitdicerules) | A pool of hit dice spent to heal during a rest. Null: none. |
| `concentration` | [ConcentrationRules](#concentrationrules) | Concentration: a condition a creature keeps while it holds an effect up, a save when it is hurt, and the held effects ending with it. Null: the table has no concentration. |
| `nonlethal` | [NonlethalRules](#nonlethalrules) | Nonlethal damage: the table's damage input offers a Nonlethal tick, the damaged event carries it (`ev.nonlethal`), and a creature brought to zero by a nonlethal blow is knocked out instead of dying (it gets Condition even when it would die at zero). Null: no such option. |
| `rests` | list of [RestRule](#restrule) | Rests the table offers, by name; a slot pool's `recoversOn` names one of these. |

## DownRules

What reaching zero on the primary resource does.

| Key | Type | What it is |
|---|---|---|
| `condition` | text (a number is text too) | Condition applied to a player character at zero ("Unconscious"). |
| `deadCondition` | text (a number is text too) | Condition that marks a dead creature; monsters and NPCs get it straight away at zero. |
| `stableCondition` | text (a number is text too) | Condition for a creature at zero that is no longer making death saves. |
| `instantDeathAtMax` | true or false | When the damage left over after reaching zero is at least the maximum, the creature dies outright. |
| `nonPlayersDieAtZero` | true or false | Non-player creatures die at zero instead of falling unconscious. |

## DeathSaveRules

Death saves for a creature at zero on the primary resource (`vitals.deathSaves`). They need `vitals.down` as well; without this block a creature at zero simply stays down.

| Key | Type | What it is |
|---|---|---|
| `die` | text (a number is text too) | The dice a death save rolls. Default `1d20`. |
| `successOn` | whole number | The lowest roll that is a success. Default 10. |
| `successesToStabilize` | whole number | Successes that make the creature stable. Default 3. |
| `failuresToDie` | whole number | Failures that kill it (a hit while down counts as one, a critical hit as two). Default 3. |
| `criticalSuccess` | whole number | A natural roll this high regains one hit point. Null: no critical success. |
| `criticalFailure` | whole number | A natural roll this low counts as two failures. Null: no critical failure. |
| `successesKey` | text (a number is text too) | Pool keys the running tally is kept in. |
| `failuresKey` | text (a number is text too) | The pool key the failures are counted in. Default `DeathSaveFailures`. |

## DamageTypeRules

Damage types and the sheet lists that halve, cancel or double them.

| Key | Type | What it is |
|---|---|---|
| `types` | list of text (a number is text too) | The damage types the table offers when it deals damage ("fire", "slashing"). Empty: the table offers none. |
| `resistancesField` | text (a number is text too) | The sheet field listing the types the creature resists: that damage is halved, rounded down. Default `resistances`. |
| `immunitiesField` | text (a number is text too) | The sheet field listing the types the creature is immune to: that damage does nothing. Default `immunities`. |
| `vulnerabilitiesField` | text (a number is text too) | The sheet field listing the types the creature is vulnerable to: that damage is doubled. Default `vulnerabilities`. |
| `flat` | true or false | The three fields hold rows of `type`, `value` and `exception`: a vulnerability adds its value to the damage and a resistance takes its value off (never below 0), the highest of each when several rows name the type. A row with an exception, or one that names no type of damage (a material), is the GM's: the table offers it as a tick where damage is dealt, and leaves it out of damage it deals by itself. Default false: lists of types, that halve and double. |
| `groups` | map of list of text (a number is text too) | With Flat: words a row may use for several types at once, each with its types (`physical: [bludgeoning, piercing, slashing]`). |

## ExhaustionRules

Exhaustion as a level counter kept in a pool, not a timed condition.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The pool key the level is kept in. Default `Exhaustion`. |
| `maxLevel` | whole number | The highest level; reaching it kills the creature when the system has `vitals.down`. Default 6. |
| `condition` | text (a number is text too) | The condition name in Conditions this replaces in the picker. |

## HitDiceRules

A pool of hit dice: one per level for characters, the stat block's count for creatures.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The pool key the remaining dice are kept in; the total is kept under the same key plus `_Max`. Default `HitDice`. |
| `levelField` | text (a number is text too) | The sheet field whose number is a character's count of hit dice. Default `level`. |
| `classField` | text (a number is text too) | The sheet field naming the class whose die a character spends. Default `class`. |
| `dieProperty` | text (a number is text too) | Class entry property with the die ("d10"). |
| `creatureDiceProperty` | text (a number is text too) | Creature property with the dice expression ("2d6") that gives count and die. |
| `attribute` | text (a number is text too) | Required: the attribute whose modifier is added to each die spent (5e: "con"). |

## ConcentrationRules

Holding an effect up by concentrating (most 5e spells with a duration).

| Key | Type | What it is |
|---|---|---|
| `condition` | text (a number is text too) | The condition a concentrating creature carries. |
| `saveAttribute` | text (a number is text too) | Required: the attribute whose save keeps concentration when the creature takes damage (5e: "con"). |
| `minimumDc` | whole number | The save's difficulty: half the damage taken, never below MinimumDc or above MaximumDc. |
| `maximumDc` | whole number | The highest the save's difficulty goes, however much damage was taken. Default 30. |

## NonlethalRules

Nonlethal damage (`vitals.nonlethal`).

| Key | Type | What it is |
|---|---|---|
| `trait` | text (a number is text too) | The trait (a weapon's `traits` entry, any case) that makes a Strike nonlethal. The Nonlethal tick of the damage input starts ticked after a Strike with such a weapon. Empty: no weapon does, and the tick is only the game master's. |
| `property` | text (a number is text too) | The weapon property that lists its traits (a list, or text split at commas). Default `traits`. |

## RestRule

A rest the table offers (`vitals.rests`): what it refills, clears and lifts.

| Key | Type | What it is |
|---|---|---|
| `name` | text (a number is text too) | The rest's name, as the table's button shows it and a slot pool's `recoversOn` names it ("Long Rest"). |
| `restores` | list of text (a number is text too) | Resources refilled to their maximum ("HP"). |
| `clears` | list of text (a number is text too) | Resources set to zero ("TempHP"). |
| `hitDiceRegain` | text (a number is text too) | Hit dice regained: "all", "half" (rounded down, at least one) or "none". |
| `spendHitDice` | true or false | Whether the table offers spending hit dice during this rest. |
| `exhaustionDelta` | whole number | Change to the exhaustion level (-1 for a long rest). |
| `clearsConditions` | list of text (a number is text too) | Conditions removed by the rest. |

## SheetRules

The rules a system applies to a character sheet, declared in `system.yaml` so a homebrew system can have its own (or none). Everything here is evaluated by the core's sheet rule engine against the sheet's field values and the content entries they reference; nothing is specific to any one game.

| Key | Type | What it is |
|---|---|---|
| `enforcement` | text (a number is text too) | "strict": players can't save a sheet that breaks a rule (the DM always can); "warn": violations are shown but saving is allowed; "off": rules are not evaluated. A campaign can override this (house rules). |
| `kinds` | list of text (a number is text too) | The sheet kinds these rules apply to (docs/COMPANIONS_DESIGN.md). Left out, they apply to every kind. A sheet of another kind runs only its kind's own model, as a system with no `sheetRules` does. Each name must be one of the system's `sheetKinds`. |
| `attributes` | [AttributeRules](#attributerules) | How scores are generated (point buy, standard array, typed in), capped and raised. Null: scores are typed in, kept within each attribute's `min` and `max`. |
| `derived` | list of [DerivedField](#derivedfield) | Read-only fields computed from the sheet (proficiency bonus from level, ...). |
| `constraints` | list of [FieldConstraint](#fieldconstraint) | Conditions a single-pick reference field's chosen entry must satisfy. |
| `lists` | list of [ListRule](#listrule) | Multi-pick lists of entries on the sheet (spells, feats, knacks...). A sheet kind's formulas read each one as a list of its picks (`count(focusSpells, s => s.kind == "focus")`, entries granted by a feature included), so a list's key may not be a value or a list of a kind. |
| `ranked` | list of [RankedListRule](#rankedlistrule) | General ranked lists (a Perception that is trained or expert, armor and weapon training, a class DC), beside the Skills and the saves. See RankedListRule. |
| `printed` | list of [PrintedNumberDefinition](#printednumberdefinition) | The numbers a printed creature (a sheet whose `attrMethod` is `printed`) carries as the stat block prints them, and which target the conditions' modifiers reach them by, so a condition lowers a printed armor class, save or Strike. See PrintedNumberDefinition. |
| `multiclass` | [MulticlassRules](#multiclassrules) | Levels split across more than one class. Null: one class only. |
| `slotPools` | list of [SlotPoolRule](#slotpoolrule) | Expendable slot pools (spell slots, pact slots...) computed from class tables and tracked during play as resources. |
| `poolNotes` | map of text (a number is text too) | A note for whoever writes homebrew, on each pool worth building on: its key (a feature's `uses.key`, or a slot pool's `key`) and a sentence or two on what it is for, what one point of it usually buys and what a new ability should mind. The world builder's AI reads them beside the pool's numbers. In your own words, not a book's. |
| `actionCosts` | list of text (a number is text too) | What a use may cost of a turn, in the system's words (`[Action, Bonus Action, Reaction]`): a feature names one in its `takes`, and an action's own time (TimeProperty) is read by them. Shown beside the button; nothing counts them. |
| `hitPoints` | [HitPointRules](#hitpointrules) | Maximum hit points computed from class hit dice and Constitution. Null: hit points are typed in. |
| `armorClass` | [ArmorClassRules](#armorclassrules) | Armor class computed from equipment, class features and bonuses. Null: typed in. |
| `inventory` | [InventoryRules](#inventoryrules) | What a character carries and wears. Null: no inventory. |
| `skills` | [SkillRules](#skillrules) | Saving throws, skills and passive scores. Null: the sheet has none. |
| `spellcasting` | [SpellcastingRules](#spellcastingrules) | Spell save DC and spell attack bonus per spellcasting class. Null: not shown. |
| `proficiencies` | [ProficiencyRules](#proficiencyrules) | Armor and weapon training, checked against what the sheet equips. Null: no warnings. |
| `inherits` | list of [InheritRule](#inheritrule) | Values copied from a referenced entry onto the sheet when the reference changes (a species' speed and size). Null: nothing is copied. |
| `features` | list of [FeatureSource](#featuresource) | Where a sheet's features come from (a class's and a subclass's feature rows, a species' traits, the feats picked), so what a feature says it grants reaches the sheet: numbers it changes, entries it adds to a list, and a counter of its uses. Empty: features are text only. |
| `grants` | list of [FeatureGrant](#featuregrant) | Numbers and ranks the system gives to features whose entries say them only in words (`Toughness`: "Increase your maximum Hit Points by your level"), for a pack that is generated or not yours to edit. Each names its feature as the other blocks do; what the entry itself carries still counts. |
| `actions` | list of [ActionSource](#actionsource) | What a sheet can do with a roll: casting what it picked, attacking with what it holds. Each source names where the entries are and how their attack bonus, save DC and dice are worked out. Empty: the sheet has no actions. |
| `multipleAttack` | [MultipleAttackRules](#multipleattackrules) | The penalty on each attack of a turn after the first. Null: every attack has the same bonus. |
| `progression` | [ProgressionRules](#progressionrules) | How many feats and skill increases a character has earned by its level, and the checks on them (ProgressionRules). Null: nothing is counted. |
| `archetypes` | [ArchetypeRules](#archetyperules) | Archetypes: groups of feats, one of them the archetype's dedication, that a character takes in place of its class's own feats (ArchetypeRules). Null: no feat belongs to an archetype as far as the rules know. |
| `featureChoices` | list of [FeatureValueChoice](#featurevaluechoice) | Features of generated content that leave the player a pick among a short list of words the system gives (FeatureValueChoice): the content's own row cannot carry the pick, so the system names the feature and says what is offered. Empty: no feature asks for such a pick. |

## AttributeRules

How ability scores are generated and adjusted.

| Key | Type | What it is |
|---|---|---|
| `methods` | list of text (a number is text too) | Methods a player may choose from: "point-buy", "standard-array", "manual". The DM can always use "manual" (typed in, capped at Max) and "printed" (a stat block's scores as the block prints them: no cap, no bonuses or increases added); imported creatures get "printed". |
| `default` | text (a number is text too) | The method a new sheet starts with, and the one a sheet that names none uses. Default `manual`. |
| `max` | whole number | Upper bound on a final score (base plus bonuses), except on a "printed" sheet. |
| `pointBuy` | [PointBuyRules](#pointbuyrules) | The budget and costs for `point-buy`; required when `methods` offers it. |
| `standardArray` | list of whole number | The fixed set of scores to assign, one per attribute, for "standard-array". |
| `bonuses` | [BonusRules](#bonusrules) | Bonuses granted by a referenced entry (a background's "+2/+1 among these abilities"). |
| `increases` | [IncreaseRules](#increaserules) | Score increases granted by entries picked in a list (an Ability Score Improvement feat). |
| `boosts` | [BoostRules](#boostrules) | The rules of the "boosts" method; required when `methods` offers it. |
| `range` | [AttributeRange](#attributerange) | A range the character's modifiers should stay in while the character is at the given level: one outside it is a warning, never a block. Not set: no range is checked. |

## PointBuyRules

Point buy (`sheetRules.attributes.pointBuy`): scores bought from a budget at a cost each.

| Key | Type | What it is |
|---|---|---|
| `budget` | whole number | The points to spend; spending more is a violation. Default 27. |
| `min` | whole number | The lowest score that may be bought, and where each score of a new point-buy sheet starts. Default 8. |
| `max` | whole number | The highest score that may be bought, before bonuses. Default 15. |
| `costs` | map of whole number | Cost of each score from Min to Max. |

## BonusRules

Bonuses a referenced entry lets the player spread over attributes (`sheetRules.attributes.bonuses`), such as a background's +2/+1.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | What the sheet calls these bonuses, and the word its messages about them start with. Default "Bonuses". |
| `fromField` | text (a number is text too) | The sheet field whose referenced entry lists the eligible attributes. |
| `property` | text (a number is text too) | The property on that entry holding the eligible attribute keys, abbreviations or labels. |
| `allocations` | list of list of whole number | Allowed distributions, e.g. [[2, 1], [1, 1, 1]]: one bonus per distinct attribute. |

## IncreaseRules

Score increases that come from picks in a ListRule: each picked entry whose Property is a positive number grants that many points, spread by the player over the attributes its OptionsProperty lists (any attribute when it lists none), and can raise a score no higher than its CapProperty (or Max). The player's choice is stored on the pick itself: `"feat-id|str:1,dex:1"`.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | What the sheet calls these increases, and the word its messages about them start with. Default "Score increases". |
| `fromList` | text (a number is text too) | The Key whose picks can grant increases. |
| `property` | text (a number is text too) | Entry property holding how many points the entry grants. |
| `optionsProperty` | text (a number is text too) | Entry property listing the attributes (keys, abbreviations or labels) the points may go to. |
| `capProperty` | text (a number is text too) | Entry property holding the highest score the increase may reach. |

## BoostRules

The `boosts` attribute method (`sheetRules.attributes.boosts`): every attribute starts at its default (a modifier of 0) and sources (an ancestry, a background, a class, a level milestone) each give boosts. A boost adds a full step (+1 to the modifier, 2 score points); at PartialFrom or above it adds half a step, and two halves make one. A flaw takes a full step away. The attributes must use the `half-minus-five` modifier and default 10 (a step is two score points), or the `value` modifier and default 0 (the attributes are modifiers: a step is 1, and a boost at PartialFrom or above is a pending partial boost that the next such boost turns into +1). A referenced entry lists its boosts in its Property: `str` (fixed), `free` (any attribute), `dex|wis` (one of those) and `-con` (a flaw).

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | What the sheet calls the boosts, and the word its messages about them start with. Default "Boosts". |
| `property` | text (a number is text too) | The entry property holding a source's boosts, a list of words as described on this class. Default `boosts`. |
| `partialFrom` | whole number | The modifier at which a boost becomes a half step. Default 4. |
| `sources` | list of [BoostSource](#boostsource) | The sources, applied in this order (it only matters for the half steps). |

## BoostSource

One source of boosts: the entry a sheet field refers to, or a level milestone with free boosts. A source's boosts all go to different attributes (a flaw is not a boost).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: names the source in the sheet's stored choices (`boost__{key}__{slot}`). |
| `label` | text (a number is text too) | The source's name as the sheet shows it, and the word its messages start with. |
| `field` | text (a number is text too) | An EntityReference actor field whose entry lists the boosts. Give this or Level. |
| `level` | whole number | A level milestone: from this level the source gives Free free boosts. |
| `free` | whole number | How many free boosts a milestone gives. Default 0. |
| `trade` | [BoostTrade](#boosttrade) | Optional: the player may give up some of the source's fixed boosts for free ones. |
| `voluntaryFlaws` | true or false | Optional, field sources only: the player may add flaws of their own on top of the entry's. They are stored beside the source's other choices (`boost__{key}__{entryId}.flaws`, one attribute each), lower that attribute, and give nothing back. No attribute takes two flaws from the source, the entry's own included. Default false. |
| `keyAlso` | [FieldProperty](#fieldproperty) | Optional, field sources only: another entry may add attributes to the source's key boost. `{ field: subclass, property: keyAttribute }`: the boost word of this source's entry that equals its own `keyAttribute` (the same Property read on the entry the source's Field names; a class's boost `dex` beside its key attribute `dex`, or `str\|dex` beside `str\|dex`) becomes a choice that also offers the attributes the other entry's property names (a rogue's racket that allows Strength). While the other entry names none, the boost is as it was. Only one word is widened, the first that matches; a stored pick that the new options leave out is a violation, as any pick is. |

## BoostTrade

The trade a source allows: give up Fixed of its fixed boosts, get Free free ones.

| Key | Type | What it is |
|---|---|---|
| `fixed` | whole number | How many fixed boosts are given up. Default 2. |
| `free` | whole number | How many free boosts come back. Default 1. |
| `flaws` | text (a number is text too) | What happens to the source's flaws once the trade is made: `keep` (they still apply) or `drop` (the trade replaces the boosts and the flaws both). Default `keep`. |

## FieldProperty

A property of the entry a sheet field references: `{ field: background, property: feat }`.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | The EntityReference actor field naming the entry. |
| `property` | text (a number is text too) | The property read from that entry. |
| `or` | [FieldProperty](#fieldproperty) | Optional fallback, read only by `containsPropertyOfField`: when the entry above has no value for its property, this field and property are read instead (a witch's spells are of her patron's tradition, a spellcaster's of her class's). |
| `also` | [FieldProperty](#fieldproperty) | Optional addition, read by `containsPropertyOfField`, `ranked[].attributeFrom` and a boost source's `keyAlso`: the names this field and property hold are joined to the first's (not read instead, as Or is). A property may hold one word or a list of words (and, for the two attribute readers, a word written `a\|b` is two attributes). A feat of a character whose ancestry holds `traits: [dwarf]` and whose heritage holds `grantsTraits: [elf]` is of the ancestry by either; a rogue's racket that allows a second key attribute adds it to the class's. |
| `except` | list of text (a number is text too) | Optional, read by `containsPropertyOfField` only: words of the property that do not count (an ancestry's creature types, `humanoid` and `plant`, are traits that say what it is, not which ancestry a feat belongs to). Compared without regard to case. |
| `stripSuffix` | text (a number is text too) | Optional, read by `containsPropertyOfField` only: an ending taken off each word read, so an entry's `id` (`fighter-class`, with `property: id`) names the word a candidate carries (`fighter`, in a class feat's traits). `id` and `name` may be read as a property here, as a condition's own property may. Compared without regard to case. |

## AttributeRange

The range of an attribute modifier at the start of play (`sheetRules.attributes.range`): at Level or below, a modifier lower than Min or higher than Max is a warning. Read on the modifier scale whatever the system's attributes are (a score is turned into its modifier), and not on a creature that prints its numbers.

| Key | Type | What it is |
|---|---|---|
| `level` | whole number | The highest level the range holds at. Default 1. |
| `min` | whole number | The lowest modifier. Required. |
| `max` | whole number | The highest modifier. Required. |

## DerivedField

A read-only number worked out from the sheet (`sheetRules.derived`): proficiency bonus, initiative.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the name formulas and other rules read the value by (`proficiencyBonus`); must not be an actor field. |
| `label` | text (a number is text too) | The value's name as the sheet shows it. |
| `description` | text (a number is text too) | One sentence on what the value is for, shown in its tooltip on the sheet and the table above how it was worked out. |
| `formula` | text (a number is text too) | A C#-style expression over the sheet's numeric fields and attribute scores, e.g. `2 + (level - 1) / 4`. Integer arithmetic; `floor`, `ceil`, `max`, `min` and `mod(key)` (an attribute's modifier) are available. |
| `category` | text (a number is text too) | A group heading for the value. Translated with the system's other headings, but this version does not group derived values by it. |
| `signed` | true or false | Whether the sheet shows the value with its sign, as a bonus (`+2`). Default true; false for a count or a threshold that is not added to anything (attacks per action `2`, critical hit from `19`). |
| `hidden` | true or false | Whether the sheet and the table leave the value out of what they show. Formulas, rules, modifiers aimed at it and a `link()` read from another sheet still see it: a number that only feeds another sheet (a familiar's extra abilities) need not be on every character. |

## FieldConstraint

Conditions the entry chosen in a single-pick reference field must meet (`sheetRules.constraints`); the field's picker offers only entries that do.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the EntityReference actor field the rule is on (`subclass`). |
| `where` | list of [RuleCondition](#rulecondition) | The conditions; each one that fails is a violation with its `message`. |

## RuleCondition

One condition on a candidate entry. Exactly one comparison is set; Property names the candidate's property ("level", "classes", "category"...), or "id"/"name"/"tags".

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the candidate's property the comparison reads. |
| `equals` | any | Candidate value equals this constant. |
| `in` | list of text (a number is text too) | Candidate value is one of these. |
| `gte` | number | Candidate numeric value >= / <= a constant. |
| `lte` | number | Candidate numeric value <= this constant (with `gte`, both must hold). |
| `equalsField` | text (a number is text too) | Candidate value equals the raw value of this sheet field (an entry id, say). |
| `orEmpty` | true or false | With EqualsField: a candidate whose property is empty (absent, null or blank text; an empty list is not read as empty) is allowed too, so an entry that names no owner is open to every owner (a heritage with no ancestry). |
| `equalsPropertyOfField` | [FieldProperty](#fieldproperty) | Candidate value equals a property of the entry a sheet field references (e.g. the feat named by the chosen background). |
| `containsNameOfField` | text (a number is text too) | Candidate list property contains the display name of the entry a sheet field references. |
| `containsPropertyOfField` | [FieldProperty](#fieldproperty) | Candidate list property contains the value of a property of the entry a sheet field references, by name or id, ignoring case (a spell whose `traditions` hold the `tradition` of the chosen class). Fails while nothing is chosen. The property read may hold a list: any of its names will do, and a Also adds the names of a second entry's property (a feat whose `traits` hold one of the chosen ancestry's `traits` or one of the chosen heritage's `grantsTraits`). |
| `contains` | text (a number is text too) | Candidate list property contains this constant (`classes` contains `Warlock`), by name or id, ignoring case. ContainsNameOfField does the same with the name of the entry a sheet field references. |
| `containsChoice` | text (a number is text too) | Candidate list property contains a value picked in another choice of the same feature (an entry choice's `where`: the spell list a Magic Initiate picked). Fails while that choice has no pick, so what depends on it offers nothing yet. |
| `containsPickOf` | [EntryPick](#entrypick) | Candidate list property contains a value picked in a choice of an entry the sheet holds, for a condition outside that entry (a list of spells of the tradition a feat's choice picked). Fails while there is no pick. |
| `equalsChoice` | text (a number is text too) | Candidate value equals a value picked in another choice of the same feature. Fails while that choice has no pick. |
| `lteField` | text (a number is text too) | Candidate numeric value <= / >= a numeric sheet field. |
| `gteField` | text (a number is text too) | Candidate numeric value >= this numeric sheet field. A candidate without the property passes. |
| `fieldDividedBy` | number | With LteField or GteField: the sheet field's value is divided by this before it is compared ("no more than half your level": `{ lteField: level, fieldDividedBy: 2 }`). Default 1. |
| `lteLookup` | [LookupRule](#lookuprule) | Candidate numeric value <= a value looked up in a referenced entry's table. |
| `lteSlotsOf` | list of text (a number is text too) | Candidate numeric value <= the highest slot level the sheet has in any of these slot pools, each one with Sources (a spell of an archetype is no higher than its slots). A list with this condition is closed while the sheet has no such slot. |
| `present` | true or false | Candidate property has a value (`true`: it is not absent, null or blank text, and not an empty list) or has none (`false`). A feat whose `archetype` is present belongs to an archetype. |
| `or` | [RuleCondition](#rulecondition) | An alternative: the condition holds when the comparison above holds or this one does (a class's own feats, or an archetype's). One level only; the alternative carries a property of its own and no message (this condition's is shown when neither holds). A condition with no comparison of its own holds whatever the alternative says. |
| `message` | text (a number is text too) | Shown when the condition fails. |

## EntryPick

A choice of one entry, for ContainsPickOf: `{ entry: witch-dedication, choice: archetype-tradition }`.

| Key | Type | What it is |
|---|---|---|
| `entry` | text (a number is text too) | Required: the id of the entry that asks for the choice. |
| `choice` | text (a number is text too) | Required: the choice's name within the entry. |

## LookupRule

Reads a value out of a row table on a referenced entry: the sheet's Field names an entry; that entry's Table property is a list of rows; the row whose RowKey equals the sheet's ByField value (or the highest row not above it) supplies Column.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the EntityReference actor field naming the entry whose table is read. |
| `table` | text (a number is text too) | Required: the entry property holding the table, a list of rows. |
| `byField` | text (a number is text too) | The sheet value the row is chosen by (with multiclass rules, their `classLevelKey`). Default `level`. |
| `rowKey` | text (a number is text too) | The column each row is keyed by. Default `level`. |
| `column` | text (a number is text too) | Required: the column whose number is read. |

## ListRule

A list of entries picked on the sheet (`sheetRules.lists`): spells, feats, fighting styles. The sheet stores the picks under Key.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the sheet key the picks are stored under, and the name other rules use for the list; must not be an actor field. |
| `label` | text (a number is text too) | The list's name as the sheet shows it, and the word its messages start with. |
| `description` | text (a number is text too) | A line of help the sheet shows with the list. |
| `targetEntityType` | text (a number is text too) | Required: the entity type the picks are of; one the system declares. |
| `where` | list of [RuleCondition](#rulecondition) | Conditions every pick must meet. With several classes, a pick is allowed when it meets them for any one class. |
| `maxCount` | [CountRule](#countrule) | How many may be picked. Null: any number. |
| `category` | text (a number is text too) | A group heading for the list. Translated with the system's other headings, but this version does not group lists by it. |
| `repeatableProperty` | text (a number is text too) | Candidate property that, when true, lets the same entry be picked more than once. |
| `repeatableWhen` | [RepeatableWhen](#repeatablewhen) | For a pack that says a feat may be taken again only in its text: an entry is repeatable when this property's text matches the pattern (`{ property: special, matches: "more than once\|multiple times" }`). Read besides RepeatableProperty; either one makes an entry repeatable. Null (the default): no entry is repeatable by its text. |
| `within` | text (a number is text too) | The key of another list of the same entry type whose picks this list narrows (an ancestry feats list is a narrower picker over the feats list): an entry picked in both gives its features once, from the other list, not as a second copy; a repeatable entry (RepeatableProperty, RepeatableWhen) is not merged: a pick of it in either list is a copy of its own. Null (the default): a feat in two lists is two copies, as it always was. |
| `grantedOnly` | true or false | Only features fill the list (Adds, an entry's `adds`): the player is offered nothing to add, and the sheet shows it only once something is in it. Default false. |
| `warnIfAlsoIn` | list of text (a number is text too) | The keys of other lists of the same entry type where holding an entry of this list a second time adds nothing (a cantrip a feat grants and one picked for the class): an entry in both is a warning on the sheet, so the player can pick another. A repeatable entry is never warned about. Empty (the default): nothing is said. |

## CountRule

A limit on a list (`maxCount`): a constant, a table lookup per class, or both, plus a number from a referenced entry.

| Key | Type | What it is |
|---|---|---|
| `value` | whole number | A fixed limit, counted once however many classes the sheet has. |
| `lookup` | [LookupRule](#lookuprule) | A limit read from each class's table and added up across classes. Unknown (no limit) until an entry is chosen. |
| `plus` | whole number | A number added to the limit. Default 0. |
| `also` | list of [LookupRule](#lookuprule) | More tables added to Lookup for every class (a subclass's own grants). |
| `fromField` | [FieldProperty](#fieldproperty) | A number on the entry a sheet field references, added once (a species' extra feat). |

## RepeatableWhen

A repeatable entry read from its text (RepeatableWhen).

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the candidate's property whose text is read (`special`); `id`, `name` and `tags` may be read too. |
| `matches` | text (a number is text too) | Required: a regular expression, matched anywhere in the text without regard to case (`more than once\|multiple times`). A pattern that is not valid makes no entry repeatable and is reported when the system loads. |
| `limits` | list of [RepeatLimit](#repeatlimit) | Caps on the copies, read from the same text (Property) the pattern is matched against. None (the default): a repeatable entry has no cap, as before. Each limit is a pattern with named groups (see RepeatLimit); the entry's cap is the lowest of what its text says. |
| `numbers` | map of whole number | The words a limit's `count` and `ordinal` groups may capture, with the number each stands for (`{ two: 2, three: 3, second: 2, third: 3 }`), without regard to case. A digit needs no entry. A captured word that is not here (and no number) makes that limit unreadable, so it is ignored. Empty (the default): only digits are read. |

## RepeatLimit

A cap on the copies of a repeatable entry (Limits): a regular expression matched anywhere in the text without regard to case, with one of two shapes of named groups. `count`: at most that many copies (`up to (?<count>\w+) times`). `ordinal` and `level`: that copy (`second` is the 2nd) needs at least that character level; every match of the pattern in the text is one such gate, and the highest copy a text names is also the most copies there are.

| Key | Type | What it is |
|---|---|---|
| `matches` | text (a number is text too) | Required: the pattern, with a `count` group, or an `ordinal` and a `level` group. |

## RankedListRule

A general ranked list (`sheetRules.ranked`): a set of keys that each hold one rank, as the skills do. Grants reach it as they reach the skills: `adds: [{ to: armor, entries: [light], rank: trained }]`, `{ to: perceptionExpert, entries: [perception] }` (the rank's sheet key), `{ to: perception, raise: 1 }`, or a choice. On a list of one key, `entries` may be left out. A list with Publish works out each key's score (Base + the attribute's modifier + the rank's value) and publishes it as a derived value under the key, where formulas, modifiers and conditions can reach it. Known limit: a published value is worked out after the features and the derived values, so a feature's amount or `when`, and a `derived` formula, that names one cannot read it (and the writer's guide does not offer it).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the list's key, and the `to` of a grant. With no List, also the one key's. |
| `label` | text (a number is text too) | The list's name on the sheet. Default: the key. |
| `ranks` | list of [RankDefinition](#rankdefinition) | The list's own ranks, lowest first (a rank's SheetKey is optional here: default String)). Or name RanksOf, not both. |
| `ranksOf` | text (a number is text too) | Use the ranks of another list: `skills`, `saves` or a ranked list with ranks of its own. |
| `list` | list of [RankedKeyDefinition](#rankedkeydefinition) | The keys the list ranks. Empty: one key, Key itself. |
| `attribute` | text (a number is text too) | The attribute whose modifier a published score adds; a key's own Attribute overrides it. |
| `attributeFrom` | [FieldProperty](#fieldproperty) | The attribute named by a property of a referenced entry (the class's key attribute), when no fixed one is given. |
| `base` | whole number | A number added to every published score (10 for a DC). |
| `publish` | true or false | Each key's score becomes a derived value under the key. |
| `hideUntrained` | true or false | A published score is shown only once the sheet has a rank in it (a spell DC, which a character who casts nothing has no use for). |

## RankDefinition

Saving throws and skills, as ranked lists. A skill's rank is the highest of: the sheet list that holds it (Ranks; by default ProficienciesKey is rank 1 and ExpertiseKey rank 2), the BackgroundProperty of the entry BackgroundField names (rank 1), a feature's grant, and the player's choices. Saving throws are ranked the same way, over the attributes: the first class's SavingThrowsProperty puts each at rank 1. What a rank adds is its Value (by default the derived field BonusKey, twice it for rank 2).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique within the list: the rank's key (`proficient`, `expert`). A grant names a rank by it, or by its number (1 is the first rank listed). |
| `label` | text (a number is text too) | The rank's name as the sheet shows it ("Expert"). Default: the key. |
| `sheetKey` | text (a number is text too) | Required (optional on a `ranked` list: default list key + rank key), unique across every ranked list: the sheet list holding the keys the player set at this rank (`skillExpertise`). |
| `value` | text (a number is text too) | What a key at this rank adds to its check: a formula over the sheet's numbers and derived values (`proficiencyBonus * 2`, `level + 4`). Empty: the rank is worth its number (1 for the first rank), which a roll formula can read. |

## RankedKeyDefinition

One key of a RankedListRule.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) |  |
| `label` | text (a number is text too) |  |
| `canonicalLabel` | text (a number is text too) | The English name, when Label is translated. |
| `attribute` | text (a number is text too) | The attribute this key adds; overrides the list's. |

## PrintedNumberDefinition

One printed number of a printed creature (`sheetRules.printed`): either `{ from, target }`, a sheet key holding the printed number and the target the condition modifiers aim at it by, `{ list, bonus, range, name }`, a list of Strikes on the sheet, or `{ list, bonus, skill }`, a list of printed skill bonuses, each aimed at its skill's check.

| Key | Type | What it is |
|---|---|---|
| `from` | text (a number is text too) | The sheet key that holds the printed number (the armor class key, a derived value, a Number field). |
| `target` | text (a number is text too) | What the number answers to: the armor class key, a derived value, a Number field, `save.<attribute>` or `check.skill.<key>`. |
| `list` | text (a number is text too) | The sheet list of Strikes, each row an attack: read by Bonus, Range and Name. With Skill, a list of skills instead. |
| `bonus` | text (a number is text too) | For a list: the key of each row's printed bonus. Required. |
| `range` | text (a number is text too) | For a list of Strikes: the key of each row's range, `melee` or `ranged`. A row without one is a melee Strike. |
| `name` | text (a number is text too) | For a list of Strikes: the key of each row's name. |
| `skill` | text (a number is text too) | Makes the list a list of skills, not Strikes: the key of each row's skill, a skill key of `sheetRules.skills` or an open subject (`lore:<subject>`). Each row's bonus then answers to `check.skill.<key>`. None: the list is Strikes. |

## MulticlassRules

Multiclassing: the sheet's ClassField is the first class, Key holds the others as `"class-id:levels"`, and LevelField stays the total character level. Every class gets its own ClassLevelKey value, so table lookups written with `byField: classLevel` read the right row for each class; list limits are summed across classes and a list entry is allowed when any one class allows it.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The sheet key holding the classes after the first, each as `"class-id:levels"`; must not be an actor field. Default `multiclass`. |
| `label` | text (a number is text too) | What the sheet calls the other classes, and the word its messages about them start with. Default "Additional classes". |
| `classField` | text (a number is text too) | Must be an EntityReference actor field: the first class. Default `class`. |
| `levelField` | text (a number is text too) | Must be an actor field: the total character level, which the other classes' levels come out of. Default `level`. |
| `classLevelKey` | text (a number is text too) | The name each class's own level goes by in table lookups (`byField: classLevel`); must not be an actor field. Default `classLevel`. |
| `prerequisitesProperty` | text (a number is text too) | Class entry property listing prerequisite options, each like `"STR 13+"` or `"DEX 13+, WIS 13+"` (all of these). Any one option is enough. |
| `requireForFirstClass` | true or false | Whether the first class must also meet its own prerequisites once you multiclass. |
| `subclassField` | text (a number is text too) | The sheet field naming the first class's subclass. Each other class stores its own after its levels: `"class-id:levels:subclass-id"`. Null: subclasses are not tracked per class. |
| `subclassClassProperty` | text (a number is text too) | The subclass entry's property naming the class it belongs to; the sheet offers a class only its own subclasses. |
| `subclassLevel` | whole number | The class level at which a subclass can be chosen; a subclass before it is a violation. |

## SlotPoolRule

One pool of expendable slots. For each of the sheet's classes, the class entry's Table row at that class's level supplies Column: either `"4/3/2"` (slots per slot level from 1 up) or, when SlotLevelColumn is set, a count of slots that are all of the level in that column. Classes are filtered by their CasterTypeProperty. When two or more classes contribute and Combine is set, their weighted levels are added up and looked up in the combined table instead. During play each slot level is a resource: `{Key}_{level}` (remaining) and `{Key}_{level}_Max`.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the prefix of the pool's sheet keys (`slots_1`, `slots_1_Max`). Default `slots`. |
| `label` | text (a number is text too) | The pool's name as the sheet and the table show it. Default "Spell slots". |
| `unit` | text (a number is text too) | One slot, as a button's label and the table log name it ("spell slot": "Use a level 3 spell slot"). The pool's label when not set. Translated through the system's values, like the label. |
| `levelLabel` | text (a number is text too) | The word the system uses for a slot's level (`Rank`), shown before the number on the slot rows, in the cast picker and in the table log ("Rank 2") in place of "Level 2"; translated like any system text. Null: "Level". |
| `field` | text (a number is text too) | The sheet field naming the class entry, and the sheet value whose row is read (with multiclass rules, use their ClassLevelKey). |
| `byField` | text (a number is text too) | The sheet value whose row of the table is read. Default `level`. |
| `also` | list of text (a number is text too) | More sheet fields whose entries may add slots to the class's: an entry with the same table, by the same level, gives its row's slots besides the class's own (a wizard's school, with one more slot of each rank). An entry without the table adds none. |
| `table` | text (a number is text too) | Required: the class entry property holding the table, one row per level (each row's `level` is its key). Default `spellcasting`. |
| `column` | text (a number is text too) | Required: the row's column with the slots. Default `slots`. |
| `slotLevelColumn` | text (a number is text too) | When set, the row's column giving the level of every slot, and `column` is then a plain count (pact magic). None: `column` reads `"4/3/2"`. |
| `casterTypeProperty` | text (a number is text too) | The class entry property with its caster type, which `includeCasterTypes`, `excludeCasterTypes` and `combine.weights` read. Default `casterType`. |
| `includeCasterTypes` | list of text (a number is text too) | Only classes with one of these caster types count (empty: any). |
| `excludeCasterTypes` | list of text (a number is text too) | Classes with one of these caster types do not count. |
| `combine` | [SlotCombineRule](#slotcombinerule) | How two or more contributing classes combine into one table. Null: each class's slots are added up level by level. |
| `recoversOn` | list of text (a number is text too) | Rest names that refill this pool ("Short Rest", "Long Rest"); the table offers one button per name. A name may also be a moment the system declares in `moments`: the table's moment command and the sheet's moments panel then refill the pool, and no rest button is named after the moment. `dawn` refills it at the table only (the sheet's panel offers declared moments). |
| `prepared` | [PreparedSlotsRule](#preparedslotsrule) | Opt-in: a class (any one of the pool's own classes) whose `prepared.property` equals `prepared.equals` prepares a spell into each slot at its daily preparations, and casts from the slot it prepared the spell in. The sheet then keeps, for each slot, the spell in it (`{key}_{level}_s{i}_Spell`) and whether it is spent (`{key}_{level}_s{i}`, a counter of 1 that this pool's moments refill), and an action that spends the pool offers only the unspent slots holding its spell. Null (or no class that matches): the pool counts its slots of each level and any slot of the spell's level or higher (`higherSlots` of the action) pays. |
| `sources` | list of [SlotSourceRule](#slotsourcerule) | Slots that entries the character holds give, in place of a class's table (an archetype's spellcasting feats): each source is one way of casting with the entries that give its slots. Set, the pool reads no class (Field, Table and the caster types are not used). Empty (the default): the class's table. |
| `lists` | list of text (a number is text too) | With Sources, required: the lists whose picks give the slots (`[feats, classFeats]`). |
| `trade` | [SlotTradeRule](#slottraderule) | Opt-in: slots of this pool the player may trade for others at the daily preparations, while a feature allows it. Null: none. |

## SlotCombineRule

How several classes' slots combine: each class adds its level times its caster type's weight (rounded per Rounding), and the sum picks a row of Table (row 1 is caster level 1).

| Key | Type | What it is |
|---|---|---|
| `weights` | map of number | Caster type -> how much each of its class levels counts (`full: 1, half: 0.5`); a type not listed counts 0. |
| `rounding` | text (a number is text too) | "up", "down" or "nearest", applied once to the weighted sum of every class's levels. |
| `table` | list of text (a number is text too) | Slots per caster level, each like `"4/3/2"`. |

## PreparedSlotsRule

When a slot pool's classes prepare a spell into each slot (Prepared): the class entry's Property holds Equals (ignoring case).

| Key | Type | What it is |
|---|---|---|
| `always` | true or false | For a pool with Sources, which has no class to ask: every slot of it is prepared. Property and Equals are then not needed. |
| `property` | text (a number is text too) | Required (unless Always): the property of the class entry (the pool's own `field`) that tells a preparing caster from another (`casting`). |
| `equals` | text (a number is text too) | Required (unless Always): the value of that property that means the class prepares (`prepared`). |

## SlotSourceRule

One way of casting whose slots come from entries the character holds (Sources), such as one archetype's spellcasting feats.

| Key | Type | What it is |
|---|---|---|
| `entries` | map of map of whole number | Required: each entry's id, and the slots it gives: the level reached (the pool's `byField`) and the level of the one slot it then gives (`{ basic-wizard-spellcasting: { 4: 1, 6: 2, 8: 3 } }`: a slot of the 1st rank at level 4, of the 2nd at 6 and of the 3rd at 8). |
| `oneMore` | list of text (a number is text too) | The ids of entries that give one more slot of each level this source has, except the highest ExceptTop of them. |
| `exceptTop` | whole number | How many of the source's highest slot levels OneMore leaves as they are. Default 2. |

## SlotTradeRule

Slots traded for others (Trade): Give slots of one level for one more slot up to UpTo levels higher, once for each level gained and only of a level the pool already has; and, with List, slots given up for more picks of a list. The slots a trade gives are not traded again. The sheet keeps the level given up (`{key}_trade_{level}`, `{key}_trade_list`).

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of the feature that allows the trade, matched like Feature. |
| `source` | text (a number is text too) | The id of the entry that carries the feature. Empty: any entry. |
| `whenChoice` | [ChoiceGate](#choicegate) | Only while the sheet's pick of a FeatureValueChoice is this word. Null: whatever was picked. |
| `label` | text (a number is text too) | Required: the heading over the trades on the sheet; translated like any system word. |
| `give` | whole number | How many slots of one level a trade takes. Default 2. |
| `upTo` | whole number | How many levels above the slots given up the new slot may be. Default 2. |
| `highest` | whole number | The highest slot level that takes part, given or gained. Null: every level. |
| `list` | text (a number is text too) | The key of a list with a `maxCount` that slots may be traded for more picks of (`cantrips`). Null: only slots for slots. |
| `listGive` | whole number | With List: how many slots of one level that trade takes. Default 1. |
| `listMore` | whole number | With List: how many more picks the trade gives. Default 2. |

## ChoiceGate

A condition on the pick of a FeatureValueChoice: it holds when the sheet's pick of that choice is Is.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | The feature that carries the choice, as written in `featureChoices`; left out: the feature of the rule the gate is on. |
| `source` | text (a number is text too) | The id of the entry that carries it, as written in `featureChoices`; left out: the source of the rule the gate is on. |
| `choice` | text (a number is text too) | Required: the choice's id in `featureChoices`. |
| `is` | text (a number is text too) | Required: the word the pick must be (one of the choice's options, ignoring case). |

## HitPointRules

Maximum hit points from the sheet's classes. Levels are taken first class first, then the other classes in order. The very first level gives what FirstLevel says (the full hit die by default), every later level the die's Average (or the player's roll in "rolled" mode), plus the Attribute modifier, never less than MinimumPerLevel. Because the modifier is read from the final score, raising Constitution raises maximum hit points for every level at once. The result is written to Key only while the sheet's ModeKey is not "manual" (a sheet without the key is manual, so existing characters and imported creatures keep their numbers).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Sheet key that receives the maximum (the primary resource's max key). |
| `currentKey` | text (a number is text too) | Sheet key of current hit points: it follows the maximum when it was at full health. |
| `classField` | text (a number is text too) | Must be an EntityReference actor field: the first class, whose entry has the hit die. Default `class`. |
| `levelField` | text (a number is text too) | Must be an actor field: the character's total level. Default `level`. |
| `dieProperty` | text (a number is text too) | Class entry property holding the hit die, like "d10". |
| `attribute` | text (a number is text too) | Required: the attribute whose modifier is added per level (5e: "con"). |
| `minimumPerLevel` | whole number | The least a level gives once the modifier is added. Default 1. |
| `firstLevel` | text (a number is text too) | What the character's very first level gives: FullDie, or "average" for the die's average. |
| `average` | text (a number is text too) | The gain a level takes in place of a roll: HalfPlusOne (a d10 gives 6) or Half (a d10 gives 5). |
| `modes` | list of text (a number is text too) | "average", "rolled" or "manual". |
| `default` | text (a number is text too) | The mode a new sheet starts in, and the one used when a sheet names a mode not in `modes`; must be one of `modes`. Default `average`. |
| `modeKey` | text (a number is text too) | The sheet key holding the sheet's mode; must not be an actor field. Default `hpMode`. |
| `rollsKey` | text (a number is text too) | Sheet key holding the player's rolls for levels 2 and up, in level order. |
| `perLevelBonus` | [FieldProperty](#fieldproperty) | Entries whose number adds to every level's gain (Dwarven Toughness): the sheet field that names the entry and the property holding the bonus. |
| `flatProperty` | text (a number is text too) | A class entry property holding the hit points a level gives, in place of a hit die (no rolls): every level, the first too, gives that number plus the Attribute modifier (never less than MinimumPerLevel). Null: hit dice, as above. Cannot be combined with FirstLevel or Average written out. A sheet without a mode follows the rules (the Default mode), where a die-based sheet is manual. |
| `once` | [FieldProperty](#fieldproperty) | With FlatProperty: the hit points an entry adds once, whatever the level (an ancestry's): the sheet field that names the entry and the property holding the number. |

## ArmorClassRules

Armor class. With body armor worn: its base plus the Dexterity modifier (limited by the armor's cap, none for a cap of 0). Without: the best of Unarmored and the classes' own formulas (ClassFormulaProperty, such as 10 + Dex + Con). Then every equipped item's bonus, the bonus of picks in BonusLists and the sheet's MiscField are added. Written to Key while ModeKey is "auto"; a sheet without that key is manual.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The sheet key that receives the armor class. Default `armorClass`. |
| `modeKey` | text (a number is text too) | The sheet key holding `auto` or `manual`: new sheets start `auto`; must not be an actor field. Default `acMode`. |
| `unarmored` | text (a number is text too) | Required: the formula over the sheet's numbers when nothing is worn and no class formula is better (5e: "10 + mod(dex)"). |
| `dexAttribute` | text (a number is text too) | Required: the attribute added to body armor's base, up to its cap (5e: "dex"). |
| `classFormulaProperty` | text (a number is text too) | Class entry property with an unarmored formula, and the one saying a shield is still allowed. |
| `classShieldProperty` | text (a number is text too) | Default `unarmoredDefenseShield`: a class entry property that, when false, means the class's unarmored formula does not count while a shield is carried. Absent: it does. |
| `typeProperty` | text (a number is text too) | Item properties: the armor type ("light", "medium", "heavy", "shield"), the base AC of body armor, its Dexterity cap (absent: uncapped; 0: no Dexterity), and the flat bonus any item gives. |
| `baseProperty` | text (a number is text too) | The item property with body armor's base armor class; an item that has it is body armor. Default `armorBase`. |
| `dexCapProperty` | text (a number is text too) | The item property capping the Dexterity added to body armor (absent: no cap; 0: none added). Default `armorDexCap`. |
| `dexCapLimitsOnlyBonus` | true or false | True when the cap is a maximum of the Dexterity bonus only: a cap of 0 lets a negative modifier through (the armor does not hide a clumsy wearer's penalty). False (the default): a cap of 0 or less adds no Dexterity either way. |
| `bonusProperty` | text (a number is text too) | The property with a flat bonus, on any equipped item (a shield, a ring) or on a pick in `bonusLists`. Default `armorClassBonus`. |
| `shieldType` | text (a number is text too) | The TypeProperty value that marks a shield. |
| `bonusLists` | list of text (a number is text too) | Lists whose picks may add BonusProperty (a fighting style feat), and the pick property that limits the bonus to wearers of body armor. |
| `requiresArmorProperty` | text (a number is text too) | The pick property that, when true, gives its bonus only while body armor is worn. Default `armorClassRequiresArmor`. |
| `miscField` | text (a number is text too) | Numeric sheet field for everything else (a spell, a magic effect). |
| `rank` | [RankLookup](#ranklookup) | Adds the rank value of the worn body armor's category (its Property), or of Unarmored when none is worn, from a `sheetRules.ranked` list. An untrained or unlisted key adds nothing. |
| `shieldRaisedEffect` | text (a number is text too) | The effect (a name in the system's `effects` or `conditions`) that must be held for an equipped shield's bonus to count. A shield raised at the table is that effect on the creature. The effect has no modifiers of its own: the engine adds the shield's own number while the effect is held. When the effect is not held the breakdown still lists what raising the shield would give, as a line that does not count toward the total. Unset (the default): an equipped shield always counts. |
| `shieldBonusType` | text (a number is text too) | The modifier type of an equipped shield's bonus (`modifierTypes`), so that it stacks with other bonuses of that type by the system's rule for it (a type that keeps the highest never adds to another of its type). Unset (the default): untyped, which adds up. |
| `raise` | [RaiseShieldRules](#raiseshieldrules) | A table button that puts ShieldRaisedEffect on the creature that wears the shield. Needs ShieldRaisedEffect. Unset (the default): no button. |
| `block` | [ShieldBlockRules](#shieldblockrules) | What a raised shield takes from a blow, and how it wears out. Needs ShieldRaisedEffect and an inventory. Unset (the default): shields have no hit points and block nothing. |
| `penalties` | [ArmorPenaltyRules](#armorpenaltyrules) | Penalties the worn armor and shield put on checks and on Speed, and how a high enough attribute removes or eases them. Unset (the default): worn items add no such penalties. |

## RankLookup

Reads a rank value from a ranked list by a property of an entry: the worn body armor's category for armor class, a weapon's category for an attack.

| Key | Type | What it is |
|---|---|---|
| `list` | text (a number is text too) | Required: the key of a `sheetRules.ranked` list. |
| `property` | text (a number is text too) | Required: the entry property naming the key (`armorCategory`). |
| `unarmored` | text (a number is text too) | Armor class only: the key that counts when no body armor is worn. |
| `byGroup` | [RankByGroup](#rankbygroup) | An action's rank only: features that let the player pick one group of the entries (a weapon group) and raise the rank of that group's entries. An entry in the picked group uses the higher of its own key's rank and the group rank for its key. Off when not given. |
| `byEntry` | [RankByEntry](#rankbyentry) | An action's rank only: features that raise the rank of the one entry a referenced entry names (a faith's favored weapon). The entry uses the higher of its own key's rank and that rank. Off when not given. |
| `asCategory` | list of [RankAsCategory](#rankascategory) | An action's rank only: features that let an entry count as one of another category, for its rank (a weapon "treated as" a simple or martial one, for proficiency). The entry uses the higher of its own category's rank and the other category's, and the group and favored-entry raises are tried for each of the categories it counts as. Off when not given. |

## RankByGroup

Group picks that raise an action's rank (ByGroup). Each From item names a feature the sheet has (a class feature at its level); once the sheet has it, the player picks one value of Property (a weapon group) for it, stored as `choice__{entryId}__{choice}` and warned about until made. The entries whose Property equals the pick take the item's rank for their key, when that is higher than the rank they already hold. Nothing is added to a rank the feature's own `adds` already give: the higher of the two counts.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the entry property that names the group (`group`). |
| `type` | text (a number is text too) | Required: the entity type whose entries' values of Property are the groups on offer (`weapon`); homebrew entries count. |
| `label` | text (a number is text too) | What the pick is called in the warning ("choose 1 more weapon group"); translated as a system word. Default: Property. |
| `from` | list of [GroupRankGrant](#grouprankgrant) | The features that ask for a pick. Needs at least one. |

## GroupRankGrant

One feature that asks for a group pick and what the pick is worth (From).

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the feature's name, matched exactly (feature rows have no key); the sheet must have it (a class feature at its level). |
| `source` | text (a number is text too) | The id of the entry that carries the feature (`fighter-class`), for a name two entries share. Empty: any entry. |
| `choice` | text (a number is text too) | Required, unique among the grants: the choice's id within its entry; the pick is stored under `choice__{entryId}__{choice}`. It may not contain `__`. |
| `ranks` | map of text (a number is text too) | Required: the rank an entry of the picked group gets, by the key the list ranks (a weapon's category): `{ simple: master, advanced: expert }`. A key left out gets nothing. |

## RankByEntry

Ranks for the one entry a referenced entry names (ByEntry): the weapon a faith's entry names as its favored one.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the EntityReference actor field whose entry names the entry (`faith`). |
| `property` | text (a number is text too) | Required: the property of that entry that holds the id of the favored entry (`favoredWeapon`). |
| `from` | list of [EntryRankGrant](#entryrankgrant) | The features that give the rank. Needs at least one. |

## EntryRankGrant

One feature that gives the named entry a rank (From).

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the feature's name, matched exactly; the sheet must have it (a feature at its level). |
| `source` | text (a number is text too) | The id of the entry that carries the feature, for a name two entries share (a doctrine's "Third Doctrine"). Empty: any entry. |
| `rank` | text (a number is text too) | Required: the rank the entry gets, whatever its key, by the rank's key. |

## RankAsCategory

A feature that makes some entries count as another category for an action's rank (AsCategory): the weapons of an ancestry's familiarity feat, or the advanced weapons of a group the player picked. The sheet must have the feature (a class feature at its level, or a picked feat). An entry whose own category is a key of Map also counts as the category it maps to, once: a martial weapon treated as simple does not go on to count as unarmed, and a weapon treated as martial by one feature is not treated as simple by another's map. The entry then uses the higher of its own rank and each such category's, never lower. Which entries: the ones in the group the player picks for Choice (needs the rank's `byGroup`, which names the groups), or the ones that fit Fits or are listed in Entries.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the feature's name, matched exactly (feature rows have no key); the sheet must have it. |
| `source` | text (a number is text too) | The id of the entry that carries the feature (a feat), for a name two entries share. Empty: any entry. |
| `choice` | text (a number is text too) | A group pick: the id of the choice within the feature's entry; the player picks one group (as `byGroup`'s items do, stored under `choice__{entryId}__{choice}`, warned about until made) and the entries of that group are the ones this reaches. Unique among the group picks, no `__`. Needs the rank's `byGroup`. Left out: Fits and Entries pick the entries. |
| `fits` | list of [DamageVariant](#damagevariant) | Selects the entries that fit any one of these, each read like Fits (an attack kind, a trait of a property; its `bonus` is not used). |
| `entries` | list of text (a number is text too) | Selects the entries with one of these ids; an entry that fits any one of Fits or is listed here is reached. |
| `map` | map of text (a number is text too) | Required: the category an entry also counts as, by the key of its own category (`{ martial: simple, advanced: martial }`), both keys of the rank's list. A category left out is not changed. |

## DamageVariant

A damage bonus for the entries it fits: Attack is the entry's `use.attack` (`melee`), and Property with Has a trait of the entry's property. Both given: both must hold. Bonus is a formula, read like DamageBonus.

| Key | Type | What it is |
|---|---|---|
| `attack` | text (a number is text too) | The kind of attack the entry's `use.attack` must be (`melee` or `ranged`). Left out: any. |
| `property` | text (a number is text too) | The entry property that lists traits (`traits`), read with Has. |
| `has` | text (a number is text too) | A trait that the entry's Property must list (ignoring case). Left out: no trait is needed. |
| `bonus` | text (a number is text too) | Required. |
| `attribute` | text (a number is text too) | A damage variant only: the attribute this damage runs on (`str`), so the roll also reads `damage.str` and what weakens that attribute reaches it. Left out: none. |

## RaiseShieldRules

The table's way of raising a shield (Raise): one button that gives the creature ShieldRaisedEffect for a number of turns.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: the button's words, translated like the system's other words ("Raise a Shield"). |
| `rounds` | whole number | How many of the creature's own turn boundaries the effect lasts before it ends. Default 1. |
| `expiry` | text (a number is text too) | Which of the creature's turn boundaries counts down: `startOfTurn` (the effect ends when the creature's next turn starts) or `endOfTurn`. Default `startOfTurn`. |

## ShieldBlockRules

Blocking a blow with a raised shield (Block). The shield takes its hardness off the damage; what is left hurts both the creature and the shield. A shield at or under its broken threshold gives no armor class and blocks nothing until it is repaired; at 0 it is destroyed. The hit points lost are kept on the inventory line of the shield.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: the words of the tick box on the damage, translated like the system's other words ("Shield Block"). |
| `hardnessProperty` | text (a number is text too) | The shield's property with the damage it takes off a blow. Default `hardness`. |
| `hitPointsProperty` | text (a number is text too) | The shield's property with its hit points; a shield without them never wears out. Default `hp`. |
| `brokenProperty` | text (a number is text too) | The shield's property with the hit points at or under which it is broken. Default `brokenThreshold`. |
| `damageTypes` | list of text (a number is text too) | The damage types that can be blocked, from `vitals.damage.types`. Empty (the default): all of them. Damage of no named type is the GM's to judge. |
| `from` | list of [FeatureReference](#featurereference) | Who can block: any one of these features. Empty (the default): whoever has a shield raised. |

## FeatureReference

A feature the sheet has now (a class row at its level, a picked feat), by its name.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the feature's name. |
| `source` | text (a number is text too) | The id of the entry that carries the feature (a class, a subclass, a feat); left out: any entry with a feature of that name. |

## ArmorPenaltyRules

Penalties of worn items (Penalties): an item's check penalty reaches the checks of the skills that read CheckTargets, its speed penalty reaches SpeedTarget. Only equipped items count, body armor and shields alike. The penalties are untyped modifiers named for the item, so they show in the breakdown of what they reach. An item whose StrengthProperty the wearer's StrengthAttribute modifier meets loses its check penalty and has its speed penalty eased by SpeedEase (never past none); an item with no such property is never eased.

| Key | Type | What it is |
|---|---|---|
| `checkProperty` | text (a number is text too) | The item property with the penalty to checks, as a negative number. Default `checkPenalty`. |
| `speedProperty` | text (a number is text too) | The item property with the penalty to speed, as a negative number. Default `speedPenalty`. |
| `strengthProperty` | text (a number is text too) | The item property with the attribute modifier that removes the check penalty and eases the speed penalty. Default `strength`. |
| `strengthAttribute` | text (a number is text too) | Required: the attribute whose modifier is compared with StrengthProperty. |
| `checkTargets` | list of text (a number is text too) | The roll targets the check penalty reaches (`check.str`, `check.dex`). The penalty is put on each skill that reads one of them, as a modifier of that skill alone (`check.skill.{key}`), so a trait can leave a skill out and an attribute check is untouched. |
| `speedTarget` | text (a number is text too) | The modifier target the speed penalty reaches (a sheet kind's value, such as `speed`). Empty: no speed penalty. |
| `speedEase` | whole number | How much meeting the strength requirement lowers the speed penalty, in the same unit as the penalty. Default 0: it never does. |
| `traitsProperty` | text (a number is text too) | The item property with the list of trait keys. Default `traits`. |
| `skipTraits` | map of list of text (a number is text too) | Traits whose holders do not take the check penalty on the named targets (`check.skill.{key}`), whatever the attribute: trait key to targets. |
| `keepTraits` | map of list of text (a number is text too) | Traits whose holders keep the check penalty on the named targets (`check.skill.{key}`) even when the strength requirement is met: trait key to targets. |

## InventoryRules

The items a sheet carries, stored under Key as `"item-id|qty:2,equipped:1"`. Items may come from any of Types. At most one suit of armor and one shield may be equipped.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The sheet key the items are stored under; must not be an actor field. Default `inventory`. |
| `label` | text (a number is text too) | What the sheet calls the inventory, and the word its messages start with. Default "Equipment". |
| `types` | list of text (a number is text too) | The entity types items may be of; each must be one the system declares. Default `[equipment]`. |
| `quantityChoice` | text (a number is text too) | The name the item's quantity is stored under after its id (`qty:2`); none stored is 1. Default `qty`. |
| `equippedChoice` | text (a number is text too) | The name that marks an item worn or wielded (`equipped:1`). Default `equipped`. |
| `weightProperty` | text (a number is text too) | The item property holding one item's weight; the sheet adds them up, times their quantities. |
| `weight` | [InventoryWeightRules](#inventoryweightrules) | How the weight of an item is read when the item property is text (a printed Bulk: `2`, `L`, `-`) rather than a number. None (the default): WeightProperty is a number and the sheet adds it up, as before. When set, it replaces WeightProperty. |
| `weightUnit` | text (a number is text too) | The word the total is shown with ("lb"), translated like the system's other words. None shows the number alone. |
| `capacity` | text (a number is text too) | A formula for how much a character can carry ("str * 15"); it may read derived values, so a feature can change it. Carrying more is a warning. None: no limit. |
| `encumbered` | [InventoryEncumbrance](#inventoryencumbrance) | A limit under Capacity: while the carried weight is above it, a condition of the system holds by itself, and goes when the weight is at or below it. None: nothing is derived from what is carried. |
| `coins` | [InventoryCoins](#inventorycoins) | The money a sheet keeps, as number fields: the inventory shows them as a purse, they can be handed over like items, and they weigh something when carried. None (the default): the system keeps no money. |
| `sizes` | [InventorySizes](#inventorysizes) | How the size of the character changes what is carried: the limits are scaled and some items count as lighter. Needs Weight (it converts the weights that item properties print as text). None (the default): every character carries by the same numbers. |
| `runeType` | text (a number is text too) | The entity type of the runes an item may carry (docs/ITEM_RUNES_DESIGN.md). A rune is attached to an inventory pick as the choice `rune.{id}` (`"ledge-axe\|equipped:1,rune.edge-1:1"`). While the item is equipped, the rune's `modifiers` reach the sheet as typed modifiers (on a weapon, `attack` and `damage` reach that weapon alone), its `extraDice` add copies of the weapon's damage dice, and its `slots`, `group` and `appliesTo` are checked. None: the item carries no runes. |
| `kits` | list of [InventoryKitSource](#inventorykitsource) | Where the starting gear is printed as lettered options (`(a) Chain Mail, 8 Javelins, and 4 GP; or (b) 155 GP`): the guided creation offers each option as a kit to take with one press. Only names that match an item of Types are added. Empty (the default): the text is only shown. |

## InventoryWeightRules

How a weight that an item prints as text counts toward what is carried (Weight). A number is that much. The light word counts as a light item, and Per light items make 1 (the light items of the whole load are counted, then divided, and the remainder is dropped). A negligible word counts nothing, and so does an empty or missing value. A value that is none of these is reported once, by item, and counts nothing. Each item's weight is for one of it; its quantity multiplies it.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | The item property holding the weight as text. Default `weight`. |
| `light` | [InventoryLight](#inventorylight) | The word for a light item, and how many make 1. None: no word means light. |
| `negligible` | list of text (a number is text too) | Words that count for nothing (a dash for an item that weighs next to nothing). Compared without regard to case. |

## InventoryLight

The light item of InventoryWeightRules: its word, and how many of them make 1.

| Key | Type | What it is |
|---|---|---|
| `value` | text (a number is text too) | The word an item prints for light (`L`). Compared without regard to case. |
| `per` | whole number | How many light items make 1; 1 or more. Default 10. |

## InventoryEncumbrance

A limit on what is carried that brings a condition (Encumbered).

| Key | Type | What it is |
|---|---|---|
| `above` | text (a number is text too) | A formula for the greatest weight carried without the condition ("5 + mod(str)"); carrying more brings it. A load of exactly this is not over it. Attribute scores in the formula are the character's totals. |
| `condition` | text (a number is text too) | The condition that holds while the load is over the limit, as the system's `conditions` name it. Its modifiers and what it implies apply wherever conditions do; it is never stored, so it cannot be removed by hand, and a GM who also lists it by hand has it once. |

## InventoryCoins

The weight of coins (Coins). The coins of every field in Fields are added up whatever the denomination, divided by Per and rounded down, and that many whole units are added to what is carried. Coins are not items: they never join the light-item pool and size does not convert them.

| Key | Type | What it is |
|---|---|---|
| `fields` | list of text (a number is text too) | The keys of the actor fields (Number) that hold a count of coins. |
| `per` | whole number | How many coins make 1 unit of weight; 1 or more. Default 1000. |

## InventorySizes

How a character's size changes what it carries (Sizes). The size is the text of the actor field Field; a value that is empty, is not a key of By or no field holds is the standard size, which changes nothing and is never a problem.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | The key of the actor field that holds the size (a dropdown, stored as the option name). |
| `by` | map of [InventorySize](#inventorysize) | The conversions by size name, compared without regard to case. |

## InventorySize

What one size changes. Thresholds are ordered, not exact: an item whose printed weight is at or below Negligible counts nothing; above that and at or below Light it counts as one light item; above Light it counts as printed. A threshold is a number or the light word (below every number). All of it is done for each item before the light items are divided, so converted items join the light pool.

| Key | Type | What it is |
|---|---|---|
| `limit` | number | What the encumbrance limit and the carrying capacity are multiplied by (0.5, 2, 4). The result is rounded down to a whole number. Default 1. |
| `light` | text (a number is text too) | The greatest printed weight that counts as one light item. None: no item is converted to light by its number. |
| `negligible` | text (a number is text too) | The greatest printed weight that counts as nothing. None: no number counts as nothing. |
| `negligibleAsLight` | true or false | The weight words that count for nothing at the standard size (the dash) count as one light item instead. An empty or missing weight still counts nothing. |

## InventoryKitSource

An entry's text that prints starting gear (Kits).

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the sheet field that references the entry (`class`, `background`). |
| `property` | text (a number is text too) | Required: the entry's property that holds the text (`startingEquipment`). |

## SkillRules

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | What the sheet calls the skills, and the word its messages about them start with. Default "Skills". |
| `bonusKey` | text (a number is text too) | The derived value skill and save bonuses add (5e: "proficiencyBonus"). Required unless Ranks and `saves.ranks` are both named, since it is what a default rank is worth. |
| `proficienciesKey` | text (a number is text too) | The sheet list of skills the player marked proficient, by key or label. Default `skillProficiencies`. |
| `expertiseKey` | text (a number is text too) | The sheet list of skills with expertise (the bonus counted twice); expertise without proficiency is a warning. Default `skillExpertise`. |
| `classField` | text (a number is text too) | The sheet field naming the first class, whose saving throws and skill choices count. Default `class`. |
| `savingThrowsProperty` | text (a number is text too) | The class entry property listing the attributes (keys, abbreviations or labels) whose saving throws are proficient. Default `savingThrows`. |
| `backgroundField` | text (a number is text too) | The sheet field naming the entry that grants skills on its own (a background). Default `background`. |
| `backgroundProperty` | text (a number is text too) | The property on that entry listing the skills it grants. Default `skillProficiencies`. |
| `backgroundChoices` | true or false | Whether a word of that list written `a\|b` (or `a\|b\|c`) is a choice among those skills, left to the player as a pick of the first rank (stored as the choices of a feature are: `choice__{entryId}__background-skills`, with `-2`, `-3` for a second and third such word). Off by default, and then a word that names no skill grants nothing. A skill the entry or the first class already trains (a fixed grant read before the pick) is not offered. |
| `warnRepeatedTraining` | true or false | Whether a skill that two sources both make trained is a warning on the sheet. The book's rule gives the second source's training to another skill of the player's choice instead; the sheet has no shape for moving it, so it says so and the player ticks the other skill themself. The sources that count are the background, a feature's fixed grant and a choice, each at the first rank; a rank step up (a raise) does not. Off by default. |
| `open` | list of [OpenSkillDefinition](#openskilldefinition) | Open-ended skills (a Lore: each subject, a trade or a place or a kind of creature, is a skill of its own, with its own rank). A rank list may then hold `{key}:{subject}` (`lore:scribing`) beside the fixed List; each subject held at any rank is a skill row of the sheet. Empty (the default): the skills are the fixed list and nothing else, and a key that is none of them is a warning. |
| `backgroundFeat` | [BackgroundFeatRule](#backgroundfeatrule) | A feat the background grants (BackgroundFeatRule): the entry property that names it and the list it goes into. Null: none. |
| `classChoicesProperty` | text (a number is text too) | The first class's property saying how many skills it lets a character choose: a number, or text whose first number is it ("Choose 2: Acrobatics, …"). More chosen than that (beyond the background's) is a warning, since a species or feat may grant more. |
| `list` | list of [SkillDefinition](#skilldefinition) | The skills, in the order the sheet shows them. |
| `passives` | list of [PassiveRule](#passiverule) | Scores worked out from a skill's bonus (passive Perception). |
| `ranks` | list of [RankDefinition](#rankdefinition) | The ranks a skill can hold, lowest first, each with the sheet list that holds the skills the player set at it and what it is worth. A skill's rank is the highest list that holds it, or that a feature, the background or a choice gives. Left out, the ranks are the two lists above: `proficient` (ProficienciesKey, worth BonusKey) and `expert` (ExpertiseKey, worth twice it). Naming ranks makes ProficienciesKey and ExpertiseKey unused. |
| `saves` | [SaveRules](#saverules) | Saving throws as a ranked list over the attributes; see SaveRules. Left out: one rank, as described there. |

## OpenSkillDefinition

An open-ended skill (Open): the family a subject belongs to. Its subjects are written `{Key}:{subject}` in the rank lists, rank as the fixed skills do.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the word before the colon in a rank list name (`lore`). No fixed skill may share it. |
| `label` | text (a number is text too) | The family's name as the sheet shows it ("Lore"). |
| `canonicalLabel` | text (a number is text too) | The family's name in the system's own language, set when a translation changes Label: a subject typed with either word is the same subject. |
| `attribute` | text (a number is text too) | The attribute every subject's bonus adds. Required: the key of one of the system's attributes. |
| `format` | text (a number is text too) | How a subject's row is named: `{0}` is the subject, capitalized ("Scribing"). Default: the subject, a space, then Label ("Scribing Lore"). A translation words it in its own order. |
| `backgroundProperty` | text (a number is text too) | The property of the background entry (the skills' BackgroundField) that names a subject the background trains, as text. A single word, or two joined by `or`, names the subject (or a choice between the two); any longer text is a description the player turns into a subject, which the sheet asks for. Null: the background grants none. |

## BackgroundFeatRule

A feat a background grants beside its skills (BackgroundFeat): the background entry's Property is a list of feat ids (a reference list): one id, or two when the skill the player picks decides which (the n-th id goes with the n-th option of the background's `a|b` skill word). A single id as text, or two joined by `|`, is read the same way. The feat goes into List as a grant, which takes no slot.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the background entry's property holding the feat ids (a list, one id, or ids joined by `\|`). |
| `list` | text (a number is text too) | Required: the key of the list the feat is put in; one of `sheetRules.lists`. |

## SkillDefinition

One skill: the attribute whose modifier it uses.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the skill's key (`athletics`). Sheets and entries may name a skill by its key or its label. |
| `label` | text (a number is text too) | The skill's name as the sheet shows it ("Athletics"). |
| `canonicalLabel` | text (a number is text too) | The label as system.yaml wrote it. Sheets and backgrounds list skills by it ("Athletics"), so the rules match on it even when a localized copy shows Label in another language. |
| `attribute` | text (a number is text too) | Required: the attribute key whose modifier the skill adds (`str`). |

## PassiveRule

A score of the form base + a skill's bonus (passive Perception is 10 + Perception).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The passive score's key (`passivePerception`). |
| `label` | text (a number is text too) | Its name as the sheet shows it ("Passive Perception"). |
| `skill` | text (a number is text too) | Required: the key of the skill in `list` whose bonus is added. |
| `base` | whole number | The number the skill's bonus is added to. Default 10. |

## SaveRules

Saving throws as a ranked list over the system's attributes (the first class's `savingThrows` put each of its attributes at the first rank). Without it a saving throw has one rank, `proficient`, kept in the sheet list `saveProficiencies` and worth the skills' `bonusKey`.

| Key | Type | What it is |
|---|---|---|
| `ranks` | list of [RankDefinition](#rankdefinition) | The ranks a saving throw can hold, lowest first. |

## SpellcastingRules

Each class that has a AbilityProperty casts with that attribute: save DC is SaveBase + the derived BonusKey + the modifier, the attack bonus is the bonus + the modifier.

| Key | Type | What it is |
|---|---|---|
| `abilityProperty` | text (a number is text too) | The class entry property naming the attribute it casts with (key, abbreviation or label). A class without it does not cast. Default `spellcastingAbility`. |
| `bonusKey` | text (a number is text too) | Required: the derived value save DCs and attack bonuses add (5e: "proficiencyBonus"). |
| `saveBase` | whole number | The number a spell save DC starts from. Default 8. |

## ProficiencyRules

Warnings (never violations: a feat or feature may grant what the class lacks) for equipped armor and weapons the first class's training doesn't cover, plus the armor's Strength minimum and stealth penalty. Class training is a list of names such as "Light Armor", "Shields", "Martial Weapons" or "All armor".

| Key | Type | What it is |
|---|---|---|
| `armorProperty` | text (a number is text too) | The class entry property listing its armor training. Default `armorProficiencies`. |
| `weaponProperty` | text (a number is text too) | The class entry property listing its weapon training, by weapon tag or name. Default `weaponProficiencies`. |
| `classField` | text (a number is text too) | The sheet field naming the first class, whose training counts. Default `class`. |
| `extraField` | text (a number is text too) | Optional: an actor field (a TagList) with armor and weapon training beyond the class's, by the same names. The player writes in it, and a feature adds to it (`adds: [{ to: <field>, entries: [Martial Weapons] }]`). |
| `armorTraining` | map of text (a number is text too) | Equipment property → the training name that covers it: "light" → "Light Armor". |
| `strengthProperty` | text (a number is text too) | Item property holding the Strength an armor needs, and the one flagging Stealth disadvantage. |
| `strengthAttribute` | text (a number is text too) | The attribute an armor's Strength minimum is checked against (5e: "str"). No default: a system without strength minimums leaves it out and none is checked. |
| `stealthProperty` | text (a number is text too) | The armor property that, when true, brings a warning of disadvantage on Stealth. Default `stealth`. |
| `weaponTag` | text (a number is text too) | Equipment tags that mark a weapon. |
| `allArmor` | text (a number is text too) | A class's armor training that covers every armor but shields ("All armor"), matched at the start of the training's name; null when the system has none. |
| `pluralSuffix` | text (a number is text too) | The plural ending dropped when a weapon is matched to a class's weapon training by name, so "Longswords" covers a Longsword ("s" in English); null to match names as they are. |

## InheritRule

Copies properties of the entry Field names onto sheet keys the moment the player picks a different entry, then leaves them alone so a hand-edited speed survives later saves. AppliedKey remembers which entry was last copied from.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the EntityReference actor field whose chosen entry the values are copied from (`species`). |
| `appliedKey` | text (a number is text too) | Required: a sheet key, not an actor field, where the id of the entry last copied from is kept (`speciesApplied`). |
| `copy` | map of text (a number is text too) | Entry property → sheet key. |

## FeatureSource

One place features come from. Either Field (the entry a reference field names) or List (every entry picked in a list). With Property the features are that property's rows (`name`, `description`, and LevelColumn); without it the entry itself is one feature. A feature, row or entry, may carry: `modifiers`: `[{ target, amount, type, when }]`, as everywhere else. `target` is the armor class or hit point key, a derived value, or a Number actor field; `amount` is a number or a formula; a `type` the system stacks as `max` (or `best`) sets a floor ("at least 120"), as `min` a ceiling ("at most 18"), instead of adding; `highest` and `lowest` add only the largest or smallest bonus of the type. The rule is declared in the system's `modifierTypes`; a type it does not name, or none, adds. `modifiers` on a roll: a `target` may also name a roll the sheet makes, and the bonus counts where that roll is made. Each roll reads the targets listed, from general to narrow. A weapon attack (an action that reads the inventory) reads `attack`, `attack.weapon`, `attack.melee` or `attack.ranged` (the action's `use.attack`), `attack.weapon.melee` or `attack.weapon.ranged`, and `attack.entry.{entry id}`. A spell attack (an action that reads lists) reads the same with `spell` for `weapon`. Damage reads `damage`, `damage.weapon` or `damage.spell`, `damage.melee` or `damage.ranged`, and `damage.entry.{entry id}`; the dice of healing are not damage. A saving throw reads `save` and `save.{attribute}`. An ability check reads `check` and `check.{attribute}`; a skill check reads `check`, `check.{the skill's attribute}` and `check.skill.{skill key}`. A number on such a target is added where the number is worked out: the action's attack bonus and damage (each slot's too), the skill's, the saving throw's and the attribute check's bonus. An `amount` written as dice (`1d4`, `-1d4`) is never folded into a number: it waits for the roll, which appends it to its expression. A modifier with `optIn` never counts on the sheet: it is a tick box the roll offers (see OptIn), with the id `{entry id}#{index}`, the index counting every modifier of the entry. A target that names none of these and no sheet value is a warning. `adds`: `[{ to, entries, level }]`: entries put on a pick list (by id or name) or values on a tag list, from `level` on. They leave again when the feature does. On a ranked list (`to: skills` or `to: saves`, or a `ranked` list's key, or a rank's own sheet list; see Ranks) an item takes more: `rank` (a rank key or number; none means the first rank) puts the entries at that rank, locked, with the feature as its source; `raise: 1` moves them that many ranks up, stopping at the top (`rank` and `raise` exclude each other). Such grants are worked out in the evaluation and never written to the sheet. Instead of `entries`, an item may leave the choice to the player: `{ to, choice, choose, from, minRank, maxRank, rank | raise }`. `choice` names the choice within its entry (required; it must be unique there, and the sheet stores the picks under `choice__{entryId}__{choice}`, `choice__{entryId}#2__{choice}` for the second copy of a repeatable feat); `choose` is how many keys; `from` is a list of keys, `any` (the default) or a filter on a key's own fields (`{ attribute: [str, dex] }`); `minRank` and `maxRank` are the ranks a key must already hold to be offered ("a skill you are proficient in"), checked against the ranks the sheet has so far without this choice's own picks. A choice not yet made is a warning, never a violation; a pick that no longer fits is a violation that says to choose again. On an item to a list of Library entries (the granted spells), `free` lets the character cast each spell without a slot: `free: atWill`, or a counter of uses written as `uses` is (`{ max, recoversOn, recovers, regain, key, label }`). Each spell gets its own counter, `free-{spell id}` (the `key` makes one shared counter instead), and the spell's action gets one more way to pay, after its slots, at the spell's own level. `uses`: `{ max, key, recoversOn, recovers, regain }`: a counter of uses, `max` a number or a formula, refilled by the rests named in `recoversOn` (a full refill on each). `key` names the pool, so features that name one share it: the highest maximum wins and the sheet warns. `recovers` is `[{ on, amount, when }]`: `on` a moment (a rest, a moment the system declares in `moments`, `initiative` or `dawn`) or `manual`; `amount` is `all`, a number, a formula or dice; `when` is `empty` or a formula. `regain: gm` lets only the GM add a use back by hand. `label` names the counter on the sheet, the Table and the log when that is not the feature's own name (a Breath Weapon shared by ten lineage rows). `spends`: `{ key, amount }`: the feature gets a Use button that spends `amount` (a number, a formula, or `ask` for the player to choose) from the pool `key`, a feature counter's `key` or a pool's own sheet key. `options` and `choose` ("choose one of the following"): `options: [{ name, description, and any key above }]` with `choose: { id, count, onChange, changesOn }` (see RowChoose; `id` is required). Only the options picked become features, named "{feature}: {option}". The pick is stored as `choice__{entryId}__{id}`; a choice inside a picked row is stored under the parent's id first, `choice__{entryId}__{parentId}__{id}`. The same shape, one level up, is Choose.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | The EntityReference actor field whose entry carries the features (`class`, `subclass`, `species`). With multiclass rules, the class and subclass fields are read once per class. |
| `list` | text (a number is text too) | Or: the key of a list in `lists` whose picked entries carry them (`feats`). On a sheet kind (`sheetKinds[].features`) a source is this alone, with `property`, `entries`, `choose` and `levelColumn`: `list` names a list of the kind's own `lists`; `field` and `byField` are refused. |
| `link` | text (a number is text too) | On a sheet kind only: the key of one of the kind's `links`. The source then reads the picks of List on the linked sheet (a list of the linked kind), and each pick's entry Property, which is required, is one grant map (`modifiers`, `adds`, `uses`, `options`) that becomes one feature of the linking sheet, named "{entry} ({link label})". Choices it asks for are stored on the linking sheet, scoped by the entry's id. The linked sheet is read as stored, one step deep: its own links are not followed. No link, or a linked actor that is gone, gives no features. |
| `property` | text (a number is text too) | The entry property holding feature rows (`features`, `traits`). None: the entry is one feature and carries `modifiers`, `adds` and `uses` among its own properties. With Link: the entry property that holds the one grant map given to the linking sheet. |
| `levelColumn` | text (a number is text too) | A row's column saying from which level it applies. Default `level`; a row without it always applies. |
| `firstOnly` | true or false | With Field on a source read once per class (`class`, `subclass` under multiclass rules): read for the first class only. A grant on the class entry itself (the skills its first level gives, which a second class does not repeat) is such a source. |
| `label` | text (a number is text too) | The name of the feature an entry becomes when the source has no Property (the entry is one feature). Default: the entry's own name. A class entry that carries a grant of its own is not best named "Rogue" in "Rogue (Rogue): choose 4 more skills". |
| `byField` | text (a number is text too) | The sheet value a row's level is compared with (`classLevel`, `level`). None: rows are not gated. |
| `entries` | list of text (a number is text too) | Only the entries with these ids carry features through this source. Empty: every entry the source reaches. Lets a Choose apply to one species and not the others whose entries have the same property. |
| `choose` | [RowChoose](#rowchoose) | Makes the player pick one row (or `count` rows) of the entry's Property: only the rows picked become features, the others give nothing, counters included. Needs a Property and a Field. Written `choose: { id, label, count, onChange, changesOn }` or, for the id alone, `choose: lineage`. The pick is stored on the sheet as `choice__{entryId}__{id}`, a list holding the rows' names as written in the entry's own language. |
| `fixedChoices` | [FieldProperty](#fieldproperty) | With Field: where an entry says what this source's own choices of a value come to, a map of the choice's id to its value. A background that gives "Magic Initiate (Cleric)" holds `featChoices: { spell-list: Cleric }`, so the feat it gives does not ask for the spell list, while the same feat taken elsewhere does. |

## RowChoose

How the player picks among rows: of a feature source's property (Choose) or of a feature row's own `options` (`choose: { id, count, onChange, changesOn }` beside `options`). Id names the choice within its entry (required; unique there); a choice nested in a chosen row is stored under `{parentId}__{id}`.

| Key | Type | What it is |
|---|---|---|
| `id` | text (a number is text too) | Required: the choice's name within its entry. The sheet stores the pick under `choice__{entryId}__{id}`. |
| `label` | text (a number is text too) | What the picker calls the choice ("Lineage"). Default: the feature's or the entry's name. |
| `count` | whole number | How many rows the player picks. Default 1. |
| `onChange` | text (a number is text too) | What happens to counters when the pick changes: `keep` (default), `refill` or `empty`. A change is never blocked, and is logged at a live table. |
| `changesOn` | list of text (a number is text too) | Moments (a rest, a moment the system declares in `moments`, `initiative` or `dawn`) at which the pick is usually changed. The picker says so, and the rest flow offers the change after that rest. Never a limit. |

## FeatureGrant

What `sheetRules.grants` gives one feature: `{ feature, source, modifiers, adds, attributes }`.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the feature's exact name, as the sheet has it (a feat, a class row at its level). |
| `source` | text (a number is text too) | The id of the entry that carries the feature. Empty: any entry. |
| `whenChoice` | [ChoiceGate](#choicegate) | Only while the sheet's pick of a FeatureValueChoice of this same feature is this word (`{ choice: arcane-thesis, is: Staff Nexus }`). Null: whatever was picked. |
| `modifiers` | list of [ModifierDefinition](#modifierdefinition) | The numbers it changes, as a feature's own `modifiers`: `{ target, amount, type, when }`. The target may also be a value of the sheet's kind (a speed). |
| `adds` | list of [GrantedRank](#grantedrank) | The ranks it gives, as a feature's own `adds` on a ranked list: `{ to, entries, rank }`; or the entries it puts in one of the sheet's `lists` (a spell a heritage gives): `{ to: grantedSpells, entries: [detect-magic] }`, or a choice of them, `{ to: grantedSpells, choice: cantrip, choose: 1, where: [...] }`. |
| `attributes` | map of text (a number is text too) | The attribute a `ranked` list uses because of this feature, by the list's key (`spellDc: wis`), when nothing but such grants gives the list a rank: an archetype's casting runs on its own attribute, and a class that casts keeps its own. The highest modifier counts when several do. |

## ModifierDefinition

A typed contribution to a target: `{ target: AC, amount: 2, type: dodge, source: Dodge }`.

| Key | Type | What it is |
|---|---|---|
| `target` | text (a number is text too) | A value key, a keyed-list entry (`skills.balance`) or a group (`'@armorPenalty'`). |
| `amount` | text (a number is text too) | A number or a formula. On a roll of `sheetRules` also dice (`1d4`), and on an attack, a save, a check or the initiative bonus the word `advantage` or `disadvantage` (docs/ROLL_ADVANTAGE_DESIGN.md). |
| `type` | text (a number is text too) | The modifier type; none is `untyped`. |
| `source` | text (a number is text too) | Where the modifier comes from, as the `modifiers` widget shows it. A condition's modifier without one is credited to the condition, a pick's to the entry. |
| `when` | text (a number is text too) | A formula; the modifier counts only while it holds. |
| `optIn` | [OptInDefinition](#optindefinition) | Makes the modifier a tick box: it never counts on the sheet, and counts in a roll that reads its target only when the player ticked it for that roll (docs/ROLL_BONUSES_DESIGN.md). |

## OptInDefinition

What makes a modifier a tick box: `optIn: { label, spends: { key, amount }, ends }`.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | What the tick box says. None: the modifier's source. |
| `spends` | [OptInSpendDefinition](#optinspenddefinition) | A pool the roll spends from when this is ticked (a `uses_*` counter's key or a resource). |
| `ends` | true or false | Only on a condition's effects: rolling with it ticked removes the condition. |

## OptInSpendDefinition

What a ticked opt-in spends: `{ key, amount }`. The amount is a whole number (default 1).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) |  |
| `amount` | text (a number is text too) |  |

## GrantedRank

A rank, or entries of a list, a FeatureGrant gives.

| Key | Type | What it is |
|---|---|---|
| `to` | text (a number is text too) | Required, but for a choice with From: `skills`, `saves`, the key of a `ranked` list or the key of one of the `lists`. |
| `entries` | list of text (a number is text too) | The keys of the list that get the rank. Empty: the list has one key, its own. |
| `rank` | text (a number is text too) | The rank, by its key. None: the first. |
| `level` | whole number | The character level from which it is given. None: from the start. |
| `choice` | text (a number is text too) | Leaves the entries to the player: the id the pick is stored by, unique in the feature. |
| `choose` | whole number | With Choice: how many to pick. Default 1. |
| `from` | list of text (a number is text too) | With Choice and no To: the words to pick from (`[arcane, divine, occult]`), which a later choice's `containsChoice` reads. |
| `where` | list of [RuleCondition](#rulecondition) | With Choice and a list: the conditions an entry must meet to be offered. Required for a choice over a list. |

## ActionSource

One kind of action and the entries that give it: the entries picked in Lists, or the items carried (Inventory). What an entry rolls is the map under its Property: `attack`: `melee` or `ranged`: the action starts with an attack roll (AttackBonus). `abilities`: the attributes the attack may use; the best one is `abilityMod` in the formulas. `save`: the attribute of the saving throw it asks for, against SaveDc. `damage`: the dice (`8d6`, `1d4+1`), `damageType` their kind, `heals: true` when they heal. Damage of several types names the type of each part in square brackets (`"1d12[electricity]+1d4[sonic]"`, in quotes), and each part meets the target's resistances by itself; `perSlot` and `alternatives` may do the same. `addAbility: true`: the dice add AbilityBonus. `perSlot`: dice added for each slot level above the entry's own (`slotStep: 2`: for every two of them); `atLevels`: `{ 5: 2d10 }`, the dice from that value of ScaleBy on; `alternatives`: `{ two-handed: 1d10 }`, other dice it may roll, and `alternativesPerSlot` what each of those gains. An entry that is paid for and has alternatives rolls nothing by itself: the player picks which. In an entry that heals, an alternative whose dice name a type is damage (`{ Undead target: "1d8[vitality]" }`). `atSlots`: `{ 8: { damage: 1d10, alternatives: { ... } } }`, what stands in for `damage` and `alternatives` from that slot level on, for an entry that grows only at some of them. `timesAtLevels`: `{ 5: 2, 11: 3 }`, how many separate attacks one use makes from that value of ScaleBy on, each rolled by itself. The formulas read the sheet's numbers and derived values, and names of their own: `abilityMod`, `trained` (1 when the first class is trained with the item, see ProficiencyRules), and `castAttack`, `castSave` and `castMod` (the best of the sheet's casting classes, see SpellcastingRules).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique. |
| `label` | text (a number is text too) | The verb on the button ("Cast", "Attack"). |
| `lists` | list of text (a number is text too) | Keys of lists in `lists` whose picked entries are actions of this kind. |
| `inventory` | text (a number is text too) | Or the inventory: `equipped` for what is worn or wielded, `carried` for everything. |
| `otherwise` | list of text (a number is text too) | With `inventory`: the entries offered while nothing the sheet holds gives this action, as `type/id` (`weapon/fist`, an unarmed Strike). |
| `tag` | text (a number is text too) | Only inventory items with this tag (`weapons`). None: every item that has Property. |
| `property` | text (a number is text too) | The entry property holding what it rolls. Default `use`. A picked entry without it is still listed (casting it spends a slot and rolls nothing); an item without it is not. |
| `levelProperty` | text (a number is text too) | The entry property with its level; an entry of level 1 or more spends a slot of Spends. |
| `timeProperty` | text (a number is text too) | The entry property that says how long using it takes (`castingTime`), shown beside it: one of ActionCosts when it starts with one, else its text up to the first comma. |
| `spends` | list of text (a number is text too) | Keys of the `slotPools` an action may spend from: one slot of the entry's level or higher. |
| `attackBonus` | text (a number is text too) | Formula for the number added to the attack roll. |
| `saveDc` | text (a number is text too) | Formula for the DC of the saving throw. |
| `damageBonus` | text (a number is text too) | Formula for a number added to every entry's dice. |
| `abilityBonus` | text (a number is text too) | Formula for the number added to the dice of an entry that says `addAbility`. |
| `scaleBy` | text (a number is text too) | The sheet value an entry's `atLevels` and `timesAtLevels` are read by. Default: the system's level field. |
| `count` | text (a number is text too) | A derived value or formula for how many of this action a turn allows (`attacks`). The Actions panel shows "×N" when it works out to more than one. Null: not shown. The formulas read the same names as AttackBonus. |
| `rank` | [RankLookup](#ranklookup) | Reads a rank for each entry: the rank value of the entry's Property key in a `sheetRules.ranked` list (a weapon's category), as the name `rankValue` in this source's formulas (0 when the key has no rank). |
| `critical` | text (a number is text too) | A derived value or formula for the lowest die face of the system's check die (`dice.check`) that is a critical hit (`critFrom`). The panel shows "crit 19–20" only when it is below the die's top face. Null: not shown. A critical's extra dice are not rolled. |
| `where` | list of [RuleCondition](#rulecondition) | Only entries that meet every one of these conditions (read on the entry's own properties) are actions of this source: a system with one spell list and several ways to cast (a cantrip spends nothing, a ranked spell a slot, a focus spell a focus point) gives each way its own source and says which entries it takes here. |
| `defense` | [ActionDefense](#actiondefense) | Reads what an entry is cast against from a text property of the entry, when its `use` map names no attack and no save. |
| `levelLabel` | text (a number is text too) | The word the system uses for the entry's level (`Rank`), shown in place of "Level" on the action's line; translated like any system text. Null: "Level". |
| `higherSlots` | [HigherSlotRule](#higherslotrule) | Only a character whose class (the entry the sheet field names) has this property value may spend a slot higher than the entry's own level (a spontaneous caster); any other character spends a slot of the entry's own level only. Null: a higher slot always works. |
| `autoLevel` | [AutoLevel](#autolevel) | The level an entry that takes no slot is used at, when that grows with the character (a cantrip): its dice gain `perSlot` for each level above the entry's own. Null: the entry's own. |
| `spendsPool` | [PoolSpend](#poolspend) | One other pool (a track of the sheet, a focus pool) this source spends from, beside the slot pools in Spends, whatever the entry's level: the action then costs Amount of it. |
| `damageVariants` | list of [DamageVariant](#damagevariant) | The first of these that fits the entry replaces DamageBonus for it (a weapon's attribute to damage depends on its range and traits). |
| `attackVariants` | list of [DamageVariant](#damagevariant) | The first of these that fits the entry replaces AttackBonus for it, as DamageVariants do for the damage (a finesse attack takes the better attribute). Each `bonus` is a formula read like AttackBonus. |
| `ways` | list of [ActionWay](#actionway) | Other ways to attack with an entry, each a row of its own beside it (ActionWay). |
| `diceCount` | text (a number is text too) | A formula for how many dice the entry rolls: it replaces the count in front of the entry's first die (`1d8` is `2d8` for 2), the rest of the dice kept. A plain number is left alone. Null: the entry's own count. |
| `rows` | [ActionRows](#actionrows) | Makes each row of a collection property of the entry an action of its own, instead of the entry (a creature type's attack rows). See ActionRows. Null: the entry is the action. |
| `damageAdditions` | list of [DamageAddition](#damageaddition) | Each of these that fits the sheet adds to the damage on top of the bonus above. |
| `leastDice` | list of [LeastDiceRule](#leastdicerule) | What lets the entry's own damage dice count for no less than a number, while the sheet has the feature. The highest that fits counts; dice a feature adds to the roll are not the entry's. |
| `damageDice` | list of [DamageDiceRule](#damagedicerule) | Extra damage dice the roller ticks on the damage roll of the entries they fit, while the sheet has a named feature (a precision die that needs a condition on the target). Each is a tick box on that entry's damage roll (target `damage.entry.{entry id}`), never part of the always-on damage; unticked, nothing is added. The dice take the damage type of the roll they join. Not offered on the attack roll, nor for an entry that heals. |
| `criticalEffects` | [CriticalEffectRules](#criticaleffectrules) | An effect the action may add on a critical success (a weapon group's critical specialization), worked out per entry from the sheet: see CriticalEffectRules. It is shown on the action's card and said in the roll's result when an attack roll graded against a number is a critical success; nothing is applied to the sheet. Off when not given. |
| `technique` | [EntryTechnique](#entrytechnique) | What the character may do with an entry they have learned to use fully (a mastered weapon's property), shown on its action. Null: nothing. |

## ActionDefense

Where an action source reads the defense an entry is cast against: Property is a text property (`Reflex`, `AC`, `basic Will`); a word listed in Attack makes the action an attack roll, the first word that is a key of Saves asks for that saving throw (the attribute it names).

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the entry property holding the defense text. |
| `attack` | list of text (a number is text too) | Words (ignoring case) that mean an attack roll against armor class. |
| `saves` | map of text (a number is text too) | Words (ignoring case) that name a saving throw, each with the attribute the sheet saves with. |

## HigherSlotRule

A class property that decides whether a slot above the entry's level may be spent: the entry the sheet field Field names must have Equals as its Property.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the sheet field naming the class. |
| `property` | text (a number is text too) | Required: the class entry's property. |
| `equals` | text (a number is text too) | Required: the value (ignoring case) that allows a higher slot. |

## AutoLevel

The level an entry is used at without a slot (see AutoLevel): `autoLevel: { property: rank, formula: "floor((level + 1) / 2)" }`.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the entry property with its own level. |
| `formula` | text (a number is text too) | Required: a formula for the level it is used at, read like AttackBonus. Never below the entry's own. |

## PoolSpend

A pool an action spends from besides slots: the sheet's number under Key, up to the number under MaxKey (default `{key}_Max`).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the sheet key of the pool. |
| `maxKey` | text (a number is text too) | Default `{key}_Max`. |
| `amount` | whole number | How much one use spends. Default 1. |
| `label` | text (a number is text too) | The pool's name as the system says it (translated like any system text). |

## ActionWay

Another way to make an action's attack with an entry it fits (a hatchet that can also be thrown): a row of its own beside the entry's own, the same in all but what this names. `ways: [{ label: thrown, attack: melee, property: traits, has: thrown, as: ranged, abilities: [dex] }]`.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: what the row says beside the entry's name (`thrown`), translated like any system word. |
| `attack` | text (a number is text too) | The kind of attack the entry's own `use.attack` must be. Left out: any. |
| `property` | text (a number is text too) | The entry property that lists traits, read with Has. |
| `has` | text (a number is text too) | The trait the entry must list for this way to be offered. |
| `as` | text (a number is text too) | The kind of attack made this way (`ranged`), in place of the entry's `use.attack`. Left out: the entry's own. |
| `abilities` | list of text (a number is text too) | The attributes the attack is made with this way, in place of the entry's `use.abilities`. Empty: the entry's own. |

## ActionRows

An action source whose actions are the rows of a collection property of each entry (Rows): a companion type's attack rows. Each row becomes one action, as if it were an entry with a `use` map built from the row's own fields: the fields below name which of the row's fields say what, and a row without one rolls without it (no Attack: no attack roll; no Damage: no damage). The action's name is the row's Name, its id the entry's id and the row's place (`ape-0`), and the row's other fields (`traits`) stay on it, so a variant that reads a trait of the entry reads the row's.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the entry property holding the rows (a Collection field). |
| `name` | text (a number is text too) | The row field that names the action. Default `name`. |
| `attack` | text (a number is text too) | The row field that says the kind of attack (`melee` or `ranged`), like a `use` map's `attack`. Default `attack`. |
| `damage` | text (a number is text too) | The row field with the damage dice. Default `damage`. |
| `damageType` | text (a number is text too) | The row field with the damage type. Default `damageType`. |
| `note` | text (a number is text too) | The row field with a line of text the action shows beside its numbers (what a hit adds that the numbers do not hold). Default `note`. |

## DamageAddition

A number added to the damage while the sheet has a feature of that name (Feature, matched exactly: feature rows have no key to match by). The formula also reads `rankIndex`, the number of the rank the entry's category holds (0 none, 1 the first rank of the list), for an action with a `rank` lookup.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of a feature the sheet has now (a class feature at its level). |
| `choice` | text (a number is text too) | The id of a choice of that feature over Library entries (`adds: [{ choice: cantrip, fromList: cantrips }]`): only the entry picked there gets the bonus. Empty: every entry of the action. |
| `bonus` | text (a number is text too) | Required. |

## LeastDiceRule

A feature that lets the entry's own damage dice count for no less than a number: `{ feature: Great Weapon Fighting, least: 3, attack: melee, property: properties, has: Two-Handed }`.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of the feature the sheet must have. |
| `least` | whole number | Required: a die that shows less counts as this. |
| `attack` | text (a number is text too) | The kind of attack the entry's `use.attack` must be. Left out: any. |
| `property` | text (a number is text too) | The entry property that lists traits, read with Has. |
| `has` | text (a number is text too) | A trait the entry must list. Left out: no trait is needed. |
| `alternative` | text (a number is text too) | The key of the entry's other dice this counts for (`two-handed`, a weapon held another way). Left out: the entry's own dice. |

## DamageDiceRule

Extra damage dice an action source offers as a tick box (DamageDice): `{count}d{die}` on the damage roll of an entry that Fits (or that a held Widen feature lets through), while the sheet has the feature Feature.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of a feature the sheet has now (a class feature at its level, or a feat), matched exactly like Feature. It is also the tick box's source. |
| `source` | text (a number is text too) | The id of the entry that carries the feature (a class, a subclass, a feat), as `rank.byGroup`'s `source`; left out: any entry with a feature of that name. |
| `count` | text (a number is text too) | How many dice: a formula over the sheet's numbers (`level`), rounded down. Default 1. Nothing is offered when it comes to less than 1. |
| `die` | text (a number is text too) | Required: the number of faces of each die, a formula over the sheet's numbers (`level >= 6 ? 6 : 4`). Nothing is offered when it comes to less than 1. |
| `optIn` | [OptInDefinition](#optindefinition) | The tick box: its `label` (the feature's name when left out; translated like any system text). It cannot spend or end a condition. |
| `fits` | list of [DamageVariant](#damagevariant) | Required: the entries the dice fit; any one of these suffices, and each is read like a DamageVariant (its attack kind and its trait), all of its parts holding. Its `bonus` is not used. |
| `widen` | list of [DamageDiceWidening](#damagedicewidening) | While the sheet also has another feature, entries that do not Fits may still get the dice, within a limit on the weapon's die. |
| `whenChoice` | [ChoiceGate](#choicegate) | The dice are offered only while the sheet's pick of a FeatureValueChoice is the word given (a hunter's edge): with no pick, or another one, nothing is offered. Left out: no condition. |

## DamageDiceWidening

A feature that lets DamageDiceRule dice reach entries beyond the ones it names (Widen): any entry whose die is no larger than the limit for its category.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of a feature the sheet has now. |
| `source` | text (a number is text too) | The id of the entry that carries the feature, as Source. |
| `property` | text (a number is text too) | Required: the entry property that holds the category (`weaponCategory`), read as text. |
| `maxDie` | map of whole number | The largest die (its number of faces) an entry of each category may have; the die is the one the Strike really rolls, after the rune dice, so only its size counts. The widening reaches only the categories listed: an entry of another category (or with none) is not widened, though it may still fit on its own (Fits). The limit applies only to entries that fit through the widening, never to ones that fit on their own. |

## CriticalEffectRules

The effect an action's entry has on a critical success (CriticalEffects), and who gets it. The effect is a line of a content entry (Text): its description holds one `Label: text` line per value of the entry's Property (`Sword: ...` for a weapon of group `sword`); the line whose label equals the entry's value (ignoring case) is the effect, and an entry whose value has no line has none. The text is read from the entry at run time, never copied into the system. A From item is a way to have the effect, tried for each of the action's entries: the sheet must have its feature, and the entry must fit it (see CriticalEffectGrant). Any one item that holds gives the effect. An item with a When gives it only on that condition, which the sheet cannot know: it is shown with the effect. When several items give an effect, it is one effect: no condition is shown when any of them has none, otherwise the conditions of all of them, each once.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | Required: the entry property whose value picks the effect (`group`), compared with each line's label ignoring case. |
| `text` | [CriticalEffectText](#criticaleffecttext) | Required: the content entry whose description holds the lines, as `{ type: rule, id: critical-specialization }`. The type is one of the system's entity types. |
| `from` | list of [CriticalEffectGrant](#criticaleffectgrant) | Required, at least one: who gets the effect. |

## CriticalEffectText

The content entry whose description holds the lines of an effect (Text).

| Key | Type | What it is |
|---|---|---|
| `type` | text (a number is text too) | Required: the entry's entity type. |
| `id` | text (a number is text too) | Required: the entry's id. |

## CriticalEffectGrant

One way to have a critical effect (From). It gives the effect to an entry when the sheet has Feature, every restriction below that is given holds (MinLevel, MinRank), and the entry is selected: by one of Fits, Entries, Favored or WidenedBy (any one of those that are given), or by none of them being given, which selects every entry.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of a feature the sheet has now (a class row at its level, or a picked feat), matched exactly like Feature. |
| `source` | text (a number is text too) | The id of the entry that carries the feature (a class, a subclass, a feat); left out: any entry with a feature of that name. |
| `minLevel` | whole number | The sheet's level (the system's level field) must be at least this, for a feature that says "from 5th level" in its own text and whose row is lower (a feat). Left out: no limit. |
| `minRank` | text (a number is text too) | The rank the action works out for the entry (its category's, raised by a weapon group or a favored entry: see RankLookup) must be this one or higher, by the key of the action's rank list (`master`). Needs the action's `rank`. Left out: any rank. |
| `fits` | list of [DamageVariant](#damagevariant) | Selects the entries that fit any one of these, each read like Fits (an attack kind, a trait of a property; its `bonus` is not used). |
| `entries` | list of text (a number is text too) | Selects the entries with one of these ids. |
| `favored` | true or false | Selects the one entry the action's `rank.byEntry` names (a deity's favored weapon). Needs it. |
| `widenedBy` | [CriticalEffectWidening](#criticaleffectwidening) | Selects the entries a Widen item of the action reaches: its feature (and source) as written there. The widening counts only while the sheet has it and the rule's own feature, and within its die limit, so the limits are written once, in `damageDice`. |
| `when` | text (a number is text too) | What the player must make true for the effect to apply, when the sheet cannot know (`Target is off-guard`): shown with the effect, in the system's language (a system word). Left out: the effect is unconditional. |

## CriticalEffectWidening

The feature of a Widen item a critical effect follows (WidenedBy).

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the widening's feature, as written in `damageDice[].widen[].feature`. |
| `source` | text (a number is text too) | The widening's source, as written there; left out: any widening of that feature. |

## EntryTechnique

A special use some entries have, for a character who picked the entry in a list (Technique): the word in the entry's Property names it (`mastery: Topple`), and a content entry of its own says what it does. The action shows the name and folds the text out; what it does to a target is for the players and the GM to apply.

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: what the technique is called in front of its name (`Weapon Mastery`). Translated like any system text. |
| `list` | text (a number is text too) | Required: the key of the `lists` list that holds the entries the character may use it with. |
| `property` | text (a number is text too) | Required: the entry property that names the technique. |
| `text` | [TechniqueText](#techniquetext) | Required: where its text is, as `{ type: rule, idPrefix: weapon-mastery- }`. |
| `numbers` | list of [TechniqueNumber](#techniquenumber) | The numbers some techniques work with, worked out for the character. The first that fits is shown. |

## TechniqueText

The content entry that says what a technique does (Text): its id is IdPrefix and the technique's word in lower case, with dashes for spaces.

| Key | Type | What it is |
|---|---|---|
| `type` | text (a number is text too) | Required: the entry's entity type. |
| `idPrefix` | text (a number is text too) | What the id starts with. Default: nothing. |

## TechniqueNumber

A number of one technique (Numbers), as `{ value: Topple, label: save DC, formula: 8 + abilityMod + proficiencyBonus }`.

| Key | Type | What it is |
|---|---|---|
| `value` | text (a number is text too) | Required: the technique's word, ignoring case. |
| `label` | text (a number is text too) | Required: what the number is. Translated like any system text. |
| `formula` | text (a number is text too) | Required: read with the same names as AttackBonus. |

## MultipleAttackRules

The multiple attack penalty (`sheetRules.multipleAttack`): Penalties is what the 1st, 2nd and 3rd and later attack of a turn add to the attack bonus (`[0, -5, -10]`; the last holds for every later attack). A weapon whose property `property` lists `has` (a trait) uses that variant's numbers instead, so a trait can lower it. The Actions panel passes the attack number, and a roll definition reads the same table with `attackPenalty(attackNumber)`.

| Key | Type | What it is |
|---|---|---|
| `penalties` | list of whole number |  |
| `variants` | list of [MultipleAttackVariant](#multipleattackvariant) |  |
| `outOfTurn` | text (a number is text too) | The name of an attack made outside the creature's own turn (a reaction), which takes no penalty and does not count as one of the turn's attacks: the choice of the attack number offers it last. Left out: not offered. |

## MultipleAttackVariant

A variant of the multiple attack penalty. Without OptIn it is a weapon trait that changes the penalty: the first variant whose weapon has it wins, always. With OptIn it is a tick box on the Strike that the player ticks when it holds (a hunted prey): while ticked, the penalties of the variants that apply to that Strike are used in place of the normal ones where they are better, the most favourable per attack number. It applies when the sheet has Feature (if given), the pick named by WhenChoice (if given), the Strike's own rank is at least MinRank (if given), and the weapon has the trait Has (if given). Only the Actions panel offers it; a named roll's `attackPenalty()` never reads it.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | The weapon's property that holds its traits (a list, or one word). Left out only on an opt-in variant that names no trait. |
| `has` | text (a number is text too) | The trait that selects this variant. Left out only on an opt-in variant that names no trait: it then fits every weapon. |
| `penalties` | list of whole number |  |
| `optIn` | [OptInDefinition](#optindefinition) | Makes the variant a tick box: its `label` (translated like any system text). It cannot spend or end a condition. While ticked, each attack number takes the better of the variant's penalty and the weapon's own (the table's, or its always-on trait variant), so ticking never makes a penalty worse; the roll's label says the variant was used. |
| `feature` | text (a number is text too) | Opt-in only: the name of a feature the sheet must have now, matched exactly like Feature. Left out: no feature needed. |
| `source` | text (a number is text too) | Opt-in only: the id of the entry that carries Feature. Left out: any entry with a feature of that name. |
| `whenChoice` | [ChoiceGate](#choicegate) | Opt-in only: the sheet's pick of a FeatureValueChoice must be the word given; its feature and source default to this variant's. |
| `minRank` | text (a number is text too) | Opt-in only: the rank the Strike works out for the weapon (see RankLookup) must be this one or higher, by the key of the action's rank list (`master`). |

## ProgressionRules

What a level gives (`sheetRules.progression`): the Slots a character has earned by its level (feats of a list, or skill increases), and the checks the sheet makes against them. All of it is a warning, never a block: a table may house-rule more, and the sheet does not know the level each pick was made at.

| Key | Type | What it is |
|---|---|---|
| `classField` | text (a number is text too) | The sheet field naming the class whose levels the slots follow, and whose entry id keys a slot's Overrides. Default `class`. The first class counts. |
| `subclassField` | text (a number is text too) | The sheet field naming the class's subclass (a rogue's racket), whose entry id keys PlusBySubclass. Null: none. |
| `levelField` | text (a number is text too) | The sheet value that is the character's level. Default `level`. |
| `entryLevelProperty` | text (a number is text too) | The entry property holding a feat's own level (`level`). A feat picked in a slot's list whose level is above the character's is a warning. Default `level`. |
| `slots` | list of [SlotRule](#slotrule) | The slots, one for each list or for skill increases. A slot's levels may be given as a list and a regular run together (a class feat at 1st level, then every second one). |
| `rankGates` | list of [RankGate](#rankgate) | The level a skill rank may first be reached at through a skill increase: `{ rank: master, level: 7 }`. A rank above that of the character's level is a warning. |
| `prerequisitesProperty` | text (a number is text too) | The entry property holding a feat's prerequisites as text (`prerequisites`). When set, text of the form "trained in Athletics" or "expert in Arcana, Nature, or Religion" (a rank word of the skills' ranks, "in", then skills; a word `X Lore` or `Lore` is an open skill's subject) is checked against the character's ranks for each feat picked in a slot list, as a warning. Text of another shape is ignored. Null: no prerequisites are read. |

## SlotRule

One kind of slot (`sheetRules.progression.slots[]`): a feat of List a character earns at the levels it names, or a skill increase.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: names the slot. |
| `label` | text (a number is text too) | The slot's name as the sheet shows it and its warnings start with ("Skill feats"). |
| `list` | text (a number is text too) | The list whose picks the slot is for: one of `sheetRules.lists`. Exclusive with SkillIncreases. |
| `skillIncreases` | true or false | The slot is a skill increase: one step up for one skill, counted against the ranks the character holds above its first level's. |
| `alsoLists` | list of text (a number is text too) | Other lists whose picks count against this slot, filling it when its own list is full. A skill feat is a general feat as well: the general feats slot lists the skill feats here. |
| `overrides` | map of [SlotLevels](#slotlevels) | Levels for a class that earns them differently, keyed by the class entry's id. The override replaces At, `From` and `Every` whole. |
| `extraFrom` | list of [ExtraSlotSource](#extraslotsource) | Slots a feature gives in its own text: one more for each entry named here that the character holds. Only for a list slot. |
| `firstLevel` | [FirstLevelSkills](#firstlevelskills) | For a skill increase: how many skills the character may be trained in by its first level without spending one (the class's own number and the attribute's modifier). |
| `at` | list of whole number | Levels listed one by one (`[1]`). |
| `from` | whole number | The first level of a regular run, with Every. |
| `every` | whole number | The distance between levels of the run. Needs From. |

## SlotLevels

The levels a slot is earned at: At lists them, and From with Every adds `From`, `From + Every`, and so on. Both may be given.

| Key | Type | What it is |
|---|---|---|
| `at` | list of whole number | Levels listed one by one (`[1]`). |
| `from` | whole number | The first level of a regular run, with Every. |
| `every` | whole number | The distance between levels of the run. Needs From. |

## ExtraSlotSource

A feat slot a feature gives in its text ("gain a general feat"): one more slot for each of the entries the character holds. Read from a field's value (a heritage) or from the picks of a list (an ancestry feat); Entries are the ids of the entries that give the slot.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | The actor field whose entry's id is looked for. Exclusive with List. |
| `list` | text (a number is text too) | The list whose picks' ids are looked for. Exclusive with Field. |
| `entries` | list of text (a number is text too) | The entry ids that give a slot each. |

## FirstLevelSkills

The skills a character is trained in before any skill increase (FirstLevel): the class entry's Property (a number), plus the modifier of Attribute when it is positive, plus Plus and the class's own PlusByClass. A skill a source trains (the background, a feature) is not counted: it is the source's.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | The class entry property holding the number of extra skills. Required. |
| `attribute` | text (a number is text too) | The attribute whose positive modifier adds to it. Required. |
| `plus` | whole number | A number added for every class. |
| `plusByClass` | map of whole number | A number added for one class, keyed by the class entry's id (a class that also picks one skill among two). |
| `plusBySubclass` | map of whole number | A number added for one subclass (a rogue's racket that trains one skill of the player's choice), keyed by the subclass entry's id. Needs `progression.subclassField`. |

## RankGate

A rank that a skill increase may reach only from a level on (RankGates).

| Key | Type | What it is |
|---|---|---|
| `rank` | text (a number is text too) | Required: a key of the skills' ranks. |
| `level` | whole number | The first level at which a skill may be at that rank. |

## ArchetypeRules

Archetypes (`sheetRules.archetypes`): feats that name an archetype entry (Field), one of which is the archetype's dedication feat. A character may take an archetype's other feats only once it holds that dedication; may not take the dedication of the archetype of a class it already is; and may not take a further dedication until the dedications it holds are complete (CompleteAfter other feats of each). Which slots take the feats is the lists' business (a list's `where` may let an archetype feat in, beside the class's own); this block adds the three rules over the picks held in a list and the lists that narrow it, and takes the feats the rules refuse out of what the picker offers. The three are warnings on the sheet, never a block, as the other checks on feats are.

| Key | Type | What it is |
|---|---|---|
| `list` | text (a number is text too) | Required: the key of the widest feat list (the one the others narrow with `within`). The feats held in it and in the lists that narrow it are the feats the character has, and its entry type is the one that carries Field. |
| `field` | text (a number is text too) | The property of a feat that names its archetype's entry (an EntityReference field of the list's entry type). A feat that has none belongs to no archetype. Default `archetype`. |
| `traitsProperty` | text (a number is text too) | The feat property that holds its traits, a list of words. Default `traits`. |
| `dedicationTrait` | text (a number is text too) | Required: the trait that marks an archetype's dedication feat (`dedication`). Each archetype has one such feat; a feat of the archetype without it is one of the archetype's other feats. |
| `classProperty` | text (a number is text too) | The property of an archetype entry that names the class it trains the specialties of (an EntityReference field of the archetype's entry type). A character of that class may not take its dedication feat. Default `class`. An archetype that names none is open to every class. |
| `characterClassField` | text (a number is text too) | The actor field that names the character's class (an EntityReference field). Default `class`. The classes of a multiclass sheet count as well. |
| `completeAfter` | whole number | How many of an archetype's other feats the character must hold before it may take a further dedication. Default 2; 0 turns the rule off. |

## FeatureValueChoice

A pick among fixed words that a feature asks for (`sheetRules.featureChoices`): the system names a feature the sheet has (a class row at its level, a feat) and the words the player picks one of. It is a choice of a value like any other (stored as `choice__{entry id}__{choice}`, a warning until made, a violation when the stored word is no longer offered, radio buttons in the choice picker), and other rules read it: a WhenChoice offers its dice only for one of the words.

| Key | Type | What it is |
|---|---|---|
| `feature` | text (a number is text too) | Required: the name of a feature the sheet has now, matched exactly like Feature. |
| `source` | text (a number is text too) | The id of the entry that carries the feature, as Source; left out: any entry with a feature of that name. The pick is stored under it. |
| `choice` | text (a number is text too) | Required: the choice's name within its entry (no `__`); the sheet stores the pick under `choice__{entry id}__{choice}`. |
| `label` | text (a number is text too) | What the choice picks, as a lower-case noun the picker's title uses (`hunter's edge`); translated like any system word. Left out: the choice's id read as words. |
| `options` | list of text (a number is text too) | Required, at least two: the words offered. The word is what is stored and what Is compares (ignoring case); each is translated like any system word. |

## SheetKindDefinition

A kind of sheet (`character`, `crew`): its values, modifiers, lists and keyed lists.

| Key | Type | What it is |
|---|---|---|
| `kind` | text (a number is text too) | Required: the kind's key (`character`, `crew`), which each sheet of it records. |
| `label` | text (a number is text too) | The kind's name as the app shows it (where a new sheet's kind is chosen); `kind` when empty. |
| `role` | text (a number is text too) | The host role: `player`, `npc`, `creature` or `shared`. |
| `partyMember` | true or false | Whether an actor with this kind of sheet is one of the party: counted in party sizes and given what every player character gets (the hero points at the start of a session). False for a companion or familiar, which a player owns without being a member of the party. It says nothing about who may edit or see the actor. |
| `values` | list of [ValueDefinition](#valuedefinition) | The sheet's numbers and choices, worked out or entered. Their order does not matter: each is worked out when first read. |
| `modifiers` | list of [ModifierDefinition](#modifierdefinition) | Modifiers every sheet of the kind has, beside those from picks and conditions. |
| `lists` | list of [PickListDefinition](#picklistdefinition) | Lists of picks (classes, feats, items), each with fields of its own per pick. |
| `features` | list of [FeatureSource](#featuresource) | Where the kind's sheets get features (special abilities, upgrades) from, as `sheetRules.features` does for a system with sheet rules; on a sheet kind a source names a `list` of the kind's `lists` (no `field`, no `byField`), or with `link` a list of the linked kind, whose picks on the linked sheet it reads (see Link). Each pick's own properties carry the grants: `modifiers` (targets are the kind's values, keyed entries or groups), `uses` and `spends` (counters), `options` with `choose`, and `adds` with a `choice` over a keyed list. A list that is a source may not also have `modifiersFrom`, or its modifiers would count twice. |
| `links` | list of [SheetLinkDefinition](#sheetlinkdefinition) | Links to the sheet of another actor of the campaign: `{ key, kind, label }` (a scoundrel's crew). The sheet stores the linked actor's id under `link__{key}`. A feature source with `link` reads the linked sheet's picks, and a formula reads its values with `link('key', 'value')`. Links are one step deep and read only (docs/CREW_LINKS_DESIGN.md). |
| `borrows` | list of [SheetBorrowDefinition](#sheetborrowdefinition) | Pools this kind has none of, that are paid from the sheet a link points to instead: `{ pool: heroPoints, link: owner }` (a companion spends its owner's hero points). The pool is a track of the linked kind, and the kind has no track of its own by that name. A `rollSpends` entry that spends the pool is then offered for this kind's actors, and takes the point from the linked actor (who must be on the table, and whom whoever spends must be able to edit). A kind with a track of its own is unchanged. |
| `keyedLists` | list of [KeyedListDefinition](#keyedlistdefinition) | Fixed sets of keys (skills, actions), each key with its own fields and worked-out values. |
| `tracks` | list of [TrackDefinition](#trackdefinition) | Values that go up and down in play (hit points, stress, slots), with their bounds and what they bring. |
| `actions` | list of [ActionSource](#actionsource) | What the sheet can do with a roll, as `sheetRules.actions` says it for a character: sources whose `lists` name lists of this kind, and whose formulas read the kind's values (`attack`, `damageBonus`). The kind's own model works them out, so they are for a kind the system's `sheetRules` do not apply to (`sheetRules.kinds`); a kind they apply to uses `sheetRules.actions`. A source here has no `inventory`, `rank`, slots, `criticalEffects` or `damageDice`. The `actions` layout widget shows them. |
| `layout` | list of [LayoutSection](#layoutsection) | How the sheet is laid out: sections of widgets bound to keys. Empty: the host's generic layout (every value, track, list and keyed list in turn). |
| `creation` | list of [LayoutSection](#layoutsection) | The steps that build a new character of this kind, as Creation gives them for a system with no sheet kinds. Empty: the steps are worked out from the `sheetRules` when they apply to this kind; any other kind has no guided creation. |

## ValueDefinition

A number (or a choice) on the sheet: worked out by Formula, or entered (Input).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the name the sheet and formulas know the value by. |
| `label` | text (a number is text too) | The value's name as the sheet shows it; `key` when unset. |
| `formula` | text (a number is text too) | How the value is worked out, over the sheet's values, attributes, lists and functions. None: 0 (or, with `input`, what was entered). |
| `modifiers` | any | A target or a list of targets (`AC`, `'@saves'`) whose modifiers are added on top of the formula. |
| `without` | list of any | Modifier types left out: a type name, or `{ type, positiveOnly: true }` to leave out only its bonuses. |
| `input` | true or false | Entered by the player rather than worked out. |
| `options` | list of text (a number is text too) | For an `input` value: the choices the sheet offers in a dropdown. Not checked: a value set another way is kept. |
| `default` | any | For an `input` value: its value until the player sets one. |

## PickListDefinition

Picks of an entry type, each with its own fields.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the sheet key the picks are stored under, and the name formulas and layouts use for the list. |
| `label` | text (a number is text too) | The list's name as the sheet shows it. |
| `type` | text (a number is text too) | The entry type the picks are of; none for a list of plain records (`hpRolls`). |
| `description` | text (a number is text too) | A line about the list, shown under it on the sheet. |
| `changesOn` | list of text (a number is text too) | The moments (a rest, one the system declares, `initiative`, `dawn`) at which the picks are usually changed, as a row choice's `changesOn` says of its pick. The sheet says so under the list, and after the moment the sheet and the table point at the list. Nothing is locked: a pick can be changed at any time. |
| `itemFields` | list of [ItemFieldDefinition](#itemfielddefinition) | The fields each pick carries besides its entry (`classLevel`, `equipped`). |
| `modifiersFrom` | [ModifiersFromDefinition](#modifiersfromdefinition) | Each pick's entry property holding modifiers, and when a pick's count (`"i => i.equipped"`). |
| `prerequisites` | text (a number is text too) | The entry property holding prerequisites, checked on the sheet without the pick. |
| `rules` | list of [SheetCheckDefinition](#sheetcheckdefinition) | Checks on the list; one with a lambda (`"c => ..."`) checks every pick. |

## ItemFieldDefinition

A field each pick or keyed entry carries (`classLevel`, `equipped`, `points`).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the field's name, as formulas read it on the pick or row (`item.classLevel`). |
| `label` | text (a number is text too) | The column heading; the key when unset. |
| `type` | text (a number is text too) | `Number` (the default), `Boolean` (a checkbox), or anything else for text. |
| `default` | any | The value a new pick, keyed entry or row has (none: 0 for a number, false for a flag). |
| `min` | number | Lower bound for a number: an intent's change stops at it, and a campaign table reports a value below it. |
| `max` | number | Upper bound for a number: an intent's change stops at it, and a campaign table reports a value above it. |
| `options` | list of text (a number is text too) | The values a text field may take. Not checked; this version uses them only to type the field in the generated `codex.d.ts`. |
| `display` | text (a number is text too) | How the field is drawn (`dots`): a `Number` from 0 to a `max` of at most 10 is then a row of dots to press. None: a number box. |

## ModifiersFromDefinition

Where a list's picks carry modifiers (`modifiersFrom`): each pick's entry property holding a list of `{ target, amount, type, source, when }`.

| Key | Type | What it is |
|---|---|---|
| `property` | text (a number is text too) | The entry property holding the modifiers. Default `modifiers`. |
| `when` | text (a number is text too) | A lambda over the pick (`"i => i.equipped"`): only picks it holds for bring their modifiers. None: every pick does. |

## SheetCheckDefinition

A problem with key Key when Check is false; a lambda checks every item.

| Key | Type | What it is |
|---|---|---|
| `check` | text (a number is text too) | Required: a formula that must be true; a lambda (`"s => s.ranks <= s.maxRanks"`) must be true for every item of the list. |
| `key` | text (a number is text too) | Required: the problem's translation key (`Actor.Rule.RankMax`); also its text when there is no `message`. |
| `message` | text (a number is text too) | The problem as shown, with `{name}` filled in from the item or the sheet's values (`{label}`, `{maxRanks}`). |

## SheetLinkDefinition

A link from one kind of sheet to the sheet of another actor (`links: [{ key: crew, kind: crew, label: Crew }]`): the sheet stores the linked actor's id under `link__{key}`, and the linked sheet must be of Kind.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the link's name, as feature sources (`link: crew`) and `link('crew', ...)` name it. Unique in the kind. |
| `kind` | text (a number is text too) | Required: the `kind` of the sheet the link points to; one of the system's sheet kinds. |
| `label` | text (a number is text too) | The link's name as the sheet shows it, also the name given to what it brings ("Composed (Crew)"); the key when empty. |

## SheetBorrowDefinition

A pool a kind pays from a linked sheet (`borrows: [{ pool: heroPoints, link: owner }]`): the track's key, and the key of the link whose sheet holds it.

| Key | Type | What it is |
|---|---|---|
| `pool` | text (a number is text too) | Required: the key of a track of the linked kind (`heroPoints`), which this kind has no track of. |
| `link` | text (a number is text too) | Required: the key of one of this kind's `links` (`owner`); the actor it points to pays. |

## KeyedListDefinition

A fixed set of keys (skills, actions), each with fields the player sets and values worked out per key.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the sheet key the entries are stored under, and the list's name in formulas (`skills.balance`) and layouts. |
| `label` | text (a number is text too) | The list's name as the sheet shows it. |
| `itemFields` | list of [ItemFieldDefinition](#itemfielddefinition) | The fields the player sets on each entry (`points`, `rating`). |
| `keys` | list of [KeyedEntryDefinition](#keyedentrydefinition) | The fixed entries the list has. |
| `derive` | map of text (a number is text too) | Per-key values as lambdas over the entry (`ranks: "s => s.points"`). `value` is the entry's own value, with the modifiers that target it added. |
| `rules` | list of [SheetCheckDefinition](#sheetcheckdefinition) | Checks on the list; one with a lambda (`"s => ..."`) checks every entry. |

## KeyedEntryDefinition

One entry of a keyed list (a skill, an action): its key, label, attribute and groups.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the entry's key (`balance`), as formulas reach it (`skills.balance`). |
| `label` | text (a number is text too) | The entry's name as the sheet shows it. |
| `attribute` | text (a number is text too) | The attribute the entry reads, if any (formulas see it as `s.attribute`). |
| `group` | text (a number is text too) | A group the entry belongs to: formulas read it as `group`, a modifier on `'@group'` reaches the entry, and a table can group rows by it. |
| `groups` | list of text (a number is text too) | More groups, as `group` (formulas read all of them as `groups`). |
| `parameter` | text (a number is text too) | One entry per subject (`knowledge.arcana`) instead of one for the key. |
| `trainedOnly` | true or false | A flag formulas read as `trainedOnly` (3.5's trained-only skills); nothing else acts on it. |

## TrackDefinition

A resource with a current value (overhaul section 3): hit points, stress, armor per location, spell slots. Its current value is a number on the sheet under Key, or for a slot track the list of what its slots hold. Formulas read the current value by the key and the maximum as `{key}_Max`. Overflow, WhenFull and Beyond act when the track changes (Codex.Rules.SheetIntents).

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The key, or for Each a template: `"slots_{item.id}_{level}"`. |
| `label` | text (a number is text too) | The track's name as the sheet shows it; the key when unset. |
| `max` | text (a number is text too) | A number or a formula; none for an open-ended track (improvement points). |
| `min` | text (a number is text too) | The lowest the current value may be: a number or a formula. Default 0; it may be negative (3.5's -10). |
| `start` | text (a number is text too) | Where a new sheet starts: a number, or `max`. |
| `display` | text (a number is text too) | `number` (default), `boxes` or `slots`. |
| `thresholds` | list of [TrackThresholdDefinition](#trackthresholddefinition) | Each adds its condition while it holds; several can hold at once. |
| `bands` | list of [TrackThresholdDefinition](#trackthresholddefinition) | The first that matches adds its condition; exactly one holds at a time. |
| `holds` | [TrackHoldsDefinition](#trackholdsdefinition) | For a slot track, what a slot may hold. |
| `levels` | any | With Each, the levels to make a track for: `"0..9"`. On a slot track, its levels of slots. |
| `each` | text (a number is text too) | A list formula: one track per item (and per level), its formulas reading `item` and `level`. |
| `overflow` | [TrackOverflowDefinition](#trackoverflowdefinition) | What a rise past the maximum does: stress into trauma, heat into wanted level. Null: the track stops at its maximum. |
| `whenFull` | text (a number is text too) | For slots in levels: `pushUp`, a full level puts what it is given in the next level up. Null: a full level takes nothing more. |
| `beyond` | [TrackBeyondDefinition](#trackbeyonddefinition) | For slots in levels: what pushing past the last level brings (Blades' fatal harm). |

## TrackThresholdDefinition

A comparison of the track's current value with a number or formula, and the condition it brings. No comparison matches always (a band's last, catch-all line).

| Key | Type | What it is |
|---|---|---|
| `atOrBelow` | text (a number is text too) | Holds when the current value is at or below this number or formula. |
| `below` | text (a number is text too) | Holds when the current value is below this number or formula. |
| `atOrAbove` | text (a number is text too) | Holds when the current value is at or above this number or formula. |
| `above` | text (a number is text too) | Holds when the current value is above this number or formula. |
| `equals` | text (a number is text too) | Equal to (YAML `equals`; named so as not to hide Object) for callers). |
| `condition` | text (a number is text too) | The condition the line brings while it holds, with its `conditionEffects`. |

## TrackHoldsDefinition

What a slot holds: entries of Type (a spell id) that pass Where, or `text`.

| Key | Type | What it is |
|---|---|---|
| `type` | text (a number is text too) | The entity type a slot holds (`spell`), checked against the Library, or `text` (the default) for free text, which is not checked. |
| `where` | text (a number is text too) | A lambda over the held entry that must be true (`"s => levelFor(s, item.name) == level"`). None: any entry of the type. |
| `message` | text (a number is text too) | The problem shown for something the slots cannot hold, with `{item.<property>}` and `{level}` filled in. |

## TrackOverflowDefinition

`{ into, by, then, ask }`: a rise past the maximum adds By to Into, and the track is then `reset` to its minimum (stress), `carry`-s what went past (heat), or `keep`-s its maximum.

| Key | Type | What it is |
|---|---|---|
| `into` | text (a number is text too) | Required: the track the overflow adds to (stress into `trauma`). |
| `by` | text (a number is text too) | A number or a formula (reading `excess`, how far past the maximum); 1 when unset. |
| `then` | text (a number is text too) | `reset`, `carry` or `keep`. |
| `ask` | [TrackAskDefinition](#trackaskdefinition) | A choice the host asks for once it overflowed (which trauma). |

## TrackAskDefinition

A choice the host asks for after an overflow (`{ who, choices }`): which trauma, say.

| Key | Type | What it is |
|---|---|---|
| `who` | text (a number is text too) | `player` or `gm`. |
| `choices` | list of text (a number is text too) | The options offered. |

## TrackBeyondDefinition

What pushing a slot track past its last level brings (`beyond`).

| Key | Type | What it is |
|---|---|---|
| `condition` | text (a number is text too) | The condition put on the sheet (Blades' fatal harm: `Dead`). |

## LayoutSection

A section of a sheet's layout: a tab of its own, or with Aside a column shown beside every tab.

| Key | Type | What it is |
|---|---|---|
| `section` | text (a number is text too) | The section's name, also its key (`Actions`, `attributes`). |
| `label` | text (a number is text too) | What the tab says; none is the host's word for a section it knows, else Section. |
| `icon` | text (a number is text too) | A Lucide icon name for the tab. |
| `hint` | text (a number is text too) | For a step of `creation`: a sentence under the step's title saying what is chosen in it. A layout's tab shows none. |
| `asks` | list of [StepAsk](#stepask) | For a step of a sheet kind's `creation`: what it asks for that its widgets do not know (four action dots to place). The guide says each one until nothing is left of it; it never blocks the way on. |
| `aside` | true or false | Shown beside every tab rather than as a tab. |
| `widgets` | list of [LayoutWidget](#layoutwidget) | The section's widgets, top to bottom; a section needs at least one. |

## StepAsk

Something a step of the guided creation asks for (Asks).

| Key | Type | What it is |
|---|---|---|
| `label` | text (a number is text too) | Required: what is asked for, as the guide names it (`Action dots`). |
| `left` | text (a number is text too) | Required: a formula over the sheet, how many are still to choose (`"7 - sum(actions, a => a.rating)"`). Zero or less: nothing. |

## LayoutWidget

One widget in a section. Generic widgets: `values` (Keys), `track` (Key, which may end in `*` for every generated track it starts), `list` and `table` (Key, Columns, GroupBy), `roll` (Roll), `text` (Key) and `modifiers` (Target). Any other name asks for a widget the host builds in (5e's `armor-class`, `hit-points`...).

| Key | Type | What it is |
|---|---|---|
| `widget` | text (a number is text too) | Required: the widget's name: a generic widget (listed with this type), a widget the host builds in, or one of the system's own `widgets`. |
| `key` | text (a number is text too) | The key a `track`, `list`, `table` or `text` widget shows; for a `track`, a prefix ending in `*` shows every generated track it starts. For `entry` and `entry-text`, the reference field whose entry is picked or quoted. |
| `keys` | list of text (a number is text too) | The keys a `values` widget shows: values, attributes, `{track}_Max` or a keyed-list entry (`list.id`). They narrow three built-in widgets: `fields` to these actor fields, `picks` to these lists, and `choices` to what the entries in these reference fields leave to the player (none: every choice no other step asks for). |
| `columns` | list of text (a number is text too) | For `list` and `table`: the columns after each row's name, as per-pick fields (editable in place), entry properties or derived values. For `entry-text`: the properties of the entry it quotes; for `entry`, those listed under the picked entry's name. |
| `groupBy` | text (a number is text too) | For `list` and `table`: the property rows are grouped under headings by (`group`). None: no headings. |
| `roll` | text (a number is text too) | For `roll`: the key of the roll in `rolls` its button makes. |
| `target` | text (a number is text too) | For `modifiers`: the target whose modifiers it lists, each with whether it counted. |
| `method` | text (a number is text too) | For `attributes` in a step of `creation`: the method (one of `sheetRules.attributes.methods`) the guide sets a character on whose attributes nobody has touched. None: the system's default method. |
| `label` | text (a number is text too) | The text a `roll` button or a `text` field shows, or the label handed to one of the system's own widgets, in place of its default. |
| `examples` | list of text (a number is text too) | For `text`: a few examples the player can press while the field is empty (`[Burglar, Smuggler]`), for a system whose rules leave the words to them. |

## CampaignObjectsDefinition

What a system lets a campaign keep beside its sheets (overhaul section 3, "Campaign objects"): clocks, and tables of named rows with fields (Blades' faction status). The campaign holds the state; this says what is allowed.

| Key | Type | What it is |
|---|---|---|
| `clocks` | [ClockRulesDefinition](#clockrulesdefinition) | Clocks: null when the system has none. |
| `tables` | list of [CampaignTableDefinition](#campaigntabledefinition) | Tables of named rows a campaign may keep (faction status). |

## ClockRulesDefinition

The clocks a campaign may keep: the sizes allowed (empty: any size from 2), and who may see one.

| Key | Type | What it is |
|---|---|---|
| `segments` | list of whole number | The clock sizes allowed (`[4, 6, 8]`), each at least 2. Empty: any size from 2. |
| `visibility` | list of text (a number is text too) | `gm` (the GM alone) and `players` (everyone at the table); the first is a new clock's. |

## CampaignTableDefinition

A table of named rows, each with the ItemFields (status from -3 to 3). Who may see it is the table's: `players` (the default) or `gm`.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the table's name, as intents (`table: factions`) and handler targets (`campaign.factions`) name it; not `clocks`. |
| `label` | text (a number is text too) | The table's heading; the key when unset. |
| `itemFields` | list of [ItemFieldDefinition](#itemfielddefinition) | The fields each row has besides its name; a row's name is its own, so no field is called `name`. |
| `visibility` | text (a number is text too) | Who sees the table: `players` (everyone at the table, the default) or `gm`. |

## ModifierTypesDefinition

Stacking by modifier type: the modifiers of a type form a group that keeps one member or all. Bonus rules add what they keep to the value: `sum` (every one), `highest` / `lowest` (the largest or smallest bonus; penalties apart). Value rules compete with the value's starting amount and replace it when they win: `max` (the greatest, a floor; `best` is its older name) and `min` (the least, a ceiling). Extra Attack 2, 3, 4 on 1 attack under `max` is 4; critical 19 and 18 on a start of 20 under `min` is 18; +1 and +2 status under `highest` plus +1 untyped on 10 is 13.

| Key | Type | What it is |
|---|---|---|
| `default` | text (a number is text too) | The rule for a type `types` does not name: `sum` (the default), `highest`, `lowest`, `max`, `min` or `best`. |
| `penalties` | text (a number is text too) | The rule for the penalties (negative amounts) of a type `penaltyTypes` does not name: `sum` (the default), `highest` (only the worst counts) or `lowest`. Not for a value type (`max`, `min`, `best`). |
| `penaltyTypes` | map of text (a number is text too) | Modifier type -> the rule for that type's penalties, over `penalties`. The four-degrees system: `penalties: highest` (a typed type keeps only its worst penalty) and `penaltyTypes: { untyped: sum }` (untyped penalties all count). A type it does not name uses `penalties`, so a system that writes none behaves as before. Ignored for a value type (`max`, `min`, `best`), whose penalties are not a group of their own. |
| `types` | map of text (a number is text too) | Modifier type -> its rule (`dodge: sum`, `armor: highest`, `base: max`, `critFrom: min`). |

## FunctionDefinition

A named function: a one-line Formula (`"(a, b) => a + b"`), a Script export (`rules.js#hitPoints`), or a compiled Type (`"Acme.Street.HitPoints, Acme.Street"`, an ICodexFunction). One of them.

| Key | Type | What it is |
|---|---|---|
| `formula` | text (a number is text too) | A one-line lambda (`"(a, b) => a + b"`), up to four parameters. |
| `script` | text (a number is text too) | A script export, `file#export` (`rules.js#hitPoints`), read from the system's folder. |
| `type` | text (a number is text too) | A compiled type, `"Namespace.Type, Assembly"`, from a DLL beside system.yaml. |
| `reads` | list of text (a number is text too) | For a script function, the parameters it takes; only their count is used, and only when the script's own parameters cannot be read. |

## IssueCheckDefinition

One check a game system adds to the consistency checker. Either a Rule (data, layer 2) over a sheet key, or a compiled Type (code, layer 3); one of them. Keys it does not read, a rule it does not know and a field that is not a sheet key refuse the system at load, with a sentence naming the check.

| Key | Type | What it is |
|---|---|---|
| `id` | text (a number is text too) | Required: the check's name, lower-case letters, digits, `-` and `_`, unique in the system. It is part of every issue's id (`system-rule:actor:<id>:<field>:<id>`), so renaming a check makes its issues new issues. |
| `rule` | text (a number is text too) | The data rule: `required` (the field is filled in), `empty` (the field is empty), `range` (a number between `min` and `max`), `reference` (the field names a Library entry that exists) or `count` (a list holds between `min` and `max` entries). With `when` a rule only applies to sheets where the condition holds (`required` + `when` is "required when", `empty` + `when` is "empty when"). Leave out when `type` names compiled code. |
| `type` | text (a number is text too) | A compiled check, `"Namespace.Type, Assembly"`, from a DLL beside system.yaml: a public class with a public parameterless constructor that implements `ICodexIssueCheck`. It is given plain copies of the campaign's cast, pages and places and returns issues as plain data; one that throws or returns what cannot be read becomes one `info` issue, "check-failed". Not with `rule`. |
| `field` | text (a number is text too) | For a rule: the sheet key it is about, one of the system's attributes, actor fields, its inventory key or its list keys. |
| `severity` | text (a number is text too) | For a rule: how serious a finding is, `error`, `warning` (the default) or `info`. |
| `message` | text (a number is text too) | For a rule: the sentence for the game master and the model, in English. `{name}` is the character's name, `{field}` the field's label, `{value}` what the field holds (the number of entries for `count`), `{min}` and `{max}` the limits. Required. |
| `fixHint` | text (a number is text too) | For a rule: what to do about it, in English, for the model: advice, never an instruction to invent content. A plain default is used when empty. |
| `code` | text (a number is text too) | For a rule: the localisation key the app shows the sentence by (`Consistency.System.Wizard`); the app falls back to `message` where it has no text for the key. Default `Consistency.System.<id>`. |
| `roles` | list of text (a number is text too) | For a rule: whose sheets it looks at, any of `pc` (player characters), `npc` and `monster`. Default `pc` and `npc`. A retired character is never checked. |
| `when` | [IssueCondition](#issuecondition) | For a rule: only sheets where this holds are judged. |
| `min` | number | For `range` and `count`: the lowest value or count that is fine. At least one of `min` and `max`. |
| `max` | number | For `range` and `count`: the highest value or count that is fine. |
| `targetEntityType` | text (a number is text too) | For `reference`: the content type the value is an entry of. Default: the field's own `targetEntityType`, or the inventory's or list's types. |

## IssueCondition

A condition on one sheet key, for When. Exactly one of `is`, `in`, `notEmpty` and `empty`.

| Key | Type | What it is |
|---|---|---|
| `field` | text (a number is text too) | Required: the sheet key it reads. |
| `is` | text (a number is text too) | The key's value is this (compared as text, any case; a number as it is written). |
| `in` | list of text (a number is text too) | The key's value is one of these. |
| `notEmpty` | true or false | True: the key holds something (a non-empty text or list, any number). |
| `empty` | true or false | True: the key holds nothing. |

## WidgetDefinition

A widget a DLL supplies: Type names an ICodexWidget (`"Acme.Street.Implants, Acme.Street"`).

| Key | Type | What it is |
|---|---|---|
| `type` | text (a number is text too) | The compiled type, `"Namespace.Type, Assembly"`, an `ICodexWidget` in a DLL beside system.yaml. |
| `label` | text (a number is text too) | The label handed to the widget when its layout entry gives none. |

## ConditionEffectDefinition

What a condition does while it holds (`conditionEffects.<name>`).

| Key | Type | What it is |
|---|---|---|
| `modifiers` | list of [ModifierDefinition](#modifierdefinition) | Modifiers that apply while the condition holds; one without a `source` is credited to the condition. |
| `value` | [ConditionValueDefinition](#conditionvaluedefinition) | Makes the condition a valued one (Exhaustion 3, frightened 2): it holds while its value is above 0, and its modifiers read the value as `value`. Null: the condition has no value (`value` is 1 in its modifiers). For the condition `vitals.exhaustion` names, the loader fills in `key` and `max` from `vitals.exhaustion`; the file may write only `decrease` there. |
| `implies` | list of [ConditionImplication](#conditionimplication) | Conditions that hold while this one holds (`implies: [Dazzled, { condition: Shaken, value: 2 }]`); never stored, read on every look at what holds (docs/CONDITION_IMPLIES_DESIGN.md). |
| `damage` | [ConditionDamageDefinition](#conditiondamagedefinition) | The condition deals damage at the end of each of the creature's turns, then a flat check may end it (`damage: { flatCheck: 15 }`). The amount and its type are given when the condition is put on a creature, so it can hold several (fire and bleed), each with its own check; of two with the same type the higher amount stays. Not for a condition with a `value`. Null: it deals none. |
| `flatCheck` | [ConditionFlatCheckDefinition](#conditionflatcheckdefinition) | A flat check the condition asks for while it holds (`flatCheck: { dc: 5, by: others }`), offered as a button on it at the table: a d20 with nothing added, rolled into the log; what it decides is the table's. Null: none. |

## ConditionValueDefinition

The value a valued condition carries (`conditionEffects.<name>.value`); see docs/SHEET_CONDITIONS_DESIGN.md.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The pool and sheet key that holds the value. Default `condition_<slug>` (`condition_frightened`); it may not be a resource's or a track's key, nor another condition's. |
| `max` | text (a number is text too) | The highest the value goes: a number or a formula. A raise stops there. Null: no maximum. |
| `decrease` | [ConditionDecreaseDefinition](#conditiondecreasedefinition) | The value dropping by itself at a moment. Null: it drops only when someone lowers it. |

## ConditionDecreaseDefinition

`{ on, by }`: the value drops by By at the moment On.

| Key | Type | What it is |
|---|---|---|
| `on` | text (a number is text too) | Required: `turnEnd`, `turnStart`, a rest of `vitals.rests` or a moment the system declares. |
| `by` | whole number | How much it drops by. Default 1. |

## ConditionImplication

One item of `implies`: a condition name, or `{ condition, value, stays }`.

| Key | Type | What it is |
|---|---|---|
| `condition` | text (a number is text too) |  |
| `value` | text (a number is text too) | For an implied condition that is valued: a number or a formula, in which `value` is the source's value (1 for a source with no value). Null: 1. |
| `stays` | true or false | The implied condition is written as a condition of its own when the source ends (Prone after Unconscious). Only for an unvalued one. |

## ConditionDamageDefinition

How a condition's damage at the end of a turn ends (`conditionEffects.<name>.damage`).

| Key | Type | What it is |
|---|---|---|
| `flatCheck` | whole number | Required, 2 to 20: after the damage a d20 with nothing added is rolled, and the condition ends when it shows this or more. |
| `helpedCheck` | whole number | The same check when somebody helps in a way that fits (water on a fire): 2 to 20. With it the table offers an extra check on the condition, plain and helped. Null: no extra check is offered. |
| `changes` | map of text (a number is text too) | Damage type -> the derived value (`sheetRules.derived`) added to both checks for damage of that type: a feat that makes bleeding easier to stop grants it -5 (`changes: { bleed: endBleed }`). |

## ConditionFlatCheckDefinition

The flat check a condition asks for (`conditionEffects.<name>.flatCheck`).

| Key | Type | What it is |
|---|---|---|
| `dc` | whole number | Required, 1 to 20: the number the die must show or beat. |
| `addValue` | true or false | True: the condition's value is added to the number (stupefied 2: 5 + 2). |
| `by` | text (a number is text too) | Who rolls it: `holder` (the default: a grabbed creature that manipulates something) or `others` (whoever targets a concealed creature, so everybody at the table has the button). |

## HazardRules

A system's guidance for how hard a hazard of each level is, for the homebrew wizard and the world builder's checks.

| Key | Type | What it is |
|---|---|---|
| `scaling` | list of map of text (a number is text too) | Rows by level, and by severity where the system has one: each is `{ level: 5, severity: Deadly, saveDc: 13-15, damage: 14-24 }`. `level` (a whole number) and `severity` (the system's own word, matched against the field the hazard type's `severity` names, ignoring case) are row keys; every other key names a field of the hazard type, and its value is a whole number, dice, or a range `low-high` (whole numbers for a Number field, averages for the damage field). A hazard reads the rows of its own severity, or the rows with no severity when it has none or a word no row uses; the row with the highest level not above the hazard's applies. The homebrew wizard fills a new hazard's numbers from it, and the world builder warns the game master when a proposed hazard's numbers are more than one row away from its level (`HazardNumbers.ScalingProblems`). Guidance only; nothing is refused. |

## EncounterRules

What the system says about encounters (`encounters:` in system.yaml): for now, how hard a lineup is for the party. Absent: the encounter builder shows no difficulty at all.

| Key | Type | What it is |
|---|---|---|
| `difficulty` | [DifficultyRules](#difficultyrules) | How hard a lineup is for the party: a total of the creatures' values compared with budgets for the party, which names a band (Low, Moderate, High). Absent: no readout. Every number is the system's own; the app ships none. |

## DifficultyRules

The difficulty readout of a prepared encounter. Two shapes. `sum`: each creature is worth a number from its entry (`creatureValue`), and the party's budget for a band is the sum, over the characters, of that band's number in the `budget` row of the character's level. `byLevel`: each creature is worth a number by how far its level is from the party's (`creatureLevel` and `values`), and each band has one budget for a party of `partySize`, with a number added or taken for each character more or fewer. A creature a line cannot value is named and left out; the band is given from the rest. Fields of the other shape are an error.

| Key | Type | What it is |
|---|---|---|
| `shape` | text (a number is text too) | Required: `sum` or `byLevel`. |
| `partyLevel` | text (a number is text too) | The actor field (a Number) holding a player character's level. Default: the `fieldRoles.level` field. Neither: the system is refused. |
| `bands` | list of [DifficultyBand](#difficultyband) | The bands, easiest first: `{ key: low, label: Low }`. At least one. Keys start with a lower-case letter and carry letters and digits (under `sum` the key `level` is reserved, since a budget row has it too); labels are translated in `system.<locale>.yaml` (`encounters.difficulty.bands`), keys never are. Under `byLevel` each band also carries its budget, `{ key: low, label: Low, value: 40, perCharacter: 10 }`. |
| `pick` | text (a number is text too) | How a total names a band. `atMost` (the default): a band's budget is the most it allows, and the total is in the first band whose budget it does not pass; a total above the last budget is "above" the last band. `atLeast`: a band's budget is what it starts at, and the total is in the last band whose budget it reaches; a total below the first is "below" the first band. |
| `creatureValue` | text (a number is text too) | `sum` only: the Number field of a creature type (one marked `actorBlueprint`) that says what a creature is worth, such as `xp`. It must be a Number wherever a creature type has it. |
| `unit` | text (a number is text too) | `sum` only: a short word shown after the total ("250 XP"). Translated. None: the bare number. |
| `creatureLevel` | text (a number is text too) | `byLevel` only: the Number field of a creature type that says the creature's level. Same rule as CreatureValue. |
| `values` | list of [DifficultyValue](#difficultyvalue) | `byLevel` only: what a creature is worth by its level minus the party's level: `{ delta: 0, value: 10 }`. The deltas go up by exactly one, with no gap. A creature whose delta is not listed is named as one the table cannot value. |
| `partySize` | whole number | `byLevel` only: the number of characters the Budget values are written for (1 or more). |
| `budget` | list of map of text (a number is text too) | `sum` only: the budgets, one row per character level in increasing level order, each `{ level: 3, low: 20, moderate: 40, high: 60 }`: a whole number per band key, per character, never smaller than the band before it. (Under `byLevel` each band carries its own budget.) |
| `note` | text (a number is text too) | Where the numbers come from, when the GM should know: a sentence or two shown beside the readout, such as that they are an estimate until the book's own are imported. Translated. None: nothing is said. A campaign can hold its own numbers for any system with this block, note or not. |

## DifficultyBand

One band of the readout: a key the rules use and a label the page shows.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | The band's key: a lower-case letter, then letters and digits. Never translated. |
| `label` | text (a number is text too) | The word shown for the band. Translated. |
| `value` | whole number | `byLevel` only (required there): the band's budget for `partySize` characters, a whole number of zero or more. |
| `perCharacter` | whole number | `byLevel` only (required there): what is added to Value for each character above `partySize`, and taken for each below it; a whole number of zero or more. A budget is never below zero, and bands may not cross for any party of 1 to 20. |

## DifficultyValue

What a creature is worth at one distance from the party's level.

| Key | Type | What it is |
|---|---|---|
| `delta` | whole number | Required: the creature's level minus the party's level. |
| `value` | whole number | Required: what the creature is worth, a whole number of zero or more. |

## RollDefinition

A named roll: how its dice are built (Dice, or Pool dice of Die), what is added, what it is compared against and the named outcome it comes to. A group roll (Participants) has no dice of its own: each participant makes another roll and the best result counts.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the roll's name, as a `roll` widget, a `then` line and `participants` name it. |
| `label` | text (a number is text too) | The roll's name on its button; the key when unset. |
| `dice` | text (a number is text too) | A fixed dice expression: `1d20`, `1d10`, `3d6`. |
| `pool` | text (a number is text too) | A formula for how many dice of Die: `actions[input.action].rating + input.bonusDice`. |
| `die` | text (a number is text too) | The die a Pool rolls: `d6`. |
| `zeroDice` | [ZeroDiceDefinition](#zerodicedefinition) | What a pool of no dice (or fewer) rolls instead. Null: such a pool is a problem with the roll. |
| `keep` | [KeepDefinition](#keepdefinition) | Which dice count. Null: all of them. |
| `explode` | [RerollDefinition](#rerolldefinition) | A die showing On adds another die. |
| `implode` | [RerollDefinition](#rerolldefinition) | A die showing On takes another die away. |
| `add` | list of text (a number is text too) | Formulas added to the dice: values, `modifiers('attack')`. |
| `inputs` | list of [RollInputDefinition](#rollinputdefinition) | The parameters the roll takes, which its formulas read by key (`target`) and as `input.key`. |
| `outcomes` | list of [RollOutcomeDefinition](#rolloutcomedefinition) | The first whose `when` holds is the outcome; one without `when` always holds. |
| `carries` | list of text (a number is text too) | Inputs copied onto the result for whatever follows (position and effect). |
| `then` | list of [RollFollowUpDefinition](#rollfollowupdefinition) | What follows the roll: another roll (a confirmation) or intents (stress to pay). |
| `participants` | [RollParticipantsDefinition](#rollparticipantsdefinition) | A group roll: who rolls, and which roll each of them makes. |
| `result` | text (a number is text too) | For a group roll, which participant's outcome is the group's: `best` (the earliest in the participants' roll's Outcomes) or `worst`. |

## ZeroDiceDefinition

`{ roll: 2, keep: lowest }`: the dice a pool of none rolls, and which one counts.

| Key | Type | What it is |
|---|---|---|
| `roll` | whole number | How many dice to roll instead. Default 2. |
| `keep` | text (a number is text too) | `lowest` or `highest`. |

## KeepDefinition

`{ highest: 1 }` or `{ lowest: 1 }`.

| Key | Type | What it is |
|---|---|---|
| `highest` | whole number | Keep this many of the highest dice. |
| `lowest` | whole number | Keep this many of the lowest dice (when `highest` is not set). |

## RerollDefinition

`{ on: 10, times: 1 }`: the face that rolls another die, and how many times in a row it may.

| Key | Type | What it is |
|---|---|---|
| `on` | whole number | The face that brings another die (`10` on a d10). |
| `times` | whole number | How many more dice one die may bring; null: as many as come up (within the engine's limit). |

## RollInputDefinition

A named parameter supplied when the roll is made.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the input's name, as formulas read it. |
| `from` | text (a number is text too) | Who supplies it: `roller` (the default), `gm`, `weapon` (a property of the item the `weapon` input names) or `parent` (the roll this one follows). |
| `label` | text (a number is text too) | What the roll widget calls the input; the key when unset. |
| `property` | text (a number is text too) | For `from: weapon`, the item property it reads. |
| `default` | any | The value when nobody supplies one. With neither a value nor a default the roll fails, naming the input. |
| `options` | list of text (a number is text too) | The values allowed, offered as a dropdown; any other fails the roll. |

## RollOutcomeDefinition

A named result a roll can come to (`critical`, `success`, `partial`); a roll's outcomes are tried in order.

| Key | Type | What it is |
|---|---|---|
| `name` | text (a number is text too) | Required: the outcome's name, as the result, `then` lines and a group roll's `result` read it. |
| `when` | text (a number is text too) | A formula over the dice and total (`natural`, `total`, `kept`, `dice`, `zeroDice`) that must be true. None: always, so it belongs last. |
| `replacesParent` | true or false | A follow-up roll's outcome that becomes the roll it follows (a confirmed threat is the attack's critical). |
| `mark` | text (a number is text too) | How the dice display marks it: `critical`, `fumble` or none. Unset, an outcome named `critical` or `fumble` is marked so. |
| `passes` | true or false | For the roll `dice.checkRoll` names: whether reaching this outcome meets the DC (a success). Unset, an outcome named exactly\n /// `success` or `criticalSuccess` passes (any other name must say `passes: true`). |

## RollFollowUpDefinition

`{ when, roll }` or `{ when, intents }`.

| Key | Type | What it is |
|---|---|---|
| `when` | text (a number is text too) | A formula over the result (`outcome`) that must be true for the line to act. None: always. |
| `roll` | text (a number is text too) | The key of the roll to make next, which sees this roll's inputs (a confirmation roll). |
| `intents` | list of map of any | Intents as overhaul section 3 names them: `{ adjust: { track, by, actor } }`. |

## RollParticipantsDefinition

A group roll's participants (`{ from, roll }`): who chooses them, and the roll each makes.

| Key | Type | What it is |
|---|---|---|
| `from` | text (a number is text too) | Who chooses the participants: `gm` or `roller`. |
| `roll` | text (a number is text too) | The roll each participant makes. |

## MomentDefinition

A moment the system declares: a named time at which feature counters refill (`recovers: [{ on: downtime }]`) and the system's `events:` handler of the same name runs.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required: the moment's name. It may not repeat a rest's name, `initiative`, `dawn` or `manual`, nor another moment's. |
| `label` | text (a number is text too) | The moment's name as the app shows it; `key` when empty. |
| `onSet` | text (a number is text too) | The key of an `input` value of a sheet kind. Setting that value on the sheet fires the moment. |
| `scope` | text (a number is text too) | `party` (the default): a time of the table, offered to the whole party on the console and on each sheet. `actor`: one creature's own act (a button on its sheet), never on the party bar, and no time a counter refills or a condition drops at. `offer`: a choice a script puts to the creature's owner and the GM, in place of what an event just did to it (the handler returns `offer: { moment }`): its button is on the creature's table card, and only while that change is still the creature's last. Pressing it undoes the handler's own changes (not the damage that came before), then runs the `events:` handler of the same name. It has no button on the sheet, and is no time of the table. |
| `while` | text (a number is text too) | A condition of the system: the button shows only while it holds on the sheet. Empty: always. |
| `note` | text (a number is text too) | A short line shown beside the moment's button on the sheet, for what it does that the engine cannot read from its handler (a script). Shown through the system's own translations (`values`). |

## DamageLocationDefinition

A place a blow can land (`damageLocations`), for a system whose armor or wounds differ by it.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: what the `damage` and `damaged` events carry as `ev.location` (`head`). |
| `label` | text (a number is text too) | The place's name as the table's damage input shows it; `key` when empty. |

## RollSpendDefinition

One way to spend on a roll already made (`rollSpends:`): what it is called and what it costs. With `add` it raises the roll's total and grades it again; without, the roll is made again. Names no game: a system says whether it is a point, a fate token or anything else its sheet tracks.

| Key | Type | What it is |
|---|---|---|
| `key` | text (a number is text too) | Required, unique: the spend's name, which the roll log keeps for a roll made again by it. |
| `label` | text (a number is text too) | The spend's name as the app shows it ("Hero Point reroll"), through the system's own translations; the key when empty. |
| `spend` | [RollSpendCost](#rollspendcost) | What the actor pays. Required. |
| `add` | text (a number is text too) | `spent`: each point paid adds 1 to the roll's total. The natural die stays as it fell, so adding never makes a critical hit of a roll whose outcomes read `natural`. Empty: the roll is made again instead. |
| `keep` | text (a number is text too) | For a roll made again: `new` (the default), the second roll stands, whatever it comes to; `higher`, the higher total of the two stands. |

## RollSpendCost

`{ track: heroPoints, by: 1 }`: a numeric track of a sheet kind, and how much of it is taken. Refused when the track holds less.

| Key | Type | What it is |
|---|---|---|
| `track` | text (a number is text too) | Required: the key of a numeric track on a sheet kind of the system. |
| `by` | text (a number is text too) | How much to take: a whole number of at least 1 (the default), or `ask`: the player picks how much, with `add: spent`. |

## Campaign conditions

A campaign can write conditions of its own, beside the system's. A system allows it by marking one content type with `campaignConditions: true`. The shipped systems mark `condition`:

```yaml
entityTypes:
  - type: condition
    label: Condition
    pluralLabel: Conditions
    folder: conditions
    icon: skull
    fields: []
    campaignConditions: true
```

The flag has rules the loader checks:

- At most one type of a system has it.
- It is not on a creature type (`actorBlueprint`) or a hazard type.
- No field of the type is named `modifiers`, `value`, `implies` or `ends`: the entry keeps those four for the condition itself.
- Only a campaign's own (homebrew) entries of that type become its conditions. A pack entry of the type stays the book's text.
- A system with no such type has no campaign conditions.

### The entry

An entry's name and description are the condition's name and the text players read. The rest is kept in the entry's properties, which the homebrew form and the world builder fill in. It has the shape a condition's effects have in `conditionEffects`:

```yaml
- name: Homesick                 # text only: no effects, lasts until removed
  description: You think of home at every turn of the road.
- name: Otherworldly chill
  description: The cold of the grave in your bones.
  modifiers:
    - { target: save.con, amount: -1, type: status }
    - { target: speed, amount: -10 }
  ends: { moment: dailyPrep }
- name: Fairy curse
  description: Your luck sours.
  value: { max: 3, decrease: { on: dailyPrep, by: 1 } }
  modifiers:
    - { target: check, amount: "-value", type: status }
  implies: [Frightened]
```

Every target, type, moment and condition an entry names must be one the same system already uses. An effect is only offered if the sheet can apply it.

| Key | What it is |
|---|---|
| `name`, `description` | The condition's name (not empty, at most 60 characters) and the text players read. |
| `modifiers` | A list of `{ target, amount, type }`, at most 12. `target` is a number the system's sheet has. `amount` is a number, a formula, or `-value` for a valued condition. `type` is one of the system's `modifierTypes`, or none. Nothing else is read: no opt-ins, source or `when`. |
| `value` | `{ max, decrease: { on, by } }` makes it a valued condition (level 1, 2, 3 ...). `max` is a number or a formula. `decrease.on` is `turnEnd`, `turnStart`, a rest or a moment the system declares, and `by` is 1 or more. The key that holds the value is made by the app and is never written. |
| `implies` | Conditions or spell effects of the system it brings with it: a name, or `{ condition, value, stays }`. At most 6. It may not bring another campaign condition. |
| `ends` | When it ends by itself. Either `{ rounds, turn }`: `rounds` is 1 to 100 and `turn` is `end` or `start` of the creature's own turn. Or `{ moment, times }`: a rest or a moment the system declares, and `times` (1 to 30, only with a moment) says how many times it must come. Left out: until removed. A valued condition has no `ends`; its value is its ending. There is no date: a campaign has no calendar yet. |

### Names

A campaign condition's name may not be the same (ignoring capitals and spaces at the ends) as:

- a condition or spell effect of the system, or a name its vitals rules use for a condition (dead, stable, concentrating, down, exhaustion);
- a translated name of any of those, in any language the system ships;
- another condition of the same campaign.

An entry with any problem is left out of the campaign's rules whole, and its Library card says why. In the homebrew form a problem stops the entry being saved.
