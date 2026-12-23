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
| `entry` | The Library entries a reference field may hold, as cards; the picked one is described in full, after the properties named in `columns`. `key` is the field. A field the rules leave nothing for (the subclass of a class without any) is left out of the step. |
| `entry-text` | Properties of a picked entry, quoted. `key` is the field, `columns` are the properties. |
| `choices` | The choices that the entries of `keys` leave to the player. Without `keys`: every choice no other step asks for. |
| `history` | The character's history, with the AI's suggestion where there is a model. Only for `creation`: the sheet has a History tab. |
| `fields`, `picks` | As on the sheet; `keys` narrows them to some fields or lists. A list with slots shows only while there is a slot, and offers nothing above the character's level. |
| `attributes` | As on the sheet. `method` is the way the guide builds them (`boosts`): it is set when the guide opens on a level 1 character whose attributes nobody has touched. |
| `skills` | As on the sheet, without the saving throws. |

These read `sheetRules`, so they are for a system without `sheetKinds`, or for a kind that `sheetRules.kinds` names. Every other sheet widget works too; on any
other sheet kind the `features` widget holds the choices. The app adds the review as the last step. Step names and hints are translated under `values` in `system.<locale>.yaml`.

A step of a sheet kind may also have `asks`: what it asks for that no widget knows. Each has a `label` and `left`, a formula over the sheet for how many are still to choose (`"7 - sum(actions, a => min(a.rating, 2))"`). A dot past the starting limit does not
count there, so the guide keeps asking until the dots are placed as the rules have it. The guide opens at the first step that asks for something, or whose `text` fields are all empty.

## Steps from the rules

A system or kind that lists no `creation` gets its steps from `sheetRules`, when those apply to the sheet (`CharacterCreation.Derived`). As with `layout`, a written list replaces them whole.

1. A step for each actor field that holds one entry, the class (`fieldRoles.class`) first: its cards and the choices the entry leaves. A field that waits for another one listed before it (the subclass, or a field whose `constraints` read the other's
   entry) is in that one's step. The step has the field's label and `description`, and its entity type's icon.
2. The attributes, on the `boosts` method where the rules have it.
3. The skills, when the rules train some at the first level (`firstLevel`).
4. The lists, with every choice no step above asks for.
5. The inventory.
6. The story: the fields that hold several entries or a line of text, and the history.

Numbers and dropdowns are left out, as most are worked out or copied from an entry. The rules cannot say which property holds the starting equipment, so a system that wants it quoted writes its steps.
Scripts are not read. A kind without `sheetRules` has nothing that says what is chosen at creation and what is a play-time number, so it needs written steps.

## What is still open

`CharacterCreation.Gaps` (Codex.Rules) reads a step's widgets against the evaluated sheet: an empty `entry` field, choices not made, lists below their
limit, ability points not spent, bonuses and boosts not placed, skills the class still lets the player train at level 1 (`firstLevel`), and entries missing
from a field that says how many it takes (`countFrom`). A step says its gaps; it never blocks the way on. A field with exactly one allowed
entry (the origin feat a background fixes) is filled in when the entry that fixes it is picked. An `entry` that no longer fits (the old class's subclass) is taken off.

## Advice

Someone with an AI model gets **Ask the AI** beside Back and Next in every step. Without a model the button is not there, and nothing else changes.

It opens a short conversation at the guide's foot, so what the answer points at stays in view above it; when none of that is in view, the page scrolls to the first
mark. The conversation stays open from step to step, and each step offers its ready questions until something is asked there. **What fits my idea?** asks who the
player wants to play the first time and keeps it. The AI may ask one short question back.

The marks on the page are one answer's: the latest, or an older one whose number was pressed. They go when the conversation is closed and come back with it.

**The AI never picks.** It answers and points. The model gets the reading tools of `CharacterAssist` (`read_sheet`, `search_library`, `get_entry`) and
`highlight`, and no tool that changes the character, so this does not rest on the prompt.

`highlight` (`CreationAdvisor`) takes up to eight marks. Each is a `place`, an optional `option` or `quote`, and a one-line `reason`:

- A place is a step (`step 3`) or a key the guide lists: a field, a list, a choice, an ability, the inventory or the history. It is the page's `data-rule-key`.
- An option is one of what the rules let the player pick there now (the page's `data-option`).
- A quote is a passage of the picked entry's text, word for word.

A mark that names something that is not there goes back to the model with what to fix, so nobody sees a wrong one. The model never sees selectors or
positions. The tool is kept apart from the page so an MCP server can offer it later.

The answer writes each mark's number (`[1]`); the page makes it a button that goes to the mark and opens its step. `codex.creationMarks` puts the number on the place
and the reason under an option, and gives the control a description for a screen reader. A mark in a step that is not open is on that step's button. Going to a mark
moves the focus and picks nothing. The reason of a pressed mark is written under the answer, and a passage whose entry is no longer picked has no mark. The conversation is not stored; its last six questions go
along with a new one.

The suggested history waits beside the box until the player puts it in, with an undo. On the sheet's History tab the text replaces the box at once.

## The GM's word

What the GM wants for the campaign's characters. It is read without an AI.

- `CampaignDocument.CharacterNote` is a plain text for whoever makes a character, written in Settings and shown at the head of the first step. Players read it, so it holds no secrets.
- `CampaignDocument.EntryWords` holds, by `type/id`, whether an entry is recommended or off limits, with one line on why. The GM sets it on the entry's page in the
  campaign's Library, for the types characters pick (reference fields, lists, the inventory).
- A player character's sheet hands `GmWords` to every picker: cards, lists, choices over entries, dropdowns, classes and level up. Recommended entries come
  first and those off limits last. A player can't pick what is off limits; the GM can. A character who already has it keeps it. An NPC's sheet and the vault have no `GmWords`.
- It guides the pickers and is not a sheet rule: the engine does not check it, so a mark made later never turns a character invalid.
- The AI reads the note and the marks with the sheet. The sheet assistant can't propose or highlight for a player what is off limits, and a character it drafts is not offered it.

## The player's own item

A player can make up an item for their character and ask the GM for it, in the guide's equipment step or on the sheet's inventory. No AI is needed.

- It waits in `ActorDocument.Proposals` (`HomebrewProposal`), beside the sheet and not in it. No rule reads it, so it changes no number, and strict rules don't refuse
  the save over an item the Library lacks. It is stored at once; the page's unsaved edits stay unsaved and can still be saved. Another player is not given it.
- The player says what it is in words and may fill in the type's plain fields. What links to other entries is the GM's to add.
- The GM answers in the campaign's Requests section, where the ideas for the world wait too. **Approve** and **Change and approve** (the homebrew editor) store it as the campaign's published homebrew, with an id
  no item has, and then hand one to the character as the GM's own giving does (`TryMoveItemAsync`). The request goes off the character in that same save.
- **Turn down** leaves it on the character with the GM's reason, until the player changes it and asks again or takes it back.
- The AI is told what waits, so it doesn't count on it.
- A vault character has no GM and so no such button. Only the inventory has it: a feat or a class of one's own is still the GM's to write.

## The player's ideas for the world

Under the history, in the guide's Story step and on the sheet's History tab, a player can offer the GM a person, a faction or a place from their character's life:
a kind, a name and a few sentences. Every system gets it, and no AI is needed.

- It waits in `ActorDocument.WorldIdeas` (`WorldIdea`), stored at once like the item above and shown to its player and the GM only. Nothing of it is in the wiki.
- With an AI provider, **Suggest from my history** brings two or three. The player asks the GM for each, changes it first, or skips it: the AI offers nothing by itself.
  The request holds the sheet, the history and the wiki pages as *this player* reads them (`AiFeatures.WorldIdeasAsync`). The World builder's own tools stay the GM's alone.
- The GM answers in the Requests section. **Approve** opens a short form: the name, kind and text to change, and who may read it: *only the player* (the default) or the whole
  party. It makes a plain wiki page. A person joins the cast, and a place goes on the map, only when the GM does that from the page. With an AI provider the GM can go
  straight on to the World builder with the new page.
- A page that already has the name is pointed out to the GM, and the name must change before the idea is approved. The player is not told, since the page may be hidden.
- *Only the player* is `WikiPageDocument.KnownTo`: the characters whose players may open a page that is not shared with the party. Their player sees it marked "Only you and
  the GM"; the GM can take it back under "Who can read it" in the page's editor. Reads for anyone else, "view as players" included, are as for any GM-only page.
- An approved idea stays on the character as a link to its page. One turned down stays with the GM's reason, as an item does.
- Not in it: classes and feats of one's own, maps, and changes to pages that exist.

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

`srd5e`, `four-degrees`, `bfrd` and `fitd-srd` list their steps. `fitd-srd` has sheet kinds alone: its steps are made of the generic widgets (`text`, `table`, `list`, `link`), and `asks` counts its action dots and special ability.
