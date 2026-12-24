# Plan: four-degrees after the player book import (scripts, leftovers, rules, faiths, stand-ins, translation)

Draft, 2026-12-19, written against `origin/main` at `4fb5a7fe`. It is read-only research: nothing here is built. It supersedes
`PF2E_HAZARDS_IMPLEMENTATION_PLAN.md`, whose P and H steps have all landed.

**Decided by the user (2026-12-19):** the GM book stays homebrew (1.5); clerics get homebrew faiths with domains and mechanics but no
deities (group D); rules-core is translated into ru and he (group F), scope still open (question 6). The licence-text and trademark fixes
the audit found (LEGAL.md, system.yaml notices, code comments, a wider guard test) are done in their own PR.

It builds on
`DEGREES_IMPORT_DESIGN.md` (later notes win), `ORC_PF2E_IMPORT_SURVEY.md`, `ORC_PF2E_HANDOFF.md` and the overhaul design, section 4.
No book text was read for it. Every number for homebrew content is still to be invented, and none appears here.

Who builds:
- Sonnet builds.
- Opus (or Fable) reviews.
- Haiku writes interface strings only.
- **Local** means the step needs a session on the machine that holds the PDFs. Every take-list or importer step is local.

---

## 1. Answers to the user's questions

### 1.1 "The C# is part of the system pack, right? Ideally everything is scripting?"

**No, the C# is not in the system pack.** The four-degrees folder holds only these files:
- `system.yaml` and its two translations;
- `rules.js` and `codex.d.ts`;
- the packs.

The settings the audit named are all in the **shared engine**: `src/Codex.Rules/Rules/SheetRuleEngine.*.cs`, the loader checks in
`src/Codex.Rules/Systems/*Checks.cs`, and `SystemDefinition.cs`. (The script host is `src/Codex.Rules/Rules/SystemScripts.cs`,
not `Codex.Core`.) Each setting is off unless a `system.yaml` writes it, and today only four-degrees writes them.

Each one was checked in the code. "Used by" means which shipped `system.yaml` writes it.

| Setting | Code | Used by |
|---|---|---|
| `rank.byGroup` | `SheetRuleEngine.GroupRanks.cs`, `RankedListChecks.cs`, `FeatureChoiceChecks.cs` | four-degrees only |
| `rank.byEntry` (favored weapon) | `GroupRanks.cs`, `CriticalEffectChecks.cs` | four-degrees only |
| `rank.asCategory` | `GroupRanks.cs`, `RankedListChecks.cs` | four-degrees only |
| `damageDice` (action source) | `SheetRuleEngine.Actions.cs`, `KindActionChecks.cs` (hazards have their own, unrelated `DamageDice`) | four-degrees only |
| `keyAlso`, `attributeFrom.also` | `SheetRuleEngine.Boosts.cs`, `SystemDefinitionLoader.cs` | four-degrees only |
| the `a\|b` key attribute word | `SheetRuleEngine.Boosts.cs` (`AttributeWords`, line 263) | four-degrees only (the fighter's and the rogue's words) |
| `containsPropertyOfField` (with `also`, `except`, `stripSuffix`, `or`) | `SheetRuleEngine.cs`, `EntryRequirements.cs`, loader | four-degrees only |
| `armorClass.shieldRaisedEffect` | `SheetRuleEngine.Vitals.cs`, `SheetModel.cs` | four-degrees only |
| `multipleAttack.variants` (and `optIn`) | `SheetRuleEngine.AttackPenalties.cs`, `MultipleAttack.cs` | four-degrees; also the `reference/degrees` test fixture. srd5e's hit on "variants" is prose. |
| `repeatableWhen` (and `limits`) | `SheetRuleEngine.RepeatLimits.cs` | four-degrees only |
| `vitals.nonlethal` | `SystemDefinition.cs` (`NonlethalRules`), `RuntimeCommands.cs`, `RollSpendCommand.cs` | four-degrees only. d35's `nonlethal: { tag, track }` is a different block. |
| `dice.criticalDamage` | `SheetRolls.cs`, `HazardCommand.cs` | four-degrees only |
| `sheetRules.progression` (with `extraFrom`, `alsoLists`, `overrides`) | `SheetRuleEngine.Progression.cs`, `SheetRuleEngine.RepeatLimits.cs` | four-degrees only. d35's `progressions:` is a different key. |
| `skills.backgroundFeat`, `backgroundChoices`, `warnRepeatedTraining`, `open` | `SheetRuleEngine.Progression.cs`, `SheetRuleEngine.Ranks.cs`, `SheetRuleEngine.Features.cs` | four-degrees only |
| `sheetRules.archetypes` | `SheetRuleEngine.Archetypes.cs` | four-degrees only |
| `featureChoices`, `criticalEffects`, `slotPools[].prepared`, `higherSlots`, `attributes.range` | partials of the same names, `CriticalEffects.cs` | four-degrees only |

**What keeping them there costs:**
- **Size.** About 1,100 lines of four-degrees-only rule code (GroupRanks, Archetypes, RepeatLimits, FeatureChoices,
  CriticalEffects, Progression, AttackPenalties, MultipleAttack), plus about 500 lines of loader checks
  (`RankedListChecks`, `FeatureChoiceChecks`, `CriticalEffectChecks`, `KindActionChecks`). More is spread through `Boosts`,
  `Ranks`, `Features`, `Actions` and `Vitals`.
- **Release coupling.** This is the real cost. The system is meant to ship as its own archive, but every fix to these rules
  needs an app release, so the archive needs a matching `minAppVersion`. Rules in a script would ship with the archive.
- **Review load.** Each change touches the shared engine. srd5e is guarded by `Srd5eGoldenCorpusTests`, but the reviewer still
  reads engine code for a one-system rule.
- **Licence split (no problem, but worth saying).**
  - The engine C# holds shapes, carries no book text, and is PolyForm.
  - `system.yaml` and `rules.js` restate the book's rules, and are ORC.
  - Moving logic into scripts moves it under the ORC, which is fine. It also settles the handoff's lawyer question
    ("is compiled code mechanics?") for those rules.

**What the script contract can do today:**
- **Functions.** A function takes numbers, text and flags and returns one number, optionally with its working.
  - The kind model's formulas can call it (`SheetModel.CallFunction`).
  - It refuses a list argument.
- **Event handlers** (`turnStart`, `turnEnd`, `damaged`, `healed`, moments, offers) return intents:
  - `adjust`, `set`, `mark`, `clear` (tracks and list fields);
  - `condition`, `roll`, `ask`, `log`, `kill`, `endConcentration`, `counter`, `initiative`, `offer`.
- **The view a handler sees** (`SheetEvents.ScriptView`): attributes, tracks, the **kind's** keyed lists, conditions,
  condition values and resources.

**What it cannot do today:**
- It cannot see the character build: class, subclass, feats, ranks, level picks or `sheetRules` choices. `codex.d.ts` lists
  only the companion kinds' lists.
- It cannot run while the sheet is evaluated. A handler runs only on a table event or a moment.
- It cannot add a modifier, a grant, a pick option or a list verdict.
- It cannot add anything to the sheet's interface: a tick box, a choice or an action.
- Limits: 500 ms a call, 4 engines a system, and a 2,048-result cache.

**Verdict:**
- **None of the settings above can move to a script now.**
  - All but two act while the sheet is built, or on a roll the sheet makes.
  - The other two act at the table but drive the interface: `vitals.nonlethal`'s tick, and `dice.criticalDamage` on the
    damage the table rolls.
- **What can move now is event-shaped rules that are still done by hand:** steps R3, and R4 if it is scripted. R1 and R2
  are plain data.
- **Proposed contract extensions:**

| Extension | What it adds | Would let a script hold | Worth it? |
|---|---|---|---|
| **X1 build view** | The handler and function view gains a read-only `build`: level, class, subclass and ancestry ids with their properties, held feats (ids and traits), rank values, and stored choices | Every handler that needs to know "is this a cleric" or "has feat X" | **Yes.** Cheap: the engine already has the evaluation. It is needed by X2 and by R-steps. |
| **X2 evaluation-time modifiers** | One optional `evaluate(build)` export, called once per recompute and cached by the build's hash. It returns **modifiers only** (`{ modifier: { target, type, amount, when? } }`), applied as a final pass after `sheetRules`. Grants stay in data, because a granted rank or feat would change what `sheetRules` already worked out (slots, lists, ranked values) and need a second run | Outwit, heritage speed changes, feat overlays on companions, Drained's hit point maximum, "a feat that raises X" in general | **Yes.** It covers most of section 3's "a named row of generated content gets a modifier" gap. One call per recompute keeps it cheap. |
| X3 list verdicts | One call per list per recompute returns verdicts for every candidate, in a batch | `containsPropertyOfField`, `archetypes`, `repeatableWhen` | **No, not now.** Feats alone are 887 entries, serialized into Jint on every recompute, to replace settings that already work and are tested. Revisit only if a second system needs list rules these settings can't express. |
| X4 script-declared choices | `{ choice: { id, options } }` shown by the existing `ChoicePicker` | `featureChoices`, `byGroup` picks | **No.** `featureChoices` is already generic data. A script would add nothing a table needs. |
| X5 roll hooks (sheet interface) | A roll asks the script for tick boxes, extra dice and a penalty row | `damageDice`, `multipleAttack.variants`, `criticalEffects` | **No.** These are interface contracts. The data form is clearer, and the loader can check it. |

**Each setting gets one of three verdicts:**
- **Keep** as a generic, documented engine feature: the shape is not four-degrees' own.
- **Move after X2**: a script can then hold it.
- **Move now**.

| Setting | Verdict | Why |
|---|---|---|
| `byGroup`, `byEntry`, `asCategory` | Keep | "A pick raises the rank of the weapons that share a property" is a shape any proficiency system has (d35 weapon focus, srd5e masteries). |
| `damageDice` (+ `whenChoice`) | Keep | Conditional extra dice on a weapon action, behind a tick box, is generic: srd5e's sneak attack and smite fit it. |
| `keyAlso` / `attributeFrom.also` / `a\|b` | Keep | "The key attribute is a choice, widened by a subclass" is a data shape. |
| `containsPropertyOfField` | Keep | A list filter that joins two entries' properties. It is the generic form of "a feat of your class". |
| `shieldRaisedEffect` | Keep | "An item's bonus counts while an effect is on" is generic. |
| `multipleAttack.variants` | Keep | Already proven generic by the `reference/degrees` fixture. |
| `repeatableWhen` | Keep | It reads the pack's own text by a pattern that the system supplies, with no English in the engine. |
| `vitals.nonlethal` | Keep | A damage input tick plus an event flag. d35 has nonlethal too, through its own block. Merging the two blocks is a later cleanup. |
| `dice.criticalDamage` | Keep | A crit multiplier on table-rolled damage is generic (d35 ×2 and ×3). |
| `progression` (slots, `extraFrom`) | Keep | "Slots at levels, per class, with overflow" is the generic form of srd5e's feats at ASI levels. |
| `backgroundFeat`, `backgroundChoices`, `warnRepeatedTraining`, `skills.open` | Keep | Generic background and skill shapes. |
| `archetypes` | Keep | It is four-degrees' own rule (two feats before another dedication), but it also hides options in the picker, which is list-verdict work (X3, rejected). If X2 later gains a `warn` intent, its warnings could move and the picker filter would stay in C#. Low priority. |
| The `sessionStart` and `dailyPrep` intents | Already data | — |

The table's plain message: **keep the settings, document each in `SYSTEM_YAML_REFERENCE.md` as generic, build X1 and X2, and put
every new four-degrees-only rule in `rules.js`.**

### 1.2 Single-system settings, in plain words

A single-system setting is a switch in the shared engine that only one game uses today. The engine (the C# every game runs on) has a
feature that stays off until a game's `system.yaml` turns it on. Only four-degrees turns these on. They are not "four-degrees code":
they don't name a class or feat. But nobody else exercises them yet, so they cost engine upkeep for one game.

Three examples:
- **Weapon-group picks (`rank.byGroup`).** At 5th level the fighter picks a weapon group and is better with those weapons. The engine
  feature is "a feature lets the player pick a value of a weapon property, and weapons with that value get a higher rank".
  `system.yaml` names the fighter's two class rows and the ranks they give.
- **Repeatable feats (`repeatableWhen`).** The engine lets a feat be taken more than once when its text matches a pattern. The
  pattern ("you can select this feat more than once ...") is written in `system.yaml`, not in C#.
- **Shield raised (`armorClass.shieldRaisedEffect: Shield raised`).** A shield's armor bonus counts only while the effect named here is
  on. The engine knows "an item bonus gated by an effect"; the system names the effect.

### 1.3 Translating rules-core into Russian and Hebrew: size and where it shows ("Wiki?")

**Size.** These are counts from the pack's text fields. Ids, sources, trait keys and numbers are left out; nested rows are included.

| Part | Entries | Words |
|---|---|---|
| Conditions, traits, actions | 42 + 125 + 86 | about 19,000 |
| Feats | 887 | about 59,000 |
| Spells | 490 | about 57,000 |
| Rules | 310 | about 59,000 |
| Classes and subclasses | 8 + 28 | about 16,000 |
| Gear, weapons, armor, heritages, companions, backgrounds, familiar abilities, archetypes, ancestries | about 410 | about 22,000 |
| **All** | **2,351** | **about 232,000** |

Inside those totals, the names are about 5,000 words and the short fields (prerequisites, trigger, requirements, special, targets,
duration, area, cost, frequency and the like) about 10,000. Those are the first two phases in section F.

That is a book-length text. At about 2,500 words an hour, one language's native review is roughly 90 hours (a rough figure).

**Mechanism.** It is the srd5e mechanism unchanged:
- Two sibling packs, `packs/rules-core-ru` and `packs/rules-core-he`, with `locale`, `translationOf: four-degrees-rules` and a
  `dependencies` entry.
- They use the same type folders, and each file lists `id` plus the translated words.
- `IContentRegistry.Localize` overlays the text at display time, and the rules keep running on the English.
- They are siblings because the importer's `--out` wipes `rules-core`.

**Where translated text shows:**

| Place | Shows the translation? | Why |
|---|---|---|
| Library (browser, entry page) and Library search | Yes | `CampaignLibrary.SearchAsync`/`GetAsync` pass the culture; search matches both names |
| Character sheet: picks, features, items, rule messages, armor class lines, critical effects | Yes | `EntryDisplay.Show` |
| Table card counters, quick add, review page swaps, event terms in the log | Yes | Same path |
| **Campaign wiki pages** | **No pack text at all** | A wiki page is the table's own writing. It holds `[[Page]]` links and stored mentions, never entry text |
| **Mentions** (in the wiki, notes, journal) | **English names** | `MentionSources.LoadAsync` calls `OptionsAsync` without a culture. Only inventory types can be mentioned at all |
| **AI prompts** (world builder, character assist) | **Mostly English names and ids** | Most `SearchAsync` calls pass no culture (one check in `WorldBuilderService.Checking` does), and `WorldBuilderService.Encounters` asks for `"en"`. The AI still writes in the reader's language (`AiPrompts.StyleFor`) |
| **Book export** | **No pack entry text; mentioned items by English name** | `BookStatBlocks.For` takes homebrew documents only. The book's prose resolves mentions (`BookBlocks`, `BookChecks`) through the same English item names. Type labels come from `system.<lang>.yaml` |
| Session log | Stored in English, shown through system terms | Unchanged |

So the answer to "Wiki?" is no, with one related gap. A mention of an item shows its English name inside a Russian page. Fixing
that is one small step (T6): pass the culture in `MentionSources`.

**Licence.**
- A translation is Adapted Licensed Material, so it goes out under the ORC.
- Its manifest copies the full license block: the ORC Notice, the upstream credit line verbatim, our credit line, "designates no
  Reserved Material", and a "translated" modification notice.
- It adds no terms of its own (ORC II.b).
- The translation is made **only from our redacted English pack**, never from the books.
- Whether a published Russian or Hebrew edition of the player book exists, and under what licence, has **not been checked**.
  Step T-1 checks it, as the project's "check before translating" rule asks:
  - an edition under the ORC may serve at least as a vocabulary reference, as the Hebrew community SRD does for srd5e;
  - any other edition is excluded.

**Gates.**
- The English denylist is hashes of English words. It cannot catch a transliterated proper noun, or a community-standard
  translated one, that a translator brings in.
- So a translation-side gate comes **before any rules text** (T0).

### 1.4 The Terms of Use snapshot

What the docs say (handoff §3, survey §6):
- Paizo's Terms of Use are probably the purchase contract. They give a personal-use licence and forbid reproduction and
  derivatives "unless otherwise authorized by our Policies" (which include Paizo's public licences). They also forbid AI
  training and removing notices.
- Paizo can change them at any time.
- The project's position is that the ORC is the irrevocable copyright grant, and the Terms are at most a contract claim and a
  managed risk.
- The **dated snapshot** records what the Terms said when the books were bought and imported. In particular it records that
  "Policies" covered the public licences. A later change to the Terms then cannot be read back onto the import.

**Is it still needed?**
- Yes, as evidence. It is cheap, and the ORC-only reliance doesn't remove a contract the buyer accepted. It doesn't change the
  copyright basis.
- It has **not been done**: nothing in the repo holds one.
- Committing Paizo's text verbatim would itself copy their text into the repo. So the snapshot is kept **outside the repo**,
  beside the PDFs, as a saved page or PDF. The repo's `LEGAL.md` (or the pack's licence notes) gets one line: the URL, the date
  retrieved and the file's SHA-256.

**What to check online first:**
- the current Terms text and its date;
- that it still points to "Policies";
- that Paizo's licences page still lists the ORC;
- whether the AI clause changed.

The lawyer item (handoff §7, Terms versus the ORC) stays open, and so does the unanswered email to Paizo.

### 1.5 GM book: stay homebrew

Agreed. The GM book holds guidance a table can play without, and it is not held. `homebrew-core` already has:
- 12 magic items and 15 runes (P10);
- 3 hazards, 3 creatures, 4 weapons;
- 2 each of ancestries, backgrounds and classes.

| Piece of the GM book | Matters for play in the app? | Plan |
|---|---|---|
| Encounter budget | **Yes**: the encounter builder's readout stays empty until `encounters.difficulty` (`byLevel` shape) exists | Stand-in, E1 |
| A DC by level | **Yes**: the pack's own text asks for "a DC for the level", and the GM check and the AI writer have no number | Stand-in, E2 |
| Hazard scaling (`hazards.scaling`) | Guidance only (nothing is refused) | Stand-in, E3, optional |
| Magic items, runes | Play needs some; homebrew-core has them | Grow only on request |
| Treasure by level | No: nothing in `src/` reads a treasure table | Skip |
| The book's hazards | No: homebrew hazards exist | Skip |
| Creature-building numbers, elite and weak | Only once `mc` is imported | Later, with the monster book |

**Rule for every stand-in.**
- Each number is **derived from this system's own formulas** (`rankBonus`, `degree`, the level ranks), with the derivation
  written beside it.
- Opus reviews the derivation. Nobody types a number from memory, and nobody compares against the GM book: it isn't held.

### 1.6 Release

`four-degrees` is in neither `bundled.txt` nor `unreleased.txt`, so the next `packaging/pack-systems.sh` run publishes it as an
installable archive. Its licence is filled in, so `--pack` won't refuse it. Three options:
- **(a)** List it in `unreleased.txt` until the user decides. Nothing ships.
- **(b)** Publish it as its own archive, as the handoff planned, so it can be withdrawn without a release.
- **(c)** Bundle it. This goes against the handoff's decision.

The choice is time-sensitive: see question 1. Under (b), raise `minAppVersion` first. Both packs carry `0.0.0`, and the system
relies on engine settings an older app doesn't know.

---

## 2. The plan

### A. Scripts and the contract

| # | Step | Area | Script/engine | Size | Depends on | Tests | Who |
|---|---|---|---|---|---|---|---|
| A1 | Document every single-system setting as generic in `SYSTEM_YAML_REFERENCE.md`, with the verdict table of 1.1 | docs | none | S | — | — | Sonnet; Opus reviews |
| A2 | **X1 build view.** Add a `build` object to the handler and function view: level, class, subclass, ancestry, heritage (id and properties), held feats (ids and traits), published rank values, stored choices. Regenerate `codex.d.ts` (`Codex.SystemCheck --types`) | `SheetEvents.ScriptView`, `SystemScripts`, `SystemCheck` types | engine (generic) | M | — | View contents on a four-degrees sheet; srd5e unchanged; a script reading `build.feats` | Sonnet; Opus reviews |
| A3 | **X2 evaluation-time modifiers.** Optional `evaluate` export: called once per recompute, cached by the build hash, returns `modifier` intents only, applied as a final pass after `sheetRules`. The loader refuses an unknown target. Scripts off means no modifiers, and the sheet says so | `SheetRuleEngine.Evaluate`, `SheetModel`, `SystemScripts` | engine (generic) | L | A2 | A modifier reaches the value and the breakdown; the cache hit; time limits; scripts off | Sonnet; **Opus** reviews (contract change) |
| A4 | Contract events the R-steps need: `cast` (after a Cast spends), `struck` (after a Strike's attack roll), `conditionAdded`/`conditionRemoved` | `SheetEvents`, table commands | engine (generic) | M | — | Each event fires once, with undo | Sonnet; Opus reviews |
| A5 | Intent `damage { amount \| dice, type, persistent? }` for handlers | `SheetEvents`, `VitalsHandlers` | engine (generic) | M | — | Damage through a handler, resistances applied, one undo step | Sonnet; Opus reviews |

### B. Player book leftovers (all local; rules-core is never hand-edited)

| # | Leftover | Class | Step | Size | Who |
|---|---|---|---|---|---|
| B1 | Weapon and armor trait definitions (paragraphs inside the trait rules) | **New take-list row** → `trait` entries | A `glossary`-style parse of the weapon and armor trait sections; the existing rule entry stays | S | Sonnet, local; Opus reviews (chapter-run review) |
| B2 | Spell sidebar traits (`morph`, `polymorph`, `summon`, `minion`, `summoned`, `spellshape`) | **New take-list rows** (named sidebars, the chapter 9 `sidebars` mechanism) → `trait` or `rule` | One row per sidebar | S | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B3 | Class words (`stance`, `flourish`, `press` and the key-term boxes of each class) | **Take-list rows** for the key-term sidebars → `trait`. Drop any that only restates a glossary entry | | S | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B4 | Gear traits (`acid`, `bomb`, `splash` ...) with no definition in the book | **Check locally**: if the equipment chapter defines them, add a take-list row; otherwise **drop** (they stay keys) | | S | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B5 | Rule sidebars left out (materials and damaging armor, quick equipment packages, the skills chapter's sidebars that were not taken later) | **Take-list rows** → `rule`. Sample-character and setting sidebars: **drop** (Reserved) | | S | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B6 | Price, income, service, spellcasting service, formula and cost-of-living tables (text rows today) | **Plain rule entries** (the user's suggestion): the `table` parser emits a markdown table inside the rule entry. No new type | The Library shows them as tables | M | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B7 | Earn Income as a roll (later, only if wanted) | **Engine**: a level lookup table as data in `system.yaml` (hand-written from the extracted text, reviewed) plus a roll definition | After B6 | M | Sonnet; Opus |
| B8 | Languages | **New entry type** `language`, with a take-list row over the language table. Languages named after a place: **drop** (clearly Reserved). Coined planar and subterranean names: **user's decision** (survey 4.5). Then `chosenLanguages` becomes a pick list | system.yaml type plus labels, take-list row, a sheet field change | M | Sonnet, local; Opus reviews; Haiku labels |
| B9 | `skillFeat` as a link | **Take-list/parser change**: emit `@feat()` markers and make the field a reference list | | S | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| B10 | Alchemical items' statistics, animals' statistics | **Drop**: another book | — | — | none (nothing changes) |
| B11 | Regenerate the denylist | `degrees denylist --fresh` after B1 to B9, with the review of new waivers. **Done:** the fresh run passed every gate with no new waiver or allowlist line; it adds 30 word hashes and removes none, the other three files are unchanged (see "Built (B11)" in the import design) | Last in group B | S | Sonnet, local; Opus reviews the waivers |

### C. Rules not modelled, in order

These steps are numbered R1 and on. A "script" step is written in `rules.js` plus data. An "engine" step is generic C#.

| # | Rule | Area | Kind | Size | Depends on | Tests | Who |
|---|---|---|---|---|---|---|---|
| R1 | Initiative from Perception (**done**, with `dice.initiativeExtra` for what raises initiative alone) | `dice.initiativeBonus: perception`. First check that it can read a published ranked value; if not, add a derived `initiative` | data | S | — | Console roll adds Perception | Sonnet; Opus reviews |
| R2 | Refocus | A `refocus` moment with an `adjust focusPoints by 1` intent | data | S | — | Moment button, cap 3, undo | Sonnet; Opus reviews |
| R3 | Slowed, Stunned, Quickened at turn start | `rules.js#onTurnStart`: log the actions lost or gained; Stunned goes down by the actions it took | script | S | — | Script tests per condition value | Sonnet; Opus |
| R4 | Condition overrides and attitudes (one condition replaces another; the attitude conditions are exclusive) | A generic `conditions.overrides` data block, if `CONDITION_IMPLIES_DESIGN` has no such form. Otherwise a `conditionAdded` script | data (engine S if new) | S | A4 if script | Adding one removes the other | Sonnet; Opus |
| R5 | Drained | Maximum hit points through a conditionEffect formula on the HP maximum (check that one can write it); the current hit point loss on gaining it through `onConditionAdded` | data + script | S | A4 | Value 1 and 2, removal | Sonnet; Opus |
| R6 | Persistent damage automated (**done**: `conditionEffects.<name>.damage`, with `vitals.damage.flat` for weaknesses and resistances; no script and no A5 needed) | The status carries dice and a type; the table deals it at the end of the turn, then the flat check | engine + data | M | A5 | Two instances, resistance, undo | Sonnet; Opus |
| R7 | Wounded ends | `healed` carries its source; Treat Wounds healing or a full-HP rest moment ends it | script | S | A4 | | Sonnet; Opus reviews |
| R8 | Stupefied on spells | `onCast`: the flat check the condition's text gives; on a failure the log says the spell is lost (the slot stays spent) | script | S | A4 | | Sonnet; Opus reviews |
| R9 | The attack penalty as turn state | `onStruck` bumps a `counter`; `turnStart` clears it; the Strike's attack-number input defaults to it (it stays editable) | script + engine S (the default reads a counter) | M | A4 | Agile, a second Strike, a new turn | Sonnet; Opus |
| R10 | Frequencies | Importer: parse `frequency` into a structured field. Engine: a `uses` counter per feat or action with `recovers` (daily → `dailyPrep`; per hour or 10 minutes → a manual Refill, a timed cooldown later) | local importer + engine | M | — | Counter per frequency word | Sonnet, local; Opus |
| R11 | Feature actions as entries | Importer: action blocks inside class features become `action` rows (actions, trigger, effect); the Actions panel lists them | local importer + data | M | — | Counts per class | Sonnet, local; Opus reviews (chapter-run review) |
| R12 | Focus spells tied to their classes | Importer: `focusGroup` becomes a reference to the class or subclass; the focus list filters by it | local importer + data | S | — | | Sonnet, local; Opus reviews (chapter-run review) |
| R13 | Outwit | An effect "Hunted prey (Outwit)", gated on the `hunters-edge` choice, holding the AC and skill bonuses; the 17th-level step through A3 | data + script | M | A2, A3 | Per edge, levels 1 and 17 | Sonnet; Opus |
| R14 | Heritage speed changes and feat overlays (companions and familiars: the four familiar feats; any "you gain +X" row) | A3's `evaluate` reads `build` and returns modifiers by entry id (an overlay in script, never in rules-core). **Partly done** without a script: `sheetRules.grants` in `system.yaml` holds what always applies (Toughness, Fleet, the multiclass dedications) | script | M | A3 | Each overlay, scripts off | Sonnet; Opus |
| R15 | The owner's hero points for a companion's avoid-death | `onAvoidDeath` reads the owner (linked sheet in the view) and spends with `actor` | script + engine S (linked owner in the view) | S | A2 | | Sonnet; Opus reviews |
| R16 | Sneak-attack feats | More `damageDice` rows (feature-gated) in `system.yaml`; "sneak attack 2d6" prerequisites read through A2 | data | S | — | Per feat | Sonnet; Opus reviews |
| R17 | Choosing another skill when one is already trained | `warnRepeatedTraining` gains `replace: true`: a pending choice per duplicate, stored like other choices | engine (generic) | S | — | | Sonnet; Opus |
| R18 | Unconventional Weaponry | A `pick: { type: weapon, where }` choice feeding `asCategory.entries` | engine (generic) | M | — | | Sonnet; Opus |
| R19 | Heightening and spell dice (**done**; two types of damage at once are one roll, `"1d12[electricity]+1d4[sonic]"`, and dice for some targets or for more actions are `alternatives`) | Importer: deterministic parse of damage dice and the "Heightened (+N)" or fixed lines into fields; Cast rolls the dice for the slot's rank (`perSlot`/`atLevels`, as srd5e does) | local importer + data | L | — | Gates: every parsed die appears in the text; a count per shape | Sonnet, local; Opus |
| R20 | Signature spells and repertoire swaps | A per-pick `signature` flag on the repertoire; `higherSlots` only for signature spells; swaps go through the level-up checklist (R27) | engine (generic) | M | R27 for swaps | | Sonnet; Opus |
| R21 | Slot checks | Warnings: prepared spells against the `spells` column; a slot's spell must be on the tradition's list | engine (generic) | S | — | | Sonnet; Opus reviews |
| R22 | Extra slots from features (the wizard's curriculum slot, archetype spellcasting benefits, the second 10th-rank slot) | `slotPools[].extraFrom` (the `progression.slots[].extraFrom` shape); the wizard curriculum's spells as subclass grants | engine (generic) + importer | M | — | | Sonnet, local; Opus |
| R23 | Archetype feats granting another class's feat; other prerequisites | A granted-feat pick with `where` (class trait, level up to half the character's); the prerequisite parser reads "expert in Perception" and similar | engine (generic) | M | — | | Sonnet; Opus |
| R24 | Thrown melee weapons | A second Strike row (ranged) for a weapon with the thrown trait | engine (generic) | S | — | | Sonnet; Opus reviews |
| R25 | Bombs as Strikes | Only if B4 or the gear text gives their dice: gear with the `bomb` trait becomes an action source | data + importer | M | B4 | | Sonnet, local; Opus reviews (chapter-run review, design section 6) |
| R25b | Sense-dependent conditions (Blinded, Dazzled, Deafened; the detection states Concealed, Hidden, Undetected, Unnoticed) | Roll-time tick boxes ("relies on sight", "relies on hearing") with the conditions' modifiers behind them (the S6 roll-scoped bonuses, `when: input.*`); the flat checks against a concealed or hidden target are a tick box on the Strike that rolls the check the text gives. Anything that needs positions stays by hand | data (engine S if `when: input` can't gate a condition effect) | M | — | Each condition with the box on and off | Sonnet; Opus |
| R26 | Critical specialization applied, flanking, Petrified, Controlled, Fleeing | **Stay by hand** (they need a target, positions or GM control). Petrified and Controlled get `implies` rows where the text allows | data | S | — | | Sonnet; Opus reviews |
| R27 | Guided creation and a level-up checklist | Web UI driven by what the engine already computes (slots, pending choices, warnings); no new rule | Web | L | R17, R20 | bUnit en/ru/he | Sonnet builds; Opus reviews; Haiku strings |

The deity weapon as a rank is **already built** (`rank.byEntry`, "Built later: weapon-group picks"), so the audit's item is stale.
What is left there needs faiths with data (group D).

### D. Faiths (homebrew)

| # | Step | Size | Depends on | Who |
|---|---|---|---|---|
| D1 | **Faith fields.** Add the two fields survey 4.2 lists that the type lacks: `attribute` (the divine attribute, as attribute words; the pack's one deity-dependent background says "an attribute specified in your deity's Divine Attribute", so allow more than one) and `clericSpells` (rows: rank and spell reference). Make `domains` a pick from the 37 cleric domain groups the pack holds: the `focusGroup` of focus spells with the `cleric` trait, counted from the pack, not the orders, curricula or hexes. Labels in ru and he | S | — | Sonnet; Opus; Haiku labels |
| D2 | **The sheet reads the faith.** The font picks heal or harm for the divine font's spells; `attribute` feeds the cleric's choice where the pack's cleric text says so (read the text first; it may need a `keyAlso`-style setting); `clericSpells` become granted spells; the skill grant already works | M | D1 | Sonnet; Opus |
| D3 | **Copy check (needs the user's OK).** A local-only importer run reads the religion section through a hash-named take path (the chapter 9 mechanism), parses each deity's mechanics tuple (font, sanctification, attribute, skill, weapon, domain set, cleric spells), and commits **only hashes**: one per whole tuple, one per domain set, one per three-of-four domain subset, and one per weapon plus font plus domain pair, beside `degrees-denylist.sha256`. An exact-tuple hash alone would pass a faith that differs in one field and is still recognisable. Nothing else is kept. A test fails when a homebrew faith's tuple or domain set hashes to one of them | M | user OK | Sonnet, local; Opus reviews |
| D3-alt | **Rule of construction** (always applies, and is the only check if D3 is refused): each faith is built from a theme we write first. The theme picks the domains, then the weapon, skill and spells. No two of our faiths share more than two domains. No faith is written by starting from a remembered deity. The reviewer sees only the theme sheet and the result | — | — | Opus reviews |
| D4 | **Write the faiths: 12.** That gives 48 domain places, so each of the 37 domains appears at least once. Fields: name (invented, generic, no deity or real-world religion name); vows and taboos (one or two lines each, our own); font; sanctification; attribute; favored weapon (a pack weapon id); four domains; three cleric spells by rank (pack spell ids); a features row with the trained skill. Tagged `homebrew` | M | D1, D3 or D3-alt | Sonnet writes; Opus reviews names against the denylist and the construction rule |
| D5 | **Where they live.** `homebrew-core` is off by default (`activeByDefault: false`), so a rules-core campaign would not see them. **Proposed:** a new pack `packs/homebrew-faiths` (id `four-degrees-faiths`), active by default, depending on `four-degrees-rules` for weapon, spell and domain ids. It carries the homebrew Reserved Material line for its names and the "homebrew tag or source" rule's tag. Alternative: `homebrew-core`, if the user accepts the visibility cost | S | user decision | Sonnet; Opus reviews |
| D6 | Unblocked by faiths: the warpriest feat that needs a simple or unarmed favored weapon; the per-deity spell variant (survey 4.3), if the import kept it as a choice | S | D4 | Sonnet; Opus reviews |

### E. Homebrew stand-ins (numbers invented by derivation, never recalled)

| # | Step | Size | Who |
|---|---|---|---|
| E1 | `encounters.difficulty` (`byLevel`): a creature's value by level difference and a per-party budget per band. The repo has no creature-by-level numbers (`mc` is not imported, and homebrew-core has 3 creatures), so the step first writes down an invented creature model, for example "a level-L creature uses a character's rank numbers at level L", marked as ours. Each number is then derived from that model and our own `degree` and rank formulas (for example, the chance a creature of level L+n hits a party member), with the working in a comment. The loader's band checks already exist | M | Sonnet derives; Opus reviews the derivation |
| E2 | A DC-by-level table plus the adjustment words the pack's text uses ("very high" and the like), derived from `rankBonus`; offered by the GM check and read by the AI writer | S | Same |
| E3 | `hazards.scaling` guidance, derived the same way (optional) | S | Same |

### F. Translation (ru, he)

| # | Step | Size | Depends on | Who |
|---|---|---|---|---|
| T-1 | **Check for a published translation first** (the project's rule): search for a Russian or Hebrew edition of the player book and read its licence notice. ORC: usable at least as a vocabulary reference. Anything else: excluded, and the glossary says so | S | — | Sonnet (web search); Opus reviews |
| T0 | **Translation gates.** Run in this order:<br>(1) The existing `Codex.TranslationCheck` parity: numbers, dice, row counts and order, and the `critical-specialization` rule entry's **line count** (it is read by position).<br>(2) A Russian capitalized-word sweep (mid-sentence) against a reviewed allowlist, the same process as the English.<br>(3) A local-only step: the importer, which holds the reserved names in plain text while it runs, writes transliteration hashes (a Latin-to-Cyrillic table and a Latin-to-Hebrew consonant table) to `degrees-denylist-ru.sha256` and `-he.sha256`, and a test checks the translation packs' tokens against them. Hebrew has no capitals, so (3) is its main gate | M | B11 | Sonnet, local; Opus reviews |
| T1 | Names (about 5,000 words), plus the system words in `system.ru.yaml`/`system.he.yaml` that the pack's values need (trait keys, weapon groups, domains). Glossary entries in `i18n-glossary.md`, `i18n-he-terms.md` and a names list for native review | M | T0, T-1 | Sonnet drafts; Opus checks terms |
| T2 | Short fields (about 10,000 words) | M | T1 | Sonnet; TranslationCheck |
| T3 | Conditions, traits, actions (about 19,000 words): the text a table reads most | M | T2 | Sonnet; TranslationCheck |
| T4 | The bulk: feats, spells, rules, classes, gear (about 200,000 words), in batches by type | L (several runs) | T3; ideally a native reviewer engaged first | Sonnet; TranslationCheck |
| T5 | Manifests: the ORC licence block, a "translated" modification notice, "machine-drafted, not native-reviewed" (as srd5e's say) | S | T1 | Sonnet; Opus checks the notice |
| T6 | Mentions in the reader's language (`MentionSources` passes the culture); optionally the AI tool lists too | S | — | Sonnet; Haiku strings if any |

Haiku is used only for interface strings, never for rules text.

### G. Housekeeping

| # | Step | Size | Who |
|---|---|---|---|
| G1 | The release decision (1.6); if (a), one line in `unreleased.txt` | S | Sonnet; Opus reviews |
| G2 | The Terms of Use snapshot: kept outside the repo, with one line in the repo (URL, date, SHA-256) | S | the user, locally |

---

## 3. What blocks what

- **A2 (build view)** blocks A3, R13, R14 and R15. **A3** blocks R13, R14 and a later `archetypes` move.
- **A4 (events)** blocks R4 (if scripted), R5, R7, R8 and R9. **A5 (damage intent)** blocks R6.
- **B1 to B9** block **B11** (denylist), which blocks **T0**. T0 and **T-1** (the published-translation check) block all translation.
- **D1** blocks D2 and D4. **D3 or D3-alt** blocks D4. **The user's D5 answer** blocks D4's placement. **D4** blocks D6.
- R17 and R20 come before R27 (the checklist shows those choices).
- E1 to E3 are independent. R1, R2, R3, R16, R21, R24 and A1 can start at once.
- **Local sessions, one writer at a time** (step 0's result: the Serena canary failed): B1 to B11, R10, R11, R12, R19, R22, R25,
  D3 and T0. Batch them so the PDFs are opened once per run.
- G1 is time-sensitive and blocks nothing else.

Suggested first wave:
- **Wave 1:** G1, A1, R1, R2, R3, D1, E2.
- **Wave 2:** A2, A4, the B-steps (local).
- **Wave 3:** A3, A5, the R-steps that need them, D2 to D4.
- **Wave 4:** B11, then T0 to T3.

T4 waits for a reviewer.

## 4. Questions left for the user

1. **Release now:** add `four-degrees` to `unreleased.txt` until you decide? The next packaging run publishes it otherwise.
2. **Faith placement:** a new active-by-default `homebrew-faiths` pack (proposed), or `homebrew-core` (off by default)?
3. **Faith copy check:** may a local run read the religion section to commit hashes only (D3)? Or rely on the rule of
   construction alone?
4. **Script contract:** build X1 (build view) and X2 (evaluation-time modifiers), and keep the other settings as generic, documented
   engine features? Or push further toward scripts (X3 to X5) despite the cost?
5. **Languages:** ship the coined planar and subterranean language names (survey 4.5 grey area), drop them, or ask the lawyer
   first?
6. **Translation scope:** stop after T3 (names, short fields, conditions, traits, actions) until a native reviewer is found? Or
   machine-draft everything as srd5e did, marked unreviewed?
7. **Terms of Use:** keep the snapshot outside the repo, with a hash line inside (proposed)?
8. **Stand-ins:** are numbers derived from the system's own formulas acceptable for the encounter budget and the DC table?
9. **Order:** the plan puts combat and conditions (R1 to R9) before build gaps (R13 to R23). Swap if character building matters more
   to you.
