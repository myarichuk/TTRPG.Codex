---
title: Scripts for homebrew abilities
lead: Let an ability react by itself when its character is hurt, healed, rests or takes a turn.
description: Writing scripts for homebrew abilities in TTRPG.Codex: what a script can listen to, what it can read, what it can change, and examples to copy.
---

## What a script is for {#script-start}

Most abilities need no script. Uses, refills, spending and bonuses are all [fields in the homebrew form](#homebrew-abilities). A script is for the rest: "when you take fire damage", "at the start of your turn", "roll a d6, and on a 1 you fall over".

A script is a few lines of JavaScript that belong to one ability. When something happens to the character who has the ability, the app calls the script, and the script answers with what should change.

Scripts work in the SRD 5.2.1, Black Flag and Four Degrees systems. Only the GM can write or approve homebrew, so only the GM decides which scripts run.

## Add one {#script-add}

1. In the homebrew form, find the ability and open “[[ui:Actor.Grants.Title]]”.
2. Under [[ui:Actor.Script.Title]], press [[ui:Actor.Script.Add]]. It starts with a small script that works, so you can change it instead of writing from nothing.
3. Save. If something is wrong, the message under the box says what, and nothing is saved until it is fixed. If the table is open, the saved script works from the next thing that happens, so you can correct one in the middle of a session.

Under the box you can read what the script listens to. In the Library and in requests, an entry with a script is marked “[[ui:Library.HasScript]]”, and the GM can open the script there and read it.

**On a computer the box is a code editor.** Press Ctrl+Space and it offers the names a script can use, in your game system's own terms: its conditions, damage types and rests. A misspelt name is underlined. Start a new line with `on` to add another function. The line `/** @type {OnDamaged} */` above a function is what tells the editor which names fit inside it; the script works without it. Tab indents, so press Ctrl+M first to leave the editor with Tab. On a phone you get a plain text box, and everything else works the same.

## Try it before you save {#script-try}

Under the box, [[ui:Actor.Script.Try.Title]] runs the script on a copy of a character. Nothing is saved, and nobody at the table sees it.

1. Pick one of your characters, or the sample character.
2. Pick what happens to them: damage of some type, healing, a turn, a rest, or the ability's own button. Only what the script listens to is offered.
3. Press [[ui:Actor.Script.Try.Run]].

You then read what the table's log would say: the dice, what changed, and any mistake in red with its line number. Below it is the list the script returned. If the script returned nothing, the app says so: usually the word `return` is missing. The character doesn't need to have the ability, and all its uses are available. If the character has other abilities with scripts, those answer too, as they would at the table.

You can also do this while you compare versions, and while you review a script the world builder wrote.

![A script in the homebrew form, and what a try of it did to a character.](shot:ability-script)

## Go back to an earlier version {#script-earlier}

Each time a save changes or removes a script, the old one is kept: up to five for each ability. They are under [[ui:Actor.Script.Title]] in the homebrew form. [[ui:Actor.Script.Earlier.Compare]] opens the old version beside the current one with the differences marked. You can take back a single change with its arrow, edit the text, and press [[ui:Actor.Script.Earlier.Restore]]. Then save the entry as usual.

## Three examples {#script-examples}

**When fire hurts you, spend a use and heal by your level.** The ability needs a counter of its own.

```js
export function onDamaged(ev, sheet, ctx) {
  if (ctx.me.uses < 1 || ev.damageType !== "fire") return [];
  return [
    { uses: { by: -1 } },
    { heal: { amount: sheet.values.level } },
    { log: `Drank the flames, ${ctx.me.uses - 1} left` }
  ];
}
```

**At the start of your turn, heal 3 if you are at half your hit points or less.**

```js
export function onTurnStart(ev, sheet, ctx) {
  const hp = sheet.resources.HP;
  if (hp < 1 || hp > sheet.resources.HP_Max / 2) return [];
  return [{ heal: { amount: 3 } }];
}
```

**A button with a risk, and a gift after a long rest.** One script can listen to more than one thing.

```js
export function onUsed(ev, sheet, ctx) {
  const roll = ctx.d(6);
  if (roll === 1) return [{ condition: { add: "Prone" } }, { log: "The spirits laugh" }];
  return [{ heal: { amount: roll + 2 } }];
}

export function onMoment(ev, sheet, ctx) {
  if (ev.name !== "Long Rest") return [];
  return [{ set: { track: "TempHP", to: 5 } }];
}
```

## What it can listen to {#script-events}

The name of each function you export says when it is called:

| Function | When |
| --- | --- |
| `onDamaged` | The character took damage |
| `onHealed` | The character was healed |
| `onTurnStart`, `onTurnEnd` | The character's turn in initiative starts or ends |
| `onMoment` | A rest, or another moment of the game |
| `onUsed` | Someone pressed the button of this ability |

A script hears only what happens to its own character, always after it happened. It can't stop damage or change a roll.

The first thing the function gets, `ev`, says what happened:

- **Damage:** `dealt` is what the character really lost, `damageType` is the type in English, and `wentDown` and `died` are true or false. `critical` and `absorbed` are there too.
- **Healing:** `healed`, and `revived` when it brought the character back from 0.
- **A moment:** `name`. Rests go by their English name, `Short Rest` and `Long Rest`. `dawn` and `initiative` exist in every system. Four Degrees also has `dailyPrep`, `catchBreath` and `sessionStart`.

## What it can read {#script-reads}

The second thing, `sheet`, is the character as it is now:

- `sheet.resources`: hit points, as `HP`, `HP_Max` and `TempHP`. Four Degrees has no `TempHP`, so a script that sets it fails there.
- `sheet.values`: worked-out numbers, such as `level` and `armorClass`.
- `sheet.attributes`, `sheet.tracks`, `sheet.conditions` and `sheet.features`.

The third, `ctx`, is everything around it:

- `ctx.me.uses` and `ctx.me.usesMax`: this ability's own counter.
- `ctx.encounter`: empty outside a fight. In a fight it has `round` and `myTurn`.
- `ctx.d(6)`: rolls a die with the table's dice. The roll shows in the log.

## What it can change {#script-changes}

The script returns a list. An empty list means nothing changes.

| Write | What it does |
| --- | --- |
| `{ uses: { by: -1 } }` | Spends a use of this ability; `by: 1` gives one back |
| `{ heal: { amount: 5 } }` | Heals the character |
| `{ damage: { amount: 3, type: "cold" } }` | Hurts the character, by the usual damage rules |
| `{ condition: { add: "Prone" } }` | Adds a condition; `remove` takes it off |
| `{ adjust: { track: "slots_1", by: -1 } }` | Moves another counter up or down |
| `{ set: { track: "TempHP", to: 5 } }` | Sets a counter to a number |
| `{ log: "Text" }` | Writes a line for the table to read |

Numbers are whole. Hit points change only through `heal` and `damage`. A script changes its own character and nobody else.

## At the table {#script-table}

- **It says what it did.** The character's card and the session log name the ability and what changed.
- **One Undo takes it all back:** the damage, and everything the scripts did because of it.
- **One script never sets off another.** If a script heals the character, no other ability hears about that healing.
- **All or nothing.** If a script makes a mistake or spends more than there is, it changes nothing. The character's card, with a warning sign, and the log say which ability and why, usually with the line number, and the game goes on.
- **Outside a live session,** rests, moments and the ability's button still run scripts from the character sheet. Damage and turns need the live table.

## Is it safe? {#script-safety}

A script can't open files, use the internet, read other characters or see your campaign's notes. It gets a copy of one character and gives back a list, and the app checks each line of that list before it changes anything. A script that runs too long is stopped.

Whoever runs the server can turn all scripts off: untick “[[ui:Admin.Settings.Scripts.Switch]]” in the server settings. The homebrew stays, and its scripts wait.

## Let the world builder write one {#script-ai}

Ask the [world builder](#build) for the ability you want, or for a change to a script you have. It looks up what scripts can do in your game system and adds the script to its proposal.

A script is code, so ticking the entry is not enough. Open the entry, press [[ui:WorldChat.Scripts.Review]], and read the new script beside the one it would replace. Take back the parts you don't want, edit the rest, and press [[ui:WorldChat.Scripts.Accept]]. A script you don't accept is not saved. If the entry was changed after the proposal was made, the review says so, and you ask for the script again.

When the world builder rewrites the abilities of an entry you made, each script stays with the ability of the same name. If an ability with a script is renamed or dropped, the change waits unticked, and the review tells you and shows the script so you can copy it.
