# Companions and familiars: design (P11)

Status: designed 2026-11-22, not built. Step P11 of [PF2E_HAZARDS_IMPLEMENTATION_PLAN.md](PF2E_HAZARDS_IMPLEMENTATION_PLAN.md). It builds on
[CREW_LINKS_DESIGN.md](CREW_LINKS_DESIGN.md) (links between sheets) and [SHEET_CONDITIONS_DESIGN.md](SHEET_CONDITIONS_DESIGN.md).

## What it is

In the four-degrees system a character can have an animal companion or a familiar. Each is a creature of its own at the table: it
has hit points, takes conditions and makes checks. Most of its numbers come from its owner:
- **A companion** has its owner's level. Its attributes, hit points and attacks start from its type (a `companion` entry of the pack),
  and it grows in stages (young, then mature, then a specialised stage) that the owner's feats unlock.
- **A familiar** also has its owner's level and a few hit points per level. Its defences and some of its checks are its owner's numbers.
  Each day, at the daily preparations, the owner picks its abilities from the `familiar-ability` entries, a set number of them plus
  any that feats add.

The pack already holds the companion types and the familiar abilities, as reference entries that no sheet reads yet. This step gives
each its own sheet kind.

The numbers (the hit points per level, the ranks at each stage, how many abilities a familiar has) come from the rule text when the
step is built, not from this design or from memory.

## What the engine has, and the two gaps

Already there:
- **Links** (CL1, CL2): a kind declares `links`, the sheet stores the linked actor's id, and `link('owner', 'level')` reads a number from
  the linked sheet, one step deep and read-only. The owner's sheet can list who links to it (`{ widget: members }`).
- **Kind values, tracks and pick lists**: formulas can read a picked entry's fields (`first(type).hp`).
- **Choices that change only at a moment** (`changes_on__*`): a pick the sheet holds until the next daily preparations.
- **Conditions on a kind sheet**: a condition modifier whose target is a kind target goes to the kind's values (`SheetConditions.KindTargets`).

**Gap 1: the character rules run on every sheet.** `SheetRuleEngine.Evaluate` applies `sheetRules` to any sheet of the system,
whatever its kind. So a companion sheet would get the character build (ancestry, class, boosts, hit points from the class).
- Add `sheetRules.kinds`: the kinds the character rules apply to. Left out, they apply to every kind, as today, so srd5e and the
  other systems do not change.
- The sheet's kind is the one `SheetLayout.KindOf` gives, never the raw stored key: a four-degrees character saved before kinds has no
  kind key and is a `character` only through the default. Comparing the stored string would take the rules off every such sheet.
- On a sheet whose kind is not listed, the engine runs only the kind's own model (values, tracks, lists, features), as it does for a
  system without `sheetRules`.
- Condition routing follows: on such a sheet every condition modifier goes to the kind's values. One whose target the kind does not
  declare reaches nothing. It is not a load error, since the same condition is fine on a character.
- **The load rule that refuses a target both sides claim** (`SystemDefinitionLoader`, from #322) is checked only for the kinds
  `sheetRules.kinds` lists. A companion's `ac` or `saves.fort` is the same name the character rules use, and that is the point: frightened
  reaches both. Checked against every kind, as today, the four-degrees system would no longer load.
- The system's `actorFields` (ancestry, class, faith) are character fields. A kind with its own `layout` shows only the fields its
  layout names. The builder confirms that is so today, and makes it so if not.

**Gap 2: `link()` cannot read all that the character rules work out.** `SheetModel.LinkModel` builds a plain kind model of the linked
sheet, which reads the sheet's stored keys. The character rules write some of their results back onto the sheet (`Recompute`: the AC
into `armorClass`, `HP_Max`, slot pools), so `link('master', 'armorClass')` already works. The saves, skills, Perception and the spell
attack and DC are worked out but not stored, and a familiar needs some of them.
- When the linked sheet's kind is one `sheetRules` applies to, `link()` evaluates it with the rule engine (its own links not followed,
  as now) and reads the result from its `SheetEvaluation`: `saves.<key>` (from `SavingThrows`), `skills.<key>` (from `Skills`), and the
  Perception and spell attack and DC under names P11a picks. `saves.` and `skills.` are what the system checker's host already reports
  (`CurrentEngineHost` in `tools/Codex.SystemCheck/SpecRunner.cs`), so P11a moves that mapping into the engine and the checker uses it
  from there. Values only: no grants cross the link, and nothing is written to the owner.
- **The formula functions read the current model from an ambient slot** (`SheetModel.Need()`). Working out the linked sheet inside a
  `link()` call runs a whole engine pass in the middle of the outer formula, so it must put the outer model back when it returns, on
  an exception too. A test reads two linked values in one formula, and a kind value after them, and checks all three.
- Each linked sheet is worked out once per evaluation (the existing `_linkModels` cache).
- An unknown link (no sheet supplied) keeps CL1's rule: nothing the link made is swept or clamped.
- A name `link()` cannot find gives 0, as now. A load check refuses a `link()` name that neither the linked kind nor the rule
  engine's value names know.

## Data (four-degrees `system.yaml`)

```yaml
sheetRules:
  kinds: [character]

sheetKinds:
  - kind: character
    # ... as now, plus the companions that link to it:
    layout: ...      # adds { widget: members } in a Companions section, if the character kind gains a layout; else the default sheet shows it

  - kind: companion
    label: Animal companion
    role: player
    partyMember: false
    links:
      - { key: owner, kind: character, label: Owner }
    lists:
      - key: type
        label: Type
        type: companion
        rules: [{ check: "count(type, t => true) <= 1", message: "a companion has one type." }]
    values:
      - { key: level, label: Level, formula: "link('owner', 'level')" }
      # Attributes: the type's starting modifiers, plus the stage's increases (from the rule text).
      # Hit points: the type's number, plus a number per level (from the rule text).
      # Ranks in AC, saves, Perception and attacks by stage (from the rule text), each worth level + the rank's step.
      # Each value names its `modifiers:` target so conditions reach it (ac, saves, perception, strike, skill checks).
    tracks:
      - { key: HP, label: Hit Points, max: "...", display: number }
    # The stage: a dropdown on the sheet (young, mature, and the specialised stages). The player sets it when a feat unlocks it.
    layout: [ ... the type, the stage, the numbers, the attacks as roll widgets, conditions ... ]

  - kind: familiar
    label: Familiar
    role: player
    partyMember: false
    links:
      - { key: master, kind: character, label: Master }
    values:
      - { key: level, formula: "link('master', 'level')" }
      - { key: ac,    formula: "link('master', 'armorClass')" }   # stored by the character rules already
      # The saves the rule text gives it from its master: link('master', 'saves.fort') and the others (Gap 2).
      # Perception and the checks the rule text sets from the master's level and spellcasting.
      - { key: abilityCount, label: Abilities per day, formula: "... + modifiers('familiarAbilities')" }
    lists:
      # Picked at the daily preparations: the choice holds until the next one (changes_on dailyPrep).
      - key: abilities
        label: Abilities
        type: familiar-ability
        rules: [{ check: "count(abilities, a => true) <= abilityCount", message: "more abilities than {abilityCount}." }]
    features:
      - { list: abilities }
    tracks:
      - { key: HP, label: Hit Points, max: "...", display: number }
```

Shapes the builder confirms or adapts (none is checked against the loader yet):
- **A pick list's size** has no `max` today, so both limits are list `rules`. The builder confirms a list rule can read a kind value
  (`abilityCount`) and puts the count in its message.
- **`changes_on` on a whole pick list**: the existing mechanism is per choice (`changes_on__*`). If it does not cover a list, the
  builder extends it, or lets the list be edited at any time with a note in the layout's help text.
- **The track key `HP`**: the table's down rule and the HP bar read `HP` and `HP_Max` (`resources`). Both kinds use those keys, so a
  companion at 0 goes down as any creature does.
- **Attacks**: the type's `attacks` rows become strike widgets with the companion's attack bonus. If a roll widget cannot take a row's
  bonus, the builder adds a kind-level `rolls` list, as `sheetRules` has.

## At the table

- **Its own combatant.** A companion or familiar is an actor, so the GM adds it to an encounter like any other. It has its own row,
  HP bar, conditions and turn. It does not join on its own when its owner does; that can come later.
- **Owned by the player, but not a party member.** A kind's `role` only says which kinds the new-actor picker offers for an actor of
  that role (`SheetLayout.KindsFor`). What makes an actor a player character is its `ActorKind`, and about 70 places read
  `ActorKind.PlayerCharacter`: who may edit it, but also party counts, the hero points at the start of a session, and the party size the
  encounter builder will use. So:
  - A companion is a `PlayerCharacter` actor, so its player can edit it, as the CL design assumed for a crew's members.
  - Its kind says `partyMember: false`. P11a lists the places that count the party and makes them skip such kinds; it does not change
    the ones that are about access.
  - The companion and familiar kinds come after `character` in `sheetKinds`, so a new player character is still a character by default.
- **Actions are text.** A minion acts when its owner spends an action to command it. The table does not count actions for anyone,
  so this stays a line on the sheet, not a rule.
- **Support** and the other benefits a type gives its owner stay the type's text. Nothing reaches across the link from the
  companion to the owner (links are read-only and one-way).

## Not in this step

- **Checking the stage against the owner's feats.** `link()` reads numbers, not feats. The stage stays the player's pick, with no
  warning when no feat allows it. A `has_feat` read across the link would be a later step.
- **Specific companions** a class or feat grants (a unique bond creature): their entries can be written later as `companion` entries.
- **Joining an encounter with the owner** automatically.
- **srd5e companions** (a ranger's beast): this design does not need them, but the kind and `sheetRules.kinds` fit them later.

## Tests

- **Load:**
  - `sheetRules.kinds` with an unknown kind is refused;
  - `link()` to a character name the rule engine knows loads, and an unknown one is refused.
- **Gap 1:**
  - a companion sheet gets no ancestry, class or boost rules, and no character hit points;
  - a character sheet is unchanged, and one with no stored kind key still gets the character rules;
  - the four-degrees system loads with a companion value named `ac` beside the character rules' AC;
  - the srd5e and fitd goldens are byte-identical.
- **Gap 2:**
  - a familiar's AC follows its master's AC (an armor change on the master moves it);
  - no owner sheet supplied: the familiar's link is unknown, and its stored values and picks stay.
- **Conditions:**
  - frightened on a companion lowers its checks and AC once;
  - a condition modifier whose target the companion lacks reaches nothing and does not throw.
- **Companion:**
  - its level, attributes and hit points follow its type, its stage and its owner's level, with numbers from the rule text;
  - changing the owner's level moves it.
- **Familiar:**
  - it can pick no more abilities than its count;
  - a feat that raises the count lets it pick one more;
  - the picks hold until the daily preparations.
- **Table:**
  - a companion at 0 HP goes down;
  - the owner's sheet lists it;
  - it gets no hero point at the start of a session, and the party count leaves it out.
- **Strings** in en, ru and he for the new labels; ru and he need native review.

## Build order

| # | Step | Who | Notes |
|---|---|---|---|
| P11a | Engine: `sheetRules.kinds`, kind-only evaluation of other kinds, condition routing and the both-claim rule on them, `link()` reading the rule engine's values, `partyMember`, load checks | Sonnet; Opus reviews | Touches `SheetRuleEngine.cs`, `SheetModel.cs`, `SheetConditions.cs`, `SystemDefinitionLoader.cs`, the party counts. Goldens must not move |
| P11b | Data: the companion and familiar kinds in `system.yaml`, their layouts, the numbers from the rule text, ru and he labels | Sonnet; Opus reviews the numbers against the rule text | After P11a. The rule text goes to the builder on its command line, never into a file |
| P11c | The shapes the data needs that P11a did not cover (a list rule reading a kind value, `changes_on` on a list, kind rolls), and the table tests | Sonnet | Only what P11b turns up |

## Decisions (2026-11-22, to confirm)

1. Companions and familiars are two kinds, each an actor of its own, linked to the character. Each is a player-character actor whose
   kind is not a party member.
2. The character rules are limited to the kinds they name (`sheetRules.kinds`). Every other kind runs its own model only.
3. `link()` reads what the character rules work out, values only, one step deep.
4. The stage is the player's pick. It is not checked against the owner's feats.
5. Numbers come from the rule text at build time.

## P11a as built

The engine half. Tests: `tests/Codex.Tests/CompanionKindsEngineTests.cs` (a small invented system, not the shipped data); the four-degrees `system.yaml` gained `sheetRules.kinds: [character]` and nothing else.

- **`sheetRules.kinds`** (`SheetRules.Kinds`). `SheetRuleEngine.AppliesTo(system, kind | sheet)` is the one test, and it finds the kind through `SheetLayout.KindOf`, so a sheet with no stored kind key is the first kind. On a sheet the rules do not apply to, the engine hands the call to a second, kind-only engine of the same system (`Apart`, `KindOnly`), which behaves as a system with no `sheetRules`: `Evaluate`, `Recompute`, `InitializeSheet`, the feature collection (`ActiveFeatures`, `Bonuses`, `OptIns`), `ApplyGranted`, `ApplyInherited`, `ApplyAttributeTotals`, `ApplySlotPools`, `Printed`, `ConditionBonus`, `EntryPicks`. `SheetModel` keeps only the rules' lists and slot pools for kinds they apply to. Left alone on purpose: `MultipleAttack` and the weapon lookup in `SheetModel` (roll helpers, not the build). `StripGranted`, `ApplyHitPoints`, `ApplyArmorClass`, `ApplyTracks`, `ApplyCounters` and `ApplyChoiceMoments` need no handing over: they act only on what the evaluation or an existing key holds.
- **Conditions.** No new routing code was needed: `SheetModel` already stacks every condition modifier of the sheet onto the kind's values by target, and the sheet-rules side takes none on a kind-only engine. A target the kind lacks reaches nothing and does not throw. `SheetConditions.KindTargets` takes an optional kind filter; the loader's both-claim rule and `PrintedChecks` pass the kinds the rules apply to, so a companion's own `armorClass` or `ac` is no clash. The list-name clash check (`sheetRules.lists` against a kind's list) is still against every kind.
- **`link()`**. `SheetModel.LinkValue` reads, in this order: `SheetEvaluation.WorkedOut()` of the linked sheet when the rules apply to its kind, then the kind's own names and stored keys as before (`level`, `armorClass`, `HP_Max`). The names `WorkedOut()` gives: every `Derived` number (the system's derived values, and a published ranked list's score under its own key: `perception`, `spellAttack`, `spellDc`, `classDc` in four-degrees), `skills.<key>` and `saves.<key>` (the bonus). The `skills.`/`saves.` mapping moved from `SpecRunner` into `WorkedOut()`, and `SpecRunner` calls it. The rule engine runs only for a name only the rules work out (`SheetRuleEngine.WorksOut`: a derived key, a published ranked key, `skills.`, `saves.`); every other name (`level`, `armorClass`, a value of the kind) reads the plain linked model with no pass. One evaluation per linked sheet per `SheetModel`, and the models one `Recompute` builds (the evaluation and the track maxima, the prerequisite checks) share one `SheetModel.LinkCache`, so it is one per linked sheet per Recompute; its own links are not followed. The outer `_current` model is saved and put back in a `finally`. An engine failure on the linked sheet reads 0 for the names only the rules give (the kind's own names still read) and adds a warning, `link:{key}`, to the outer evaluation. The linked sheet's kind is found through `SheetLayout.KindOf` (`SheetLinks.Linked(system, ...)`), so an owner saved before kinds (no `kind` key) is the default kind and reads. An unknown link is unchanged: no sheet supplied, nothing swept or clamped.
- **Load checks.** `sheetRules.kinds` with an unknown kind is refused. `link('key', 'name')` with a literal name is refused when its root (the part before the first dot) is none of: a value, track (and `_Max`), list or keyed list of the linked kind; an attribute, actor field, resource, valued condition or the level field; and, for a kind the rules apply to, a derived or ranked key, `skills`/`saves` (when the rules have skills), the hit point or armor class key, a slot pool, a rules list or the inventory key. The check is for typos, not for stored keys the system never names; it cannot see a name built in a formula.
- **`partyMember`** (`SheetKindDefinition.PartyMember`, default true). `SheetLayout.IsPartyMember(system, sheet)`; `SystemMoments.RunsHandler(system, sheet)` is the one rule: the system's `events.<moment>` handler runs only for a member of the party (the handlers are the party's, such as the session-start hero point); a non-member still gets its own sheet's recoveries (counters, slot pools, `changes_on__` choices, its tracks) at every moment. Applied in the same way on all three paths: `MomentCommand.Apply` (the handler is skipped for a non-member), the sheet page's `FireMomentAsync` (same), and the party bar through `SystemMoments.ReachesPartyMember(system, sheet, moment)` (dawn reaches every character; a member gets any moment that matters to it; a non-member only one its own sheet keys wait for). `SystemMoments.Matters` (so the moment's button on the sheet and the table) counts the handler only where it runs. Changed: `CombatConsole.razor` `Matters` and `MomentAsync` (the party bar's moments), and `TableNotesDrawer.razor` (the "The party" group of who can join a conversation, now with a `Definition` parameter from `TableNotesHost`). Looked at and left: party rest and `OfferPartyChoices` (a rest should heal a companion too), `CardActors` and the card toggles, `HazardsTable`, `CastSection`, `LoreSection`, `ItemsSection`, `PlayedCharacters`, `BookCompiler`, the death-save flag in `TableRules` and `InitiativeRow`, and every `RavenActorRepository` check (access and ownership). `rules.js` and the script host do nothing for every actor: the session-start hero point is the declarative `events.sessionStart` handler, which the console sends per actor. There is no party size, XP or encounter-budget code yet (the encounter builder is only designed), so it must use `IsPartyMember` when it comes.

A kind with its own `layout` shows only the actor fields it names: `SheetLayout.Generic` and a declared kind layout never add the built-in `fields` widget, so a companion shows none of ancestry, class or faith unless its layout lists them.

Where it differs from the design: the kind-only mode is a second engine instance, not a flag read in each pass; condition routing needed only the loader change; the `link()` cache is shared across the models of one `Recompute` (the engine's own), not across a host's separate calls (the sheet page's roll and view models each repeat the evaluation when a rules-only name is read).

Also changed by the review: the sheet page and the table read the character rules only for a sheet of a kind they apply to (`SheetRuleEngine.AppliesTo`): `ActorSheet.Rules` (the header armor class, the hit point, armor class, slot and picks panels, the guards, the opt-ins; the conditions panel keeps reading `system.SheetRules`), `AttributesPanel`, `TableCard`, and `CheckService.PrintedArmorClass`. `PruneChoices` goes through the kind-only engine like the other entry points. `LibraryReferenceCheck` (`WorldStructureChecks.cs`) checks the inventory of every sheet the rules do not run on, so a companion's inventory is no longer checked by nothing. The "reaches nothing" warning for a feature's modifier (`UnreachedKindModifiers`) uses the same per-kind filter as the both-claim rule. Not done: no bUnit test was added for the sheet page or the card (no test of those components reads `Rules` for a kind), and the page's generic-field hiding list (`hiddenKeys`) still names the rules' keys for every kind.

## P11b as built

The data half, all in `content/systems/four-degrees/system.yaml` (plus `system.ru.yaml`, `system.he.yaml` and the regenerated `codex.d.ts`); tests in `tests/Codex.Tests/CompanionDataTests.cs`, against the shipped system and its pack. No engine code changed.

- **`companion`**: `link owner`, a `type` pick list (one, a list rule), inputs `stage` (young, mature, nimble, savage) and `specialization` (none, ambusher, bully, daredevil, racer, tracker, wrecker). A specialization counts only on a nimble or savage companion (p212); on another a second `type` list rule warns and the numbers ignore it. A stage or specialization the system does not name is young, and none. Attributes, hit points (`first(type).hp + (6 + con) * level`), armor class, saves, Perception, attack bonuses (Strength, and finesse), five skills, the dice count and extra damage are values; ranks are 0 to 4, worth `rankBonus(level, rank)`. Not modelled: size, Speeds, senses, the barding item bonus (the dice and traits of each attack row are on the sheet since the attack-rows step, below).
- **`familiar`**: `link master` (labelled "Bonded to", so no translation needs the game master's word), level, armor class and saves read through the link by the `plain.` names (`plain.armorClass`, `plain.saves.con|dex|wis`: the master's numbers with no condition holding and no shield counted; p259, p213), hit points 5 a level (+2 with the `tough` input), Perception, Acrobatics and Stealth at `level + max(3, casterModifier)` (the master's spellcasting modifier is typed in), other skills at the level, and an `abilities` list limited to `abilityCount`, with the `tough` ability counted against it (p213, p259).

**Engine change in P11b (S1, the only one):** `link('key', 'plain.<name>')` reads a name of `SheetEvaluation.WorkedOut()` (and the armor class key) from a second evaluation of the linked sheet with its conditions and valued condition keys cleared; the armor class there is the rules' total less the shields worn. Code: `SheetModel.LinkedSheet.WorkedOutPlain`, the `plain` root in `SheetRuleEngine.WorksOut` and `SheetEvaluation.PlainRoot`. Plain names are worked out once per linked sheet per model, like the others. Other names are unchanged, so the srd5e and fitd goldens do not move.
- **The ability count across the link works** through a character derived number, `sheetRules.derived.familiarAbilities` (formula 0): a feat's modifier aimed at `familiarAbilities` reaches it, and `link('master', 'familiarAbilities')` reads the total. The pack's feats are generated and carry no such modifier, so for now only an entry of a table's own raises the count.
- **Fell back:** the abilities list has no `changes_on` (that is per row choice), so it can be edited at any time, with a note in its description (superseded in P11c: the list has a `changesOn`, still no lock); the roll widget cannot take a type's attack row, so a companion had attack values and a generic strike roll (superseded: each row is a Strike action now, see "Attack rows as actions"); the master's spellcasting attribute modifier is not published alone, so it is an input. The companion's attack values take the `attack` target and its own roll, `companionStrike`, does not add `modifiers('strike')` again, so each condition counts once.
- **Layouts** for both kinds (the owner is picked with their `link` widget). The character kind still has none, and `SheetLayout.Generic` never adds a `members` widget, so the owner's sheet does not list its companions or familiars yet. Building that (a character layout, or `members` in the generic one) is for P11c (superseded in P11c: the generic sheet now ends with a members widget).

## P11c as built

The shapes the data needed, and the table tests. Tests: `CompanionDataTests` (the shipped system), `SheetShapesP11cTests` (an invented system), `Components/SheetWidgetP11cTests` (bUnit) and `CompanionTableTests` (Raven, the shipped system).

- **The owner's sheet lists its companions and familiars (done).** `SheetLayout.Generic(kind, system)` ends the generic section with a `members` widget when some sheet kind of the system links to that kind (the one-argument call is as before); `SheetLayout.For` passes the system. The character kind has no layout of its own, so its generic sheet (values, tracks, trinkets) now ends with the members list; the companion and familiar kinds have declared layouts and are unchanged, and so are srd5e (no sheet kinds) and fitd (the scoundrel and crew kinds declare layouts). The widget itself was there (CL2): it lists the actors that link to this one, named as the viewer may see them. The generated one carries the key `linked` (`SheetLayout.GeneratedMembers`): it has its own heading, "Linked to this sheet" (`Actor.Members.LinkedHeading`, en, ru, he), and while nothing links to the sheet it draws nothing and the sheet page leaves its section out, so a character with no companion sees no crew-style "No members yet". A members widget a system declares (fitd's crew) is drawn as before.
- **A pick list that is usually changed at a moment (done, as guidance).** `lists[].changesOn: [<moment>]` on a pick list (`PickListDefinition.ChangesOn`). A row choice's `changesOn` is not a lock either: it is the sheet's note that this is the usual time to change the pick, and a notice after the moment pointing at it. The list does the same, and no more: `SheetRuleEngine.ApplyChoiceMoments` (run by `Recompute`) writes `changes_on__{listKey}` and its `_Label` for the sheet's kind's lists, and takes them off when the list loses its `changesOn`; `ChoicesToChangeAfter` and `SystemMoments.Matters` read them as they read a row choice's, so the moment's button and the rest and party notices offer the list, also for a creature that is not a party member (a familiar). The notice's link (`#choice-{key}`) opens the sheet on the tab whose layout shows the list (`LinkWidgets.ListAnchoredAt`, `TabOfList`; `ActorSheet.OpenChoice` and `OpenChoiceFromAddress`) and scrolls to the list widget's `data-rule-key`. A list key may not start with `choice__` (a loader check), so the two kinds of `changes_on__` key cannot meet. A familiar saved before P11c gets its `changes_on__abilities` key at its next recompute, which is harmless (P11b was never released). The list widget shows the list's `description` (it was reserved and unread until now) and "Usually changed on {moment}" under the table, with the `choice-{key}` anchor the notice links to. The loader refuses a moment the system does not have. **Not built: a lock.** The familiar's abilities can still be edited at any time; locking would need a stored "open" state, the moment to set it and every editing path (the sheet page, the table, the AI) to honour it. The familiar's `abilities` list uses it with `dailyPrep`; its description is reworded to "They stay until the next daily preparations. ..." (en, ru, he).
- **A derived number the sheet leaves out (done).** `sheetRules.derived[].hidden: true` (`DerivedField.Hidden`): the number is worked out and stays in `SheetEvaluation.Derived`, formulas, modifiers aimed at it and `link()` read it, and the three places that list derived numbers (the attributes panel, the sheet's stat strip, the table card) skip it. `familiarAbilities` is hidden, so a character with no familiar no longer shows "Extra familiar abilities 0".
- **The feats that add familiar abilities (not done).** The importer has no committed overlay or rule that adds modifiers to imported entries (the pack's entries carry only what the book's text gives, and `grep` over `tools/Codex.ContentImport/Degrees` finds no `modifiers` written), and building one is outside this step. The entries are `enhanced-familiar`, `enhanced-familiar-witch`, `enhanced-familiar-wizard` and `incredible-familiar` in `feats`; a table's own entry aimed at `familiarAbilities` still works, as before.
- **Companion damage (done in the attack-rows step).** A `damageBonus` value (`str + damageExtra`), shown with the attacks, so the player no longer adds Strength by hand. P11c left the type's attack rows off the sheet (a list widget cannot show a collection, and `SheetModel.Rows` gives a collection cell as nothing); they are now the sheet's Strikes, below.
- **Table tests (done).** A companion at 0 hit points goes down in an encounter and its owner does not; a session start gives the owner a hero point and the companion and familiar none (by the party bar's rule and by the command); the daily preparations reach a familiar through its own list and leave its picks alone; the owner's sheet (its generic layout and `LinkWidgets.Members`) lists the companion and the familiar linked to it, not an unlinked or retired one.

Hero points for a companion: see "Hero points for a companion" below. The component tests have no page-level pattern for `ActorSheet` or `TableCard`, so the hidden derived number is tested on the attributes panel only, and the notice link's tab choice through its two helpers.

New labels: the translation of the reworded `abilities` description, "Damage bonus" and "Linked to this sheet", in ru and he (native review wanted for all). The UI line "Usually changed on {0}" already existed (`Actor.Choice.ChangesOn`).

## Attack rows as actions

A companion's sheet lists each attack row of its type as a Strike, with an attack button and a damage button, in the Actions panel that character Strikes use.

**How a character's Strike is made, and why it did not reach a companion.** A `sheetRules.actions` source (`ActionSource`) turns entries into `SheetAction`s (`SheetRuleEngine.EvaluateActions`): an entry's `use` map says what it rolls, the source's formulas work out the attack bonus and the damage, and `ActionsPanel` draws the row and rolls it. The multiple attack penalty is read there too (`sheetRules.multipleAttack`, with `MultipleAttack.Penalty` reading the weapon's `traits`). But `sheetRules.kinds: [character]` hands a companion to the kind-only engine (`Apart`), which has no `sheetRules`, so `EvaluateActions` never ran for it. Adding `companion` to `kinds` was the dead end: it would run the whole character build (attributes, classes, skills) on a creature that has none of it.

**Decision: a kind's own `actions`.** `sheetKinds[].actions` (`SheetKindDefinition.Actions`) takes the same `ActionSource`s; the kind-only branch of `SheetRuleEngine.Evaluate` runs the same `EvaluateActions` over them, after the kind's model, so the kind's values are in `result.Derived` and a formula names `attack`, `attackFinesse` and `damageBonus` as it names a derived number. The built-in `actions` layout widget is allowed in a kind that has some (`SheetLayout.WidgetProblems`), so no new widget. A source's `lists` names a list of the kind (the picks are read from the sheet and resolved, as the model does); `inventory`, `rank`, slots, `criticalEffects`, `damageDice` and the rest of the character build are refused for a kind's source by the loader (`KindActionChecks`), and so are `actions` on a kind the rules apply to (it uses `sheetRules.actions`).

**What the declarative shape lacked, and the generic fields added** (all in `ActionSource`, none four-degrees specific):
- `rows: { property, name, attack, damage, damageType, note }`: each row of a Collection property of the picked entry is one action, built as a stand-in entry (id `{entry}-{place}`, the row's name, the row's own fields, and a `use` map built from the fields the source names). The row's `traits` stay on it, so `multipleAttack.variants` (agile) and `attackVariants`/`damageVariants` read the row's own traits (the entry's property of that name is not read). A rows source has a weapon roll site (`attack.weapon`, `attack.melee` or `attack.ranged` by the row's kind, `damage.weapon`...), like a character Strike's. On a kind the rules do not apply to, a rows source reads only the first pick of its list, as the kind's formulas do with `first(type)`. Four-degrees maps the row's `kind` to the attack and `extra` to the note.
- `attackVariants`: the first that fits the entry replaces `attackBonus`, as `damageVariants` do for damage. A finesse row takes `attackFinesse`, any other `attack`.
- `diceCount`: a formula for how many dice the entry rolls, replacing the count in front of its first die (`1d8` is `3d8` for a specialized mature companion). The book's rule is a number of dice, not a multiplier, so it replaces.
- `SheetAction.Note`: the row's note, shown as printed in the action's line (the scorpion's "plus poison (see Special)"). Nothing is applied.

**Conditions count once, and reach by range.** The companion's `attack` value takes the `attack` target, so a condition on it is already in the value (P11b). The action's bonus is that value plus what the kind's model adds for the roll site's other targets (`SheetModel.SiteModifier`: `attack.weapon`, `attack.ranged`, `attack.entry.{id}`; for damage all of them), leaving out any target a value of the kind already counts. So Clumsy (`attack.ranged`) lowers a ranged row and not a melee one. These extra targets stack as one pool, apart from the value's: two penalties of one type, one on `attack` and one on `attack.ranged`, both count rather than only the larger. A kind-only engine has no condition modifiers on the rules' side (`ConditionModifiers` is empty without `sheetRules`), so the roll adds nothing on top; tests check `Bonuses` of the site is 0 under a condition. Opt-in (ticked) modifiers and dice amounts on these targets are not offered for a kind's actions. While checking it, `SheetRuleEngine.Bonuses` threw on a kind the rules do not apply to (it asked for the worn items' penalties, which need the attribute rules); it now leaves them out there. That would have broken any companion roll that built its tray.

**The generic roll stays.** `{ widget: roll, roll: companionStrike }` is kept under the actions, for an attack the type's rows do not hold (the arboreal sapling's thrown rock is in its description, not its rows) and a type not yet picked. It asks for the bonus and the attack number by hand.

**Not done.**
- A row's `extra` is text, never applied (poison, grab); the type's special abilities and advanced maneuvers stay text on the type's entry.
- The row's name is as the pack prints it ("fist"), with no translation: the pack has no ru or he for the rows.
- The kind-only engine offers no opt-in multiple attack variants (the ranger's hunted prey is a character feature) and no rank-based or feature-based attack bonuses; a companion has none.
- The hero point drawn from the owner for a companion is done for the reroll (below); avoiding death is not.
- No page-level test of `ActorSheet` with a companion: the engine and the panel are tested, and the page's `actions` case is the one the character sheet uses.

## Hero points for a companion

The rules let a player spend a hero point for a companion or familiar, drawn from the owner's. A companion has no hero point pool, and until now nothing reached across a link, so the GM did it by hand.

**What existed.** A hero point is spent in two places: the reroll (`rollSpends` in `system.yaml`; `RollSpends.Offered` offers it only when the actor's kind has the `spend.track`, and `RollSpendCommand` takes the point from the actor's own live sheet), and avoiding death (`rules.js` `onAvoidDeath` offers the `avoidDeath` moment when the creature's own `sheet.tracks.heroPoints` is 1 or more; the handler then spends all of the creature's own hero points). Both stayed with the actor that rolls or dies.

**Decision: a kind-level `borrows`.** `sheetKinds[].borrows: [{ pool: heroPoints, link: owner }]` says that a kind with no track of its own by that name pays that pool from the actor its link points to. Generic: nothing names four-degrees in code. The companion kind borrows `heroPoints` through `owner`, the familiar through `master`. A kind with a track of its own is unchanged (`RollSpends.LenderOf` returns nothing for it, and the loader refuses a borrow of a pool the kind also has). Load checks: the link is one of the kind's, the linked kind has a track of that name, no pool is borrowed twice, and a borrow names both.

**Reroll, at the table and on the sheet page (both go through `RollSpendCommand`).**
- `RollSpends.Offered` counts a borrowed pool only once the sheet's link names an actor, so a companion with no owner linked offers nothing (`NotOffered`).
- `TableVisibility.SpendsFor` takes a `lenderOf` function: the owner's actor as this viewer may see it, and whether they may edit it. The choice then carries `PaidBy` (the owner's name) and `Held` (the owner's count); `RollSpendButton` shows "Paid by Brin: Hero Points, 2 left." beside the button, tied to it by `aria-describedby`, and the existing "Not enough" line when it is 0. No lender found, or one the viewer cannot edit (the GM always can): no button.
- `RollSpendCommand` pays from the lender: the owner's live resource through `TableEvents.Spend` on the owner, so the table's pool and the stored sheet change together. It is refused with `Short` when the owner is not on the table (the point cannot be taken from a sheet that is not live) or holds none, and with `NotAllowed` when a player owns the companion but not the owner (the GM is never refused). The command now names both actors as affected, and the session event is for both.
- Undo: the companion's undo point keeps the owner's state from before and after (`CampaignRuntime.NoteLender`, the `Lender` of an undo point), so undoing the companion's reroll gives the owner's point back and frees the roll for another reroll. A companion's own state does not change by a reroll, so such a point exists because of the lender. The owner's pools go back whole, but of the owner's sheet only the keys the reroll wrote, so an edit made to the owner since stays. It is refused, as every undo is, when the owner's pool or those keys have changed since (the owner spent a point of their own, say). `UndoLastChangeCommand` now carries `UserId` and `AsGm` (the GM by default, as the button has been): giving back the owner's point is allowed to the GM or a player who owns both actors, otherwise it logs `Undo.NotAllowed`; the log names whose pool got it back (`Undo.Returned`).
- The link must point to an actor of the kind the link declares and not to the borrower itself (`RollSpends.LenderOf` with `sheetOf`); the table offers it only when the owner is on the live table.
- The log line is `Roll.RerolledFrom` / `Roll.RerolledHigherFrom` ("Fang used Hero Point reroll on Perception: 26, was 12. 1 Hero Points paid by Brin."), in en, ru and he. The copy names the amount and the pool's label and says "paid by", not "owner". The sheet page needed no cross-actor write of its own: the page sends the same command and the runtime writes both actors; it offers the button only when the owner is on the table and in the visible actors, and the viewer can edit them.

**Not done.**
- **Avoiding death with hero points for a companion.** `onAvoidDeath` is a script that reads the creature's own `sheet.tracks.heroPoints`, and the `avoidDeath` handler spends the creature's own points and takes back the creature's own rise in its dying value. Borrowing there needs the script host to read a linked actor's track (`link()` reads values in formulas only), an offer that spends the owner's points while undoing the companion's rise, and an undo point across both actors for the offer's take-back (`TakeOffer`). It is a change to the offer machinery and rules.js, so it is left for its own step: a companion that is dying has no hero point button, and the GM spends the owner's by hand.
- **Heroic recovery** (the dying creature's own button, spending all the owner's points) is likewise the creature's own.
- A **retired or off-table owner** offers nothing at the table and refuses on the command; the sheet page cannot spend a point of a stored sheet that is not live.
- No component test drives `ActorSheet` or `CombatConsole` as a page; the choices are tested through `TableVisibility.SpendsFor`, the same helper both call, with `TableDicePanel` and `RollSpendButton` rendered.
- New text to review by a native speaker: `Combat.RerollFrom` and `Event.Roll.RerolledFrom` / `RerolledHigherFrom` in ru and he.
