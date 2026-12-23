# Campaign conditions: design

Status: designed 2026-12-16 on `origin/main`. Built: CC1 to CC10 (section 8). The decisions in section 2 are the user's and are settled. It builds on
`SHEET_CONDITIONS_DESIGN.md` (valued conditions, the live view), `CONDITION_IMPLIES_DESIGN.md` (`implies`, `stays`, printed creatures),
`HOMEBREW_DRAFTING_DESIGN.md` (the homebrew wizard and its feature editor) and `ENCOUNTER_BUILDER_DESIGN.md` (prepared encounters). It
builds on the waive and reason PR (`feat/condition-waive-reason`), which is merged; this design
uses it by what it does, not by its code. Examples use invented names and numbers.

## 1. What it is

Today a condition exists only in a system's `system.yaml`: `conditions`, `effects` and `conditionEffects`
(`SystemDefinition.Conditions`, `Effects`, `ConditionEffects`; `ConditionEffectDefinition` in `SheetKinds.cs`). A campaign's homebrew can add
spells, items, feats and creatures, but not a condition. A GM who wants "Homesick", a fairy curse or the cold a wight's touch leaves can only
type the name into the table's condition field. `TableCommandPanel.AddConditionAsync` accepts any text (`ConditionLines.Canonical` returns
unknown text as typed), so the name shows on the card and changes nothing. Nobody can read what it means, and it never ends by itself unless the
GM gave it rounds.

After this:
- A campaign condition is a homebrew entry: a name, a description, optional sheet effects in the system's own modifier words, an optional value
  that can step down by itself, optional book conditions it brings, and a default ending.
- The GM writes one in the homebrew form, or the world builder proposes one in its chat.
- The table offers it beside the book conditions. Applied, it works exactly like a book condition: its modifiers reach rolls, armor class and
  derived numbers, it brings what it implies, and a valued one steps down.
- It ends by itself: after rounds, at the creature's next rest or other moment, or when the GM removes it.
- Players see all of it: name, description, effects and ending.
- A place or a prepared encounter can list the conditions it may bring. The GM sees those first in the picker and applies one with one click.

### Goals
- One condition model. A campaign condition goes through the same code as a book one (`SheetConditions.Holding`, `SheetRuleEngine` condition
  modifiers, `TableRules.DecreaseConditions`), with no second path.
- Nothing that silently does nothing. An effect is saved only if the system's sheet reads its target.
- System-agnostic. A system says whether campaign conditions are allowed, and the words they may use come from the system.

### Non-goals
- Conditions applied automatically by a place, an encounter, a hazard or a script.
- A campaign condition that changes a book condition, or a book condition that implies a campaign one.
- Auto-fail or "cannot act". The engine has no word for these (`SHEET_CONDITIONS_DESIGN.md`, "Not in this design"). Advantage and disadvantage
  work since `ROLL_ADVANTAGE_DESIGN.md`: the words go in a modifier's amount.
- Translating a campaign condition's name or description.
- Ending on an in-world date. The app has no campaign calendar (section 4.6).
- Campaign conditions in a content pack. A pack may hold `condition` entries, but those are book text; a homebrew export of a campaign
  condition carries its fields as text that a pack does not read as rules.

## 2. Decisions (settled by the user)

1. A campaign condition is a homebrew entry with:
   - a name;
   - a description players read;
   - optional sheet effects in the same modifier vocabulary the system's book conditions use, so only effects the system's sheet understands;
   - an optional value with steps (like frightened 2), and whether it steps down by itself;
   - optional book conditions it implies;
   - a default ending.
2. Authors: the GM in the homebrew editor (a form, like homebrew items), and the world builder through its chat (a proposal the GM accepts or
   edits, like its other drafts).
3. Players see everything: name, description and effects. Nothing is hidden.
4. Endings are part of the definition:
   - rounds or turns, as today;
   - until the next rest;
   - until a date in the campaign calendar, if the app tracks dates (it does not: section 4.6);
   - until removed.

   It counts down or ends by itself. The GM can always end it early. The GM can set a different ending when adding it.
5. No automatic attaching. A place or an encounter may list the conditions it can bring. The picker shows them first for that scene, one
   click to apply.
6. The table's add-condition picker shows campaign conditions beside the book conditions.
7. The waive and reason PR adds a reason line to any manual condition (on the chip and in the log). A campaign condition reuses it.

## 3. Data

### 3.1 The system allows campaign conditions

A content type says that its homebrew entries are the campaign's own conditions:

```yaml
# content/systems/srd5e/system.yaml and content/systems/four-degrees/system.yaml: the condition type both already have
  - type: condition
    label: Condition
    pluralLabel: Conditions
    folder: conditions
    icon: skull
    fields: []
    campaignConditions: true   # a homebrew entry of this type is a condition of the campaign; a pack entry stays the book condition's text
```

- `ContentTypeDefinition` gains `bool CampaignConditions`. The localized copy (`SystemDefinition.Apply`, the `new ContentTypeDefinition { ... }`
  block) must copy it, as it copies `Hazard`.
- Loader checks (`SystemDefinitionLoader`):
  - at most one type has it;
  - that type is not an `actorBlueprint` and has no `hazard`;
  - its `fields` do not use the keys the entry reserves: `modifiers`, `value`, `implies`, `ends`.
- **Only homebrew entries** (`ContentEntry.PackId` starting with `HomebrewEntryDocument.PackIdPrefix`) become campaign conditions. Pack entries of
  that type stay what the comment above the four-degrees type says they are: the rules text of a book condition.
- **Which effects are allowed is not declared again.** A campaign condition may use exactly what a book condition's effects may use: the
  targets, modifier types, formulas, moments and condition names the system already has (3.4, 5.2).
- A system without such a type has no campaign conditions. The homebrew wizard still makes a plain Library entry of any type, as today.
  `fitd-srd` has no condition type; see open question 6.
- **Entries made before this.** A campaign may already hold homebrew entries of type `condition` (the wizard offers the type today). Once the
  flag is on, each one becomes a text-only campaign condition that lasts until removed. One whose name clashes with a book condition (3.4) is
  left out of the merge, and its Library card says why.

### 3.2 The entry

The entry is a `HomebrewEntryDocument` like any other. Its `Name` and `Description` are the condition's name and the text players read. The
rest is in `Properties`, under the keys a book condition's effects use, so the form, the world builder and the parser share one shape:

```yaml
# four-degrees: three campaign conditions, as their Properties are stored
- name: Homesick                        # text only: no effects, lasts until removed
  description: You think of home at every turn of the road. ...
- name: Otherworldly chill
  description: A wight's touch leaves the cold of the grave in your bones. ...
  modifiers:
    - { target: save.con, amount: -1, type: status }
    - { target: speed,    amount: -10 }
  ends: { moment: dailyPrep }           # gone after the creature's next daily preparations
- name: Fairy curse
  description: The fair folk took offence. Your luck sours, and you cannot look away from them. ...
  value: { max: 3, decrease: { on: dailyPrep, by: 1 } }
  modifiers:
    - { target: check,      amount: "-value", type: status }
    - { target: perception, amount: "-value", type: status }
  implies: [Fascinated]

# srd5e: the same three
- name: Homesick
  description: ...
- name: Otherworldly chill
  description: ...
  modifiers:
    - { target: save,  amount: -1 }
    - { target: speed, amount: -10 }
  ends: { moment: Long Rest }
- name: Fairy curse
  description: ...
  value: { max: 3, decrease: { on: Long Rest, by: 1 } }
  modifiers:
    - { target: check, amount: "-value" }
  implies: [Charmed]
```

Every target, type and moment above is one the same system's own `conditionEffects` already uses.

- `modifiers`, `value` and `implies` have the shape of `ConditionEffectDefinition` (`ModifierDefinition`, `ConditionValueDefinition`,
  `ConditionImplication`). `value.key` may not be written (3.4).
- `ends` is the default ending (section 4). It is one of:
  - `{ rounds: 3, turn: end }` (or `turn: start`): as the table's rounds field today, counted on the creature's own turns;
  - `{ moment: Long Rest }`: a rest of `vitals.rests` or a moment the system declares. It may add `times`, a whole number from 1 to 30:
    `{ moment: dailyPrep, times: 7 }` is "until the 7th daily preparations" (open question 1, settled yes). `times` goes only with a moment;
  - absent: until removed.

  A valued condition has no `ends`. Its value is its ending (4.4).

`CampaignConditions.Read(ContentEntry entry)` (new, Codex.Rules) turns an entry into a `ConditionEffectDefinition` and a
`CampaignConditionDefinition`. It reads the `implies` items the way `ConditionImplicationConverter` does, and the modifiers the way
`FeatureGrantData.Read` reads feature modifiers from entry properties.

```csharp
// Codex.Plugin.Abstractions
public sealed class CampaignConditionDefinition
{
    public string EntryId { get; set; } = "";      // the homebrew entry's EntryId: stable, used by place and encounter lists
    public string Name { get; set; } = "";         // as the GM wrote it; the name the table stores (3.4)
    public string? Description { get; set; }       // markdown, shown to everyone who sees the chip
    public ConditionEnding? Ends { get; set; }     // the default ending; null: until removed
}

public sealed class ConditionEnding
{
    public int? Rounds { get; set; }               // with Turn
    public string Turn { get; set; } = "end";      // "end" or "start" of the creature's own turn
    public string? Moment { get; set; }            // a rest or a declared moment
    public int? Times { get; set; }                // with Moment: how many times it must come (1 to 30); null: the next one
}
```

### 3.3 One merged definition per campaign

Every reader of conditions works from a `SystemDefinition`: `SheetConditions.EffectOf`, `Holding`, `Valued` and `Drops`,
`SheetRuleEngine.Conditions.cs`, `SheetModel`, `VitalsHandlers`, `ConditionLines`, `TableRules.DecreaseConditions`. So a campaign condition joins
them by being in the definition the campaign reads:

```csharp
// Codex.Rules, new CampaignConditions.cs
/// The system with the campaign's conditions added: ConditionEffects holds the book's and the campaign's, CampaignConditions lists the
/// campaign's. An entry that fails CampaignConditions.Check is left out whole, and reported. Pure; never changes `canonical`.
public static (SystemDefinition Merged, IReadOnlyList<CampaignConditionProblem> LeftOut) Merge(SystemDefinition canonical, IEnumerable<ContentEntry> entries);
```

- `SystemDefinition` gains `[NotInYaml] List<CampaignConditionDefinition> CampaignConditions`, empty as loaded.
- `Merge` makes a shallow copy, as `Localize` does, with a **new** `ConditionEffects` dictionary (book entries shared, campaign entries
  added) and the new list. `Conditions` and `Effects` stay the book's lists, so the picker can group them (7.1).
- **Merge the canonical definition, then localize the merged copy.** The world builder and the checks read `system.Canonical`
  (`WorldBuilderService.Checking.cs`), so a merge of a localized copy would lose the campaign conditions there.
- **The localized cache.** `Localize` caches its copies in the private `_localized` dictionary (`SystemDefinition.cs:885`). A shallow copy
  shares that dictionary, so the merged copy would hand back the book-only translation. `Merge` must give the copy a fresh cache. A test pins
  it.
- **Holding.** A held campaign condition is a name in the live view's `conditions` (a status) or a value above 0 (a valued one), exactly like a
  book condition. `SheetConditions.Holding` finds its effect through `EffectOf` and expands its `implies`. Nothing new is stored.
- **Implies.** A campaign condition may imply book conditions and spell effects (`conditions`, `effects` and the vitals names, the set
  `ImplicationChecks` calls known). It may not imply another campaign condition, and a book condition never names one. The book graph has no
  cycles (the loader refuses one), so the merged graph has none either, and no cycle check is needed per campaign. `value` and `stays` follow
  the rules `ImplicationChecks` already applies.
- **Valued.** A valued campaign condition is a pool and a sheet key, never a status (`SHEET_CONDITIONS_DESIGN.md`, "Storage"). The picker
  sends `AdjustConditionCommand(+1)`, the stepper raises and lowers it, `decrease` lowers it, and `ActorSheetSync` mirrors its key, all
  through `SheetConditions.Valued(system)`.
- **Hybrid systems.** On a system with both `sheetRules` and `sheetKinds` (four-degrees), a modifier goes to the side that owns its target, by
  the routing rule in `SHEET_CONDITIONS_DESIGN.md`. The same check `ValidateConditionRouting` makes for book conditions runs on campaign ones.
- **Printed creatures.** A campaign condition on a printed creature reaches its printed numbers through `sheetRules.printed`
  (`SheetRuleEngine.Printed.cs`), as a book condition does.
- **Scripts.** A script's view (`SheetEvents.ScriptView`) sees a campaign condition among the held names. Scripts are the system's and cannot
  name one, which is right.

### 3.4 Names and keys

**On a creature, a campaign condition is its name.** The status's `EffectId`, the sheet's `conditions` list, the log's `EventTerm.Condition`,
`DisplayCondition` and `ConditionLines.Canonical` all work by name today, so they need no change. **In campaign records** (place and encounter
lists, section 6) it is its `EntryId`, which never changes.

- **The value key comes from the entry id.** The default key is `condition_<slug(name)>` (`SheetConditions.DefaultKey`), which a rename would
  move, orphaning the stored value. `Merge` writes `value.key = "condition_homebrew_" + Slug(EntryId)`. The form never lets the key be written.
  The key checks of `ValidateConditionValues` still run on it.
- **Name clashes are refused** (trimmed, without regard to case):
  - a book condition, a spell effect or a vitals condition name (dead, stable, concentrating, the down and exhaustion conditions);
  - **any translated label of those**, in every language the system ships (`SystemDefinition.Translations`). Otherwise
    `ConditionLines.Canonical`, which maps a name typed in the reader's language back to the rules name, would turn a GM's Russian or Hebrew
    name into a book condition;
  - another campaign condition of the same campaign.
- **Rename and delete while held are refused.** A held status stores the name, so a rename would leave a name that does nothing. The form
  says who holds it ("Held by Ash and Bram. End it on them first, or make a new condition."). Held means:
  - a status on an actor, at the running table or stored in `ActorDocument.State`;
  - a name in an actor sheet's `conditions` list;
  - a value above 0 under its key.

  A retired actor still holds it (it may come back). Giving a held condition a value, or taking its value away, is refused like a rename: a stored status or list entry
  would otherwise change what it means under the holder. `CampaignConditionsService.HoldersAsync(campaign, name)` answers it, and `HeldAgainstChangeAsync` takes the new
  name and whether the entry is valued. "Valued" is `CampaignConditions.Read(entry).Effect.Value != null` on both sides, so `value: false` is not valued. When a holder is retired the
  message names the retired ones and says to restore them first or make a new condition (`Wizard.Condition.HeldByRetired`). See open question 3.
- **Deleting one that a place or encounter lists** asks first, names them, and takes it off those lists. Lists are matched by `CampaignConditions.SameId`, not by exact
  text, so a ref spelled with another case or with `_` for `-` is still found. If the sweep fails after the entry is gone, the form and the world builder's card say
  which lists still hold it. A place or encounter saved from its editor drops a `homebrew:` ref only when no stored entry of the campaign has that id (`ConditionLists.WithoutGoneRefs`); a ref to an entry that exists but is left out of the rules is kept and labelled. The sweep and the "listed by" count skip a deleted id while another stored entry with the same slugged id survives (`my-hex` and `My_Hex`), since their refs are the survivor's. A condition name cannot hold a line that starts with `:::` (`Wizard.Condition.NameMarker`), and an implied condition with no name has its own message (`Wizard.Condition.ImpliesEmpty`). A failed sweep is logged.

### 3.5 Who sees what

- **The merge reads every campaign condition, published or not.** Homebrew has `IsPublished`
  (`HomebrewEntryDocument.IsPublished`), and `GetVisibleForCampaignAsync` gives players published entries only. The world builder saves drafts
  unpublished. If the merge used the reader's access, a player's page would not know an unpublished condition the GM applied to them: no
  effects, no description, and the player's numbers would differ from the GM's. So the merge is built with the GM's access, as the table's
  runtime already reads everything (`CampaignRuntimeManager.GetOrStartAsync` hydrates with `dmAccess`).
- **The Library still follows publication.** A player's Library lists the published campaign conditions, like any homebrew. A GM can keep a
  curse unpublished until it lands.
- **Once applied, nothing is hidden.** Whoever sees the creature's chip sees the condition's name, description, effects, value and ending.
  Applying does not publish the entry; it shows the condition on that chip only.
- **GM secret blocks are stripped** from every text the merged definition holds: the description, the name, the tags and each text property (`CampaignConditionsService` maps each entry through `SecretText.ForPlayers` before `Merge`), so what a chip shows never carries one. The Library card keeps them for the GM.
- The place and encounter lists (section 6) are GM prep and never reach a player.

### 3.6 Language

- A campaign condition's name and description are shown as the GM wrote them, in every language. Homebrew has no translations; `EventTerm`
  already treats homebrew this way (`EventMessage.cs`, the route term: "a homebrew one, which has no translation").
- What is shown about it is in the reader's language: target labels (from the localized system), "status", "until the next Long Rest",
  "Fairy curse 2".
- Names are wrapped in `<bdi>`, as `SheetConditionList` does, so a Latin name reads right in a Hebrew sentence and the other way round.
- A modifier's type is shown by its key, as the feature editor shows it (a system's `valueLabels` translate its own words, not modifier types). A moment is said through the translation's `moments:` (`EventTerm.Moment`, `TableRules.MomentTerm`), in the chip, the card and the log alike, including the line of a moment button (`Rest.Moment`).
- The formula parser's own English inside a loader problem's `{1}` is passed through as it is; only the words round it are translated.
- The world builder's review card tells the list a place or encounter had before from the stored items (`WorldDraft.ConditionsBeforeItems`), each in the reader's language, with
  "no longer in the rules" for one that names nothing; `ConditionsBefore` stays English, for the model only.

### 3.7 Hosts that must take the merged definition

A host that reads the catalog's definition sees no campaign conditions, and a held one would do nothing there. Found by searching for
`GetLocalizedDefinition(`, `GetDefinition(` and `plugin?.Definition`. CC3 repeats the search before it starts.

| Host | Today | After |
|---|---|---|
| `CampaignRuntimeManager.GetOrStartAsync` (the table's rules) | `plugin?.Definition` | merged |
| `CampaignPage.razor:458` (`CampaignContext.System`: the console, cards, sheets in the campaign) | `Catalog.GetLocalizedDefinition` | merged, then localized |
| `ActorSheet.razor:1335` (the sheet page) | the runtime's `System`, else the catalog's | the runtime's (merged), else merged |
| `ConsistencyService`, `WorldBuilderService.Checking`, `.Reading`, `.Saving`, `.Encounters` | `GetDefinition` | merged |
| `CampaignLibrary.cs:30` | localized catalog | merged, so a condition's card can say its effects in words |

Imports (another campaign, a pack) are not guarded: they store the entries and then count the ones the merge leaves out (`ImportReport.LeftOut`, `PackImportResult.LeftOut`), which the Library says in
its notice, and a left-out condition's list row carries a "Left out" pill for the GM. `CampaignRuntime.System` changes only through `UseDefinition`, and a character accepted into a campaign with
a carried entry raises `HomebrewChanged` too. `CampaignExportService` needed no change.

Not changed: `AiFeatures` and `VaultService`. They build a sheet off any table, where no condition holds.
`CharacterAssist` moved: its panel sits on the sheet page, whose sheet can hold a campaign condition, so `StartAsync` takes the page's definition (its canonical form) and the checks and the model's reading of the sheet count the condition's effects.
A vault sheet has no campaign: the service returns the catalog's definition for an empty campaign id.

**Book-only on purpose.** Some readers build their names from `Conditions` and `Effects`, which `Merge` leaves as the book's lists. They stay
book-only:
- `ScriptTypings` (the `ConditionName` type for system scripts) and the script and vitals `condition` intents (`TableRules.cs:54`,
  `SheetIntents.cs`): scripts belong to the system and cannot know a campaign's names;
- `BookDraftAi.cs:85`, which lists the system's own words for the book prompt;
- the loader's own checks (`SystemDefinitionLoader.cs:850, 981, 1213`).

`ConditionLines.Canonical` already reads `ConditionEffects.Keys` as well (`ConditionLines.cs:120`), so it matches campaign names with no change.
The sheet page's add uses `ConditionLines.Options` (`ActorSheet.razor:309`), so it gets the campaign group with the table's (7.1).

**Where the merge lives.** `CampaignConditionsService` (Codex.Web/Services) loads the campaign's entries of the condition type with the GM's
access, merges, and caches one merged definition per campaign. Any write to an entry of that type drops the cache:
- the wizard's save and delete;
- `HomebrewImportService`;
- `WorldBuilderService.Saving`;
- the campaign import (`CampaignExportService`).

Raise one `HomebrewChanged(campaignId, type)` event after the save or delete in `RavenHomebrewRepository`, rather than four calls.

**A running table picks up a change.** `CampaignRuntime.System` has no setter (`CampaignRuntime.cs:102`). The RulesOff switch already
does this for the resolver (`CampaignRuntimeManager.ApplyRulesOffAsync`, then the `RulesChanged` event that `ActorSheet` and `CombatConsole`
listen to):
- `CampaignRuntimeManager` gains `CampaignDefinitions`, a delegate the Web host sets, like `EntryResolvers`.
- It gains `ApplyCampaignConditionsAsync(campaign)`. It sends a `UseDefinitionCommand(merged)` through the runtime's loop, so no command sees
  half of a change. The command is not undoable and logs nothing.
- Then it raises `RulesChanged`, so open pages take the new merged definition.

## 4. Endings

### 4.1 The kinds

| Ending | Stored as | Ended by |
|---|---|---|
| Rounds (`ends: { rounds, turn }`) | `ActiveEffect.RoundsRemaining`, `Expiry` (as today) | the turn advance (`AdvanceTurnCommand`, the start-of-turn tick), as today; and the end of the encounter, which drops every status with a round count (`EndEncounterCommand`, `RuntimeCommands.cs:801`) |
| Until a moment (`ends: { moment }`) | `RoundsRemaining = Indefinite` and the new `ActiveEffect.EndsAt` | that creature's `RestCommand` or `MomentCommand` for that moment |
| Until removed (no `ends`) | `RoundsRemaining = Indefinite` | the GM |
| A valued condition | its value | `decrease`, the stepper or the GM (4.4) |
| A date | not built (4.6) | |

### 4.2 Until a moment

- `ActiveEffect` (`Codex.Rules/Components.cs`) gains a last positional parameter, `EffectEnd? EndsAt = null`, as `HeldBy` was added. Old stored
  states read it as null. `EffectEnd` is `(string Moment, int Times = 1)`: the moment, and how many times it must still come for the creature
  (each moment counts it down by one; it ends at 0). A status with `EndsAt` is always indefinite in rounds (`World.AddStatus` makes it so), so ending an
  encounter keeps it and turns never tick it.
- `AddStatusEffectCommand` gains `EffectEnd? EndsAt = null`, and passes the ending to `World.AddStatus`. The moment is
  looked up with `SystemMoments.Find` and stored as the system writes its key; times are held to 30. A moment that is none of the table's (unknown,
  initiative, a turn word, one only a script offers or one creature's own act) drops the ending: the status is added as if none were given.
  **The command takes exactly the ending it is given; it never reads the entry's default.** An earlier draft had a `UseDefaultEnding` flag that made the command take the
  entry's ending in its place; it was removed (CC10 review), because nothing but the table panel ever asked for it and the panel can read the default itself. The panel's "Lasts"
  control starts at the entry's default (`DefaultLasts`) and sends the moment as `EndsAt`, or the rounds and turn, as it stands; rounds below 1 mean until removed (the "∞" button).
- **The pages read a snapshot, not the effect.** `CampaignRuntime` copies the effect's fields into `EffectSnapshot` (`EffectId`, `SourceId`,
  `RoundsRemaining`, `Expiry`, `HeldBy`, `Reason`). `EffectSnapshot` gains `EndsAt` too. Without it a card would read the status as indefinite and say
  "until removed".
- **The party bar brings the moments that are not rests (CC5).** A moment matters to a creature, a monster or a companion too, when its snapshot holds a status
  whose `EndsAt.Moment` is that moment, or its sheet list holds a campaign condition whose default ends there (`SystemMoments.HeldUntil`). The party bar's
  button for a declared moment or dawn shows when that holds for any creature at the table, and sends the `MomentCommand` to each such creature as well as to the
  player characters it already reaches. A rest is still the party bar's rest buttons (player characters only). A per-creature moment button is CC6's.
- **The words are the ones `decrease.on` already takes**, without `turnEnd` and `turnStart`: a rest of `vitals.rests` or a moment the system
  declares (`SystemMoments.IsTableMoment`, as `ValidateConditionValues` checks). A moment of scope `offer` is refused: it only exists as a
  script's offer. So "until the next rest" is `Long Rest` or `Short Rest` on srd5e, and `dailyPrep` (Daily preparations) on four-degrees,
  which has no `vitals.rests`.
- **Ending it.** A new `TableRules.EndAtMoment(runtime, actorId, entity, moment)`:
  - counts down each of the creature's statuses whose `EndsAt` is that moment (without regard to case), and removes the one whose count was 1. A
    status that stays is logged `Rest.ConditionTimes` ("has 2 more times to go");
  - removes that one status only (another of the same name stays), and writes the `stays` condition it implies as a status, as other removals
    write it (the same rule as `RemoveStatusLeaving`, for one instance);
  - also takes off the sheet's own `conditions` list each campaign condition whose definition's default ending is that moment (4.7), as
    `RemoveStatusEffectCommand` already edits that list, and its reason with it. A list holds no count, so one whose default has `times` above 1 is
    taken off the list and becomes a status with `times - 1` left: from then on the table counts it;
  - returns one `Rest.Lifted` line per condition that ended, the line a rest's `clearsConditions` already writes, and a `Status.Gained` line for
    each `stays` condition written.

  `RestCommand` calls it after `DecreaseConditions` when it is a full rest (not `PoolsOnly`: the sheet's own rest button lifts no condition
  today). `MomentCommand` calls it beside its `DecreaseConditions`.
- **Whose rest.** Each creature's own rest or moment ends its own conditions, as a rest refills only that creature.

### 4.3 The GM ends it early, or sets another ending

- **Early end.** The chip's remove button sends `RemoveStatusEffectCommand`, as for any status. The reason line from the waive and reason PR
  says why ("the witch lifts the curse"). A valued condition is lowered to 0 with the stepper.
- **Another ending when adding.** The picker's ending control (7.1) starts at the definition's `ends`. Whatever the GM picks is what is sent;
  the definition is not changed. A book condition starts at today's default (1 round, end of turn). The same control works for book
  conditions, since `EndsAt` is not specific to campaign ones.
- **Concentration.** "Held by" (`AddStatusEffectCommand.HeldBy`) works for a campaign condition as for any other.

### 4.4 Valued campaign conditions

A valued condition has no status, so it has nowhere to keep a per-application ending (`SHEET_CONDITIONS_DESIGN.md`, "A valued condition is
never a status"). Its ending is its value:
- `decrease: { on, by }` steps it down by itself at the end or start of the creature's turn, at a rest or at a moment
  (`TableRules.DecreaseConditions`, `DecreaseConditionsUndoably`).
- One that should end whole at a rest writes `decrease.by` equal to its `max`.
- With no `decrease`, it lasts until the GM lowers it.
- The form hides "How it ends" for a valued condition and says why. The picker shows no ending control when a valued one is chosen. This is
  open question 7.

### 4.5 Undo and log

- Adding is `AddStatusEffectCommand` (undoable). Removing is `RemoveStatusEffectCommand` (undoable). A rest or a moment is one undo point, so
  undoing it brings back the conditions it ended. A valued drop at a turn has its own undo point (`DecreaseConditionsUndoably`), as today.
- Log lines:
  - adding with a moment ending: `Status.Gained` followed by a new `Status.UntilMoment`, "until {creature}'s next {moment}". The creature is
    always named, as `Status.UntilEnd` names the turn's owner, because "their" has a gender in Hebrew. With `times` above 1 the line is
    `Status.UntilMomentTimes` ("until {creature}'s {moment}, which must come {n} more times"); in Russian and Hebrew the words come before the number.
    A rest is named as a rest term (read in the reader's language); a moment the system declares is named as a moment term (`EventTerm.Moment`, CC10), which each reader sees as
    the system's translation of their language writes it (`moments:` in a translation file), or the stored label where it has none. `Rest.Moment`'s own line still writes the label as stored.
    The chips still read the snapshot's rounds, so CC6 must read `EffectSnapshot.EndsAt` before it says "until removed".
  - ending at a moment: `Rest.Lifted` inside the rest's or moment's line;
  - every other line is as today.
- The reason, when the GM wrote one, is on the gain line, as the waive and reason PR adds it.

### 4.6 Dates

There is no campaign calendar. A search for calendar, date and day tracking finds only the "calendar" icon of the Sessions section. A session's
dates are real-world dates. So "until a date" cannot be built now.
- `ends` refuses a `date` or `days` key with a message that says so.
- A later step adds it on top of a calendar design: an `EndsOn` date on `ActiveEffect`, ended when the GM moves the calendar on.
- Meanwhile a moment ending takes a count: `times` (open question 1, settled yes in CC5).

### 4.7 Off the table

The GM can add a condition on the sheet page off a running table. It goes into the sheet's `conditions` list (`SheetModel.ConditionsKey`),
which stores no ending. So that a campaign condition still ends by itself (decision 4):
- **A moment default still holds.** One whose definition ends at a moment ends at the creature's next such rest or moment at the table:
  `EndAtMoment` takes it off the list (4.2). The sheet page's own rest button is `PoolsOnly` and lifts nothing, as today for every condition.
- **A rounds default does not.** Rounds need a turn order. The sheet page says so when the GM adds one ("Lasts until removed here; add it at
  the table to count rounds"), and the chip says "until removed".
- A book condition set there lasts until removed, as today.

## 5. Authoring

### 5.1 One set of checks

The loader's condition checks are private methods of `SystemDefinitionLoader`:
- the condition half of `ValidateModifiers` (opt-ins, through `OptInChecks.Problems` with `inCondition: true`);
- `ValidateConditionValues`;
- `ValidateConditionRouting`;
- `ImplicationChecks`, already its own class.

CC1 moves them, and nothing else, into a pure `ConditionEffectChecks` (Codex.Rules/Systems), the way `ImplicationChecks` was split out. The loader's messages stay
word for word (a test pins them). `CampaignConditions.Check(system, entry)` runs the same checks on the merged definition, keeps the problems
at that entry's path, and adds the campaign's own:
- **Name:** not empty, at most 60 characters, and no clash (3.4).
- **Known target. New, and not in the loader today.** No check of a condition's target was found. `ValidateConditionRouting` skips a target
  `SheetRuleEngine.KindOf` calls `Unknown`, and the engine skips such a modifier without a word (`SheetRuleEngine.Conditions.cs:29`; a feature's
  unknown target at least warns, `SheetRuleEngine.Features.cs:771`). So a book condition with a mistyped target loads and does nothing. For a campaign condition, a target must be one
  `KindOf` knows (armor class, hit points, a derived value, a Number field, a published ranked key, a roll target), or one
  `SheetConditions.KindTargets` lists. Message: "'spd' is not a number this system's sheet has, so the effect would do nothing." Open
  question 2 is settled: the loader reports the same thing for a book condition as a load warning, not an error.
- **Amount:** a number, a formula `SheetFormulas.For(system).Check` reads (with `value` in it only for a valued condition), or dice where a roll
  reads the target (as `OptInChecks` decides).
- **Type:** one of `modifierTypes`, or none.
- **Ending:** exactly one kind. Rounds from 1 to 100. A moment as in 4.2. No `ends` on a valued condition. No date (4.6).
- **Caps:** at most 12 modifiers and 6 implied conditions.
- Problems are a key and arguments, with English in Core for logs. `SheetConditions.UnreachedKindModifiers` and `Wizard.Modifiers.UnreachedLine`
  already work this way, so the form and the world builder show them in the reader's language.

### 5.2 The vocabulary

The form offers, and the world builder's guide lists, exactly what the check accepts. `FeatureGrantVocabulary` is not enough:
- its `Targets` are armor class, hit points, derived values and Number fields, with no roll targets;
- `FeatureGrantVocabulary.For` returns null when `sheetRules` has no features, as on a sheet-kind system.

A new `ConditionVocabulary.For(system)` (Codex.Rules) gives:
- **Targets, with labels:**
  - the sheet-rules side: the armor class and hit points keys, derived values, Number fields, published ranked keys, and the roll targets of
    `ROLL_BONUSES_DESIGN.md` (`attack`, `save`, `save.<attribute>`, `check`, `check.<attribute>`, `check.skill.<key>`, `damage`...);
  - the sheet-kind side: `SheetConditions.KindTargets`, its `@groups` included.
- **Modifier types** (`system.ModifierTypes`).
- **Moments** for `decrease.on` and `ends.moment`.
- **Implied names:** book conditions and spell effects, each with whether it is valued, and its `max`.
- **Formula names**, `value` included.

A system with neither `sheetRules` nor `sheetKinds` has no targets. Its campaign conditions are text, endings and implies.

### 5.3 The homebrew form

When the type with `campaignConditions` is chosen, `HomebrewWizard` shows a `ConditionStepForm`, as it shows `HazardStepForm` for a hazard type.
The steps:
1. **Basics:** name and description (the wizard's own).
2. **What it does:**
   - modifier rows: a target (a select grouped as the vocabulary groups them), an amount and a type (no tick-box label: a condition's modifier
     takes only `target`, `amount` and `type`, `CampaignConditions.ModifierKeys`; built in CC7). Reuse the
     modifier rows of `FeatureGrantEditor`, given `ConditionVocabulary`'s targets instead of `FeatureGrantVocabulary`'s.
   - "It has a value" check box, with the highest value, and "Steps down by itself": by how much, and when.
   - The step says plainly that an effect is only offered if the sheet can apply it.
3. **What it brings:** book conditions to choose from, each with a value when that condition is valued, and "Stays when this ends" where
   `stays` is allowed.
4. **How it ends:**
   - After rounds: a number, at the end or start of the creature's turn.
   - At the creature's next rest or moment: a select of the vocabulary's moments.
   - When removed.

   For a valued condition the step is replaced by one sentence: "It ends when its value reaches 0."
5. **Art and review**, as for every type. The preview shows the effects in words (7.2) and every problem.

Problems show beside their field as they arise. Unlike the unreached-modifier list, which only warns, **an error blocks saving**. Rename and
delete are refused while the condition is held (3.4).

### 5.4 The world builder

There is no new draft kind. A campaign condition is a `DraftKinds.Homebrew` draft whose `type` is the condition type, with its fields in
`WorldDraft.Properties`, in the shape of 3.2:

```json
{"ref": "c", "kind": "homebrew", "type": "condition", "name": "Otherworldly chill",
 "text": "A wight's touch leaves the cold of the grave in your bones. ...",
 "properties": {"modifiers": [{"target": "speed", "amount": -10}], "ends": {"moment": "Long Rest"}}}
```

- **Parser.** `WorldBundle.ApplyHomebrew` keeps only keys that are fields of the type and drops the rest without a word
  (`WorldBundle.cs:1697`). The condition type has `fields: []`, so today all four keys would vanish. For the type with `campaignConditions`,
  it keeps `modifiers`, `value`, `implies` and `ends` as they are written, as the drafting work already keeps a written `use`
  (`HOMEBREW_DRAFTING_DESIGN.md`, "Built"), and leaves them to the check below.
- **Guide.** A `ConditionGuide` beside `FeatureGrantGuide` and `ActionUseGuide`, built from `ConditionVocabulary`, joined by `EntryGuide`
  for the condition type. It says:
  - what a campaign condition is;
  - the shape;
  - the targets, types and moments, and the book conditions it may bring;
  - that a condition with no numbers is fine and often right;
  - that it describes the condition in its own words and never copies a book condition's text;
  - that it keeps to few effects.
- **Check.** A `ConditionsAsync` pass in `WorldBuilderService.Checking`, as `HazardsAsync` checks hazard drafts. It runs
  `CampaignConditions.Check` on each draft of that type against the merged definition. An error keeps the draft from being ready and goes
  back to the model in the result, so it can fix it and propose again. An edit of an existing one (`existing:homebrew:condition/<id>`) is checked
  the same way.
- **Review card.** It shows the description, the effects in words, the value and how it steps down, what it brings, and the ending, as the
  table will show them.
- **Places and encounters.** The `place` and `encounter` proposal kinds gain `conditions`: names of book conditions, refs of condition drafts
  in the same proposal, or `existing:homebrew:condition/<id>`. They are saved after the conditions, as encounters are saved after the homebrew
  they use (`ENCOUNTER_BUILDER_DESIGN.md` 6.2).
- **Guard rails:**
  - The model proposes. The GM reviews and applies.
  - The model has no table tool, so it never puts a condition on a creature.
  - Only the system's vocabulary passes the check, and the caps of 5.1 hold.
  - A clashing name is refused with the reason.
  - Saved unpublished, like all its homebrew. That does not hide it once applied (3.5).

## 6. Scene suggestions

### 6.1 The field

```csharp
// LocationDocument (SpatialModels.cs, stored inside RegionDocument) and PreparedEncounterDocument
/// Conditions this place (or encounter) can bring, GM only: a book condition by its rules name, or a campaign condition as "homebrew:<EntryId>".
/// A suggestion for the picker; nothing is applied by itself.
public List<string> Conditions { get; set; } = new();
```

- Edited in the place form (`WorldSection.razor`, beside the description) and in `EncounterEditor.razor`. Each is a picker of the merged
  definition's conditions with remove buttons.
- GM only. A revealed place shows players its description, never this list.
- Export and import need no mapping for these ids: the import gives documents new ids but keeps a homebrew entry's `EntryId`
  (`CampaignExportService` maps `Id`, never `EntryId`). The valued key `condition_homebrew_<EntryId>` (3.4) survives an import for the same
  reason. A deleted campaign condition is taken off the lists
  (3.4). A book condition the system no longer has shows as "no longer in the rules" and is skipped by the picker.

### 6.2 What the picker suggests

The scene is the running encounter (`EncounterDocument`):
- its place (`LocationId`) and the places it is inside, walking up `ParentId`. A curse on the whole wood also applies in a clearing of it.
  Hazards walk down to the places inside instead (`HazardsTable.Chain`);
- and the prepared encounter it was started from (`PreparedEncounterId`).

With no encounter running there is no scene and no suggestions (open question 5). The suggestions are those lists, deduplicated, in the order
encounter, place, parent places.

## 7. UI and accessibility

### 7.1 The table (`TableCommandPanel.razor`, GM only)

- **Suggested here.** Above the condition field, when the scene has suggestions: a labelled group, "Suggested here: Fey Wood", of buttons,
  one per condition. A press applies it to this creature with its default ending, or `AdjustConditionCommand(+1)` for a valued one. The flash
  and the log say what was done. Each button's accessible name is "Add Fairy curse to Ash". The group's label names the encounter or place.
  The panel is the GM's, so a hidden place's name is safe there.
- **The full list.** The field stays a `<datalist>`, which cannot be styled or highlighted; that is why the suggestions are a separate row.
  Campaign conditions come after the book conditions and spell effects, each with the label "Campaign condition", as spell effects carry
  theirs (`ConditionLines.Options`). `ConditionLines.Canonical` also matches campaign names.
- **Free text.** Text that matches nothing is still added, as today. A hint under the field says it changes nothing on the sheet, with a link
  "Make it a campaign condition" that opens the Library in a new tab with `?new=1&name=` and the form with that name (open question 4).
- **Ending.** The "Rounds" and "Ends at" pair becomes one control, "Lasts":
  - for rounds (then the rounds field and the end-or-start select);
  - until the creature's next {moment}, one option per moment of the vocabulary;
  - until removed.

  It starts at the chosen condition's default. It is hidden for a valued condition.
- **Reason.** The reason field the waive and reason PR adds sits in the same row and is sent with the command.

### 7.2 Chips, for everyone who sees them

On `TableCard`, `InitiativeRow` and `SheetConditionList`, a campaign condition's chip has a small button that opens its card in place:
- the description (markdown, rendered as the Library renders homebrew);
- the effects in words: "Checks −2 (status)", "Speed −10", "Brings Fascinated";
- the ending: "2 rounds left", "Until Ash's next Daily preparations", "Until removed", or "Steps down by 1 at Daily preparations";
- the reason line, when there is one.

`ConditionWords.Lines(system, name, value)` (Codex.Web, beside `ConditionLines`) writes those lines from the localized merged definition and
the vocabulary's labels. It is plain data, tested without a page. The Library's card for a campaign condition uses it too. Book conditions keep
their chips as they are; the same card could serve them later.

### 7.3 Accessibility

- The details button is a disclosure: `aria-expanded`, `aria-controls`, and the name "About Fairy curse". It works by keyboard, and Escape
  closes it.
- The card is text, never only colour or an icon.
- The suggestion group is `role="group"` with a visible label. A press is announced through the existing flash in a polite region.
- Names are in `<bdi>`. Check RTL in Hebrew: the chip's button and the group's buttons change sides.
- The form's steps follow the wizard's: labelled fields, problems linked by `aria-describedby`, the step list as navigation.

### 7.4 Strings (en, ru, he)

- `Strings.Combat`: the "Lasts" control and its options, "Suggested here: {0}", "Add {0} to {1}", "Campaign condition", the free-text hint
  and its link, the chip's details button and card lines.
- `Strings.Event`: `Status.UntilMoment`.
- `Strings.Wizard`: the condition steps, field labels, and every check message key.
- `Strings.Campaign` and `Strings.Encounters`: the place and encounter field.
- `Strings.WorldBuilder`: the review card's lines.
- `LocalizationTests` keeps key parity across the three languages. Russian and Hebrew need native review, as all the others do. The names and
  descriptions the GM writes are never translated.

## 8. Build order

One writer at a time across worktrees (the Serena canary failed; `PF2E_HAZARDS_IMPLEMENTATION_PLAN.md` 2). Every brief starts with the Serena
line in that plan's section 6. The waive and reason PR is merged, so CC6 no longer waits for it (both changed `ActiveEffect`, the chips and
`TableCommandPanel`).

| # | Step | Main files | Who |
|---|---|---|---|
| CC1 | Move the condition checks out of the loader into `ConditionEffectChecks`. A pure move: no new check, messages word for word | `SystemDefinitionLoader.cs`, new `ConditionEffectChecks.cs` | Sonnet |
| CC2 | `campaignConditions` on `ContentTypeDefinition` with loader checks, copied by `Apply`. `CampaignConditionDefinition`, `ConditionEnding`, `SystemDefinition.CampaignConditions`. `CampaignConditions.Read`, `Check` and `Merge` (with its own localized cache). `ConditionVocabulary`. The flag on srd5e's and four-degrees' condition types | `SystemDefinition.cs`, `SystemDefinitionLoader.cs`, new `CampaignConditions.cs`, `ConditionVocabulary.cs`, two `system.yaml` | Sonnet; **Opus reviews the merge and the checks before CC3** |
| CC3 | `CampaignConditionsService`, its cache and `HomebrewChanged`. The hosts in 3.7, for pages and services; a table started after a change gets the merged definition | the services, `RavenHomebrewRepository.cs`, `CampaignRuntimeManager.cs` (start only), `CampaignPage.razor`, `ActorSheet.razor` | Sonnet; Opus reviews the host list |
| CC4 | A running table takes a change: `CampaignDefinitions`, `ApplyCampaignConditionsAsync`, `UseDefinitionCommand`, `RulesChanged`. `HoldersAsync`, with rename and delete refused while held | `CampaignRuntimeManager.cs`, `CampaignRuntime.cs`, `RuntimeCommands.cs`, the service, `HomebrewWizard.razor` | Sonnet; Opus reviews |
| CC5 | Endings: `ActiveEffect.EndsAt`, `EffectSnapshot.EndsAt`, `AddStatusEffectCommand.EndsAt`, `TableRules.EndAtMoment` (statuses and sheet-list entries) in `RestCommand` and `MomentCommand`, `Status.UntilMoment` | `Components.cs`, `CampaignRuntime.cs`, `RuntimeCommands.cs`, `TableRules.cs`, `Strings.Event*` | Sonnet |
| CC6 | The table: the third group in the picker, "Lasts" (starts at the entry's default and sends it as `EndsAt` or rounds; "∞" is rounds 0), a per-creature moment button on the card (a monster's "until dawn" or a rest it takes alone), the free-text hint, the chip card (read `EffectSnapshot.EndsAt` before saying "until removed") and `ConditionWords` (after the waive and reason PR) | `TableCommandPanel.razor`, `ConditionLines.cs`, new `ConditionWords.cs`, `TableCard.razor`, `InitiativeRow.razor`, `SheetConditionList.razor` | Sonnet |
| CC7 | The form: `ConditionStepForm` in `HomebrewWizard`, the modifier rows from `FeatureGrantEditor`, live checks, the Library card | `HomebrewWizard.razor`, new `ConditionStepForm.razor`, `FeatureGrantEditor.razor`, `EntryDetail.razor` | Sonnet |
| CC8 | The world builder: the parser keeps the condition keys, `ConditionGuide`, `ConditionsAsync`, the review card | `WorldBundle.cs`, `ConditionGuide.cs`, `EntryGuide.cs`, `WorldBuilderService.Checking.cs`, `WorldProposalPanel` | Sonnet; Opus reviews the guide text |
| CC9 | Scene suggestions: the two fields, their editors, export, the `conditions` field on place and encounter proposals, the "Suggested here" row | `SpatialModels.cs`, `PreparedEncounterDocument`, `WorldSection.razor`, `EncounterEditor.razor`, `CampaignExportService.cs`, `WorldBundle.cs`, `TableCommandPanel.razor` | Sonnet |
| CC10 | **Built.** Strings en/ru/he (the `Loader` problems have keys of their own, a declared moment's label is said in the reader's language in the log, every key the campaign-condition code uses is held to exist in all three), `SYSTEM_YAML_REFERENCE.md` (its "Campaign conditions" section is written in `SystemSchema.cs`, so the generated file keeps it) and the schema regenerated, an accessibility pass | resx, docs | Haiku for strings; Sonnet for docs and accessibility |
| later | "Until a date", after a campaign calendar design | | |

CC1 and CC2 come first and in order. CC5 needs only CC2 and can come before CC3. CC7 and CC8 need CC4. CC9 needs CC6.

Notes for later steps, from the CC2 review:
- **CC3 keeps entry ids unique, and does not refuse a save.** `Merge` reports a blank or repeated id and leaves that entry out; it does not repair it. The repository gives a condition entry an id of its
  own when its stored (type, id) is new or changes (`curse`, `curse-2`; ids compare by value key, `CampaignConditions.KeyOf`), but it saves whatever else it is given. So the checks are the caller's:
  **CC7 (the homebrew form) and CC8 (the world builder) call `CampaignConditionsService.CheckAsync(campaign, entry, editing)` before saving** (`editing: true` for an existing entry), and show the problems.
  Entries that arrive another way (an import, a campaign import, a carried entry) are not checked on the way in: they rely on `Merge`'s `LeftOut`, which the GM should see (`CampaignConditionsService.LeftOutAsync(campaign)`;
  CC7's Library card shows it).
- **CC4: the pages reload on `RulesChanged`.** `CampaignPage` (the `CampaignContext.System` it builds) and `HomebrewWizard` (through that context) must reload `Ctx` and listen to `RulesChanged`, as `ActorSheet` and
  `CombatConsole` do, or an open page keeps the definition it loaded.
- **CC10 localized the `Loader` problems.** Each loader check a campaign condition can fail has a key of its own with its arguments apart (`Wizard.Condition.Loader.*`), found by `CampaignConditions.LoaderProblem` reading the loader's wording back; the loader's English text is unchanged. A message it does not know stays the one `Wizard.Condition.Loader` key, whole and in English. The checks a campaign condition's form cannot reach (an opt-in on a modifier, "needs a condition name", "cannot imply itself", an implied value on a condition that has none) are not given keys.

### Tests

- **CC1:** the loader's existing condition tests pass unchanged, with the same messages. srd5e and fitd goldens byte-identical.
- **CC2:**
  - The flag: two types with it, one on a creature type, a field named `modifiers` on it.
  - `Read`: each shape of 3.2, `implies` as a name and as a map, every kind of `ends`.
  - `Check`:
    - each name clash: book, spell effect, vitals name, a Russian and a Hebrew label, another campaign condition;
    - an unknown target, a bad formula, `value` in an unvalued condition's amount, an unknown type;
    - an unknown moment, an offer-scope moment, `ends` on a valued condition, a `date`;
    - implying a campaign condition, `stays` under a valued source;
    - over the caps;
    - each with its message key.
  - `Merge`:
    - a held campaign condition's modifier lowers a check on srd5e and on four-degrees;
    - on four-degrees, a `speed` modifier goes to the sheet kind and `save.con` to the sheet rules, counted once;
    - `implies` brings Fascinated and Charmed;
    - the valued key is `condition_homebrew_<id>`;
    - a failing entry is left out whole;
    - the canonical definition is untouched;
    - `Merge(...).Localize("ru")` holds the campaign conditions;
    - a pack `condition` entry is never merged.
  - Goldens: srd5e and fitd `expected.txt` byte-identical (no golden holds a homebrew condition).
- **CC3:**
  - A runtime test: a table started with a campaign condition held lowers the card's numbers.
  - The sheet page's numbers equal the table's.
  - A player's page knows an unpublished condition the GM applied, while the player's Library does not list it.
  - The cache drops after a save through each write path.
- **CC4:**
  - Saving a new condition while the table runs makes it work there without a restart, through `UseDefinitionCommand`.
  - An open sheet page takes the change through `RulesChanged`.
  - Rename and delete refused while held: a status at the table, a stored status, a sheet list, a value.
- **CC5:**
  - "Until next Long Rest" survives `EndEncounterCommand` and turn advances, and ends at that creature's Long Rest, not another's.
  - A `PoolsOnly` rest leaves it.
  - A four-degrees `dailyPrep` moment ends it.
  - A campaign condition set on the sheet page with a moment default ends at that moment at the table, and leaves the sheet's list.
  - Undoing the rest brings it back.
  - A `stays` condition it implies is written when it ends.
  - The actor's `EffectSnapshot` carries `EndsAt`.
  - The log lines in en, ru and he.
  - An old stored `ActiveEffect` without `EndsAt` reads back.
- **CC6:**
  - `ConditionLines.Options` lists campaign conditions last, labelled; `Canonical` matches their names (it already reads
    `ConditionEffects.Keys`).
  - "Lasts" starts at the default, and a changed ending is what the command carries.
  - `ConditionWords` lines for modifiers, a value, implies and each ending, in three languages.
  - The chip card's disclosure (bUnit where the component has tests).
- **CC7:** the form saves the shape of 3.2. An error blocks saving. A valued condition hides the ending step. The modifier rows offer exactly
  `ConditionVocabulary`'s targets.
- **CC8:**
  - The parser keeps `modifiers`, `value`, `implies` and `ends` on a condition draft, and still drops unknown keys on other types.
  - A scripted model proposes a condition and a place that lists it; the check passes and both save in order.
  - An unknown target goes back to the model as a problem.
  - A clashing name is refused.
  - An edit of an existing condition is checked.
- **CC9:**
  - The picker suggests the encounter's, its place's and the parent places' conditions, in that order, without repeats.
  - No encounter: no suggestions.
  - A player never receives the lists.
  - Export and import keep them, and they still name the same entries.
  - Deleting a listed campaign condition takes it off the lists.
- **CC10:** key parity; every key the campaign-condition code uses exists in all three languages and is not left in English (`CampaignConditionStringsTests`); each loader problem has its key and renders in Russian and Hebrew with nothing left in English (`CampaignConditionLoaderProblemTests`); a declared moment in the log is read through the system's translation; the schema has `campaignConditions` (`SystemSchemaTests`); bUnit assertions for the accessibility fixes (the free-text hint's live region, the chips' ending and reason as text, the review card's group).

## 9. Open questions

1. **Something like a date, before a calendar exists.** Settled in CC5: yes. A moment ending takes a count, `ends: { moment: dailyPrep, times: 7 }`
   ("until the 7th daily preparations"), a whole number from 1 to 30 and only with a moment (`CampaignConditions.Check`). It is one more number on
   `ActiveEffect.EndsAt`, counted down by `EndAtMoment`. It covers "a week" well enough until a calendar design.
2. **Unknown targets in `system.yaml`.** Settled in CC2. The known-target check was run over the book conditions of every shipped system
   (srd5e, four-degrees, fitd-srd) and all pass. It is still a load warning, not a loader error (`PluginLoader.ProblemsOf`), because minimal systems and
   third-party ones name targets with no sheet behind them; making it an error broke 74 tests that use such systems. CC10 or later can revisit it.
3. **Rename while held.** Refuse (this design), or rename every held copy (statuses at the table, stored states, sheet lists) in one step?
   **Recommended:** refuse. Renaming a curse that is in play is rare, and the refusal names who holds it.
4. **Free text in the picker.** Keep it, or allow only known conditions? **Recommended:** keep it, with the hint and the "Make it a campaign
   condition" link. A one-off mark ("Marked by the hunter") should stay one click.
5. **A scene outside a fight.** Suggestions come from the running encounter only. A table-wide "current place" does not exist.
   **Recommended:** encounter only for now. When a scene place is added to the table, the picker reads it as well.
6. **`fitd-srd`.** It has no condition type, so no campaign conditions. **Recommended:** add a `condition` type with `campaignConditions:
   true` in a small data PR after CC2. Its sheet-kind targets (`@pools`) already work for conditions.
7. **Another ending for one valued application.** A valued condition has no status to carry one. **Recommended:** no. The GM steps it by hand,
   and the definition's `decrease` covers the common case.
