# Black Flag Reference Document: licence, source and gaps

Written 2026-11-12 and revised 2026-12-22 against `main` at `ad590fa9` (after 2.1.0). It says whether we may ship the BFRD,
what our system model still lacks to play it, and in what order to build it. It also plans a website page where people can
get every game system without going to GitHub. Section 5 says which steps are done.

**Ground rules for this work** (decided 2026-12-22):
- There are no known users, so breaking changes are fine: no aliases for renamed keys and no migration code. A PR that
  breaks a format updates every system in the repo, the schema, the reference and the site guide in the same PR.
- The one exception to watch is our own data: the development app shares its data folder with the installed app. Export any
  campaign worth keeping before a PR that changes stored sheet keys, and say so in that PR.
- When BFRD needs something the engine lacks, build it as a general feature that names no game, and use it in at least one
  other system where that system's rules call for it.

## 1. Licence: clean, under CC BY 4.0

- The BFRD comes in **two editions**. One is under the **ORC License**: v0.1 (October 2023) and v0.2 (May 2024). The
  other is under **CC BY 4.0**: 1.0 (July 2025), 1.1, and **1.2** (26 August 2026, 414 pages). Kobold's page says you
  may work from either one.
  - Page: https://koboldpress.com/black-flag-roleplaying/
  - CC 1.2 PDF: https://koboldpress.com/wp-content/uploads/2026/09/Black-Flag-Roleplaying-v1-2.pdf
  - Kobold's CC FAQ v2.3: https://koboldpress.com/wp-content/uploads/2026/09/Black-Flag-Creative-Commons-FAQ-v2-3-1.pdf
- **We use the CC 1.2 edition.**
  - It is the same licence as our SRD 5.2.1, so the two sit together with no conflict.
  - It has no Reserved Material and no share-alike. ORC would have made a generated pack "Adapted Licensed Material",
    which we would then have to offer under ORC too.
  - We owe attribution only. The memory rule "no ORC data" therefore still holds.
- **What CC does not cover:** art, maps, trade dress, trademarks and logos.
  - Kobold Press, Tales of the Valiant (and TOV), its logo and Midgard are trademarks.
  - The rules text of 1.2 names none of them except in its copyright line.
- **Attribution.** We carry Kobold's exact sentence, plus the SRD 5.1 credit that the BFRD carries itself, and mark the
  text modified (`modified: true` with notices, as in fitd-srd):
  > This work includes material taken from the Black Flag Reference Document 1.2 ("BFRD 1.2") by Kobold Press and
  > available at https://koboldpress.com/Black-Flag-Roleplaying. The BFRD 1.2 is licensed under the Creative Commons
  > Attribution 4.0 International License available at https://creativecommons.org/licenses/by/4.0/legalcode.
  > Black Flag Roleplaying Reference Document v1.2, © Open Design LLC d/b/a Kobold Press
- **Naming.** We name the system after the document, as with "Fifth Edition SRD (5.2.1)": something like
  **"Black Flag Reference Document (1.2)"**.
  - We never write "Tales of the Valiant" in the UI, the pack or the AI vocabulary.
  - We add a "not affiliated with or endorsed by Kobold Press" line.
  - We skip Kobold's compatibility-logo licence. It needs an application, does not list software, and rules out
    standalone systems.
- **Fix needed elsewhere:** `docs/AUDIT_2026-10-18.md` calls the BFRD CC BY 4.0. That is true only from 1.0 on. Correct it in
  the first PR.
- The Four Degrees packs are ORC, so ORC content as such is no longer ruled out in this repo. The CC edition is still the
  right one here: it needs no redaction step and puts no licence on our adaptation.

## 2. Source: the PDF, read by an importer

| Source | Licence | Covers | Verdict |
|---|---|---|---|
| BFRD 1.2 PDF (Kobold) | CC BY 4.0 | everything below | **Use it** |
| Open5e API v2 `data/v2/kobold-press/bfrd/` | tagged `cc-by-40`, but its description says "v0.2", an ORC-only edition | classes, features, creatures only | Do not build on it until its source edition is confirmed. At most, use it to cross-check stat blocks |
| Foundry `koboldpress/black-flag` `packs/_source` | ORC | all of it, structured | **No**: ORC data |
| `foundryvtt/black-flag` (2023) | forbids redistribution | | No |

**What the 1.2 PDF holds:**
- 16 classes, each with one subclass (cleric has two). Barbarian, bard, cleric, druid, fighter, mechanist, monk,
  paladin, ranger, rogue, sorcerer, theurge, vanguard, warlock, witch, wizard.
- 6 lineages and 9 heritages.
- Only 3 backgrounds: Criminal, Scholar and Soldier.
- Magic, martial and technical talents.
- Spells by source list (Arcane, Divine, Primordial, Wyrd) and rituals.
- Equipment and about 35 pages of magic items, plus firearms, siege weapons and vehicles.
- Gods, the play rules, and GM rules: Attitude, Dread, curses, diseases, hazards and traps, optional Doom.
- About 360 stat blocks (360 lines have the shape "name, CR n"; the exact number comes with the importer) and the
  conditions.
- It is a subset of the published books, not the whole Player's Guide or Monster Vault.

**Checked in the PDF on 2026-12-22:** the hash still matches
(`6f7a7f8a087c6e0a81092e05ba0bb008a96a1f0c0fc1b60d79418fe0418c31b8`), and Kobold's page still links this edition. It has 414
pages and 52 bookmarks on two levels: chapters, classes and sections. There are no bookmarks for single spells, talents,
items or monsters, so the importer finds those by their heading fonts.

**The importer.** We add a `bfrd` command to `tools/Codex.ContentImport`, beside `fitd` and `degrees`.
- **Pinning.** Pin the PDF by URL **plus SHA-256**. Kobold can replace a file at the same URL, which a pinned git commit
  cannot.
- **Shared PDF layer.** The `degrees` importer already reads a rulebook PDF with PdfPig: words with fonts and boxes, the
  bookmark tree, columns and rebuilt tables. Move the general parts of `LayoutStage`, `SpineStage`, `BlocksStage` and
  `MarkdownTables` out of `Degrees/` into a `Pdf/` folder both importers use. The entry and stat block parsers stay with
  their books.
  - Leave `SpanText` alone. The redaction table is keyed by its hashes.
  - CI has no Four Degrees books, so it cannot catch a mistake in this move. The merge gate is a local
    `degrees --check` on both books that finds no byte of difference.
  - **Done (step 3).** `tools/Codex.ContentImport/Pdf/` has the word layout, font roles, bookmark tree, block reader and
    markdown tables. Sidebars, take-lists and the gear and stat tables stay in `Degrees/`. Both packs and every other output of
    a run came out the same.
  - PdfPig does not always give a page's words in the same order: `layout.json` differed on one page between runs of one
    build. Nothing after it changed, but the `bfrd` importer must not depend on that order.
  - A first try on the BFRD PDF reads its two columns in order, with whole words. A class can start partway down a page
    (wizard, page 73), so its text starts at its heading, not at its page.
- **Text fixes.** A generic reader splits glyphs ("Y ou", "T alents") and runs the columns together. The layout stage works
  from word boxes, which should remove most of it. What is left goes in a small reviewed table, as in `SpellTextFixes.cs`.
- **Progression tables.** Try the table stage first. Where a table still comes out wrong, keep a hand-checked JSON file beside
  the importer, like `Data/srd521-class-tables.json`.
- **No redaction step** and no local-only rule: the text is CC BY and the PDF is free, so CI can run this importer.
- **CI check.** Regenerate the pack and fail on any difference, as for fitd. Keep the PDF in the Actions cache under its
  SHA-256. If the cache is empty and Kobold's site is down or serves another file, print a warning and skip the check, so
  that their site cannot block our PRs.

## 3. What our system model covers, and what it lacks

Checked against the code on `main`, not only the reference.

BFRD takes the **four-degrees shape**: `sheetRules` for the build and a `sheetKinds` character for Luck. A plain copy of
srd5e would not do, because `rerolls` can only spend a numeric track of a sheet kind.

### What changed since November

| Gap in the first version of this plan | Now |
|---|---|
| A candidate that is in a list on the class or background (talent lists, background menus, spells by source) | **Closed** by `containsPropertyOfField`. It also takes one word or an `id` on the candidate's side: `{ property: category, containsPropertyOfField: { field: class, property: talentLists } }` |
| "+1 and a talent" at Improvement | **Should work as data, needs a test**; see the first proof below |
| Luck | **Partly closed**: `rerolls`, tracks and scripts exist. The rest is G1 and G2 |
| Hazards and traps "stay text" | **Closed**: hazards are an entry type with notice, disable, effect and complex routines |
| Exhaustion effects "stay text" | **Partly closed**: `conditionEffects` can halve or stop speed. Disadvantage came with G3. Halving the hit point maximum is still text |
| Ability bonus tied to the method | Open: G4 |
| Size Small or Medium | Open: G5 |
| Stat blocks that print modifiers | Open: G6 |

### Fits as data

| BFRD rule | How |
|---|---|
| Point buy with 32 points, 8 to 18 | `pointBuy` budget 32, max 18, costs 16→11, 17→13, 18→16 |
| Standard array 16/14/14/13/10/8 | `standardArray` |
| Proficiency bonus, skills, saves, passives, spell DC and attack | As in srd5e |
| Lineage plus heritage | Two reference fields and two `features` sources. `inherits` copies speed and darkvision from the lineage |
| Talents: magic, martial, technical | A `talent` type with `category`; each class carries `talentLists` |
| Background's talent menu (Soldier: Combat Casting, Combat Conditioning or Field Medic) | `{ property: id, containsPropertyOfField: { field: background, property: talents } }` |
| Human's talent from any list | An entry choice on the trait row |
| Improvement (+2, +1/+1, or +1 and a talent) | An `improvement` type read by `increases`; the third option also has an entry choice for a talent |
| Spells by **source** | Each class names its `spellSource`; a spell lists its `sources`. A homebrew class then gets its spells too, which the old importer workaround did not allow |
| Spell circles 0 to 9, schools | The `spell` type with `level` labelled "Circle" |
| Slots, and multiclass slots (half casters round **down**) | `slotPools` + `combine` (`rounding: down`) |
| Warlock: Wyrd slots as a half caster, plus Pact Magic uses per rest | An ordinary slot pool, plus a feature row with `uses` refilled on both rests |
| Rituals: no slot, a count known, one source list | Their own list, and an action with no `spends` |
| Multiclassing | `multiclass`. The BFRD's table leaves out theurge, vanguard and witch; the importer fills them from each class |
| Hit points, hit dice, rests, death saves, massive damage | `vitals` as in srd5e |
| Exhaustion: 6 levels, −1 a long rest, death at 6 | `vitals.exhaustion`, with speed effects in `conditionEffects` |
| Conditions that include others (Stunned includes Incapacitated) | `implies` |
| Curses, diseases, hazards and traps (18, on pages 154–155 and 168–171) | The `hazard` type, with what sets it off, what it does and what ends it |
| Languages | Entries and a pick list, as srd5e now has |
| Equipment, armor, weapons, magic items, rules glossary | As in srd5e |
| Book shape for the AI | `ai.bookShape` / `playerBookShape` written for this system, in its own voice, with no trademark |

**Encounter difficulty.** I found no party budget table in the document. It gives XP by CR and one guideline: a party of four
should beat a creature whose CR equals its level. Declare no `encounters:` block; do not borrow srd5e's numbers.

### Two things to prove first

These are combinations of features that exist but have not been used together. Each gets a check in `spec.yaml` before any
content is imported.

1. **"+1 and a talent".** One repeatable entry must raise a score *and* offer a talent choice.
   - Granted talents go to their own `grantedTalents` list. An entry granted into a list with a `maxCount` counts against
     that limit.
   - The granted talent's own modifiers must reach the sheet. `ApplyGranted` collects the features before it adds the
     granted entries, so a talent that changes a Number field such as speed may arrive one pass late.
   - The choice must read the talent lists of the right class when the character has two.
2. **Homebrew helpers.** `EntryRequirements` works out what a new homebrew entry needs to fit a list. For
   `containsPropertyOfField` it always writes a list, which is wrong for a one-word field such as a talent's `category`.
   Expect a small fix.

**Result (step 2).** The proofs are `tests/Codex.Tests/BfrdSkeletonTests.cs`; they run the character build, which `spec.yaml` cannot. Four
engine fixes came out of them, all general:
- An entry's own `where` ignored `containsPropertyOfField` and `equalsPropertyOfField`, so an improvement offered every talent. It reads them now.
- What a granted entry gives (speed, more grants) arrives in the same recompute, and leaves in one.
- A choice on a feat, talent or species is judged against every class of the character, as the lists are. Before, only the first class counted.
- `EntryRequirements` writes one word for a property that holds one value.

A look in the app found a fifth: a character with both `sheetRules` and a sheet kind showed only the kind's own section, with no attributes, skills,
picks or inventory. Four Degrees, already released, had the same fault. Such a kind now gets the built-in panels as well (`SheetLayout.For`).

**Found on the way, still open:**
- *Prepared spells have no limit.* The wizard prepares INT modifier + level, and `maxCount` reads only numbers and tables. A formula there would do.
- *Conditions that halve.* A modifier cannot halve the number it changes, so exhaustion levels 2 and 4 stay text.
- *A stop that also cancels bonuses.* Grappled, Restrained and exhaustion level 5 set the speed to 0, but bonuses are added after that, so a
  creature with a +10 bonus still shows 10. The document says it gets no bonus either.
- *A talent taken twice through choices.* Two improvements that pick the same repeatable talent (School Specialization) put it on the sheet
  once, and nothing warns when a talent that is not repeatable is picked twice.
- *Whose improvement it is.* An improvement does not say which class gave it, so a fighter's may take a magic talent once the character has a
  level of wizard.
- *Quick* gives speed only out of medium and heavy armor, and no formula can read the armor worn. It stays text.
- *One talent held twice.* A background talent and the same one from an improvement both count, since they sit in a field and a list.
- *Bonuses to passive scores* (Scrutinous) have no modifier target.
- *A third caster* (Spell Blade) needs an exact third in `slotPools.combine`: 0.333 of 3 levels rounds down to 0.

### Engine features to build

All of these are general, and none may name BFRD in code. G1 and G2 are needed before release. G3 is the largest and can come
after.

**G1. A `rolled` event.** Today a system's script hears about turns, rests, damage and healing, but not about rolls.
- It is raised after an attack, save or check is graded, with: kind, name, total, natural die, DC, outcome, whether it is
  secret, and whether it is a reroll.
- Raise it from the commands that make rolls, not from `RecordRoll`. That method does nothing without a session, and it also
  records hazard rolls and others.
- `RollDiceCommand` makes attack rolls but cannot be undone and names no affected actor. It has to become undoable, so that
  undoing a miss also takes back the Luck.
- BFRD must declare `dice.checkRoll`, or nothing is graded. srd5e declares none today. It should get one as well: its rolls
  would then say hit, miss or critical.
- Cases to settle in the design:
  - *No DC known:* nothing is raised. The player uses a "Gain Luck" button on the sheet.
  - *Secret roll:* no automatic gain, since a Luck point appearing would give the result away.
  - *A failure that is then rerolled or raised to a success:* the gain is taken back. The rules say Luck comes only once you
    officially fail.
  - *Once per turn:* the script needs a marker that clears on every creature's turn, not only its own. `turnStart` reaches
    only the creature whose turn it is.

**G2. Spending on a roll already made.** Replace `rerolls:` with one list, `rollSpends:`, whose items either roll again or add
to the result.
- For example: `{ key: luck, spend: { track: luck, by: ask }, add: spent }` beside
  `{ key: luckReroll, spend: { track: luck, by: 3 } }`. Without `add`, the roll is made again.
- Adding changes the logged total, grades the roll again and can be undone. A natural 1 stays a miss, and adding up to 20 is
  not a critical hit, so the natural die is never changed.
- The amount can be a number the player picks. Dice are left out until a system needs them.
- *Also useful for:* Four Degrees' hero points (moved to the new key in the same PR), and srd5e features that add a die to a
  roll after seeing it.

**G3. Advantage and disadvantage as data.** *Built in step 8: `ROLL_ADVANTAGE_DESIGN.md`.* Modifiers could add numbers and dice, but nothing could say "roll twice". Most 5E-shaped
conditions therefore stayed text.
- A modifier on a roll target may say `advantage` or `disadvantage`. Any number of both cancel to a normal roll. The roll panel
  shows why, and the player or GM can override it.
- Effects on rolls *against* a creature (attacks on someone Prone) need the target, so they are a second step.
- *Also useful for:* srd5e's conditions, armor and species traits. BFRD gets exhaustion levels 1 and 3, its conditions, many
  lineage and heritage traits, and Doom.
- It is a feature in its own right: give it its own design document.

**G4. Score bonuses by method, and rolled scores.**
- `attributes.bonuses` becomes a list. Each item may say which `methods` it applies to, may leave out `fromField` (any
  attribute), and may cap the result.
- BFRD's rolled method gives +2 to one score of 16 or below and +1 to one of 17 or below, so a result never passes 18. Point
  buy and the array give nothing.
- Add a `rolled` method (`dice: 4d6 drop lowest`, six times) that the app rolls and logs, and the player assigns. srd5e can
  offer it too; today only the GM can enter rolled scores.

**G5. `inherits` with a choice.** A copied property may hold several values (`size: [Small, Medium]`), and the sheet then asks.
Beastkin and humans need it here, and so may srd5e species.

**G6. Creatures that print modifiers.** BFRD characters have scores, but its stat blocks print `+5 −1 +6`. Let a creature type say
that its attribute properties are modifiers. This replaces the old idea of writing score = 10 + 2 × modifier, which would have
shown made-up scores on every creature card. Stat blocks also give no hit dice, so `vitals.hitDice` must accept that.
- **Done (step 4)** as `attributesAreModifiers: true` on an actor blueprint type. The sheet, the card, initiative and rolls read
  the printed number as it is. A creature without hit dice needed no change.

**G7. Lending a pool.** The Vanguard's banner stores Luck that allies in range can spend. `borrows` lends a pool to a linked sheet
(a companion), not to allies. This stays text for the first release; note it when G2 is designed.

### Luck, as the document has it

Read from the 1.2 text ("Luck", pages 142 and 143):
- Characters start with 0 and hold at most 5.
- Once per turn, failing to hit with an attack roll or failing a save gives 1. The GM can also award it.
- Gaining when you already have 5 means rolling a d4 and setting Luck to the result.
- Luck adds to any check one for one. The document's example spends it after seeing the die.
- Or, right after a check, 3 Luck rerolls a d20 used for it.
- Luck cannot stop a critical miss on a 1 or make a critical hit. Luck gained from a failed roll cannot be spent on that roll.
- Talents and features change these numbers: Touch of Luck gains 2 and resets to 1d4 + 1. The script must read them from the
  sheet, not hard-code 1 and d4.

**How it is built:** a `luck` track (0 to 5), the `rolled` event (G1), two `rollSpends` (G2), and a short `rules.js` for the gain,
the once-per-turn limit and the d4 reset. A `gainLuck` button (a moment with `scope: actor`) covers rolls made without a DC. The
GM awards Luck from the table.

### Stays text

- Doubling the proficiency bonus on particular checks, unless it fits a skill rank.
- Weapon options, firearms, siege weapons and vehicles.
- Dread and Attitude.
- The Doom pool. It could later be a campaign table, once G3 exists.
- Gods and pantheons.

## 4. The website: a page for game systems

**The problem.** Only the 5E system ships inside the app. Four Degrees and Forged in the Dark are released as separate archives,
and BFRD will be too. The site's install guide mentions them in one section, names only Four Degrees, and sends anyone without a
connection to GitHub Releases. That page is a list of ten files, mostly installers. It is a poor place to meet a game system.

**What we have already.** The app has a "Get more game systems" page that installs a released system in a few clicks. It is the best
route, and the website should lead to it. What is missing is a page that shows which systems exist and lets someone download one.

### The page

- **Address.** `/systems/` is taken by the "Make your own system" guide. Give the plain name to the page more people want:
  `/systems/` becomes **Game systems**, and the guide moves to `/make-a-system/`. Old links may break. The menu gets both.
- **One card per system:** name, one or two plain sentences, what is inside (classes, spells, creatures), languages, licence,
  version and size.
  - 5E: "Included with the app", with no download button.
  - The others: a **Download** button that points straight at the zip file.
- **How to install,** beside the cards:
  1. *In the app (easiest):* open "Get more game systems" and press Install. Link to
     `http://localhost:5080/systems/get`, labelled "if Codex is running on this computer".
  2. *From a file:* download it here, then choose the file on that same page. Say to leave it zipped, since some browsers
     unpack zip files by themselves.
- **Credits.** Each card links the system's licence and shows its attribution. The BFRD card follows the naming rules in section 1.
- **Home page and install guide.** The home page's systems section and the install guide's "More game systems" section link here
  instead of GitHub Releases. The main app downloads already link straight to the files.
- English, Russian and Hebrew, like every other page.

### Where the data comes from

- **Build time, from the latest release.** `build.mjs` reads that release's `systems.json`, the file the app's own list uses, and
  writes the cards with links to `releases/download/<tag>/<file>`. The page then works without JavaScript, as the site promises,
  and shows only systems that are really released.
- **Not from the repo's `system.yaml`,** which can be ahead of the last release.
- **Not from `systems.json` in the visitor's browser.** Release files are probably blocked for scripts on other sites. `site.js`
  already asks GitHub's API for the newest release, so it can also refresh these links when the page is older than the release.
- **More facts in `systems.json`.** Add optional fields: number of entries by type, languages, attribution and licence link.
  `Codex.SystemCheck --pack` can write them all. The app's page can show them too.
- **Words in three languages.** `systems.json` is English only. Short descriptions by system id go in each language's `site.json`.
  A system with none falls back to the English one, so a new system never breaks the build.
- **Offline or pull-request builds.** If the release cannot be read, use a small checked-in sample. The build that publishes the
  site must fail instead of publishing the sample.

### Keeping it current

`pages.yml` runs when `site/` changes, not when a version is released, so the page would show old versions. Rebuild it on a release:
- When a draft is published by hand, a `release: published` workflow starts `pages.yml` on `main`.
- When a tag releases directly, the release is made with the workflow's own token, and GitHub does not start other workflows for
  that. The last step of `release.yml` starts `pages.yml` on `main` itself.
- Starting it on `main` also avoids the Pages environment refusing to deploy from a tag.

### Should the small systems just ship in the app?

The two archives are 0.4 and 0.9 MB beside installers of about 200 MB, so size is no reason to keep them apart. The reason is
withdrawal: a system can be taken down without rebuilding every release (`content/systems/bundled.txt`). That still holds, so BFRD
stays separate. With one-click install in the app and this page, separate costs people little.

## 5. Order of work

Each step is one PR or a few. Steps 1 and 2 do not depend on each other.

| # | Step | Done when |
|---|---|---|
| 1 (done) | **Website page** for the two systems already released, the rebuild on release, and the extra `systems.json` fields | A visitor can download either system without seeing GitHub Releases, and publishing a release updates the page |
| 2 (done) | **BFRD skeleton:** `system.yaml`, `spec.yaml`, `LEGAL.md`, and a few hand-made entries for the two proofs in section 3. Fix the licence line in the audit | `Codex.SystemCheck` passes and both proofs hold, or their fixes are in |
| 3 (done) | **Shared PDF layer** | `degrees --check` finds no difference on both books |
| 4 (done) | **Thin slice:** wizard and fighter with their subclasses, two lineages, two heritages, the three backgrounds, their talents and spells, the conditions, ten creatures. G6 | A level 1 and a level 8 character of each class build with no false warnings, and a fight runs at the table |
| 5 (done) | **Luck:** G1, then G2 | Luck is gained, spent, rerolled and undone at a live table. Hero points still work |
| 6 (done) | **The rest, chapter by chapter:** classes, talents, spells, equipment, magic items, creatures, rules. G4 and G5 where they fit | Counts match the document, and the CI check runs |
| 7 (done) | **Release:** Russian and Hebrew system labels, the card's words, remove from `unreleased.txt` | The app's list and the website both offer BFRD |
| 8 (done) | **G3, advantage and disadvantage**, with its own design | srd5e and BFRD conditions both use it |

**Result (step 4).** `ContentImport bfrd` writes 257 entries: 2 classes, 2 subclasses, 2 lineages, 2 heritages, 3 backgrounds,
30 talents, 2 improvements, 16 conditions, all 188 Arcane spells (38 of them rituals) and 10 creatures. The readers also parse the
document's other spells and creatures (316 and 360) without an error; `BfrdImporter.cs` only selects what to write. Level 1 and
level 8 fighters and wizards build with no warning, and a fight against two goblins and a young black dragon ran at the table.

- *By hand:* `Data/bfrd-overlay.yaml` holds what the text cannot say as data (uses, modifiers, choices). A key that matches nothing
  stops the import, so a new edition cannot drop a rule silently.
- *Creature cards* now show every field a system declares. The SRD's resistances, immunities and gear were missing from them too.

Left for later steps:
- No equipment yet, so a fighter's weapon attacks are rolled by hand.
- Creature Resilience traits, lair actions and regional effects are text.
- The fighter's heroic boon is text, not a choice.
- The spell card says "Level 3" where the document says "3rd circle".

**Result (step 5).** A failed attack or save gives Luck once per turn, 5 resets on a d4, and Touch of Luck and the two Fortitude
talents change that. Luck is added to a roll point by point, or 3 of it rolls again. All of it can be undone.

- *G1:* the `rolled` event has `kind`, `name`, `total`, `natural`, `dc`, `outcome`, `passed`, `again`, `changedThisTurn` and, for a named roll, `inputs`. It is
  not raised for a secret roll or one that was not graded. What it changed is kept on the roll, so a spend on that roll takes it
  back first: the Luck a miss gave cannot pay for undoing that miss. *Once per turn* needs no marker, because it is worked out
  from the rolls of the turn. Without an encounter there are no turns, so every failure counts.
- *G2:* `rollSpends:` replaced `rerolls:`, and Four Degrees' hero points use it.
- *Scripts* can read `sheet.features`, the ids of the entries whose features the sheet has.
- *Creatures* are a sheet kind of their own, because a sheet with no kind counts as a character and would have gained Luck.
- *On the sheet* Luck stands beside the hit points (`layout:` of the character kind), so it shows beside every tab, and on the phone's Vitals tab.

Left out:
- A roll made with advantage cannot be rolled again with Luck, because the app does not know which die would be rolled again. Luck
  can still be added to it.
- Luck cannot be added to a death save, and a hazard's saves do not give any. The Gain Luck button covers the second.
- srd5e still declares no `checkRoll`. Its attacks would need the same rules for a natural 1 and 20 as BFRD's.

**Result (step 6).** All 316 spells, all 360 creatures, the 6 lineages, the 9 heritages, the 16 classes with their 17 subclasses, the equipment (201 entries), the 208 magic items and the rules are in.

- *The import checks itself.* Every spell is listed under each of its sources on pages 176 to 181, and those lists must agree with the spells read.
  Each creature must account for one row of abilities. The first check found that Aid, the very first spell, had been read as the end of Acid Splash.
- *Names.* The document sorts some creatures by family. "Wolf, Dire" is written as Dire Wolf, and "Bat, Swarm of Bats" as Swarm of Bats.
- *Proficiency bonus* comes from the document's table by challenge rating, and the creature's sheet uses it.
- *Resistances* to "bludgeoning, piercing, and slashing damage from nonmagical attacks" are one item. Cut at the commas, the first held for magic too.

- *Natural Adaptation* (beastkin and smallfolk) is a choice on the sheet, and Sturdy and Gnomish count. Climbing, swimming and flying speeds, tools and
  weapon picks, and advantage on particular checks are text.

- *Class options:* the 31 invocations, 14 metamagic options, 14 stratagems, 13 augment effects and 7 witch implements are entries of one type and share
  one list on the sheet. The class table says how many of them a character has.
- *Two sources:* a theurge picks from Arcane and Divine. A bard may take spells and rituals from the other sources, and the document's limit on how many
  is not checked.
- *Domain, oath and similar spells* are granted at the class level of their row. The draconic ones depend on the dragon chosen.
- *Multiclassing:* the document's table has no row for the theurge, the vanguard and the witch, so those three have no prerequisites.
- *Conditional bonuses* are text, as in srd5e: a critical hit with some weapons, speed without armor, auras.
- *Unlimited rage* at level 20 has no counter.
- *The Picks tab* no longer shows a list that may hold nothing and does, in every system.

- *Equipment:* a weapon's entry has the words of its weapon options, and its attack is rolled from the sheet. A blunderbuss rolls no attack, because it asks for
  a save. Siege weapons and vehicles are entries with their stat block as text. Prices of services, food and lodging are rules.
- *Not worked out:* the 10 feet of speed that Cumbersome armor takes from a weak wearer, and the ranged attack of a thrown weapon.

- *Magic items:* three tables are printed on a page of other items, and are put back with their own. "Weapon, +1, +2, or +3" is one entry, as in the document
  and in srd5e, so a magic weapon or armor does not change the numbers of the sheet by itself. The cloak and the ring of protection do.

- *Rules:* one entry for each rule somebody would look up, sorted by the document's chapters. `Chapters` and `Split` in `BfrdImporter.Rules.cs` say where a
  chapter is cut. A heading that means nothing alone says what it belongs to: "Range (Spell)", "Actions (Stat Block)".
- *Hazards:* the 18 curses, diseases, hazards and traps have their checks, saves and damage as data where the table can roll them. The poison needle's damage
  is text, because a save does not change it. The document's severity table guides new ones (`hazards.scaling`).
- *The Library page* showed no text over 160 characters and no check of a hazard, in every system. It does now.
- *Languages:* the document has no list, so the 23 entries are the languages that its heritages, classes and creatures name.

**Result (step 7).** The system has Russian and Hebrew labels (machine drafts), and `bfrd` is out of `unreleased.txt`, so the next release carries
`system-bfrd-1.2.0.zip` and lists it in `systems.json`. The app's list and the website's page both read that file: the card appears once that
release is published, with its words from `site.json`.

**Release trap.** `pack-systems.sh` releases every folder under `content/systems/` that is in neither `bundled.txt` nor
`unreleased.txt`. Step 2 must add `bfrd` to `unreleased.txt` in the same PR that creates the folder, or the next release ships a
half-built system.

**Entry text stays English** in the first release, as in Four Degrees. Translating the packs is separate work.

**Result (step 8).** `amount: advantage` or `disadvantage` works on an attack, a save, a check or initiative. srd5e and BFRD use it for
Blinded, Frightened, Invisible, Poisoned, Prone and Restrained, srd5e also for Grappled and Incapacitated, and BFRD for exhaustion
levels 1 and 3. The design and what it leaves out are in `ROLL_ADVANTAGE_DESIGN.md`. Traits such as "advantage on saves against
poison" are still text, because nothing on the sheet says what a save is against.

## 6. Decisions

**Settled:**
- System first, then content. The old question, whether to build the missing condition before importing, is gone: it exists.
- BFRD is a separate download.
- `rerolls:` is replaced, not kept beside `rollSpends:`.

**Open, with the choice I would make:**
- *Does BFRD wait for G3?* No. Release with those effects as text, as srd5e does today.
- *Does `/systems/` change hands?* Yes. It is the address people will guess for "which systems can I play".
