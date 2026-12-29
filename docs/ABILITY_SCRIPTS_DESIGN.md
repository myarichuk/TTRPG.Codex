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
   log names the ability and the line, and the other scripts still run.
5. **One undo.** The event and what the scripts did are one step.
6. **Nothing remembered.** Every call gets a new Jint engine, because a pooled one keeps the module's variables. That costs about 0.04 ms.

## The sandbox

The limits of system scripts (`SystemScripts.CreateEngine`): no .NET access, and limits on time, statements, memory, recursion and regexes.
On top of them: 20,000 characters of source, 50 requests a call, whole numbers up to 1,000,000, log lines cut at 200 characters, and one
second for all the scripts of one event together; those after it are skipped and the log says so.

- The admin's switch (`Codex:Systems:Scripts`) turns homebrew scripts off with the systems' own. The text is kept.
- Only a GM saves homebrew, and an entry with a script is marked in the Library and in the review of requests, where its text can be read.
- The world builder can't propose one: `FieldCoercion` drops the key from a model's rows. When a model
  rewrites an entry's features, `AbilityScripts.CarryOver` gives each script to the ability of the same name (then the same `id`) in the
  proposal. A script with nowhere to go leaves the edit unticked, and the review names it and shows its text.

## Where it runs

- `TableScripts` at a live table, for damage, healing, turns, rests, moments and Use. What the scripts said is in the session log and on the
  creature's card (`ActorStateSnapshot.ScriptLines`) until its next change.
- `SheetScriptHost` on the sheet with no live table: rests, moments and Use only.

A campaign condition that has an ending of its own, added by a script (or by a system's handler), is a status at the table with that ending,
as when the GM adds it.

## Not built

Buttons and offers, effects on others that the GM confirms, scripts on conditions, more events, a real code editor (Monaco), and scripts
written by the AI.
