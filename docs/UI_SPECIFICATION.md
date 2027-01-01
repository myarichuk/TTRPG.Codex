# UI specification

The web UI is a Blazor Server app with a token-based stylesheet (`src/Codex.Web/wwwroot/app.css`)
over a vendored Bootstrap. The look is dark stone, leather and brass; dark is the default whatever
the OS prefers, and the opt-in light theme, *parchment*, is toggled from the header. Every colour
pair meets WCAG AA. Nothing loads from the internet at runtime, fonts included.

## Principles

1. **Plain words.** Sign in, Password, Delete campaign. No flavour copy on controls.
2. **Every control is named.** Labels (or `aria-label`) on every input, select, textarea and
   icon button; routed sections use `aria-current`; status messages are a `role="status"` live
   region; confirmations use the native `<dialog>`; `prefers-reduced-motion` is honoured.
3. **One place per thing.** One campaign list, one campaign workspace, one Library.
4. **Deep links everywhere.** Sections, Library entries, sheets and sessions are URLs.
5. **Motion explains, never decorates.** Panels and rows rise in when they appear, the current
   turn pulses, hit-point bars slide and change colour, dialogs scale in. Every animation is under
   half a second, eased out, triggered by the element entering the DOM (no JavaScript timers), and
   switched off under `prefers-reduced-motion`.
   One exception, asked for by the project's owner: the *ritual circle* glowing behind the campaign list (`RitualCircle`,
   `lib/ritual/ritual.js`), with a slow light, flickering glyphs and small lightning. It keeps to these rules: only on a page
   with room to spare, never at the table; a button on the page puts it away, remembered per browser; still under
   `prefers-reduced-motion`, asleep in a background tab, fewer moving parts on a phone; only opacity and transform animate, and
   never a second animation on an element that already has one (it moves the first off the compositor for good); words that lie
   on the page keep a dark (or parchment) halo.

## Shell

- **Header**: leather with a brass rule, sticky. Brand, top-level nav (Campaigns, Library, About),
  theme toggle, user chip, sign out. Nav labels hide below 720px.
- **Campaign workspace** (`/campaigns/{id}/...`): a sticky side rail on wide screens holding the
  campaign name on a strip of its cover and the section links in four groups (Play, World, Publish,
  Reference), kept close enough that the campaign book is in sight on a 900px high window; the
  system, the reader's role and the tagline are on the overview; a "Live" badge appears on
  Table while the runtime is running. Below 992px the rail becomes a horizontal, scroll-snapping
  strip that sticks under the header; the content stacks beneath it.
- **Fluid width**: the page fills the window (`--content-max` is 2560px, only an ultra-wide screen gets
  margins); the gutter and the rail (`--rail-w`) scale with the viewport. Layout inside the workspace
  responds to the space it actually gets, not the window: `.ws-main` is the `main` size container, so
  Bootstrap `col-lg-*` splits stack below ~50rem (an even 6/6 pair below ~38rem), whatever the rail
  or the notes drawer took. Running text keeps a readable measure instead (`.wiki-body` 75ch,
  subtitles 60ch).
- **Phone tab bar**: the GM has Table, Sessions, Cast and Wiki; a player has Table, My sheet, Sessions and
  Journal, and everything else is under More. "My sheet" is the player's one character, in the side rail as
  well; with none yet, or with several, that place is Cast.
- **Invite link**: when it names this very computer (`InviteLinks.OnlyHere`), a warning under it says players
  cannot open it and which launcher switch to turn on.
- **Notes at the table**: on a phone the notes drawer's tab is the tab bar's last button, so it lies
  over nothing on the page; on wider screens it hangs at the page's edge.
- **Fitted type**: below 992px the campaign name shrinks so its longest word stays on one line
  (`--title-fit` from the page, sized in `cqi`), and beside the page it takes two lines at most; ability plates are one row whenever each gets ~4.6rem,
  else two even rows (`--attr-wrap`), and their numbers scale with the panel.
- **Loading**: skeleton rows (`LoadingSkeleton`) rather than spinners, so layout doesn't jump.
- **Sign in / Register** render as static server pages (`[ExcludeFromInteractiveRouting]`) so the
  form always posts with the antiforgery token and an `HttpContext`, no matter how slowly the user
  types.

## Tokens

Colours (`--bg` stone; `--surface`, `--surface-2/3` leather; `--text`, `--text-2/3` bone;
`--accent` brass and `--accent-2` bone; `--arcane` verdigris for magic and the AI helpers;
`--danger`, `--success`, `--warning`; `--hp`, `--hp-mid`, `--hp-high`, `--hp-track` blood), borders
(`--rule`, a dark line, for dividers and for the edge of panels and cards; `--border`, dim brass, for buttons, menus and
portraits; `--field-line` for what you type in or tick; `--border-strong`, bright brass, for dialogs, hover and the row
whose turn it is; `--frame` the inner dark line that completes a two-tone border), radii (`--radius-sm/md/lg/xl`, 2 to 4px),
shadows (`--shadow-1/2/3`), type (`--font-display`, `--font-body`), motion (`--ease-out`,
`--ease-spring`, `--dur-fast`, `--dur`, `--dur-slow`) and layout (`--header-h`, `--content-max`,
`--gutter`) all live on `:root`, which is the dark theme. Parchment overrides them under
`:root[data-theme="light"]`; the inline script in `App.razor` applies the saved choice before first
paint and falls back to dark. There are no gradients, blurs or `backdrop-filter` anywhere in the
stylesheet except the scrims that fade a cover image into its card, the loading-skeleton shimmer, the
pictures of things in the game (`.emblem`, `.avatar-emblem`), whose colours are the same in both themes, and `.parchment`.

### Type

Two OFL typefaces, self-hosted under `wwwroot/fonts` and recorded in `LEGAL.md`: **Cinzel**
(engraved Roman capitals; its lower case is true small capitals) for `h1`-`h3`, `.brand`,
`.attr-mod` and the `.stat-numeral` HP/AC figures, set with positive tracking; **Alegreya Sans** for
everything else. Labels (field-group legends, table heads, the side-rail group names, ability names,
feature levels, the type line above a Library entry) share one style, `.label-caps`: body face,
bold, `font-variant-caps: all-small-caps`, 0.08em tracking, `--text-3`. Do not add new uppercase
eyebrows or inline `letter-spacing`.

### Contrast

Checked with the WCAG relative-luminance formula; text needs 4.5:1 and borders of controls, focus
rings and the HP bar's fill against its track need 3:1.

| Pair | Need | Dark | Parchment |
|---|---|---|---|
| `--text` on `--surface` | 4.5 | 14.9 | 13.7 |
| `--text` on `--bg` | 4.5 | 15.9 | 11.7 |
| `--text-2` on `--surface-2` | 4.5 | 9.8 | 8.0 |
| `--text-3` on `--surface-2` (muted text, placeholders) | 4.5 | 6.3 | 5.5 |
| `--text-3` on `--surface-3` | 4.5 | 5.6 | 4.7 |
| `--accent` on `--surface` (links, labels) | 4.5 | 8.4 | 6.4 |
| `--accent-hover` on `--surface` | 4.5 | 10.7 | 8.9 |
| `--on-accent` on `--accent` (primary buttons, active chips) | 4.5 | 8.5 | 6.9 |
| `--on-accent` on `--accent-hover` | 4.5 | 10.8 | 9.5 |
| `--arcane` on `--surface` / `--bg` | 4.5 | 8.5 / 9.1 | 5.9 / 5.0 |
| `--danger` on its tint over `--surface-2` | 4.5 | 5.5 | 4.6 |
| `--success` on its tint over `--surface-2` | 4.5 | 7.1 | 4.8 |
| `--warning` on its tint over `--surface-2` | 4.5 | 6.8 | 4.5 |
| `--border-strong` on `--surface` / `--bg` | 3 | 4.8 / 5.1 | 4.9 / 4.2 |
| `--field-line` on `--surface` / `--bg` | 3 | 3.6 / 3.8 | 3.9 / 3.4 |
| `--hp-high` / `--hp` fill on `--hp-track` | 3 | 3.3 / 4.6 | 4.2 / 3.3 |

## Screens

| Route | What |
|---|---|
| `/` | The campaigns you own or play in, as cards with cover art. New campaign dialog (name, system, description), which lists by name the systems the server could still install. |
| `/campaigns/{id}` | Overview, in this order: the running table or the next planned session; the story in the bronze frame (the last session's recap and the open quests, without the GM's secret blocks for the GM too, `WikiPageDocument.QuestDone`); the party's portraits; pages changed lately; the description last. Beside them the campaign book with its PDF (GM only), members, invite link. |
| `/campaigns/{id}/book/{gm\|party}[/{chapter}]` | The campaign book, GM only. It opens on the finished pages; Edit, or an address with a chapter, opens the editor (`BOOK_EXPORT.md` 49 and 54). |
| `/campaigns/{id}/cast` | Player characters, NPCs and monsters with portraits. Players create (step by step where the system lists the steps, with the GM's note and what they recommend or put off limits, on a blank sheet, or from an AI concept), edit and retire their own character; the GM reveals/hides and deletes anything. |
| `/campaigns/{id}/cast/party[/{actorId}]` | GM: the party, to build the world around. A card per player character: who plays them, class and level, best attributes and skills, their history, the wiki pages that mention them (or that none does yet) and their player's waiting ideas. *Write a page* (`/cast/party/{actorId}`) opens the wiki editor beside the cards, with the character mentioned and their card first; *Mention* on any card puts that character in at the caret, and saving goes back to the cards. The two fill the screen and each scrolls by itself. Where the section is narrower than 52rem the page and the cards show one at a time, picked from tabs; with a text model set up, the world builder starts from the party or from one character. A player gets the cast. |
| `/campaigns/{id}/bestiary` | GM: a shortlist of Library creatures for upcoming encounters (note, count, "to cast"), plus monsters in play. Players: the creatures they have met. |
| `/campaigns/{id}/world` | Regions (each with a type: realm, wilderness, city, dungeon, vessel, plane) and the places inside them, nested to any depth: area › settlement › district › site › section › room › feature. A feature (a chest, a safe behind a false wall, a mimic) carries GM-only notes on its lock, trap, hiding place, contents and creature. Reveal to party, add places from setting packs. |
| `/campaigns/{id}/items` | Handing items over. GM: give from the Library to any character, or move items between any characters. Player: hand what their own character carries to another player's character. The receiver gets the item unequipped, and its player reads what came on every campaign page (`ActorNewsBanner`, `ActorDocument.News`) until they press Got it (the same place tells a player on another page that the GM is showing something). The party's stash (`CampaignObjectsDocument.Stash`) holds items and coins: the GM fills it, a player takes from it for their own character and puts things back. In a system whose sheets count coins (`sheetRules.inventory.coins`), coins are handed over like items and the GM shares a sum among the party; what does not divide goes to the stash. |
| `/campaigns/{id}/requests` | GM: what players made up and ask for, in one place: ideas for the world (approved into a wiki page for that player or the whole party) and items (approve, change and approve). Either can be turned down with a reason. A count beside the section says how many wait. |
| `/campaigns/{id}/wiki[/{slug}[/edit]]` | The world wiki: GM-written pages linked with `[[Page title]]`, each GM-only, known to the players of some characters (an approved idea of theirs), or shared with the party (a player never sees the title of a page they may not open: such a link shows only its own `|shown` words, or nothing; `WikiText.ForReader`); backlinks; player notes per page; "Expand with AI". |
| `/campaigns/{id}/build[?chat={id}]` | GM: the world builder (docs/WORLD_BUILDER.md). A workbench filling the screen under the header: the GM's named chats, the conversation (each tool call the AI made, with its arguments, result and timing, and raw JSON on request), and the proposal to review entry by entry and apply. The chats fold into a drawer when the workbench is narrower than 1280px; under 760px one pane shows at a time, picked from tabs. Laid out by container queries on the workbench, not the viewport. |
| `/campaigns/{id}/lore` | Facts with visibility: GM only, revealed to a character, or the whole party. |
| `/campaigns/{id}/sessions` | Planned, live and completed sessions. |
| `/campaigns/{id}/sessions/{sid}` | Player recap and GM-only summary (both with AI drafts), table notes (private or party), the reader's private journal for the session, event log. |
| `/campaigns/{id}/journal` | The reader's private notebook for the campaign: one entry per session plus free entries. Never visible to anyone else, the GM included. |
| `/campaigns/{id}/table` | The live table: initiative, hit points, conditions, dice, quick notes, quick-add creatures. The GM holds up a picture of the campaign, one from their device, or a letter for everyone (`ShowPanel`, `CampaignObjectsDocument.Shown`, served to members at `/media/campaigns/{id}/shown` only while it is held up), and the map of the place the fight is in opens from here. |
| `/campaigns/{id}/library[/{type}[/{entry}]]` | Reference content for the system plus homebrew; the GM authors homebrew, clones a pack entry as a variant, imports homebrew from other campaigns they run, and exports it as a pack, all of it or only what carries chosen tags. On a wide screen the open entry stays in view beside the list; opening or closing one changes neither the list's filter nor where it is scrolled. A player's list holds only entries they may open. An open creature offers the GM Add to cast (a generic copy) and Add as a named NPC, which asks for a name, adds a hidden NPC with the creature's stat block and opens its sheet. |
| `/campaigns/{id}/settings` | Name, system, cover art, active packs, members and roles, invite link, backup, delete. |
| `/campaigns/{id}/actors/{aid}` | The character sheet, rendered from the system's `system.yaml`; portrait, history (AI rewrite), GM notes (GM only, AI draft), level-up advice. `#create` opens a player character in the guided creation (docs/CHARACTER_CREATION_DESIGN.md); a class or a people wears its picture and one plain sentence there (`GameArt`), and a step is ticked only when something is in it. |
| `/settings/ai` | The reader's AI providers: presets (OpenRouter first), key, model; test connection; which one is the default. |
| `/library[/{system}[/{type}[/{entry}]]]` | Read-only browser across loaded systems. |
| `/about` | Loaded systems and packs with their licence attribution; content load warnings. |
| `/login`, `/register`, `/campaigns/join/{code}` | Authentication and invites. |

## Components and frames

Controls are owned by the app, not Bootstrap. Every page uses these; Bootstrap's grid, spacing and `input-group` utilities remain, but no `btn`, `btn-*`, `form-control`, `form-select`, `form-check` or `form-label` classes are left (`OwnedControlsTests` fails on a new one). The icon buttons in the header (theme, sign out) have their own styles. The reconnect dialog works without a circuit, so it uses the `cx-btn` classes on plain buttons. A button-shaped link is `<a class="cx-btn cx-plaque">` (or `cx-etched`, `cx-sm`).

| Component | Use |
|---|---|
| `CodexButton` | One button. `Variant` is `Plaque` (brass call to action), `Etched` (default), `Blood` (destructive), `Rune` (icon alone: pass `Label`, it becomes the accessible name) or `Link` (reads as a link, for a sentence or a dense row; at least 24px high). `Small` for dense rows, `Class="cx-arcane"` for the AI helpers. Extra attributes (`data-testid`, `aria-*`, `title`) go to the `<button>`. Normal height is 44px, small 38px. |
| Text fields | Plain markup, no component: `label.field-label` with `for`, then `input.field-input` or `select.field-select` (add `field-sm` for compact), then an optional `.field-hint` named by the control's `aria-describedby`. |
| `CodexCheck` | A checkbox with its label. Plain markup can use `div.field-check` with `input.field-box`. |

Frames: a panel, a card and a list row have a quiet `--rule` edge and no title band. The two-tone brass border with corner fittings belongs to `dialog.codex-dialog` alone (one masked `::before` layer built from `--corner-tl/tr/br/bl`, coloured by `--border-strong`), and to the campaign book, which has its own themes. `.pill` is a chamfered plaque without an outline. `.divider-orn` is the ornamental rule.

Gold: aim for one gold (`Plaque`) button in view, the thing to do next: *Next turn* while a fight runs, *Save changes* once something changed. Everything beside it is `Etched`. Besides that, gold marks where you are (the open section, the selected tab, whose turn it is). The sparkles icon means an AI helper and nothing else; a system's picks use `bookmark` and `star`.

Words: a page has a subtitle only when it says something the title and the page do not. An empty state is an icon, one line and the action, with no frame of its own.

Tooltips: there is one, `.tip` in `app-startup.js`, and markup asks for it with a plain `title`. A mouse opens it after a moment, keyboard focus opens it, a long press opens it on a touch screen, and Escape or scrolling closes it. While it shows, the `title` is put away so that the browser's own never appears beside it. It lives in the top layer, so a dialog does not cover it, and it is `aria-hidden`, because a screen reader already reads the `title`. An icon-only button still needs its `aria-label`.
A number that was worked out goes in `NumberTip`: a button whose tooltip also opens on a tap (`data-explains`). `NumberWords` words it: what the number is (the system's `description` of a derived value), the formula with this sheet's numbers in it, and a line per feature that changed it. With nothing to say it is plain text, not a button.

## The sheet

A sticky plate sits under the header: portrait, name, kind, class-and-level and species plaques, then a stat strip (hit points with bar, AC on a shield, then each derived number such as proficiency bonus and initiative, and speed). The plate also holds Save, with a count of unsaved changes next to it; it turns gold only when there is something to save. Every number in the strip that was worked out says how in its tooltip. On a phone the stat strip is one row that scrolls sideways, hit points and AC first. Below the plate come the tabs: Attributes (attributes, skills, sheet fields, classes, linked Library entries), Picks, Inventory, History, and GM notes (the GM only). The "From the Library" list sits at the foot of Attributes. A tab appears only when the system or the viewer has something to put in it. The tabs are a navigation of buttons (`aria-current="page"`), not an ARIA tablist, so they are reached with Tab and activated with Enter or Space. Hit points, armor class, slots, level-up and visibility stay in the right column on every tab.

Under the numbers the plate has one status line, shown only when it has something to say. Broken rules and warnings are each a pill with a count that opens the list over the page; a message has a Show link when the sheet can bring up the place that fixes it, and a refused strict save opens the list of broken rules by itself. Next come the condition chips and, for the GM off a live table, Add condition, which opens the form. The roll choice sits at the far end, and the latest roll under the line. The camera on the portrait opens a menu with upload, draw with AI and remove. A new thing that needs a word on every tab goes in this line as a pill, not as a panel above the tabs.

The layout's aside sections (hit points, armor class, actions, features) are a column beside the tabs, with the AI change panel and the GM's visibility panel under them. Where the columns stack, that column is the Vitals tab instead: the first one, and open when the sheet opens (a creature's sheet opens on Stat block for the GM). The stylesheet decides which (`.tab-vitals`), with the grid's own breakpoints; a system whose layout has nothing aside gets no such tab.

A creature's sheet (scores "As printed", no class) opens on a GM-only Stat block tab instead: the printed card, and Edit stat block for the form behind it. It hides classes, picks with nothing in them and level-up. Its proficiency bonus, saves and skills are the printed ones; a skill the block does not print falls back to the ability modifier. The table's card for the GM reads the same stat block off the creature's own sheet, so an edited or homebrew creature shows its own actions. Under each action sits one button per roll its text prints (`PrintedRolls`: attack, each damage, recharge); the text is the only copy of those numbers. The Library's card has no such buttons, since a roll there has nowhere to go.

Build an action (`ActionBuilder`, on the Stat block tab and on the homebrew editor's Traits and actions step) is a three-step dialog: the kind (attack, saving throw, Library spell, text), the numbers, then name, list and limit with a preview. It works out the attack bonus and DC from the scores, and writes stat block text that `PrintedRolls` reads back (`ActionDraft`). The AI box fills in the same steps from a description and never sets the bonus or the DC; nothing is added until the GM presses Add to the stat block. Each step moves the focus to its heading.

Ability plates show the modifier large and the score in a medallion; with the point-buy or standard-array method the medallion is the input.

## Quick lookup

`QuickLookup`, on every campaign page for every role: a Library search in a dialog over the page, opened by a `data-lookup-open` button or Ctrl/Cmd+K. The browser opens it (app-startup.js), so letters typed right after the shortcut land in it. Up to eight results; the arrow keys walk them, Enter in the box opens the first, and an entry opens inside the dialog. It searches through `CampaignLibrary.SearchAsync`, so a player is never offered what the Library would not open for them. The box carries no `value`: written back from the server it dropped letters of fast typing.

A reader with a text model also gets "Ask the AI" under the results (`RulesAdvisor`): one question, no conversation, two tools that read (`search_library`, `get_entry`) with the reader's own access. The answer lists the entries `get_entry` handed out, which is what was read and not what the model says it read; when it read none, the box says to check the answer. Typing other words, or Stop, ends the call.

## The table

A player's own characters come first, as full cards above the order, so on a phone their hit points and
actions are on the first screen. The GM's page opens on the order; every other card sits below it.

The order is a row of portraits (`.order-row`), the one who acts larger and ringed in gold; the one the GM is changing opens to the full width with its
commands. Those show damage and healing, with conditions and the rest under two folds. In a fight the GM's page keeps only the acting creature's card open;
a card someone opened or closed stays that way. A card is framed in bronze (`.parchment`): brown leather in the dark theme, parchment in the light one, so nothing glares on a dark page. It lists, top down: what the
character does (a system's own rolls and tracks, else attacks and spells with their pictures), slots, counters, saving throws, what is equipped. A system with
`sheetKinds` and no `sheetRules` shows the rolls and tracks of the sections that hold a roll or a track that does something when it fills; `ChangeTrackCommand`
changes them on the live sheet. The campaign's cover, darkened, is the page's background here.

Above the order, a sticky banner names whose turn it is (and "Turn n of m"). Access keys, named in each control's tooltip: T for Next turn, R for the dice box, F for the creature search, N for notes (access keys, not bare letters, so typing never triggers them). A complex hazard's row says "Hazard" instead of hit points. Starting an encounter offers one button that rolls for the whole party. Ending the encounter closes an open improvised move and drops a waiting challenge roll. A player asked to roll a challenge may type the face of a real die (the app adds the bonus and the log says the die was real), and the GM may hide the number to reach. A creature quick-added, or a prepared encounter started from its editor, while a fight is on joins the order at once. The amount in the command panel goes back to 0 once it is applied, so "+5" never adds to the last blow. Under a damage roll with a save, the GM can roll the creatures' saves alone and pick each character's part by hand. On a phone a player sees their own card, then the dice, then the order, and creatures in the order are not listed a second time as cards. Each tile is a token (portrait, symbol or initials, ringed in the colour of the kind: brass for characters, verdigris for NPCs, blood for monsters), the name, an initiative plaque, state badges with the hit points among them, an HP bar (the numbers are on the badge only), and a strip of condition chips (icon, name, rounds left, and a remove button for the GM). Players see the bar only for characters they can see exactly; hostiles keep the coarse band text.

**Improvise** (GM only, in every system) is the way in for a move no rule covers; there are no buttons for particular moves. One press opens the move, and whatever the table does until "Done" belongs to it, in any order. `StoryPanel`,
above the order, is seen by everyone: the lines so far (redacted for each viewer), and one form that takes words, dice to roll, or the total from real dice. A player speaks for their own characters only. The GM also gets
"Change…", which opens the very `TableCommandPanel` of the order for anyone at the table (without the turn row for someone not in it). That panel has the creature's equipment too (`ItemKnobs`, `ChangeItemCommand`), wherever it is open.
Each thing is applied and logged at once; its log lines carry the move's id (`SessionEvent.StoryId`) and the session page tells them as one entry. Closing the move leaves every creature it changed with one undo point
(`CampaignRuntime.CloseStory`), which `UndoStoryCommand` takes back together or not at all; while it is open, undo goes back change by change. "Next turn" closes it unless the GM ticked otherwise, and "Done" is the gold button while it is open.
The open move lives in the table's memory: after a server restart its lines stay in the log as one entry without a name. Its undo covers creatures, not clocks, notes, or who was added to the table.

**Challenge** (GM only, in systems with `sheetRules.skills`) is the same kind of move with its rolls and results set up first (it was called Improvise until 2026-12-24, and the log still stores that as its event type). `ChallengePanel` opens inside the order's panel: who tries it,
up to four checks in a row, each against a number or against each target's own roll, what it does to every target, and what a failure does to the one who tried. The GM asks the character's player for the roll or
makes it; `ChallengePrompt`, a strip above the page, shows only the GM and that player what is asked and what came of it. `ChallengeCommand` makes it one line in the log and one undo point per creature,
which `UndoChallengeCommand` takes back together or not at all. The player makes the rolls of a row one press at a time, the first miss ends the move, and the log waits for the end. A challenge can be prepared in an encounter plan (`PreparedEncounterDocument.Challenges`, docs/ENCOUNTER_BUILDER_DESIGN.md 22): `PreparedChallenges` offers them above the form, and a tap fills it in.
The system's `dice.checkRoll` judges each roll:
every outcome a check can reach besides success and failure has a folded section of its own in the form (`ActorChecks.OtherOutcomes`), and left empty it works or fails as usual, with
`dice.criticalDamage` on one marked critical. The request lives in the table's memory, so a restarted server forgets it. A condition can carry the check that ends it
(`ActiveEffect.Escape`); its chip then has a Break free button for the GM and the owner. The table has no positions: "dragged away" is the reason on a condition.

## Dice

`DiceResult` draws one roll: what it was for, each die as a face (dropped dice dashed and struck
through), the modifier, and the total in display type. A natural 20 or 1 on a single d20 is marked in
words for screen readers as well as colour. The table's roll log uses the compact form.

The sheet has roll buttons beside each ability, save, skill and spell attack. The plate's status line
holds the Normal / Advantage / Disadvantage choice, what a check is against where the system has one,
and the bonuses the player can tick. The latest roll shows once, in the sticky plate, so it stays in
view while scrolling, with its rerolls. During a live session the roll goes into the table's shared
log under the character; with no session it is rolled and shown to that user only, and the plate says
so.

## Game icons

`Emblem` draws the picture of a Library entry on its own colour: a class or subclass on a shield, a creature, people or item on
a tile. `GameArt.cs` picks the symbol by id, then by category or creature type; the files are in `wwwroot/lib/game-icons`, each
with its author in the `LICENSE` there. Pictures belong on the screens people play on; settings and admin pages stay plain.

`DomainIcon` draws the game's own concepts: conditions, damage types, schools of magic, item
categories, creature types, kinds of content (class, species, spell, ...), roles and actor kinds. The
glyphs are drawn for this app on a 24-unit grid; Lucide stays for interface chrome only. Three sizes:
small 16, medium 22, large 32. An unknown key gets a heraldic placeholder (a shield with its initial)
rather than nothing. The Library shows an entry's kind by its glyph, in words when all kinds are listed, and a second glyph for a spell's
school, a monster's creature type or an item's category (`DomainIconMap`; the Library's lists use `Emblem` for the last two); condition chips on the
table use the condition glyphs. Icons are decorative; the words always carry the meaning.

## Library cards

An entry with structured properties is drawn as a reference card (`EntryDetail` picks one, else falls
back to the generic property list): `MonsterCard` is a stat block (type line, red rule, AC / HP /
Speed, the six scores with modifiers, saves, skills and senses, then banded Traits, Actions, Bonus
Actions, Reactions and Legendary Actions); `SpellCard` has school and level on the header strip, a
grid of casting time, range, components and duration, concentration / ritual / damage-type tags and
the class list; `ItemCard` shows category and rarity (written out and edge-coloured) with cost,
weight and, for magic items, the type line. The text the card already shows from the properties is
stripped from the description so nothing appears twice.

The list shows 150 entries and "Show N more" adds the rest. The list and the detail pane keep their
two-column widths whether or not an entry is open, with a quiet placeholder until one is chosen. The
homebrew editor opens in the detail pane beside the list instead of above it.

## Consistency rules

- Interface icons come in three sizes: 14 (inside small buttons and chips), 18 (everything else) and 28
  (empty states). Game concepts use `DomainIcon`'s own three sizes.
- Edit is always `edit-3`; Campaigns is `compass` and Places is `map`.
- Edit and remove buttons are `CodexButton` runes (remove in `cx-blood`); a bare `icon-btn` is only for
  header chrome (theme, sign out, dismiss). Deleting anything asks first, including journal entries.
- An editor that is saved with a button uses `UnsavedChangesGuard`, so leaving with unsaved changes asks first, and `SaveBar`, which
  marks what is not saved yet. A page with several saves (campaign settings: details, content packs) gives each its own bar and says
  under the fields what that save covers; saving one never drops what is unsaved in another.
- Every search box is a `.search` wrapper with the magnifier, in a toolbar or on its own.

## Test ids

Playwright scenarios rely on `data-testid` attributes rather than copy; keep them when restyling
(`new-campaign`, `campaign-title`, `section-*`, `start-table`, `participant-row`, `hp-badge`,
`library-search`, `library-item`, `entry-attribution`, `create-character`, `sheet-save`, ...).
The initiative heading's text (`Initiative - Round N`) is asserted verbatim.

## Visibility rules the UI relies on

- **GM notes** on an actor are stripped by the repository before a non-GM receives the document;
  a player's save never writes them.
- **GM summary** on a session is only bound into the GM's editor; players get the recap.
- **Wiki** pages are GM-only until shared; a `[[link]]` to a page the reader can't see renders as
  plain text (or a "create it" link for the GM).
- **Journals** are filtered by owner inside the query; they are absent from exports and AI digests.
- **Player AI drafts** (recap, history) are built from `SessionDigest`/sheet facts that exclude
  secret rolls, private notes and GM notes.
- **Art** is served through `/media/...` endpoints that resolve `CampaignAccess` first, so a hidden
  NPC's portrait is not reachable by URL.

## Art

Covers (campaign) and portraits (actors) are RavenDB attachments on the owning document, so they
back up, export-delete and cascade with it. PNG, JPEG, WebP, GIF and AVIF up to 6 MB; SVG is
refused. URLs carry a version query so browsers cache them. Actors without a portrait get the
symbol of their class or creature type (`GameArt`), and otherwise initials on a hue derived from the name (`ActorAvatar`). A
named person with a humanoid's numbers keeps their initials.

## Installable app

`manifest.webmanifest`, icons under `wwwroot/icons` and `sw.js` make the site installable. The
service worker caches only the static shell (styles, scripts, icons) and an offline page; pages,
`/media` and the Blazor circuit are never cached. Standalone mode respects the safe-area insets.

## Mobile

The layout works on phones and installs as an app; a native or hybrid companion needs an API and a
table hub first. See [MOBILE.md](MOBILE.md).
