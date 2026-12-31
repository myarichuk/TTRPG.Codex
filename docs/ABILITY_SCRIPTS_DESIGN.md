# Scripts on homebrew abilities

A homebrew ability may carry a small JavaScript module in its `script` key: a feature row, an option of its choice, or an entry that is one
feature itself (a feat). How to write one is on the website (`site/src/content/en/guide/scripts.md`). This page is about how it works inside
and why.

## The contract

- The exported names are the declaration: `onDamaged`, `onHealed`, `onTurnStart`, `onTurnEnd`, `onMoment`, `onUsed`. They are read from the
  parsed module (`AbilityScripts.Check`), which is never run for it. Another exported name, a default export and an `import` are refused on save.
- Each is called `(ev, sheet, ctx)` and returns a list of requests: `uses`, `adjust`, `set`, `condition`, `damage`, `heal`, `log`. Unknown
  fields and broken numbers are refused. Hit points move only by `damage` and `heal`, so the damage rules always apply.
- `sheet` is the plain view system scripts get, plus `resources`; `ctx` has `me`, `encounter`, `d(sides)` and `call(name, ...)`.

## The rules it keeps

1. **After the event only.** The system's own handler runs first, then the abilities in the order of the sheet, each seeing what the one
   before changed. A script can't stop or change damage.
2. **No chains.** What a script does never sets off another ability's script.
3. **Its own creature only.** It hears that creature's events and changes nobody else. `onUsed` reaches only the ability that was used.
4. **All or nothing.** The requests of one call are checked and applied as one. An error, or spending more than is left, changes nothing; the
   log and the creature's card (as a problem) name the ability and the line, in at most 200 characters, and the other scripts still run.
5. **One undo.** The event and what the scripts did are one step.
6. **Nothing remembered.** Every call gets a new Jint engine, because a pooled one keeps the module's variables. That costs about 0.04 ms.

## The sandbox

The limits of system scripts (`SystemScripts.CreateEngine`): no .NET access, and limits on time, statements, memory, recursion and regexes.
On top of them: 20,000 characters of source, 50 requests a call, whole numbers up to 1,000,000, log lines cut at 200 characters, and one
second for all the scripts of one event together; those after it are skipped and the log says so.

- The admin's switch (`Codex:Systems:Scripts`) turns homebrew scripts off with the systems' own. The text is kept.
- Only a GM saves homebrew, and an entry with a script is marked in the Library and in the review of requests, where its text can be read.
- A script the world builder writes goes in its own list on the entry (`DraftScript`), never in the fields: `FieldCoercion` drops the key from a
  model's rows. A `scripts` list the model put among the entry's fields is read as that list, not dropped. The game master reads each one beside the script it replaces, and only what they accept (`DraftScript.Accepted`, which they may
  have edited) is saved. A ticked entry whose script was not accepted is saved without it. An edit that is only scripts arrives unticked. An entry
  saved since the proposal is refused by its stamp, and the review says so (`WorldBuilderService.OutdatedAsync`).
- When a model rewrites an entry's features, `AbilityScripts.CarryOver` gives each script to the ability of the same name (then the same `id`) in the
  proposal. A script with nowhere to go leaves the edit unticked, and the review names it and shows its text.

## Where it runs

- `TableScripts` at a live table, for damage, healing, turns, rests, moments and Use. What the scripts said is in the session log and on the
  creature's card (`ActorStateSnapshot.ScriptLines`) until its next change. The table reads the library again when the campaign's homebrew
  changes (`CampaignRuntimeManager.RefreshEntriesAsync`), so a corrected script or a new counter works from the next command on.
- `SheetScriptHost` on the sheet with no live table: rests, moments and Use only.

A campaign condition that has an ending of its own, added by a script (or by a system's handler), is a status at the table with that ending,
as when the GM adds it.

## Writing one

- `ScriptEditor` is a text box that Monaco (`wwwroot/lib/monaco`, vendored) covers on a computer. The box stays the form's field, so phones, which
  Monaco does not support, and a failed load keep working. `AbilityScriptTypings` gives it the names, from the campaign's own system; the world
  builder's `script_guide` tool returns the same text.
- `ScriptCompare` is the same editor with two texts. It is used for a version kept earlier and for one the world builder proposes: the current
  script on the left, the one that would replace it on the right, where it can be edited.
- `ScriptCopy.Keep`, in `TrySaveAsync`, keeps the scripts a save changed or took out: five for an ability, twenty for an entry. Players never get them.

## Trying a script

`ScriptTry` (under the script box, and in `ScriptCompare`) runs the text in the editor before it is saved.

- `ScriptTrial` copies the character and makes a `CampaignRuntime` for it alone, with no repositories, so it has nowhere to write. The event runs by the
  table's own commands: resistances, the system's rule and the log's lines are the table's, not a second version of them.
- `AbilityTrial` is the library with the edited entry in place of the saved one. `CollectFeatures` adds the ability when the character does not have it.
- The ability's counter is full. In a fight the character is the only one in the order, so `ctx.encounter.myTurn` is always true there.
- `IAbilityScriptHost.Answered` tells what a script returned before it is checked. That is how a missing `return` is told from an empty list; the live
  table does not say either.

## Not built

Buttons and offers, effects on others that the GM confirms, scripts on conditions, more events, merging two versions of a script by
itself, and a version number for the contract.
