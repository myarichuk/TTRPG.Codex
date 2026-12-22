# Guided character creation

A new player character can be built step by step instead of on a blank sheet. The guide is one component for every system; which steps there are is data.

## The idea

The guide is a mode of the character sheet, not a second form. Each step holds the sheet's own widgets, bound to the same unsaved sheet state, so a pick
is limited by the same rules, saved by the same command and refused for the same reasons as on the sheet. There is no draft format and nothing to convert:
leaving the guide halfway leaves an ordinary character.

## In `system.yaml`

`creation` is a list of layout sections with a `hint`. A system with `sheetKinds` gives each kind its own `creation`.

```yaml
creation:
  - section: Class
    icon: swords
    hint: What your character does best.
    widgets: [{ widget: entry, key: class }, { widget: choices, keys: [class] }]
```

| Widget | What it shows |
|---|---|
| `entry` | The Library entries a reference field may hold, as cards; the picked one is described in full. `key` is the field. |
| `entry-text` | Properties of a picked entry, quoted. `key` is the field, `columns` are the properties. |
| `choices` | The choices that the entries of `keys` leave to the player. Without `keys`: every choice no other step asks for. |
| `fields`, `picks` | As on the sheet; `keys` narrows them to some fields or lists. |

These read `sheetRules`, so they are for a system without `sheetKinds`. Every other sheet widget works too, in both; on a sheet kind the `features`
widget holds the choices. The app adds the review as the last step. Step names and hints are translated under `values` in `system.<locale>.yaml`.

## What is still open

`CharacterCreation.Gaps` (Codex.Rules) reads a step's widgets against the evaluated sheet: an empty `entry` field, choices not made, lists below their
limit, ability points not spent and background bonuses not placed. A step says its gaps; it never blocks the way on. A field with exactly one allowed
entry (the origin feat a background fixes) is filled in when the entry that fixes it is picked.

## Getting in and out

- The create dialog offers **Build step by step** and **Open a blank sheet** for a player character in a system with steps. An NPC or a system without steps
  has the one Create button.
- The guide is the sheet's address with `#create`. **Show the full sheet** leaves it with everything typed kept, and unsaved.
- **Save and finish** saves; if the save is refused, the guide stays open with the reason.
- The sheet of a level 1 player character with gaps offers to continue at the first step that has one.

## Not in it

- Taking a starting equipment package in one press. The step quotes what the class and background give; the packs hold it as text.
- Building above level 1. Use Level up.

## Systems

`srd5e` has steps. `four-degrees`, `bfrd` and `fitd-srd` are to follow, one pull request each.
