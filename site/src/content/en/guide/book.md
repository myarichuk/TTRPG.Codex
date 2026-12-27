---
title: Print your campaign as a book
lead: Turn the campaign into a book you can edit and print: one for the players, one for you.
description: The TTRPG.Codex campaign book: editions, themes and layouts, the editor, pictures, pasting Homebrewery brews, and downloading a PDF.
---

[[ui:Page.Campaign.Section.Book]], under [[ui:Page.Campaign.Group.Publish]] in the campaign's side rail, opens the book on a page of its own, for the GM only. The campaign's [[ui:Page.Campaign.Section.Overview]] shows it too, with a button that makes the PDF at once: players do not see the book, and its pages and files are refused to them.

It turns the campaign into a book you can edit, then print as a PDF: a title page with the campaign cover, a contents page, and chapters in the order of a published adventure: an introduction, the story so far (the sessions), the places, the lore and a compendium of the wiki pages, then the people the party meets and the homebrew as appendices. The players' own characters are not in it.

The book is built on the server's own machine from what the campaign holds. Nothing is sent anywhere unless you choose an AI step, and each of those shows its cost first.

The book opens on its finished pages, as they print. **[[ui:Campaign.Book.Page.Edit]]** in the bar on top opens the editor, and **[[ui:Campaign.Book.Page.Read]]** goes back.

![The campaign book as it opens: the finished pages, with Edit and Download PDF above them.](shot:book-panel)

## Pick an edition {#book-editions}

Choose the edition in the bar at the top before anything else. Each edition is a separate book with its own pictures and its own edits.

- **[[ui:Campaign.Book.Edition.Party]]** is made from exactly what a player may read. Hidden characters, GM-only pages and secrets are left out, not blacked out, and a character the party has not met appears under their public description only. This is the one to hand out.
- **[[ui:Campaign.Book.Edition.Dm]]** has everything you can see, with your secrets in boxes. Keep it behind the screen.

## Look, language and paper {#book-look}

Press [[ui:Campaign.Book.Page.Edit]]: the theme list in the bar sets the look. A new book starts in [[ui:Campaign.Book.Draft.Theme.folio]], bright, with cream paper, illuminated initials and painted edges; [[ui:Campaign.Book.Draft.Theme.ashen-vellum]] is dark and weathered; [[ui:Campaign.Book.Draft.Theme.plain]] is black on white and saves ink.

Under the three dots you pick the language and the paper (A4 or Letter). The pages on the right are what the PDF is printed from, and **[[ui:Campaign.Book.Draft.Download]]** prints them as they are. A book you have not touched already follows the campaign, so for a quick copy open the page and download it.

## How the chapters are divided {#book-template}

**[[ui:Campaign.Book.Template]]**, beside the theme, sets how the book is divided into chapters.

- The [[ui:Campaign.Book.Template.world]], which the book of a campaign without chapters starts in, has a chapter for each region: what is going on there, then each place with its lore, its map, the people met there and the fights you prepared for it (maps you have not shown to the players, and the fights, are in your edition only). A person belongs to the place that mentions them, so mention people and places with `@` where you write about them.
- The [[ui:Campaign.Book.Template.adventure]] follows the chapters you wrote in the wiki, and a campaign that has any starts in it. In your edition each chapter opens with a table of its levels, places, quests, encounters and where it leads. Then comes everything that belongs to it. What is in no chapter goes to the gazetteer and the pages after them. The players' edition has only the chapters you shared.
- The [[ui:Campaign.Book.Template.investigation]] opens with your mysteries, the quests you gave clues to: what really happened, a table of the clues and another of the suspects. The world follows, as in the [[ui:Campaign.Book.Template.world]]. You choose this layout yourself, and it changes your edition only.
- The [[ui:Campaign.Book.Template.intrigue]] opens with your factions in one chapter: a table of what each wants, hides and whom it holds something over, then each faction with its people. The places after it list who is found there. The players' edition has the factions you shared, without your plans.
- The [[ui:Campaign.Book.Template.one-shot]] is a short book to run one evening from: what is going on, a table of the scenes with who is there and what is prepared for them, then the scenes in the order your places have. In your edition every creature you prepared, homebrew or from the Library, has its stat block beside the fight, and the book ends with the credits their licences ask for.
- The [[ui:Campaign.Book.Template.classic]] has a chapter for each kind of entry.

You can choose one for each edition in the book, or one for the whole campaign in [[ui:Page.Campaign.Section.Settings]]. Your edits move with their entries, and whatever has no place in the new layout is kept in a chapter of its own.

When the campaign has only one region, a chapter for the region would be the whole book. Its large places, those with most of a page or more to say, then become chapters of their own, and the region's chapter keeps the quests, the factions and the smaller places. If you add a second region later, the chapters are laid out anew and your edits move along.

A wiki page about a place or a person is printed with that place or person, numbered copies of a creature share one entry, and names with nothing written about them become one line. Short chapters share a page. If you want each chapter on a page of its own, press [[ui:Campaign.Book.Page.Edit]] and add `.page { --book-flow: pages; }` on the [[ui:Campaign.Book.Source.Style]] tab.

To change the words, press [[ui:Campaign.Book.Page.Edit]] and type in the middle pane.

## Open the editor {#book-editor}

1. Open [[ui:Page.Campaign.Section.Book]], choose the edition and press [[ui:Campaign.Book.Page.Edit]].
2. The page has three panes: the chapters on the left, the chapter's text in the middle and the printed pages on the right. Fold the chapters or the preview with the small button on their headers when you want more room.

   Drag the bar between the text and the pages to change their widths, or focus it and press Left or Right.

3. Type in the middle pane. It is Markdown, and the pages on the right follow as you type. Changes are saved on their own: the title says *[[ui:Campaign.Book.Draft.Unsaved]]* until they are, then *[[ui:Campaign.Book.Draft.Saved]]*.

   If the connection drops, keep typing: the text is saved when it comes back. If the page has to load again before that, it offers the unsaved text with **[[ui:Campaign.Book.Kept.Back]]**.

   A book open in two tabs is saved from one of them; the other says so and stops taking text, and **[[ui:Campaign.Book.Draft.Reload]]** there carries on from the saved book.

4. Under the panes, the dock has four tabs: [[ui:Campaign.Book.Draft.Ai.Title]], [[ui:Campaign.Book.Tab.Art]], [[ui:Campaign.Book.Draft.Problems]] (what needs your attention) and [[ui:Campaign.Book.Cheats.Title]] (what you can write, with [drawn examples](#book-cheats)).
5. Under the three dots, **[[ui:Campaign.Book.Theme.Open]]** brings in a Homebrewery theme of your own.

While you edit, the address names the edition and the chapter, so a reload or a link comes back to the same place.

![The book editor: chapters, the Markdown of the Cast chapter, the printed pages beside it, and the Ask AI bar below.](shot:book-editor)

> [!TIP]
> The three dots also hold **[[ui:Campaign.Book.Draft.StartOver]]**, which throws away your edits and makes the book again from the campaign. It asks first.

## See what you can write {#book-cheats}

The [[ui:Campaign.Book.Cheats.Title]] tab under the panes lists every block: boxes, stat blocks, tables, picture shapes and breaks. What the book's theme adds comes first.

1. Pick a block. It is drawn beside the list as this theme prints it, with the Markdown that makes it.
2. Some blocks come in variants, such as `torn`, `oval` and `round` for a picture. Press one to see it.
3. Put the cursor where the block should go and press **[[ui:Campaign.Book.Cheats.Insert]]**. If you selected some text first, the block goes around it.

![The Cheat sheet tab: the list of blocks, the Markdown of a handwritten note, and the note drawn on the page.](shot:book-cheats)

## Arrange things on the page {#book-arrange}

Click a stain, a picture, a note or any other box, even one from a brew you pasted, in the pages beside the text. It gets a frame, and the cursor goes to its line.

1. Drag it to move it. The square handle changes its size and the round one turns it (hold Shift for steps of 15 degrees).
2. The bar under it has more: **[[ui:Campaign.Book.Arrange.Shape]]**, colour and strength for a stain, a copy, and delete. For a picture with a painted edge, choose whether you move the picture or its edge.
3. **[[ui:Campaign.Book.Arrange.Back]]** puts a picture or a note back where it is written.

Every change is written into the text as Homebrewery markup, and one undo takes it back. With the keyboard, go to the bar's move button: the arrows move, Alt with up and down changes the size, and Alt with left and right turns.

A click on any other paragraph, list or table goes to the line where it is written, in whichever chapter that is. To stop that, turn off **[[ui:Campaign.Book.Preview.Follow]]** over the pages.

![A stain selected on the page: a frame with handles, the bar under it, and its line in the text.](shot:book-arrange)

## Handwritten notes and page borders {#book-folio}

The [[ui:Campaign.Book.Draft.Theme.folio]] theme has two blocks of its own. Typing `{{` in the chapter's text offers both, and the [[[ui:Campaign.Book.Cheats.Title]]](#book-cheats) tab draws them. A book in this theme also opens with a short list of the same: a comment at the top of the first page's text. It never prints, and you can delete it.

- `{{note,scrap` prints a few handwritten words on a scrap of paper. Each note lies at a slight angle of its own. To set the angle yourself, write it: `{{note,scrap,rotate:4deg`.
- Chapters take turns with three page borders: vines, stars and ferns. `{{page-border,dungeon}}` above or under a chapter's title changes the border from that page to the chapter's end. The names are `vine`, `star`, `fern`, `dungeon` and `none`.

## Paste a Homebrewery brew {#book-paste}

A brew you made at Homebrewery works here as you wrote it.

1. Pick the theme **[[ui:Campaign.Book.Draft.Theme.homebrewery]]** and open the chapter the brew should go in.
2. Paste the brew's text into the chapter, and its CSS into **[[ui:Campaign.Book.Source.Style]]**.
3. Wait a moment. The server fetches the pictures, fonts and stylesheets it names by web address, once, and keeps them with the book. What it could not fetch is listed under [[ui:Campaign.Book.Draft.Problems]], with the reason.

Stains (`{{watercolor3}}`) and picture edges (`{{imageMaskEdge2}}`, `{{imageMaskCorner5}}`, `{{imageMaskCenter1}}`) work with the places, sizes and turns you gave them. The shapes are our own, so their outlines differ from Homebrewery's. SVG pictures are not taken.

## When the campaign changes {#book-stale}

A chapter you have not edited quietly follows the campaign. A chapter you have edited never changes by itself. When the campaign moves on, it shows a notice, and you choose:

- **[[ui:Campaign.Book.Draft.Merge.Button]]** takes in the campaign's changes and keeps your edits. It works one entry at a time, and you review each change before it is kept. Only an entry that both you and the campaign changed ever needs an AI model, and the cost is shown first. Choose [[ui:Campaign.Book.Draft.Merge.WithoutAi]] to merge with no model at all: those entries then show the campaign's text, and you reject it to keep yours.
- **[[ui:Campaign.Book.Draft.Regenerate]]** replaces the chapter with a fresh one from the campaign. Your edits to it are gone, but **[[ui:Campaign.Book.Draft.Undo]]** brings them back.
- **[[ui:Campaign.Book.Draft.Keep]]** dismisses the notice until the campaign changes again.

![A chapter you edited, after the campaign changed: the notice with its three choices.](shot:book-stale)

## What seems too short {#book-thin}

Published adventures have an introduction that sets things up, and say enough about each place to run it. The **[[ui:Campaign.Book.Draft.Problems]]** tab lists what your book lacks beside them, under **[[ui:Campaign.Book.Thin.Title]]**: places, people, quests and factions that the rest of the book leans on but that say very little, and missing parts such as the adventure's background and hooks. It is advice. It never prints and it stops nothing.

- **[[ui:Campaign.Book.Thin.Write]]** drafts the missing text from what your book already says. You see the cost first, then review the text, and only what you accept goes in. The secrets in your book are not sent.
- **[[ui:Campaign.Book.Thin.Edit]]** puts the cursor in the right place, under a heading if the part needs one.
- **[[ui:Campaign.Book.Thin.Fine]]** puts the mark away until that text changes.

What you write here goes into the book, not into the wiki.

![The Problems tab: parts the book lacks and entries that seem too short, each with its three buttons.](shot:book-thin)

## Fit pages {#book-fit}

Text does not always break into pages where you would like. **[[ui:Campaign.Book.Draft.Fit]]** lays the book out as it prints and writes a page break wherever a page runs over. Run it again after you edit. Anything too tall for a page even on its own is listed on the [[ui:Campaign.Book.Draft.Problems]] tab, so you can shorten or split it before it prints cut off.

## Pictures {#book-pictures}

The [[ui:Campaign.Book.Tab.Art]] tab of the dock is the tray. It shows every place a picture can go: the cover, above a chapter, and beside an entry. For more room, drag the dock's top edge, or press the up arrow key on it; a double-click puts it back.

- **Your own pictures.** [[ui:Campaign.Book.Art.Upload]] puts one in a place (PNG, JPEG, WebP, GIF or AVIF, under 6 MB). [[ui:Campaign.Book.Art.Replace]] and [[ui:Campaign.Book.Art.Remove]] change it later. A picture added in the party edition prints in both books. One added in the GM edition prints in the GM book only.
- **The art director.** With a text model set up, **[[ui:Campaign.Book.Art.Suggest.Start]]** reads a short outline of the edition, without secrets, and suggests what each picture could show. Before it sends anything, the tray says how many requests it needs, about how many tokens, and the cost if you entered prices. Suggestions are text only.
- **Drawing.** With a picture model set up, tick the places you want drawn, choose a style for the whole book, and read the cost: the number of pictures and the price of each. Nothing is drawn until you press **[[ui:Campaign.Book.Art.Draw.Pick]]**. The picture a place already has is kept among its versions; if the place already has three, the tray says first which one a new drawing drops.
- **Versions.** A place keeps up to three pictures, whether you added them or the model drew them, and only the one in use prints. Open the place's versions to see them, press **[[ui:Campaign.Book.Art.Versions.Use]]** to switch, or **[[ui:Campaign.Book.Art.Versions.Delete]]** to remove one for good (it asks first). **[[ui:Campaign.Book.Art.Remove]]** only takes the picture out of the book: it stays among the versions, so you can put it back.
- **Small pictures and scenes.** Every entry can have one small picture that closes it, listed as "Small picture after" the entry. Each session of the Chronicle, in both editions, also has a place for a scene picture. The art director may suggest both, and they work like any other place.
- **In the text.** Under the heading of an entry that has no picture, the editor shows a small chip. **[[ui:Campaign.Book.Chip.Add]]** uploads a picture, or asks the art director about that chapter with the cost first. Once a place has a suggestion, the chip shows it.

  Point at it, or press Alt+Enter in the text to move to it, and it shows exactly what the picture model would be sent and the price. **[[ui:Campaign.Book.Chip.Draw]]** asks once more, with the cost, before anything is drawn. The finished picture is written under the heading as one change, which Ctrl+Z takes back.

   A chip is never part of the text or the PDF. Turning off **[[ui:Campaign.Book.Draft.Assist]]** hides the chips.

![The Pictures tab: the places for pictures, the versions of one picture, the art director's suggestions and the drawing choices, before anything is run.](shot:book-art)

> [!NOTE]
> Both steps use the models from [[ui:Layout.User.AiSettings]], and bill your provider. Without a model the tray says so and everything else keeps working. Your own picture style from AI settings, if you set one, is used for every picture in place of the style choices.

## Optional AI {#book-ai}

All of this is optional, and it never runs by itself. Nothing reaches a model before you press a button, and the editor shows the cost first. Secrets are never sent: they are cut out before a model reads the text and put back afterwards.

- **Ask AI.** In the editor's [[ui:Campaign.Book.Draft.Ai.Title]] tray, select a passage, or nothing for the whole chapter, then press a preset: **[[ui:Campaign.Book.Draft.Ai.Preset.shape]]**, **[[ui:Campaign.Book.Draft.Ai.Preset.shorter]]**, **[[ui:Campaign.Book.Draft.Ai.Preset.readaloud]]** or **[[ui:Campaign.Book.Draft.Ai.Preset.tidy]]**. Or type what you want, such as "in the voice of a ship's log", and press **[[ui:Campaign.Book.Draft.Ai.Ask]]**.
- **As the book.** [[ui:Campaign.Book.Draft.Ai.Preset.shape]] rewrites a chapter the way this game's published books read, one entry at a time, from the campaign's notes. The three dots hold **[[ui:Campaign.Book.Draft.ShapeBook]]**: it goes chapter by chapter, and you review each chapter before the next is sent.
- **The cost, first.** Before anything is sent, you see the model, how many requests, about how many tokens, and what that is in money if you have entered prices in AI settings. Press **[[ui:Campaign.Book.Draft.Ai.Send]]** to go on, or Cancel.
- **You review everything.** The model's answer is never written straight into the book. It comes up as a list of changes, with what goes struck through and what comes in marked. Accept or reject each one, then **[[ui:Campaign.Book.Draft.Ai.KeepAccepted]]**, **[[ui:Campaign.Book.Draft.Ai.AcceptRest]]** or **[[ui:Campaign.Book.Draft.Ai.Discard]]**. A reply that adds names, numbers or secrets the campaign does not hold is refused.

The [[ui:Campaign.Book.Draft.Ai.Title]] tab also says what this edition's AI work has cost so far, over every run.

> [!NOTE]
> A rewrite is a tidy-up, not new writing: the model is told to invent nothing. It costs your own tokens, and the estimate is only an estimate.

## Check the party book before you hand it out {#book-leak}

Once you can type freely, nothing can stop you pasting a secret into the party book. So when you download the party edition, the editor first compares it with the GM edition.

If it finds words of a secret, the name of a hidden character, or anything else only the GM edition should hold, nothing is printed. The [[ui:Campaign.Book.Draft.Problems]] tab opens with each hit, the chapter it is in (click it to go there) and the words found.

Fix the text, or press **[[ui:Campaign.Book.Draft.Leak.Anyway]]** if you know better. It is a warning, not a lock. The GM edition is not checked.

![The leak check: a hidden character's name typed into the party book's Cast, found before anything is downloaded.](shot:book-leak)

## A copy for each player {#book-players}

Some things only one player's character was told. Write them for that character in the campaign (a `:::for` block), and they stay out of the party book.

In the editor of the party edition, open the three dots and look under **[[ui:Campaign.Book.Draft.ForPlayer]]**: every player who owns a character is listed by their characters' names. Choosing one makes that player's own copy: the party book, plus a note under each entry with what only their characters were told, headed "Only for" and their name.

The file is named after the campaign and the characters. Nothing is stored, so make it again after you edit.

![The editor's three dots menu in the party edition, listing a copy for the player of Aria Stonehelm.](shot:book-player)

## Download {#book-download}

- **[[ui:Campaign.Book.Draft.Download]]**, in the editor's toolbar, prints the book on the server with Chrome, Edge or Chromium (one of them must be installed on that machine) and sends you the file. If a page still prints cut off, the Problems tab says which.
- **[[ui:Campaign.Book.Draft.Markdown]]**, under the three dots, gives the chapters as one text file for Homebrewery or a text editor. The pictures and the stylesheet are not in it. The GM edition holds every secret, so the editor asks before it makes that file.

![Three pages of a printed GM edition: the cover with the campaign's picture, and a chapter the GM added in the editor, with a banner, read-aloud text, a sidebar, a secret, a table and a stat block.](shot:book-pages)

## Other languages {#book-languages}

The book follows the language you pick under the three dots on the Book page (it starts with the language of the app), in English, Russian or Hebrew. Each language has its own copy of the book, with its own edits, because the chapter titles are translated.

The Plain, [[ui:Campaign.Book.Draft.Theme.folio]] and Ashen Vellum themes print Russian and Hebrew, and Hebrew is mirrored right to left. The Homebrewery layout is English only, and the editor greys it out for the other two.
