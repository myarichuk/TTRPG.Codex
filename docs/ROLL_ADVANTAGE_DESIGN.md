# Advantage and disadvantage as data

Status: built 2026-12-23. Step 8 (G3) of `BFRD_IMPORT_PLAN.md`. It extends `ROLL_BONUSES_DESIGN.md`: a modifier could add a number
or dice to a roll, and nothing could say "roll twice", so most conditions of 5E-shaped systems were text.

## Data

The word goes where the number or the dice go. No new key:

```yaml
conditionEffects:
  Poisoned:
    modifiers:
      - { target: attack,     amount: disadvantage }
      - { target: check,      amount: disadvantage }
      - { target: initiative, amount: disadvantage }
  Exhaustion:                    # Black Flag: by level
    modifiers:
      - { target: attack, amount: disadvantage, when: "value >= 3" }
  Grappled:                      # only the player knows when: a tick box
    modifiers: [{ target: attack, amount: disadvantage, optIn: { label: Target is not the grappler } }]
```

It works wherever a modifier does: conditions, spell effects, a campaign's own conditions, and the features of classes, species, feats and
homebrew. `when` and `optIn` mean what they always mean.

**Targets.** An attack, a save or a check, as wide or as narrow as `ROLL_BONUSES_DESIGN.md` names them, and the derived value
`dice.initiativeBonus` names. On that last one the word is for the initiative roll and never touches the number. Anywhere else (damage, speed,
armor class), and in a system whose `dice.check` is not one die, the loader reports an error.

**Initiative is written on its own**, even where the book calls it an ability check. A system decides whether a check's modifiers reach it.

## The rule

- Any advantage with any disadvantage is a normal roll, however many there are of each. Two of one kind are still one.
- `1d20` becomes `adv` or `dis`; another check die becomes `2dNkh1` or `2dNkl1`. Everything added to the roll stays.
- `RollEdges` holds all of this; the sheet, the table card, initiative and `CheckService` call it, so they agree.

## Who decides

| Choice in "Roll with" | What it does |
|---|---|
| As the sheet says (Normal, when the sheet says nothing) | what the conditions and features come to |
| Advantage, Disadvantage | counts as one more, so it can cancel what the sheet gives |
| One die, whatever the sheet says | ignores the sheet: the frightening creature is out of sight |

- The sheet and the table card list what holds, by roll and with who gives it, before anything is rolled. The list describes the select for a
  screen reader.
- The roll's label says why: `Attack (+1d4 Bless; disadvantage: Poisoned, Prone)`. Both sides are named when they cancel.
- The table card has the select too. The GM uses it for what a target's condition does to an attack.
- A creature's printed attacks take the conditions as well. They had taken none, so Bless and Exhaustion now count there too.
- For a hazard's check, dice the GM picked stand as they are.

## Not in this design

- **Rolls against a creature** (an attack on someone Prone, Blinded or Paralyzed). The table does not know an attack's target. Until it does, the
  GM chooses it on the card.
- **A save that fails by itself** (Paralyzed, Stunned, Unconscious) and "can't act".
- **Death saves and a hazard's own attack rolls.**
- **Stealth in heavy armor** stays a warning, and traits such as Keen Senses or a dwarf's poison resistance are still text. The engine can hold the
  traits now; writing them is content work.
- **Rolling again** a roll with two dice (3 Luck). The app does not know which die would be rolled again, and more rolls have two dice now.
