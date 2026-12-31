---
title: Build your world
lead: Places, maps, a wiki and secrets, each shown to the players when you decide.
description: Building a world in TTRPG.Codex: places, maps and their versions, the wiki with secrets and templates, and lore the party discovers.
---

## Places {#places}

[[ui:Page.Campaign.Section.Places]] holds regions and the places inside them, which can nest (a tavern inside a village inside a coast).

New places start hidden; press [[ui:Campaign.World.Reveal]] to show one to the party, and [[ui:Campaign.World.Hide]] if you showed it too soon. If its wiki page is still shared with the party, a message tells you.

Setting packs can add ready-made places too. In a campaign with more than a hundred places the regions start closed: click a region to see its places, or press [[ui:Campaign.World.OpenAll]].

![Regions and places, with Reveal and Edit buttons, plus places offered by packs.](shot:places)

## Maps {#maps}

A map is a picture, such as a region, a town or a dungeon floor, with your places marked on it. Any region or place can have maps. Players open the maps you show them and see the places they already know.

**Put a map on a place.**

1. Open [[ui:Page.Campaign.Section.Places]] and find the region or place. Press [[ui:Map.Add]] on it.
2. Choose a picture: a JPEG, PNG or WebP, up to 25 MB and 67 million pixels. If it is bigger, the page says so and asks for a smaller one. [[ui:Map.Picture.Replace]] swaps it later.
3. The map starts hidden from players. Show it when you are ready (see below).

> [!WARNING]
> Once a map is shown, players see the whole picture, not only the places they know. Upload a picture that is safe for the players to see, with no secret rooms, hidden names or notes on it.

**Look around.** Zoom with + and −, or with Ctrl (Cmd on a Mac) and the mouse wheel. Press 0 to fit the picture to the screen. Move with the arrow keys or by dragging; on a phone, pinch to zoom. [[ui:Map.Panel]] opens and closes the side panel, which lies over the map on a wide screen. It lists the places on the map: [[ui:Campaign.World.Reveal]], [[ui:Campaign.World.Edit]], [[ui:Map.Move]], [[ui:Map.Remove]] and [[ui:Campaign.World.OpenPage]] are on each row. [[ui:Map.Remove]] only takes the place off the map. The place stays.

**Put a place on the map.** In the side panel, under [[ui:Map.Panel.NotOnMap]], press [[ui:Map.PlaceOnMap]] on a place. Then choose its shape:

- **[[ui:Map.Placing.Pin]]:** click the map where it is.
- **[[ui:Map.Placing.Area]]:** click each corner of the area. Finish by double-clicking, by clicking the first corner again, or with [[ui:Map.Placing.Finish]]. An area needs at least 3 corners.

You can also place without a mouse. Move the cross-hair with the arrow keys (hold Shift to go ten times further). Press Enter to drop a pin. For an area, press Space at each corner and Enter to finish. Backspace takes the last corner back, and Escape stops.

**Maps inside maps.** A place can have its own map. On the map of its region, pick the place and press [[ui:Map.OpenMap]]. A breadcrumb at the top leads back up.

![A region's map with two places on it, and the side panel that lists them.](shot:map)

## Versions of a map {#maps-versions}

The same place can need more than one picture: summer and winter, before and after a siege or a fire, the ground floor and the cellar. Each is a version of the map.

1. On the map, press [[ui:Map.Version.Copy]].
2. Give the new version a label, such as Winter, After the fire or Second floor. The copy keeps the picture and the places on it. It starts hidden from players.
3. Use [[ui:Map.Picture.Replace]] to give it its own picture, and move the places that changed.

The versions are listed under [[ui:Map.Versions]]. Pick one to open it. The open version can be [[ui:Map.Version.MakeCurrent]] (the one that opens first), [[ui:Map.Version.Rename]], [[ui:Map.Version.Show]] or [[ui:Map.Version.Hide]], or [[ui:Map.Version.Delete]]. Deleting a version removes its picture and where the places sit on it, but not the places. It asks first, and it cannot be undone. A place with only one map shows "map" instead of "version", with [[ui:Map.Single.Delete]] in place of the delete button.

## What players see on a map {#maps-players}

Players see a map only when all of this is true:

- the map is shown to them,
- it has a picture, and
- they know the place it belongs to. For a region's own map, they know at least one place in the region.

On it they see only the pins and areas of places they know. A place you have not revealed stays off their map, and so does its name. A player who opens a map you showed sees the whole picture, and a nested map appears with [[ui:Map.OpenMap]] once they know that place.

To check, switch the map between [[ui:Map.View.Gm]] and [[ui:Map.View.Party]] under [[ui:Map.ViewAs]]. The players' view says why they cannot see a map yet.

> [!NOTE]
> Players do not need to reload. When you show a map, move a pin or reveal a place, their open Places page or map changes at once, and a message names the new place.

## The wiki {#wiki}

[[ui:Page.Campaign.Section.Wiki]] is a set of pages you write in plain text.

![The wiki's page list, with filters by kind, sorting, and a count of the GM-only blocks on a page.](shot:wiki-list)

- Link pages by typing a title in double brackets, like `[[The Drowned Chapel]]`: typing `[[` offers the pages you have, and the page list beside the editor puts a link where the cursor is. Backlinks list what mentions what. Hover over a link or a mention to see a card with the first lines and the picture; it shows only what the reader is allowed to see.
- The page list filters by kind (person, place, faction, quest) as well as by tag, and sorts by title or by when a page last changed.
- Mention a character with `@`, a place with `#` and an item with `$`.
- Every place already has a wiki page of its own, and a page can be put on the map, or promoted into the cast.
- Players can leave notes on any page they can read.

![A wiki page as the GM sees it: a GM-only secret with what the players are told instead, and the card a link shows on hover.](shot:wiki-page)
![Writing a page: typing double brackets offers the other pages, and the bar under the text says the changes are not saved yet.](shot:wiki-edit)

### Who can read a page {#wiki-secrets}

- Every page starts as [[ui:Campaign.Wiki.DmOnly]]. Press [[ui:Campaign.Wiki.SharePage]] to make it readable by the whole party.
- A shared page can still hide parts of itself. Put a secret between a line `:::dm` and a line `:::` (the eye button in the toolbar, or Ctrl+Shift+H, does it for you): players never receive that text, not even its links. Change `:::dm` to `:::party` when the party learns it, and use `:::players` for what the players are told instead of the truth. The same works in a place's description and a character's history.
- Press [[ui:Campaign.Wiki.ViewAs.Party]] above a page to read it exactly as the players do.
- [[ui:Campaign.Wiki.Secrets.PlayersVersion]] beside a secret writes what the players are told instead (drafted by the AI when one is set up): you read and change it, and it goes in as a `:::players` block right after the secret.
- A block `:::for @Aria` in a character's history is read by Aria's player only, apart from the history they edit.
- To reveal a secret at the table, press [[ui:Common.Secret.Reveal]] on the block itself, or [[ui:Campaign.Wiki.Secrets.RevealEllipsis]] in [[ui:Campaign.Wiki.Secrets]] beside the page, which lists every secret on it. Either opens a dialog with the whole secret in it: reveal it to the party, or to some characters only (it becomes `:::for @Aria`).

  [[ui:Common.Secret.Hide]] takes it back. If a session is running, the log notes that something was revealed on the page (its title, never the secret). Players see what was revealed since they last opened a page marked [[ui:Campaign.Wiki.NewReveal]].

### Chapters, mysteries and factions {#wiki-kinds}

- A page can be a **[[ui:Campaign.Wiki.Kind.Chapter]]** of your adventure. Beside its text you set its order, the levels it is for, the places, encounters and quests that belong to it, and the chapters it leads to (more than one, when the story branches). Players never see that list, even after you share the page. The campaign book then [follows your chapters](#book-look).
- A quest can be a mystery. Open **[[ui:Campaign.Wiki.Mystery.Title]]** under its text and write what the party must work out, the clues to each part of it and where each clue is found, then who is suspected, what they say and what is true.

  While a conclusion has fewer than three clues, the editor tells you, because players miss clues. Players never see any of this, even after you share the quest. In your edition of the campaign book it becomes a table, and each place, person or fight lists the clues found there.

- A faction can have plans. Open **[[ui:Campaign.Wiki.Faction.Title]]** under its text and write what it wants and hides, who is in it with their role and their own aims, and how it stands with other factions and people, including what it holds over them.

  Players never see any of this, even after you share the page. In your edition of the campaign book it becomes tables, and each person's entry says which factions they belong to and who has something on them.

### Templates {#wiki-templates}

**Templates** save typing. In a page (and in a place's description, a character's history and your GM notes), type a template's abbreviation and press Tab (`enc` for an encounter, `npc` for a person in brief, `dmb` for a GM-only block, `dmp` for the truth beside what players are told), or type `/` and pick one. The template goes in and Tab moves from field to field (Shift+Tab goes back, Esc stops); on a phone or tablet, the arrows on the hint under the box do the same.

As in a code editor, a field waiting to be filled shows its name, greyed, and typing replaces it; a name you leave standing is taken out when you finish or save. A field used twice fills in both places.

A new page can start from the outline of its kind, and a page written earlier gets a button that adds the headings it lacks. Change the built-in templates, turn them off or write your own under [[ui:Campaign.Templates.Title]] (the button at the top of the wiki); the AI writes pages to your outlines too.

In a template, `$name$` is a field, `$name:text$` a field with text already in it, and `$END$` where the cursor ends up.

## Lore {#lore}

[[ui:Page.Campaign.Section.Lore]] is for facts. Each fact is visible to the GM only, revealed to one character who then knows it, or shared with the whole party.

Add one with [[ui:Campaign.Lore.AddFact]]. Mention @characters and #places in its details, or link a `[[page]]`, and the fact shows on their pages and sheets too; a page or sheet has a button to write one more about it.

The GM also finds every secret of the wiki here, with who it is revealed to, and players find what the wiki revealed to them, newest first. In a long campaign the page opens on the first 30 of each; the button below them shows more, and the search looks through all of them.

![The lore page: facts with their visibility.](shot:lore)
