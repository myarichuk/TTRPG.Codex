# Changes to book entries

A GM can change a creature, spell or item from a content pack for one campaign, see what differs from the book, and undo it.
"Book" here means the pack's entry. The code is `EntryChanges` (`src/Codex.Persistence`, pure), the storage is
`RavenHomebrewRepository`, and everything else reads through `CampaignLibrary`.

## What was decided

- **Creatures in play keep the stat block they were created with**, undo included. New ones get the campaign's current version.
- **A changed spell or item counts for everyone, right away**, also in the middle of a fight.
- Other campaigns on the server, and the Library outside a campaign, keep reading the book.
- Only the GM changes entries. Players see the changed entry and the words "Changed by your GM", not the comparison.

## Storage

One document a campaign, `EntryChanges/{campaignId}`. It holds a `ChangedEntry` for each entry and, in it, one `EntryChange` for each
changed field:

| Field | Meaning |
|---|---|
| `Field` | the property's key, or `@description` / `@tags` |
| `Row` | the row's name in the book, when one row of a list (an action, a trait) was changed; null for the whole field |
| `Was`, `Now` | the book's value when the change was made, and the campaign's; null means "not there" |
| `By`, `At` | who and when, stamped by the repository; a change that stays as it was keeps them |

The values are JSON text, so a number stays a number and nested rows come back as they were, whatever store or export file they went
through. A copy of the whole entry would have been simpler to store, but would hide every later correction of the book.

Rows are matched by `name`. When a list has unnamed or repeated names, or its rows were put in another order, the whole list is one change.

The document travels in the campaign export and the backup, is copied when a campaign is imported as a copy, and is deleted with the
campaign. It is not part of an exported homebrew pack, because a pack holds whole entries: use a homebrew copy for that.

## Reading

`CampaignLibrary` lays the changes over a clone of the book's entry after translating it, in `SearchAsync`, `GetAsync` and `LookupAsync`.
The registry itself is never changed. Three details:

- `ContentEntry.Relaid` lets `ContentRegistry.Localize` lay the changes over again. A sheet holds the English entry and asks for the
  reader's language itself, and a translation replaces whole fields.
- A 5E stat block repeats its numbers in its text. A changed creature leaves that text out and is drawn from its fields (`EntryChanges.Ground`),
  so an old "HP 10" does not stay beside the new value. The Hebrew and Russian
  packs hold a creature's traits and actions only inside that text, so `TranslatedRows` first reads them back out of it, and
  matches each to the book's row by the numbers it prints. The pirate captain and the unicorn stay in English in Russian,
  because their translation has a section the book hasn't. A creature in play is shown the same way
  (`EntryChanges.InLanguage`): its sheet is a copy of the book's English, and what on it still equals the book is shown translated.
  The sheet itself, and the form that edits it, stay as they are stored.
- For a player, the GM's own blocks are taken out of the changed text, as in homebrew.

A search still looks at the book's words, not at the changed text.

Every write raises `HomebrewChanged`. An open table (`CampaignRuntimeManager.RefreshEntriesAsync`) and open character sheets then read their
entries again.

## Changing

"Change in this campaign" opens the homebrew form on the entry. The name, type and picture stay the book's. What is stored is the
difference between the book and the form (`EntryChanges.Between`), compared in the language the form was shown in, so an untouched
translated field is no change. The last step shows the comparison, and points out when the description still says an old value.

A save is refused when someone else changed the entry after the form was opened.

`EntryChanges.CanChange` decides which types can be changed: creatures (`actorBlueprint`), the sheet's inventory types, and spells,
trinkets and runes.

## When the book is updated

`Was` is compared with what the book says now:

- The book did not touch the field: nothing to say, and its other corrections show through.
- The book changed the field too: the campaign's value still counts, and the entry is marked "Book updated". The GM chooses "Keep mine"
  (the change now stands against the new value) or "Use the book's" (an undo).
- The book now says the same: there is no change left to show.
- The entry is in no installed pack: the changes are kept, listed in the Library, and apply again when the pack is back.

## Later

Not built, and each needs its own decision:

1. Creatures remember which entry they came from, with an Update button for long-lived ones.
2. The World Builder proposes changes to book entries, and gives a reason for each changed script.
3. Earlier versions of the campaign's own homebrew, then changes to classes and feats with scripts.
