# A companion system for use with Cyberpunk RED: licence, gaps and order of work

Written 2026-12-22 against `main` at `71a616f`. Built so far: G1 and step 1 (`content/systems/street-sheet`). A GM has asked for this system, so it comes before the
other candidates (Draw Steel, Starforged, Cairn, Basic Roleplaying).

**This is not an import.** The game has no open licence. What we may ship is a sheet that does the arithmetic, with short summaries and
page references. The group still needs the rulebook.

## 1. What we may ship

Source: R. Talsorian Games' Homebrew Content Policy, updated 2021-03-22, read 2026-12-22:
https://rtalsoriangames.com/homebrew-content-policy/ (its section "Virtual Tabletops and Apps").

| Allowed | Not allowed |
|---|---|
| Character sheets | The rulebook's text, beyond a summary |
| Generators: characters, Lifepath, encounter tables, Night Markets | Full stat blocks for NPCs, monsters, defenses or hazards, in any form |
| Automated skill checks and damage rolls | Their art, logos, fonts, colours or trade dress |
| Gear, weapon, armor and cyberware numbers filled in on the sheet | The game's name in our title (a descriptive subtitle is fine) |
| | Charging for it |

**Rules for this work**
- **It can be withdrawn.** The policy lets R. Talsorian ask for removal at any time. So the system is never listed in `bundled.txt`: it is
  its own `system-<id>-<version>.zip`, and withdrawing it removes one download. No other system or test may depend on it.
- **Summaries are ours.** At most one line per entry, in our own words, with a page reference. The importer tools are not used, and nobody
  pastes text from the book or from another fan tool.
- **No NPC pack.** The GM makes NPCs with the homebrew form and the action builder. Our fixtures and examples use invented people.
- **The disclaimer** goes in the manifest's `license.attribution`, so About and the Library show it:
  > [Title] is unofficial content provided under the Homebrew Content Policy of R. Talsorian Games and is not approved or endorsed by RTG.
  > This content references materials that are the property of R. Talsorian Games and its licensees.
- **Name.** Our own title, with "for use with Cyberpunk RED" in the description. The title is open (section 5).
- The policy does not mention translations. English first. Ask R. Talsorian before Hebrew and Russian summaries.

This is our reading of the policy, not legal advice.

## 2. What the engine already does

The `street` reference fixture (`tests/Codex.Tests/Fixtures/reference/street`) is our own street-level homebrew with the same shape: no
levels, a trait plus a skill plus a die, armor per location, a wound state and spending points. All its expectations pass. The rules in
the left column are from memory and must be checked against the book before they become data.

| Rule | How |
|---|---|
| Stat + skill + 1d10 against a difficulty | `rolls:` with `add` and `outcomes` |
| A 10 adds another die once, a 1 subtracts one once | `explode` / `implode` with `times: 1` |
| Hit points and the wound threshold from two stats | `values` formulas; no script needed |
| Wound states and their penalties | track `thresholds` + `conditionEffects` |
| Death saves with a growing penalty | a roll-under roll and a track |
| Head and body armor that wears down | one track per location |
| Humanity lowered by cyberware, and Empathy from it | a value over a track, `sum` over a list |
| Skills tied to stats | `keyedLists` |
| Luck points spent on a roll | a track; the spend needs a test (section 3) |

## 3. What is missing

Read from the code on `main`. Each fix is general and names no game.

| Gap | Evidence | Fix |
|---|---|---|
| **G1. The table never says where a hit landed.** | `ApplyDamageCommand.Apply` raises `damage` with amount, critical, source, damage type and nonlethal. The fixture's handler reads `ev.location`, which only its spec supplies | **Built:** `damageLocations` in `system.yaml`. The table's damage input offers them, and `damage` and `damaged` carry the choice as `ev.location`. A system that declares none sees no change |
| **G2. Spending improvement points does nothing in the app.** | The fixture declares `events: advance`, but nothing in `src/` raises that event | A "raise" button on a keyed list's row that raises `advance`. Until then points and levels are edited by hand |
| **G3. Luck added before the roll** | The roll takes the points as an input and its `then` line spends them | **Settled:** works as it is. `luck-is-added-and-spent` in the system's `spec.yaml` proves it |
| **G4. A skill bought per subject has no way in.** | `parameter:` on a keyed entry works in the rules, but the sheet's table has no control that adds a row (`language.french`) | An "add" control under the table. Until then the sheet has one row for each such skill, and two for languages |
| **G5. The table does not show a wound state.** | `Seriously Wounded` comes from a track's `bands`. The sheet page shows it and its penalty counts, but the table's rows and cards list only stored conditions | The table has no library to work an item-based maximum out with, so it needs the sheet's stored answer |
| **G6. The `roll` event is never raised in the app.** | Only a spec raises it. The app raises `rolled` instead, for a graded roll. The Forged in the Dark system's experience for a desperate action still waits for `roll` | Move that system's handler to `rolled`. This system uses the roll's own `then` lines, which do run |

**Stays manual in the first version:** netrunning, vehicles, autofire, critical injury tables and the Night Market generator. The first
two are games of their own. The rest can follow once a group has played with it.

## 4. Order of work

Each step is one pull request that leaves `main` shippable.

1. **Skeleton.** `content/systems/<id>/` with stats, skills, hit points, armor, humanity, wound states, checks and death saves, and a
   `spec.yaml` with invented characters. Listed in `unreleased.txt`. This also settles G3. **Built** as `street-sheet`. Its
   numbers were written from memory: each one to compare with the book is marked `CHECK` in `system.yaml`.
2. **Hit locations at the table (G1),** used by the `street` fixture as well.
3. **Gear.** Weapons, armor and cyberware with numbers, one-line summaries and page references. Needs the book.
4. **Roles and the character form.** The ten roles, each with its ability as a rank and a summary.
5. **A trial session with the GM who asked,** at a real table. What annoys them decides the next step.
6. **Raising skills (G2)** and Lifepath.
7. **Release.** Remove it from `unreleased.txt` and add it to the website with the disclaimer, in the same pull request.

Steps 1 and 2 need no text from the book, only its numbers checked.

## 5. Open questions

- **Who has the rulebook?** Steps 3 and 4 are typed in from it by someone who owns it.
- **Title.** Working title: "Street Sheet", described as "an unofficial character companion for use with Cyberpunk RED".
- **What the GM does most at the table.** If it is netrunning, the order above is wrong.
