---
title: Using TTRPG.Codex
lead: A walkthrough for DMs and players, in the order a campaign actually unfolds. Every button name below is exactly as the app shows it.
description: A usage guide to TTRPG.Codex: creating a campaign, inviting players, characters and sheets, the world wiki, the Library and homebrew, running the live table, session recaps, optional AI and campaign settings.
---

## The big picture {#overview}

A **campaign** has one DM (the person who made it) and any number of players. Players join with an invite link and follow along in their own browser. What each person sees depends on their role, so the DM can prepare secrets freely: nothing reaches a player until it is revealed.

Inside a campaign, a side rail holds the sections. On a phone it becomes a strip along the bottom.

| Section | What it is for |
| --- | --- |
| [[ui:Page.Campaign.Section.Overview]] | The description, a cast summary, who is online, members and the invite link. |
| [[ui:Page.Campaign.Section.Table]] | The live table: initiative, hit points, conditions, dice. |
| [[ui:Page.Campaign.Section.Sessions]] | Planned, live and finished sessions, with recaps, notes and the event log. |
| [[ui:Page.Campaign.Section.Journal]] | Your private notebook. Nobody else can read it, the DM included. |
| [[ui:Page.Campaign.Section.Cast]] | Player characters, NPCs and monsters, with portraits. |
| [[ui:Page.Campaign.Section.Bestiary]] | The DM's shortlist of creatures for upcoming encounters. |
| [[ui:Page.Campaign.Section.Encounters]] | Fights the DM prepares before the session, with a difficulty readout, ready to start at the table. |
| [[ui:Page.Campaign.Section.Places]] | Regions and the places inside them. |
| [[ui:Page.Campaign.Section.Wiki]] | Linked pages about your world. |
| [[ui:Page.Campaign.Section.Build]] | The AI world builder (optional). |
| [[ui:Page.Campaign.Section.Lore]] | Facts, and who knows them. |
| [[ui:Page.Campaign.Section.Library]] | Rules reference and your homebrew. |
| [[ui:Page.Campaign.Section.Settings]] | Details, packs, members, backup. |

![The campaign overview: the cast at a glance, members and the invite link.](shot:overview)

## Create your campaign {#start}

1. Sign in and press [[ui:Page.Home.New]]. Give the campaign a name and choose a game system. Systems you do not have yet are listed under it, with [[ui:Page.Systems.Install]] beside each for a server administrator. The system decides which character sheet, conditions and Library content you get.
2. Open [[ui:Page.Campaign.Section.Settings]] to add a tagline, a description players will see on the overview, and cover art.
3. Copy the **invite link** from the Overview (or from Settings) and send it to your players.

Until the campaign is set up, the Overview shows you a [[ui:Campaign.Setup.Title]] list: describe the campaign, invite players, add a character, write a page, put a place on the map and plan a session. Each step ticks itself off when it is done, however it got done: the pages, places and cast members you accept from the [[ui:Page.Campaign.Section.Build]] count too. The invite step copies the link; it ticks off once a player joins. The cross puts the list away for good, and so does finishing it.

![The Overview's Getting started list: the campaign described, the players invited and the cast begun; a page, a place and a session still to do.](shot:setup)

When a player opens the link they sign in or create an account and land in the campaign as a player. A link works for anyone who has it, so if it spreads further than you wanted, press [[ui:Campaign.Settings.NewLink]] in Settings: the old link stops working. Before making one, choose how long new links work: [[ui:Campaign.Settings.InviteValidity.Forever]], [[ui:Campaign.Settings.InviteValidity.Week]], [[ui:Campaign.Settings.InviteValidity.Day]], or [[ui:Campaign.Settings.InviteValidity.Once]] (the first player to use it gets in, and nobody after them).

![The Campaigns page, with a campaign card and a New campaign button.](shot:home)

> [!TIP]
> Only people who can reach your computer can open the link at all. See [Let your players join](../install/#players) for Wi-Fi and Tailscale.

## Characters, NPCs and monsters {#cast}

Open [[ui:Page.Campaign.Section.Cast]].

- **Players** press [[ui:Campaign.Cast.NewPlayer]] and build their own character. In the D&D SRD, Four Degrees, Black Flag and Forged in the Dark, [[ui:Campaign.Cast.CreateGuided]] walks through what the system builds a character from (class, people, background, scores, feats and spells, and equipment, or a scoundrel's action dots and special ability) one step at a time, says what each step still needs, and ends with a list of anything left open. Each step is saved as you go on to the next. In the D&D SRD, the [[ui:Actor.Kits.Title]] panel in the equipment step adds a class or background kit to the inventory in one press; coins and "of your choice" items stay for you to add. A skill, cantrip or spell you picked twice gets a note, so you can pick something else. [[ui:Campaign.Cast.CreateSheet]] skips the steps. You can stop halfway: the sheet of an unfinished level 1 character offers [[ui:Actor.Guide.Resume]]. With an AI model set up, [[ui:Actor.Advice.Title]] at the foot of each step takes your question, or one of a few ready ones. It is a conversation: you can ask on, and it stays open from step to step. Each answer marks what it means on the page above, such as a class card or a line of the rules. It never picks for you. The last step before the review can suggest a history, which you put in yourself. The DM can steer all of this: the [[ui:Campaign.Settings.CharacterNote]] in [[ui:Page.Campaign.Section.Settings]] opens the first step, and [marks in the Library](#library) show what is recommended or off limits. Each player can keep their own characters and retire them with [[ui:Campaign.Cast.Retire]]. A retired character leaves the cast and the table, but notes and pages that mention it keep its name, and the DM can press [[ui:Campaign.Cast.Restore]] in the retired list at the foot of the cast to put it back.
- **The DM** presses [[ui:Campaign.Cast.NewDm]] for an NPC or monster, or [[ui:Campaign.Cast.CreateWithAi]] to turn a one-line concept into a draft sheet that uses only classes, species and backgrounds in your Library.

Every NPC and monster has a visibility, and this is how you keep secrets:

| State | What players see |
| --- | --- |
| [[ui:Campaign.Cast.HiddenFromPlayers]] | Nothing at all, not even a name. |
| [[ui:Actor.Sheet.VisLabelUnknown]] | A stranger: only the public name and description you give on the sheet, such as "A figure in a wet cloak". Never the real name, history, portrait or sheet, though the stranger can still be mentioned, speak, and take part in a fight. |
| [[ui:Actor.Sheet.VisLabelKnown]] | The full character, name and public bio. |

Use [[ui:Campaign.Cast.Stranger]], [[ui:Campaign.Cast.Reveal]] and [[ui:Campaign.Cast.Hide]] on a row to move a character between states as the story demands.

![The cast: player characters on the left, NPCs and monsters on the right, with Reveal and Hide controls.](shot:cast)

To turn a Library creature into someone the story can remember, open it in the [[ui:Page.Campaign.Section.Library]] and press [[ui:Campaign.Library.AddNamed]]. Type a name, and you get a hidden NPC with that creature's stat block and a sheet of their own. The Library entry never changes.

**See the party in one place.** Press [[ui:Campaign.Party.Title]] at the top of the cast. Each player's character gets a card: their history, best attributes and skills, and the wiki pages that mention them. A character your world says nothing about yet is marked, and [[ui:Campaign.Party.Write]] opens a new page beside the cards that already mentions them, so the histories stay in view while you write. [[ui:Campaign.Party.Mention]] on another card brings that character into the page too. On a phone you switch between the page and the cards with a tap. With an AI model set up, [[ui:Campaign.Party.BuildAll]] opens the [[ui:Page.Campaign.Section.Build]] and asks for people, places and secrets that grow out of the histories, or you start from one character. The same cards stay there beside the conversation, on a tab next to the proposal. Only the DM sees the party. The model reads the histories, never your notes or a player's journal.

The [[ui:Page.Campaign.Section.Bestiary]] is a shortlist of Library creatures you expect to need, each with a note and a count. When the fight starts, add them to the cast in one click. [[ui:Campaign.Bestiary.NewHomebrew]] writes a creature of your own in any game system, such as a constable or a gang member, and the [[ui:WorldChat.Title]] can write a set of them for you.

## The character sheet {#sheet}

Click any character to open their sheet. It is drawn from the game system's definition, so a homebrew system gets its own sheet. At the top, a plate shows the portrait, name, class and level, and the numbers that matter: hit points, armor class, proficiency bonus, initiative and speed. Point at a number, reach it with Tab or tap it, and it says how it was worked out.

![A character sheet with the stat plate, the status line and the attribute scores.](shot:sheet)

Below it, tabs hold the attributes and skills, the picks (feats, spells and so on), the inventory, the history and, for the DM only, private notes about the character. Press [[ui:Actor.Sheet.SaveChanges]] when you are done; a counter next to it shows how many edits are unsaved. Ctrl+S (Cmd+S on a Mac) saves too, here and in every other editor; on a phone, Save stays at the bottom of the screen while you write.

**On a phone or in a narrow window.** The sheet opens on [[ui:Actor.Sheet.Vitals]]: hit points, armor class, actions and features, the things you reach for in play. On a wider screen the same panels stand beside the tabs.

A creature's sheet opens on its [[ui:Actor.Sheet.StatBlock]] instead: traits, actions and reactions as printed, with the printed proficiency bonus, saving throws and skills used for its rolls. Press [[ui:Actor.Sheet.StatBlock.Edit]] to change, add or remove an action for this creature only. Only the DM sees the stat block, here and on the creature's card at the table. At the table and on this tab, each action has a button for every roll it prints: the attack, the damage and the recharge. The buttons read the action's own text, so one you write yourself rolls too when it is worded like a stat block (`+7 to hit`, `15 (2d10 + 4) piercing damage`). A creature of another system has buttons for its saves, its perception and every Strike it prints.

To add an action, press [[ui:Actor.Build.Open]], here or in the homebrew editor. Three steps ask what it does (an attack, a saving throw, a spell from the Library or plain text), its numbers, and its name and how often it can be used. The attack bonus and the save DC are worked out from the creature's scores, and you can type over them. If you have set up an AI service, describe the action in your own words and [[ui:Actor.Build.Write]] fills in the steps for you to check.

**The status line.** Under the numbers, one line gathers what needs your eye: how many rules are broken, how many warnings do not block saving, the conditions that hold, and how your next roll is made (normal, with advantage or with disadvantage). Press a count to open its list, and [[ui:Actor.Sheet.ShowRule]] to go to the place that fixes it. Away from a live table the DM adds a condition there with [[ui:Combat.AddCondition]]. Your latest roll appears under the line; on a phone it waits at the bottom of the screen until you close it. The camera on the portrait opens a menu to upload a picture, draw one with AI or remove it. When a condition or a feature gives advantage or disadvantage, the line says on which rolls and why, and your rolls follow it. An advantage and a disadvantage cancel. If a rule does not apply right now, choose “[[ui:Actor.Sheet.RollPlain]]”.

**Rule checks.** Point buy, class spell lists, subclass and feat limits come from the system. Under [[ui:Page.Campaign.Section.Settings]] you set **[[ui:Campaign.Settings.Rules.Label]]** to *Strict* (players cannot save a sheet that breaks a rule), *Warn only*, or *Off*. The DM can always enter scores by hand. A character with several classes prepares spells against each class's own limit, so a wizard 5 / cleric 1 cannot spend the cleric's share on wizard spells. A homebrew class with no hit die, or with spell slots but no spellcasting ability, is named in a warning, and so are skills chosen beyond what the class offers.

**Archetypes.** Where a system has archetypes, a class feat slot can take a feat of the character's class or of an archetype. The sheet warns, and still lets you save, when an archetype feat comes before its first feat (the dedication), when the archetype belongs to your own class, or when you start a new archetype before finishing the last one. An archetype's spells are kept apart from the class's: its first feat asks which cantrips you take, and its spellcasting feats open that archetype's own list of spells, of its tradition only, with slots that only those spells use. A character with two archetypes has two lists and two sets of slots.

**Languages.** Where a system has languages, the sheet picks them from the Library's list, as the SRD sheet does. A name typed on an older sheet still shows.

**Carried weight.** The inventory adds up what the character carries and shows it against what they can carry (for the SRD, Strength × 15 pounds). Carrying more is a warning, not a block. A system that counts Bulk instead of pounds adds it up in the same place and shows its limits. If it counts coins, they add to the load, and a character's size can change what counts and what they can carry. Past the first limit the sheet applies Encumbered by itself, with its penalties, and drops it when the load is back under. The GM can switch this off for the whole campaign (see [Campaign settings](#settings)).

**Attacks, spells and armor.** Where a system describes them, a weapon's strike rolls its attack and its damage, with Strength added as the rules say, and casting a spell rolls its attack or shows its save and spends a slot of the right rank. The spell's damage or healing grows with the slot, and a cantrip's with your level, wherever the system carries the dice. A spell that makes several attacks, such as a high-level Warlock's Eldritch Blast, says how many: roll each one with its own damage. A D&D character with Weapon Mastery picks the weapons on the sheet, in the list “Weapon masteries”, and their attacks then say what the mastery does, with its saving throw DC or damage. When a feature trains a character with more weapons or armor, as a Cleric's Divine Order does, the sheet counts it; training from elsewhere goes in “Other Training”. When a spell depends on how many actions you spend, casting it spends the slot, and you then press the button for the number of actions. Some spells hurt or heal later, not when they are cast, such as a wall of fire: casting spends the slot, and the spell keeps a button for those dice. Damage that only sometimes applies, such as sneak attack dice, is a tick box on the damage roll. Armor class counts a shield only while it is raised, and worn armor's penalties apply, eased by enough Strength. A system that says what a critical hit does to damage has a tick, “[[ui:Actor.Actions.CriticalNext]]”. An attack that comes out critical ticks it for you, the next damage roll doubles what the rules double and adds what the weapon adds, and the tick is gone. The saving throws have buttons on the card at the table too.

**Dealing damage to several creatures at once.** Under a damage roll at the table, the DM has “[[ui:Combat.Deal]]”: pick who it hits, roll all their saves with one button (or the creatures' alone, when your players roll their own), and each takes none, half, all or double, as the rules say for their result. When one roll deals two types of damage, such as Thunderstrike's electricity and sonic, each part meets the target's resistances by itself. A weapon that can deal another type, or a spell whose caster picks the energy: choose the type in the same panel. A weakness or resistance that depends on what struck, such as “physical 5, except silver”, is a tick beside the target. Persistent damage, such as a spell's acid or a creature's bleeding bite, goes on each target with it, twice as much on a critical result. When someone helps, such as by pouring water on a fire, the help buttons beside the condition roll one more check to end it. Any of it can be changed by hand first, and each creature has its own undo.

**Spell slots.** A system can name its own word for the slot's level, such as rank. Where a caster prepares a spell into each slot, the sheet lists every slot with its spell: choose the spell from the list ([[ui:Actor.Slots.PreparedNone]] is the empty choice). A slot reads [[ui:Actor.Slots.PreparedReady]] or [[ui:Actor.Slots.PreparedSpent]], and [[ui:Actor.Slots.Use]] and [[ui:Actor.Slots.Regain]] change it. Casting offers only a prepared slot that is ready, at that slot's rank. A rest that refills slots makes them ready again and keeps the spells. Where a feature lets a caster trade slots (the Spell Blending thesis of a Four Degrees wizard), the trades are under the slots: choose which slots you give up for the bonus slot, and choose [[ui:Actor.Slots.TradeNone]] to take it back.

**Levelling up.** The [[ui:Actor.Sheet.LevelUp]] panel explains what the next level brings from the Library's class entries and which choices it forces, new feats and skill increases included. With an AI model set up, it can also suggest picks that fit the character and the story.

**Live hit points.** Hit points on the sheet and on the live table are the same number: change one and the other follows.

## Build your world {#world}

### Places {#places}

[[ui:Page.Campaign.Section.Places]] holds regions and the places inside them, which can nest (a tavern inside a village inside a coast). New places start hidden; press [[ui:Campaign.World.Reveal]] to show one to the party, and [[ui:Campaign.World.Hide]] if you showed it too soon. If its wiki page is still shared with the party, a message tells you. Setting packs can add ready-made places too. In a campaign with more than a hundred places the regions start closed: click a region to see its places, or press [[ui:Campaign.World.OpenAll]].

![Regions and places, with Reveal and Edit buttons, plus places offered by packs.](shot:places)

### Maps {#maps}

A map is a picture, such as a region, a town or a dungeon floor, with your places marked on it. Any region or place can have maps. Players open the maps you show them and see the places they already know.

**Put a map on a place.**

1. Open [[ui:Page.Campaign.Section.Places]] and find the region or place. Press [[ui:Map.Add]] on it.
2. Choose a picture: a JPEG, PNG or WebP, up to 25 MB and 67 million pixels. If it is bigger, the page says so and asks for a smaller one. [[ui:Map.Picture.Replace]] swaps it later.
3. The map starts hidden from players. Show it when you are ready (see below).

> [!WARNING]
> Once a map is shown, players see the whole picture, not only the places they know. Upload a picture that is safe for the players to see, with no secret rooms, hidden names or notes on it.

**Look around.** Zoom with + and −, or with Ctrl (Cmd on a Mac) and the mouse wheel. Press 0 to fit the picture to the screen. Move with the arrow keys or by dragging; on a phone, pinch to zoom. The side panel lists the places on the map: [[ui:Campaign.World.Reveal]], [[ui:Campaign.World.Edit]], [[ui:Map.Move]], [[ui:Map.Remove]] and [[ui:Campaign.World.OpenPage]] are on each row. [[ui:Map.Remove]] only takes the place off the map. The place stays.

**Put a place on the map.** In the side panel, under [[ui:Map.Panel.NotOnMap]], press [[ui:Map.PlaceOnMap]] on a place. Then choose its shape:

- **[[ui:Map.Placing.Pin]]:** click the map where it is.
- **[[ui:Map.Placing.Area]]:** click each corner of the area. Finish by double-clicking, by clicking the first corner again, or with [[ui:Map.Placing.Finish]]. An area needs at least 3 corners.

You can also place without a mouse. Move the cross-hair with the arrow keys (hold Shift to go ten times further). Press Enter to drop a pin. For an area, press Space at each corner and Enter to finish. Backspace takes the last corner back, and Escape stops.

**Maps inside maps.** A place can have its own map. On the map of its region, pick the place and press [[ui:Map.OpenMap]]. A breadcrumb at the top leads back up.

### Versions of a map {#maps-versions}

The same place can need more than one picture: summer and winter, before and after a siege or a fire, the ground floor and the cellar. Each is a version of the map.

1. On the map, press [[ui:Map.Version.Copy]].
2. Give the new version a label, such as Winter, After the fire or Second floor. The copy keeps the picture and the places on it. It starts hidden from players.
3. Use [[ui:Map.Picture.Replace]] to give it its own picture, and move the places that changed.

The versions are listed under [[ui:Map.Versions]]. Pick one to open it. The open version can be [[ui:Map.Version.MakeCurrent]] (the one that opens first), [[ui:Map.Version.Rename]], [[ui:Map.Version.Show]] or [[ui:Map.Version.Hide]], or [[ui:Map.Version.Delete]]. Deleting a version removes its picture and where the places sit on it, but not the places. It asks first, and it cannot be undone. A place with only one map shows "map" instead of "version", with [[ui:Map.Single.Delete]] in place of the delete button.

### What players see on a map {#maps-players}

Players see a map only when all of this is true:

- the map is shown to them,
- it has a picture, and
- they know the place it belongs to. For a region's own map, they know at least one place in the region.

On it they see only the pins and areas of places they know. A place you have not revealed stays off their map, and so does its name. A player who opens a map you showed sees the whole picture, and a nested map appears with [[ui:Map.OpenMap]] once they know that place.

To check, switch the map between [[ui:Map.View.Gm]] and [[ui:Map.View.Party]] under [[ui:Map.ViewAs]]. The players' view says why they cannot see a map yet.

> [!NOTE]
> Players do not need to reload. When you show a map, move a pin or reveal a place, their open Places page or map changes at once, and a message names the new place.

### The wiki {#wiki}

[[ui:Page.Campaign.Section.Wiki]] is a set of pages you write in plain text.

![The wiki's page list, with filters by kind, sorting, and a count of the DM-only blocks on a page.](shot:wiki-list)

- Link pages by typing a title in double brackets, like `[[The Drowned Chapel]]`: typing `[[` offers the pages you have, and the page list beside the editor puts a link where the cursor is. Backlinks list what mentions what. Hover over a link or a mention to see a card with the first lines and the picture; it shows only what the reader is allowed to see.
- The page list filters by kind (person, place, faction, quest) as well as by tag, and sorts by title or by when a page last changed.
- Mention a character with `@`, a place with `#` and an item with `$`.
- Every page starts as [[ui:Campaign.Wiki.DmOnly]]. Press [[ui:Campaign.Wiki.SharePage]] to make it readable by the whole party.
- A shared page can still hide parts of itself. Put a secret between a line `:::dm` and a line `:::` (the eye button in the toolbar, or Ctrl+Shift+H, does it for you): players never receive that text, not even its links. Change `:::dm` to `:::party` when the party learns it, and use `:::players` for what the players are told instead of the truth. The same works in a place's description and a character's history.
- Press [[ui:Campaign.Wiki.ViewAs.Party]] above a page to read it exactly as the players do.
- [[ui:Campaign.Wiki.Secrets.PlayersVersion]] beside a secret writes what the players are told instead (drafted by the AI when one is set up): you read and change it, and it goes in as a `:::players` block right after the secret.
- A block `:::for @Aria` in a character's history is read by Aria's player only, apart from the history they edit.
- To reveal a secret at the table, press [[ui:Common.Secret.Reveal]] on the block itself, or [[ui:Campaign.Wiki.Secrets.RevealEllipsis]] in [[ui:Campaign.Wiki.Secrets]] beside the page, which lists every secret on it. Either opens a dialog with the whole secret in it: reveal it to the party, or to some characters only (it becomes `:::for @Aria`). [[ui:Common.Secret.Hide]] takes it back. If a session is running, the log notes that something was revealed on the page (its title, never the secret). Players see what was revealed since they last opened a page marked [[ui:Campaign.Wiki.NewReveal]].
- **Templates** save typing. In a page (and in a place's description, a character's history and your DM notes), type a template's abbreviation and press Tab (`enc` for an encounter, `npc` for a person in brief, `dmb` for a DM-only block, `dmp` for the truth beside what players are told), or type `/` and pick one. The template goes in and Tab moves from field to field (Shift+Tab goes back, Esc stops); on a phone or tablet, the arrows on the hint under the box do the same. As in a code editor, a field waiting to be filled shows its name, greyed, and typing replaces it; a name you leave standing is taken out when you finish or save. A field used twice fills in both places. A new page can start from the outline of its kind, and a page written earlier gets a button that adds the headings it lacks. Change the built-in templates, turn them off or write your own under [[ui:Campaign.Templates.Title]] (the button at the top of the wiki); the AI writes pages to your outlines too. In a template, `$name$` is a field, `$name:text$` a field with text already in it, and `$END$` where the cursor ends up.
- A page can be a **[[ui:Campaign.Wiki.Kind.Chapter]]** of your adventure. Beside its text you set its order, the levels it is for, the places, encounters and quests that belong to it, and the chapters it leads to (more than one, when the story branches). Players never see that list, even after you share the page. The campaign book then [follows your chapters](#book-look).
- A quest can be a mystery. Open **[[ui:Campaign.Wiki.Mystery.Title]]** under its text and write what the party must work out, the clues to each part of it and where each clue is found, then who is suspected, what they say and what is true. While a conclusion has fewer than three clues, the editor tells you, because players miss clues. Players never see any of this, even after you share the quest. In your edition of the campaign book it becomes a table, and each place, person or fight lists the clues found there.
- A faction can have plans. Open **[[ui:Campaign.Wiki.Faction.Title]]** under its text and write what it wants and hides, who is in it with their role and their own aims, and how it stands with other factions and people, including what it holds over them. Players never see any of this, even after you share the page. In your edition of the campaign book it becomes tables, and each person's entry says which factions they belong to and who has something on them.
- Every place already has a wiki page of its own, and a page can be put on the map, or promoted into the cast.
- Players can leave notes on any page they can read.

![A wiki page as the DM sees it: a DM-only secret with what the players are told instead, and the card a link shows on hover.](shot:wiki-page)
![Writing a page: typing double brackets offers the other pages, and the bar under the text says the changes are not saved yet.](shot:wiki-edit)

### Lore {#lore}

[[ui:Page.Campaign.Section.Lore]] is for facts. Each fact is visible to the DM only, revealed to one character who then knows it, or shared with the whole party. Add one with [[ui:Campaign.Lore.AddFact]]. Mention @characters and #places in its details, or link a `[[page]]`, and the fact shows on their pages and sheets too; a page or sheet has a button to write one more about it. The DM also finds every secret of the wiki here, with who it is revealed to, and players find what the wiki revealed to them, newest first. In a long campaign the page opens on the first 30 of each; the button below them shows more, and the search looks through all of them.

![The lore page: facts with their visibility.](shot:lore)

## The Library and homebrew {#library}

[[ui:Page.Campaign.Section.Library]] is your rules reference: classes, subclasses, species, backgrounds, feats, spells, creatures, conditions, languages, equipment, magic items and a rules glossary. Search by name, tag or text, and filter by type.

![The Library showing creatures, with a creature's entry open on the right.](shot:library)

The DM can extend it:

- [[ui:Campaign.Library.NewHomebrew]] walks you through writing an equipment item, class, subclass, feat, spell or creature of your own, or, in a system that allows them, a [condition](#conditions). Homebrew starts hidden from players. For a weapon, a spell or a feat, the [[ui:Wizard.Step.Rolls]] step asks for its dice, damage type, magic bonus and saving throw, so the sheet and the table roll it as they roll a published one. Under “[[ui:Actor.Grants.Title]]” a feature can change the character's numbers or train a skill: choose the skills list and press the skills. In Four Degrees a creature's spells are picked rank by rank. Your own creatures can be added straight to a running fight by name, like any other.
- [[ui:Campaign.Library.HomebrewCopy]] on any entry makes your own editable variant of it.
- [[ui:Campaign.Library.ImportFromCampaign]] brings homebrew over from another campaign you run.
- [[ui:Campaign.Library.ExportPack]] saves homebrew as a pack file, all of it or only entries carrying a tag you choose, and [[ui:Campaign.Library.ImportPack]] loads one. That is how you share a set of rules with another DM.
- [[ui:Library.Word.Recommended]] or [[ui:Library.Word.OffLimits]] on the page of a class, a spell, an item or anything else a character picks tells players what fits your campaign, with a line on why. They see what you recommend first, and can't pick what is off limits. A character who already has it keeps it.
- Your players can bring ideas too, and all of them wait for you under [[ui:Page.Campaign.Section.Requests]]. [[ui:Actor.Own.Ask]] in a character's inventory sends you an item they made up, in their own words and with whatever numbers they know. It waits there, where you approve it, change it first, or turn it down and say why. Until you approve it, it changes no numbers on the sheet. Once approved, it joins your homebrew and goes into the character's inventory. A new request and your answer show at once on pages that are already open.
- [[ui:Actor.Ideas.Add]], under a character's history, does the same for the world: an old teacher, a gang they left, the street they grew up on. With an AI model set up, [[ui:Actor.Ideas.Suggest]] offers the player a few to choose from. Approve one, changed if you like, and it becomes a wiki page. You decide who reads it: only that player, or the whole party. If the wiki already has a page by that name, hidden or not, only you are told.

To add a whole new game system, or a setting pack, write YAML files and drop them in your `content` folder. The format is described in [the content pack documentation](https://github.com/myarichuk/TTRPG.Codex/blob/main/docs/CONTENT_PACKS.md). Systems released with the app, such as the four-degrees d20 system with its player book and its monster book, are installed from the app: see [More game systems](../install/#systems).

### Campaign conditions {#conditions}

A **campaign condition** is a condition you make up for your table: a curse, a haunting, the cold a ghost leaves behind. The SRD system and the four-degrees system allow them.

- **Make one.** Press [[ui:Campaign.Library.NewHomebrew]] and choose the condition type. After the basics there are three steps: what it does, what it brings and how it ends. A condition can be text only. Only effects the character sheet can apply are offered, and a problem shows beside its field and stops you saving. A condition can also have a value that counts up and down and steps down by itself. While someone holds a condition, it cannot be renamed or deleted.
- **Or ask the AI.** A chat in the [[ui:Page.Campaign.Section.Build]] can propose one. As always, you review it and nothing is saved until you apply it.
- **Put it on a creature.** At the table, the condition list in a creature's panel shows campaign conditions after the book ones. [[ui:Combat.Lasts.Label]] says how long it stays: [[ui:Combat.Lasts.Rounds]], until that creature's next rest or moment (you can ask for it to come more than once), or [[ui:Combat.Lasts.UntilRemoved]]. It starts at the ending you wrote. A condition with a value has no such choice: it ends when its value reaches 0. [[ui:Combat.Reason.Label]] adds a few words that show on the condition and in the log. You can remove it early, as with any condition.
- **Players see what it does.** Anyone who can see the creature can open its condition and read the name, the text, the effects and the ending. Nothing about an applied condition is hidden. The condition stays out of the players' Library until you publish it.
- **Suggest it where it fits.** A place has a [[ui:Campaign.World.Conditions]] list, and a prepared encounter has [[ui:Encounters.Field.Conditions]]. While a fight is set at that place, or at a place inside it, or runs from that encounter, the table shows them first as buttons above the condition field, and one press adds the condition with its own ending. Nothing is added by itself, and players never see these lists.
- **Text that is no condition.** A name that matches nothing is still added as a mark that changes nothing on the sheet. [[ui:Combat.FreeText.Make]] opens the form with that name filled in.

## Prepare encounters {#encounters}

A **prepared encounter** is a fight you set up before the session: where it happens, which creatures are in it, how many, and what to remember when it starts. Only you see it. Players see nothing until you start it at the table, and then only what the table always shows them.

Open [[ui:Page.Campaign.Section.Encounters]] (it is for the DM only). Each row shows the encounter's name, its place, its creatures, a difficulty band when the system can give one, and its status: [[ui:Encounters.Status.Draft]], [[ui:Encounters.Status.Ready]] or [[ui:Encounters.Status.Ran]], with how many times it ran. Search by name, or filter by place and by status. Press [[ui:Encounters.New]] to prepare one.

![The Encounters page: three prepared encounters with their place, creatures, a difficulty band and a status.](shot:encounters)

### Write the encounter {#encounters-editor}

1. Give it a name, choose its place from your [[ui:Page.Campaign.Section.Places]] and set its status. Leave it as [[ui:Encounters.Status.Draft]] while you are still working: the table offers only the ready ones.
2. Write notes that only you see: tactics, terrain, what sets it off and how it can end.
3. Add creatures from the add panel. The [[ui:Encounters.Add.Library]] tab searches the Library's creatures and your homebrew. The [[ui:Encounters.Add.Cast]] tab adds someone already in your cast, such as a named NPC. [[ui:Encounters.Add.Shortlist]] adds every creature on your Bestiary shortlist. Adding the same creature again raises its count.
4. Set how many of each in the count box (up to 20), and add a short note, such as where it waits. Tick [[ui:Encounters.StartsHidden]] on a creature that should be hidden when the fight starts, like an ambusher.
5. Press [[ui:Encounters.Save]].

A cast member is one person, so its count stays at 1. Player characters cannot be in an encounter. If a creature or place is later deleted, the encounter keeps its name and warns you instead of dropping it.

![The editor: the lineup with counts, one creature starting hidden, and the Difficulty readout below it.](shot:encounter-editor)

### The difficulty readout {#encounters-difficulty}

When the game system has a rule for rating a fight, the [[ui:Encounters.Difficulty.Title]] panel reads your lineup against your party and names a band, and it follows the lineup as you edit, before you save. It follows that system's own rule. For the bundled 5e SRD system it is the SRD's XP budget: every character of the party has a budget for their level, the budgets are added up, and the creatures' XP is counted against the total. The panel shows the result ("Moderate: 2350 XP for 4 characters of level 5") and where each band ends. A lineup past the last band reads "Above High".

The party is the campaign's player characters, at the level on each sheet (companions do not count). To try another party without changing anything, press [[ui:Encounters.Difficulty.Different]] and set a number of characters and a level; it is only for looking and is not saved. A creature with no XP value, as a homebrew one may be, is named and left out of the total. The list and the table's picker show the band as a small tag, but only when the campaign has characters to rate for. A system with no rule for it shows no readout at all.

[[ui:Encounters.Numbers.Edit]] opens every number behind the readout, in any system that has one. What you save counts for the whole campaign; a number you leave as it is follows the system. [[ui:Encounters.Numbers.Fill]] brings the system's back. Some systems come with an estimate because their book's numbers are not imported yet: the readout then says [[ui:Encounters.Numbers.Estimate]], and pressing that tells you more.

### Hazards at the encounter's place {#encounters-hazards}

The [[ui:Encounters.Hazards]] panel of the editor lists the hazards placed at the encounter's place or inside it, with their state. A complex hazard, one that takes its own turn, has a tick, [[ui:Encounters.Hazards.JoinsOrder]], on by default: untick it to leave that hazard out of this encounter. A hazard that is disabled or already set off cannot join, and the editor says so. A simple hazard never joins the order.

To place a complex hazard from here, open the [[ui:Encounters.Add.Hazards]] tab of the add panel, pick one from the Library or your homebrew, and save: it is placed on the encounter's place (a place holds one hazard). Other hazards are placed on the place's page in [[ui:Page.Campaign.Section.Places]].

### Prepare a challenge {#encounters-challenges}

In a system that rolls skill checks, the editor has a [[ui:Encounters.Challenges]] panel for moves you expect: crossing a rope bridge, stopping a runaway cart. Press [[ui:Encounters.Challenges.Add]], name it, and set the rolls and what comes of them, as in [a challenge at the table](#challenge). Then press [[ui:Combat.Challenge.Keep]] and save the encounter. You choose who tries it at the table. An encounter can hold challenges and no creatures at all.

For a trap that can be noticed, disarmed or set off, place a hazard instead.

At the table, press [[ui:Combat.Challenge]] and pick it under [[ui:Combat.Challenge.Prepared]]. The form fills in: choose who tries it and ask for the roll. The encounter does not have to be running, or even ready. Players see nothing of it until you ask.

### Start it at the table {#encounters-run}

1. Start the table, then press [[ui:Combat.Prepared.Open]] beside [[ui:Combat.StartEncounter]]. The list shows the ready encounters and the ones that already ran, those at the place you used last first, each with its place, creatures and band.
2. Press the encounter's name. The table asks first how many creatures and hazards will join; press [[ui:Combat.Prepared.Start]].
3. Its creatures join the cast and roll initiative by the system's own rule, as if you had rolled for them yourself. Creatures set to start hidden stay hidden from the players. Complex hazards at its place join the order too, hidden, with a roll only you see. The table's place is set, so the Hazards panel shows that place, and the encounter's notes wait in a folded panel on the table that only you can open.
4. Player characters are not rolled for you: add them with [[ui:Combat.AddToInitiative]], where one button rolls for the whole party.

The encounter is then marked as run, and the list says when. You can run it again. From the editor, [[ui:Encounters.Start]] does the same while a table is running; save your changes first.

To bring another prepared encounter into a fight that is already running, press [[ui:Combat.Prepared.OpenAdd]]. The fight keeps its place. The confirmation counts only the creatures who are not in the fight yet, and names those who already are; when nobody new would join, it does not ask and tells you why. A complex hazard that joins from a plan at another place is listed on the Hazards panel, with its place, for as long as it is in the order.

![The table's list of prepared encounters, opened beside the usual way to start a fight, with each one's place, creatures and difficulty band.](shot:encounter-start)

### Build one with AI {#encounters-ai}

[[ui:Encounters.BuildWithAi]], on the list and in the editor, opens a chat in the [[ui:Page.Campaign.Section.Build]]. Describe the fight; the model reads the place, its hazards, your party and the Library, and proposes an encounter. It can also change or delete the ones you have. As everywhere in the world builder, you review each proposal and **nothing is saved until you apply it**. The AI never starts an encounter. See [Optional AI](#ai).

## Run the table {#table}

This is the part you use at the table.

1. Open [[ui:Page.Campaign.Section.Table]] and press [[ui:Combat.Console.StartTable]]. Every player's page attaches to the running table; until then they see “[[ui:Combat.Console.WaitingDm]]”. Players press [[ui:Campaign.Overview.JoinTable]].
2. Add combatants with [[ui:Combat.AddToInitiative]]: pick someone, then either roll a d20 for them or type their total and press [[ui:Combat.Set]]. One button above the list rolls for the whole party at once. Use [[ui:Combat.QuickAdd]] to search the Library and drop a monster straight in. A player can also roll for their own character ([how](#players-view)). To bring in a whole fight you prepared earlier, press [[ui:Combat.Prepared.Open]] instead ([how that works](#encounters-run)). In a system without initiative, such as Forged in the Dark, nothing is rolled: whoever you add joins at the end of the order.
3. Press [[ui:Combat.NextTurn]] to move through the order ([[ui:Combat.Previous]] steps back). The active turn is highlighted, and the round counter advances.
4. Click a combatant to open their controls. Apply damage or healing, add temporary hit points, and add a condition and choose how long it lasts: a number of rounds that counts down by itself, until the creature's next rest, or until you remove it ([how that works](#conditions)). Death saves, hit dice, spell slots and exhaustion are tracked here as well. A rest pressed on a character's own sheet does the same as one at the table: hit points and hit dice come back with the slots. Pressed the wrong button? The undo button in the same panel takes back the last change to that creature.
5. The dice tray rolls any expression such as `1d20` or `2d6+3`. Tick **[[ui:Combat.SecretRoll]]** and only you see the result.
6. The [[ui:Combat.Notes.Tab]] tab on the edge of the screen holds quick notes you can mention people and places in. They flow into the session log. An unfinished note in the notebook waits for you while you move between the campaign's pages.
7. When the fight is over, press [[ui:Combat.EndEncounter]]. When the evening is over, press [[ui:Combat.EndTable]].

![The live table: initiative order, hit-point bars, condition badges and the dice tray.](shot:table)

**Controls that come from the system.** A system can add controls to a creature's panel, and they appear only when they apply. A creature with a shield equipped can raise it on its own turn, and the shield counts for armor class until the start of its next turn. In the four-degrees system a character with Shield Block can stop part of a blow with the raised shield: tick it on the damage, and what the shield does not stop hurts them both. The shield keeps its own hit points, breaks, and is repaired on the character's sheet. A melee weapon that can be thrown has a second row for throwing it. An attack made as a reaction, such as a Reactive Strike, is a choice beside the number of the attack, and takes no penalty. A hero point can be spent to roll a check again, and the second roll must be used. A companion or familiar spends its owner's hero point, and the table says who paid. When a character's dying value rises and it has hero points, its owner and the DM are offered to spend them all to avoid death: that takes back the rise, not the damage. In a system with nonlethal damage, the damage box has a [[ui:Combat.Nonlethal]] tick, already ticked after a strike with a nonlethal weapon, so a character brought to 0 is unconscious instead of dying. In a system with hit locations, the damage box has a [[ui:Combat.HitLocation]] list. A condition that keeps hurting, such as persistent damage in the four-degrees system, asks for [[ui:Combat.Ongoing.Dice]] and [[ui:Combat.Ongoing.Type]] when you add it. Pressing [[ui:Combat.NextTurn]] at the end of that creature's turn then rolls the damage, takes it off, and rolls the flat check that may end it. Fire and bleeding are kept apart, each with its own check, and one undo takes the whole step back. A condition that asks for a flat check, such as Concealed or Stupefied, has a button that rolls it. In that system typed damage also counts the creature's weaknesses, resistances and immunities; one with an exception, such as “except silver”, is left to the DM. A character knocked out on another creature's turn moves in the order to just before that creature. A condition that comes from what is carried, such as Encumbered, says so and has no remove button, because it goes when the load does. The DM can [[ui:Combat.Waive]] such a condition for one character, with a reason if they like, and [[ui:Combat.WaiveLift]] later. While it is waived it stays in view, struck through, and changes nothing.

### Moves the rules don't cover {#improvise}

A half-orc picks up a goblin and throws him at his friends. No rule says how, so the DM has two buttons above the order: [[ui:Combat.Improvise]] to play a move as it comes, and [[ui:Combat.Challenge]] to set up its rolls and results first.

Press [[ui:Combat.Improvise]] and a panel opens for the whole table. From then on, everything that happens belongs to the move, in any order.

- **Tell it.** You and the players add lines: what someone does, with dice to roll or the total from real dice if there was a roll. A player speaks for their own character.
- **Change anyone.** Under [[ui:Combat.Improvise.Change]], pick anybody at the table, in the order or not. You get the same controls as in the order: damage and healing, conditions, rests, and what they carry. Only the DM has them.
- **Take a step back.** While the move is open, a creature's undo button goes back one change at a time.

Press [[ui:Combat.Improvise.Done]] and the session log tells the move as one story, under the name you gave it. One press on [[ui:Combat.Challenge.UndoAll]] takes back everything it changed, as long as nothing else has changed those creatures since. The move also ends with the turn, unless you tick [[ui:Combat.Improvise.KeepGoing]]. This works in every system.

### Plan the rolls first: a challenge {#challenge}

When you already know what has to be rolled, press [[ui:Combat.Challenge]]. The button is there in systems that roll skill checks (the D&D SRD, Four Degrees and Black Flag). A challenge made during an improvised move becomes part of it.

1. Name the move, choose who tries it and what they roll: a skill, a saving throw or an attribute. They roll against a number you set, or against each target's own roll. On a tie the target holds.
2. Tap everyone it hits, then say what happens [[ui:Combat.Challenge.Works]]: damage, a condition, or both. The damage is rolled once for all of them. Open the line below it to say what happens to the one who tries when it goes wrong.
3. For a player's character, press the button that asks for the roll. The player sees the name of the move, what to roll and one button. A player who rolls real dice types what the die showed instead, and the app adds the bonus. Tick [[ui:Combat.Challenge.HideDc]] to keep the number to yourself. For anyone else, or in a hurry, press [[ui:Combat.Challenge.RollNow]].

The damage and conditions land at once, and the session log tells it as one line. [[ui:Combat.Challenge.UndoAll]] takes everything back together, as long as nothing else has changed those creatures since.

A move can take up to four rolls: the monk runs, then leaps off the burning hobgoblin. Press [[ui:Combat.Challenge.AddRoll]] for each. They are made in order, a player presses once for each, and the first miss ends the move. The last roll decides the result.

In a system with more outcomes than success and failure, such as Four Degrees, a critical success multiplies the damage as that system says. Below the form, each such outcome can have a result of its own. A homebrew system that declares its own outcomes gets them here too.

A lasso or a net can hold someone until they get out: choose a check under [[ui:Combat.Challenge.Escape]] and the number to reach. The condition then has a button that rolls it, for you and for the character's player, and a success takes the condition off.

You can also set one up before the session: see [Prepare a challenge](#encounters-challenges).

### What players see {#players-view}

Players follow the same initiative order and see changes the moment you make them. A player's own character comes first on the page, as a full card above the order, and the card says [[ui:Combat.YourTurn]] when it is. They see exact numbers for their own characters, while creatures show only how they look ([[ui:Combat.Hp.Healthy]], [[ui:Combat.Hp.Bloodied]] and so on), and hidden NPCs do not appear in the order at all. While a hidden creature acts, the turn banner reads “[[ui:Combat.SomeoneUnseen]]”, as a DM pauses behind the screen; its name, rolls and place in the order stay hidden. A roll made from a card shows its result right under the button, as well as in the dice log. Whoever rolled can write a short note beside the roll (what it was for), and so can you, on any roll. Everyone who sees the roll sees the note, who wrote it and whether it was edited; earlier wordings are not kept, and the roll itself never changes. On a phone the table is laid out for one hand.

Once a fight has begun, a player whose character is not in the order yet has a button on the character's card that rolls its initiative and puts it in. It works once per fight, and never for a dead character. If the DM takes a character out of the order, only the DM can put it back in that fight. Features that heal, such as Second Wind in the D&D SRD, roll the healing and apply it when the player uses them. A Druid's Wild Shape gives its temporary hit points the same way, and an Orc's Relentless Endurance has a button that works at 0 hit points.

![A player's phone: their own character's card first, above the initiative order.](shot:phone-table)
![A player's phone: the initiative order and a character sheet.](shot:phone-sheet)

## After the session {#after}

Open [[ui:Page.Campaign.Section.Sessions]] and choose the session. Everything that happened at the table is in its event log: rolls, damage, conditions, turns. Game terms in the lines, such as damage types, conditions and feature names, read in each person's own language where the system or its translation has them.

- **Recap.** Write what the party should remember, or press [[ui:Session.Prefill]] to start from the log. If you have already written something, it asks before it replaces it. Once it is saved, the players can read it.
- **DM summary.** A separate, secret summary for you. It can include things the players never saw.
- **Table notes** can be private to their author or shared with the party.
- **My journal** is each person's private notebook, one entry per session or free-standing. Nobody else sees it, not even the DM.

Saving a session as finished while its table is still open asks first, then closes the table too. While a fight is running, end the fight first.

One [[ui:Common.Save]] at the bottom of the page saves everything you changed here, the recap, the summary and your journal alike; Ctrl+S does the same. The DM can remove a session with [[ui:Session.Delete.Label]], though not while the table is running it.

![A session page with the recap editor, the private journal and the event log.](shot:session)

With an AI model set up, [[ui:Session.DraftAi]] writes a first draft of the recap. The player draft is built only from material the players could see; secret rolls and private notes never reach it.

## Print your campaign as a book {#book}

[[ui:Page.Campaign.Section.Book]], under [[ui:Page.Campaign.Group.Publish]] in the campaign's side rail, opens the book on a page of its own, for the GM only. The campaign's [[ui:Page.Campaign.Section.Overview]] shows it too, with a button that makes the PDF at once: players do not see the book, and its pages and files are refused to them. It turns the campaign into a book you can edit, then print as a PDF: a title page with the campaign cover, a contents page, and chapters in the order of a published adventure: an introduction, the story so far (the sessions), the places, the lore and a compendium of the wiki pages, then the people the party meets and the homebrew as appendices. The players' own characters are not in it. The book is built on the server's own machine from what the campaign holds. Nothing is sent anywhere unless you choose an AI step, and each of those shows its cost first.

The book opens on its finished pages, as they print. **[[ui:Campaign.Book.Page.Edit]]** in the bar on top opens the editor, and **[[ui:Campaign.Book.Page.Read]]** goes back.

The editor has the chapters on the left, the chapter's text in the middle and the printed pages on the right, and a dock below with three tabs: **[[ui:Campaign.Book.Draft.Ai.Title]]**, **[[ui:Campaign.Book.Tab.Art]]** and **[[ui:Campaign.Book.Draft.Problems]]**. Drag the bar between the text and the pages to change their widths, or focus it and press Left or Right. While you edit, the address names the edition and the chapter, so a reload or a link comes back to the same place.

![The campaign book as it opens: the finished pages, with Edit and Download PDF above them.](shot:book-panel)

### Pick an edition {#book-editions}

Choose the edition in the bar at the top before anything else. Each edition is a separate book with its own pictures and its own edits.

- **[[ui:Campaign.Book.Edition.Party]]** is made from exactly what a player may read. Hidden characters, DM-only pages and secrets are left out, not blacked out, and a character the party has not met appears under their public description only. This is the one to hand out.
- **[[ui:Campaign.Book.Edition.Dm]]** has everything you can see, with your secrets in boxes. Keep it behind the screen.

### Look, language and paper {#book-look}

Press [[ui:Campaign.Book.Page.Edit]]: the theme list in the bar sets the look. A new book starts in [[ui:Campaign.Book.Draft.Theme.folio]], bright, with cream paper, illuminated initials and painted edges; [[ui:Campaign.Book.Draft.Theme.ashen-vellum]] is dark and weathered; [[ui:Campaign.Book.Draft.Theme.plain]] is black on white and saves ink. Under the three dots you pick the language and the paper (A4 or Letter). The pages on the right are what the PDF is printed from, and **[[ui:Campaign.Book.Draft.Download]]** prints them as they are. A book you have not touched already follows the campaign, so for a quick copy open the page and download it.

**[[ui:Campaign.Book.Template]]**, beside the theme, sets how the book is divided into chapters. The [[ui:Campaign.Book.Template.world]], which the book of a campaign without chapters starts in, has a chapter for each region: what is going on there, then each place with its lore, its map, the people met there and the fights you prepared for it (maps you have not shown to the players, and the fights, are in your edition only). A person belongs to the place that mentions them, so mention people and places with `@` where you write about them. The [[ui:Campaign.Book.Template.adventure]] follows the chapters you wrote in the wiki, and a campaign that has any starts in it. In your edition each chapter opens with a table of its levels, places, quests, encounters and where it leads. Then comes everything that belongs to it. What is in no chapter goes to the gazetteer and the pages after them. The players' edition has only the chapters you shared. The [[ui:Campaign.Book.Template.investigation]] opens with your mysteries, the quests you gave clues to: what really happened, a table of the clues and another of the suspects. The world follows, as in the [[ui:Campaign.Book.Template.world]]. You choose this layout yourself, and it changes your edition only. The [[ui:Campaign.Book.Template.intrigue]] opens with your factions in one chapter: a table of what each wants, hides and whom it holds something over, then each faction with its people. The places after it list who is found there. The players' edition has the factions you shared, without your plans. The [[ui:Campaign.Book.Template.one-shot]] is a short book to run one evening from: what is going on, a table of the scenes with who is there and what is prepared for them, then the scenes in the order your places have. In your edition every creature you prepared, homebrew or from the Library, has its stat block beside the fight, and the book ends with the credits their licences ask for. The [[ui:Campaign.Book.Template.classic]] has a chapter for each kind of entry. You can choose one for each edition in the book, or one for the whole campaign in [[ui:Page.Campaign.Section.Settings]]. Your edits move with their entries, and whatever has no place in the new layout is kept in a chapter of its own.

When the campaign has only one region, a chapter for the region would be the whole book. Its large places, those with most of a page or more to say, then become chapters of their own, and the region's chapter keeps the quests, the factions and the smaller places. If you add a second region later, the chapters are laid out anew and your edits move along.

A wiki page about a place or a person is printed with that place or person, numbered copies of a creature share one entry, and names with nothing written about them become one line. Short chapters share a page. If you want each chapter on a page of its own, press [[ui:Campaign.Book.Page.Edit]] and add `.page { --book-flow: pages; }` on the [[ui:Campaign.Book.Source.Style]] tab.

To change the words, press [[ui:Campaign.Book.Page.Edit]] and type in the middle pane.

### Open the editor {#book-editor}

1. Open [[ui:Page.Campaign.Section.Book]], choose the edition and press [[ui:Campaign.Book.Page.Edit]].
2. The page has three panes: the chapters on the left, the chapter's text in the middle and the printed pages on the right. Fold the chapters or the preview with the small button on their headers when you want more room.
3. Type in the middle pane. It is Markdown, and the pages on the right follow as you type. Changes are saved on their own: the title says *[[ui:Campaign.Book.Draft.Unsaved]]* until they are, then *[[ui:Campaign.Book.Draft.Saved]]*. If the connection drops, keep typing: the text is saved when it comes back. If the page has to load again before that, it offers the unsaved text with **[[ui:Campaign.Book.Kept.Back]]**. A book open in two tabs is saved from one of them; the other says so and stops taking text, and **[[ui:Campaign.Book.Draft.Reload]]** there carries on from the saved book.
4. Under the panes, the dock has four tabs: [[ui:Campaign.Book.Draft.Ai.Title]], [[ui:Campaign.Book.Tab.Art]], [[ui:Campaign.Book.Draft.Problems]] (what needs your attention) and [[ui:Campaign.Book.Cheats.Title]] (what you can write, with [drawn examples](#book-cheats)).
5. The theme list in the toolbar sets the look: [[ui:Campaign.Book.Draft.Theme.folio]] (what a new book starts in), [[ui:Campaign.Book.Draft.Theme.ashen-vellum]] or [[ui:Campaign.Book.Draft.Theme.plain]]. Under the three dots, **[[ui:Campaign.Book.Theme.Open]]** brings in a Homebrewery theme of your own.

![The book editor: chapters, the Markdown of the Cast chapter, the printed pages beside it, and the Ask AI bar below.](shot:book-editor)

> [!TIP]
> The three dots also hold **[[ui:Campaign.Book.Draft.StartOver]]**, which throws away your edits and makes the book again from the campaign. It asks first.

### See what you can write {#book-cheats}

The [[ui:Campaign.Book.Cheats.Title]] tab under the panes lists every block: boxes, stat blocks, tables, picture shapes and breaks. What the book's theme adds comes first.

1. Pick a block. It is drawn beside the list as this theme prints it, with the Markdown that makes it.
2. Some blocks come in variants, such as `torn`, `oval` and `round` for a picture. Press one to see it.
3. Put the cursor where the block should go and press **[[ui:Campaign.Book.Cheats.Insert]]**. If you selected some text first, the block goes around it.

![The Cheat sheet tab: the list of blocks, the Markdown of a handwritten note, and the note drawn on the page.](shot:book-cheats)

### Arrange things on the page {#book-arrange}

Click a stain, a picture, a note or any other box, even one from a brew you pasted, in the pages beside the text. It gets a frame, and the cursor goes to its line.

1. Drag it to move it. The square handle changes its size and the round one turns it (hold Shift for steps of 15 degrees).
2. The bar under it has more: **[[ui:Campaign.Book.Arrange.Shape]]**, colour and strength for a stain, a copy, and delete. For a picture with a painted edge, choose whether you move the picture or its edge.
3. **[[ui:Campaign.Book.Arrange.Back]]** puts a picture or a note back where it is written.

Every change is written into the text as Homebrewery markup, and one undo takes it back. With the keyboard, go to the bar's move button: the arrows move, Alt with up and down changes the size, and Alt with left and right turns.

A click on any other paragraph, list or table goes to the line where it is written, in whichever chapter that is. To stop that, turn off **[[ui:Campaign.Book.Preview.Follow]]** over the pages.

![A stain selected on the page: a frame with handles, the bar under it, and its line in the text.](shot:book-arrange)

### Handwritten notes and page borders {#book-folio}

The [[ui:Campaign.Book.Draft.Theme.folio]] theme has two blocks of its own. Typing `{{` in the chapter's text offers both, and the [[[ui:Campaign.Book.Cheats.Title]]](#book-cheats) tab draws them. A book in this theme also opens with a short list of the same: a comment at the top of the first page's text. It never prints, and you can delete it.

- `{{note,scrap` prints a few handwritten words on a scrap of paper. Each note lies at a slight angle of its own. To set the angle yourself, write it: `{{note,scrap,rotate:4deg`.
- Chapters take turns with three page borders: vines, stars and ferns. `{{page-border,dungeon}}` above or under a chapter's title changes the border from that page to the chapter's end. The names are `vine`, `star`, `fern`, `dungeon` and `none`.

### Paste a Homebrewery brew {#book-paste}

A brew you made at Homebrewery works here as you wrote it.

1. Pick the theme **[[ui:Campaign.Book.Draft.Theme.homebrewery]]** and open the chapter the brew should go in.
2. Paste the brew's text into the chapter, and its CSS into **[[ui:Campaign.Book.Source.Style]]**.
3. Wait a moment. The server fetches the pictures, fonts and stylesheets it names by web address, once, and keeps them with the book. What it could not fetch is listed under [[ui:Campaign.Book.Draft.Problems]], with the reason.

Stains (`{{watercolor3}}`) and picture edges (`{{imageMaskEdge2}}`, `{{imageMaskCorner5}}`, `{{imageMaskCenter1}}`) work with the places, sizes and turns you gave them. The shapes are our own, so their outlines differ from Homebrewery's. SVG pictures are not taken.

### When the campaign changes {#book-stale}

A chapter you have not edited quietly follows the campaign. A chapter you have edited never changes by itself. When the campaign moves on, it shows a notice, and you choose:

- **[[ui:Campaign.Book.Draft.Merge.Button]]** takes in the campaign's changes and keeps your edits. It works one entry at a time, and you review each change before it is kept. Only an entry that both you and the campaign changed ever needs an AI model, and the cost is shown first. Choose [[ui:Campaign.Book.Draft.Merge.WithoutAi]] to merge with no model at all: those entries then show the campaign's text, and you reject it to keep yours.
- **[[ui:Campaign.Book.Draft.Regenerate]]** replaces the chapter with a fresh one from the campaign. Your edits to it are gone, but **[[ui:Campaign.Book.Draft.Undo]]** brings them back.
- **[[ui:Campaign.Book.Draft.Keep]]** dismisses the notice until the campaign changes again.

![A chapter you edited, after the campaign changed: the notice with its three choices.](shot:book-stale)

### What seems too short {#book-thin}

Published adventures have an introduction that sets things up, and say enough about each place to run it. The **[[ui:Campaign.Book.Draft.Problems]]** tab lists what your book lacks beside them, under **[[ui:Campaign.Book.Thin.Title]]**: places, people, quests and factions that the rest of the book leans on but that say very little, and missing parts such as the adventure's background and hooks. It is advice. It never prints and it stops nothing.

- **[[ui:Campaign.Book.Thin.Write]]** drafts the missing text from what your book already says. You see the cost first, then review the text, and only what you accept goes in. The secrets in your book are not sent.
- **[[ui:Campaign.Book.Thin.Edit]]** puts the cursor in the right place, under a heading if the part needs one.
- **[[ui:Campaign.Book.Thin.Fine]]** puts the mark away until that text changes.

What you write here goes into the book, not into the wiki.

![The Problems tab: parts the book lacks and entries that seem too short, each with its three buttons.](shot:book-thin)

### Fit pages {#book-fit}

Text does not always break into pages where you would like. **[[ui:Campaign.Book.Draft.Fit]]** lays the book out as it prints and writes a page break wherever a page runs over. Run it again after you edit. Anything too tall for a page even on its own is listed on the [[ui:Campaign.Book.Draft.Problems]] tab, so you can shorten or split it before it prints cut off.

### Pictures {#book-pictures}

The [[ui:Campaign.Book.Tab.Art]] tab of the dock is the tray. It shows every place a picture can go: the cover, above a chapter, and beside an entry. For more room, drag the dock's top edge, or press the up arrow key on it; a double-click puts it back.

- **Your own pictures.** [[ui:Campaign.Book.Art.Upload]] puts one in a place (PNG, JPEG, WebP, GIF or AVIF, under 6 MB). [[ui:Campaign.Book.Art.Replace]] and [[ui:Campaign.Book.Art.Remove]] change it later. A picture added in the party edition prints in both books. One added in the GM edition prints in the GM book only.
- **The art director.** With a text model set up, **[[ui:Campaign.Book.Art.Suggest.Start]]** reads a short outline of the edition, without secrets, and suggests what each picture could show. Before it sends anything, the tray says how many requests it needs, about how many tokens, and the cost if you entered prices. Suggestions are text only.
- **Drawing.** With a picture model set up, tick the places you want drawn, choose a style for the whole book, and read the cost: the number of pictures and the price of each. Nothing is drawn until you press **[[ui:Campaign.Book.Art.Draw.Pick]]**. The picture a place already has is kept among its versions; if the place already has three, the tray says first which one a new drawing drops.
- **Versions.** A place keeps up to three pictures, whether you added them or the model drew them, and only the one in use prints. Open the place's versions to see them, press **[[ui:Campaign.Book.Art.Versions.Use]]** to switch, or **[[ui:Campaign.Book.Art.Versions.Delete]]** to remove one for good (it asks first). **[[ui:Campaign.Book.Art.Remove]]** only takes the picture out of the book: it stays among the versions, so you can put it back.
- **Small pictures and scenes.** Every entry can have one small picture that closes it, listed as "Small picture after" the entry. Each session of the Chronicle, in both editions, also has a place for a scene picture. The art director may suggest both, and they work like any other place.
- **In the text.** Under the heading of an entry that has no picture, the editor shows a small chip. **[[ui:Campaign.Book.Chip.Add]]** uploads a picture, or asks the art director about that chapter with the cost first. Once a place has a suggestion, the chip shows it. Point at it, or press Alt+Enter in the text to move to it, and it shows exactly what the picture model would be sent and the price. **[[ui:Campaign.Book.Chip.Draw]]** asks once more, with the cost, before anything is drawn. The finished picture is written under the heading as one change, which Ctrl+Z takes back. A chip is never part of the text or the PDF. Turning off **[[ui:Campaign.Book.Draft.Assist]]** hides the chips.

![The Pictures tab: the places for pictures, the versions of one picture, the art director's suggestions and the drawing choices, before anything is run.](shot:book-art)

> [!NOTE]
> Both steps use the models from [[ui:Layout.User.AiSettings]], and bill your provider. Without a model the tray says so and everything else keeps working. Your own picture style from AI settings, if you set one, is used for every picture in place of the style choices.

### Optional AI {#book-ai}

All of this is optional, and it never runs by itself. Nothing reaches a model before you press a button, and the editor shows the cost first. Secrets are never sent: they are cut out before a model reads the text and put back afterwards.

- **Ask AI.** In the editor's [[ui:Campaign.Book.Draft.Ai.Title]] tray, select a passage, or nothing for the whole chapter, then press a preset: **[[ui:Campaign.Book.Draft.Ai.Preset.shape]]**, **[[ui:Campaign.Book.Draft.Ai.Preset.shorter]]**, **[[ui:Campaign.Book.Draft.Ai.Preset.readaloud]]** or **[[ui:Campaign.Book.Draft.Ai.Preset.tidy]]**. Or type what you want, such as "in the voice of a ship's log", and press **[[ui:Campaign.Book.Draft.Ai.Ask]]**.
- **As the book.** [[ui:Campaign.Book.Draft.Ai.Preset.shape]] rewrites a chapter the way this game's published books read, one entry at a time, from the campaign's notes. The three dots hold **[[ui:Campaign.Book.Draft.ShapeBook]]**: it goes chapter by chapter, and you review each chapter before the next is sent.
- **The cost, first.** Before anything is sent, you see the model, how many requests, about how many tokens, and what that is in money if you have entered prices in AI settings. Press **[[ui:Campaign.Book.Draft.Ai.Send]]** to go on, or Cancel.
- **You review everything.** The model's answer is never written straight into the book. It comes up as a list of changes, with what goes struck through and what comes in marked. Accept or reject each one, then **[[ui:Campaign.Book.Draft.Ai.KeepAccepted]]**, **[[ui:Campaign.Book.Draft.Ai.AcceptRest]]** or **[[ui:Campaign.Book.Draft.Ai.Discard]]**. A reply that adds names, numbers or secrets the campaign does not hold is refused.

The [[ui:Campaign.Book.Draft.Ai.Title]] tab also says what this edition's AI work has cost so far, over every run.

> [!NOTE]
> A rewrite is a tidy-up, not new writing: the model is told to invent nothing. It costs your own tokens, and the estimate is only an estimate.

### Check the party book before you hand it out {#book-leak}

Once you can type freely, nothing can stop you pasting a secret into the party book. So when you download the party edition, the editor first compares it with the GM edition. If it finds words of a secret, the name of a hidden character, or anything else only the GM edition should hold, nothing is printed. The [[ui:Campaign.Book.Draft.Problems]] tab opens with each hit, the chapter it is in (click it to go there) and the words found.

Fix the text, or press **[[ui:Campaign.Book.Draft.Leak.Anyway]]** if you know better. It is a warning, not a lock. The GM edition is not checked.

![The leak check: a hidden character's name typed into the party book's Cast, found before anything is downloaded.](shot:book-leak)

### A copy for each player {#book-players}

Some things only one player's character was told. Write them for that character in the campaign (a `:::for` block), and they stay out of the party book. In the editor of the party edition, open the three dots and look under **[[ui:Campaign.Book.Draft.ForPlayer]]**: every player who owns a character is listed by their characters' names. Choosing one makes that player's own copy: the party book, plus a note under each entry with what only their characters were told, headed "Only for" and their name. The file is named after the campaign and the characters. Nothing is stored, so make it again after you edit.

![The editor's three dots menu in the party edition, listing a copy for the player of Aria Stonehelm.](shot:book-player)

### Download {#book-download}

- **[[ui:Campaign.Book.Draft.Download]]**, in the editor's toolbar, prints the book on the server with Chrome, Edge or Chromium (one of them must be installed on that machine) and sends you the file. If a page still prints cut off, the Problems tab says which.
- **[[ui:Campaign.Book.Draft.Markdown]]**, under the three dots, gives the chapters as one text file for Homebrewery or a text editor. The pictures and the stylesheet are not in it. The GM edition holds every secret, so the editor asks before it makes that file.

![Three pages of a printed GM edition: the cover with the campaign's picture, and a chapter the GM added in the editor, with a banner, read-aloud text, a sidebar, a secret, a table and a stat block.](shot:book-pages)

### Other languages {#book-languages}

The book follows the language you pick under the three dots on the Book page (it starts with the language of the app), in English, Russian or Hebrew. Each language has its own copy of the book, with its own edits, because the chapter titles are translated. The Plain, [[ui:Campaign.Book.Draft.Theme.folio]] and Ashen Vellum themes print Russian and Hebrew, and Hebrew is mirrored right to left. The Homebrewery layout is English only, and the editor greys it out for the other two.

## Optional AI {#ai}

AI is off until you set it up, and it never runs by itself. Click your name in the header and choose [[ui:Layout.User.AiSettings]].

1. Add a **text model**. OpenRouter is pre-selected (one key, most current models), and there are presets for OpenAI, Groq, Mistral, a local Ollama or LM Studio, and any custom `/v1/chat/completions` endpoint.
2. Paste your key. Keys are stored encrypted on your server and tied to your account, and settings are per user. If you set up AI in an older version, enter your keys once more: the page says which ones.
3. Optionally add an **image model** to draw portraits and art. Leaving with a half-filled form or an unsaved picture style asks first.

![AI settings: text and image models, with OpenRouter pre-selected.](shot:ai-settings)

The person running the server can also give the whole server a model and key in its settings file. Anyone without models of their own then uses those, within a daily allowance per account (200 requests and 20 pictures unless the server sets other numbers). AI settings says when this is so and how much you have used today; the server's admin sees everyone's use.

What it can do: draft session recaps, write or rewrite a character's history or the DM's notes on an NPC, give level-up advice, build a character from a concept, expand rough wiki notes, and, in the [[ui:Page.Campaign.Section.Build]], hold named chats that read your campaign and Library and propose places, people, factions, quests, secrets, spells, items, creatures, [campaign conditions](#conditions) and [prepared encounters](#encounters-ai) (it can also change or delete the encounters you have). Each proposal is reviewed entry by entry, and **nothing is saved until you apply it**; everything starts hidden. Every tool call the model makes can be opened, down to the raw JSON. In a new campaign that says little about its world, it asks you a few short questions before its first proposal, then proposes your answers as a change to the campaign itself (tagline, description, [[ui:Campaign.Settings.WorldNotes]], [[ui:Campaign.Settings.Directions]] and book layout). Apply that change and later chats start from it instead of asking again.

If the AI can't answer, the page says why in your language: the key was refused, the credit ran out, the provider is having trouble, or the model declined. What you typed stays, so you can send it again. An answer that reaches the model's length limit says that it is not finished.

> [!NOTE]
> The world builder needs a model that supports tool calls. Nothing is sent to any model until someone clicks an AI button, and the AI writes in the reader's language.

The game master's chats in the world builder send the same long instructions with every step. With Claude, directly or through OpenRouter, the provider keeps them for an hour and charges much less to read them again; OpenAI and Gemini do this by themselves. To see the real cost under each reply, fill in **[[ui:Page.AiSettings.PriceCached]]** beside the model's other prices.

## Campaign settings {#settings}

[[ui:Page.Campaign.Section.Settings]] is for the DM and holds:

- **Details:** name, tagline, description, cover art and the sheet-check rule.
- **[[ui:Campaign.Settings.WorldNotes]]:** what only game masters and the world builder read: genre, tone, main places and powers, what to avoid, a published setting you follow. Players never see it.
- **[[ui:Campaign.Settings.Directions]]:** one-shot, adventure, sandbox, investigation, intrigue, or any mix. The world builder shapes its suggestions by it, and the settings tell you when another book layout would fit better.
- **Carried weight:** where the system tracks what characters carry, untick [[ui:Campaign.Settings.CarriedWeight.Label]] to have no total, no limits and no Encumbered at this table. Where it also counts coins, untick [[ui:Campaign.Settings.CoinBulk.Label]] to make coins weigh nothing. Each switch shows only when the system has that rule.
- **[[ui:Campaign.Settings.Packs.Title]]:** untick a pack to keep it out of this campaign's Library.
- **[[ui:Campaign.Settings.Members]]:** give each person a role of [[ui:Campaign.Settings.Role.DM]], [[ui:Campaign.Settings.Role.Player]] or [[ui:Campaign.Settings.Role.Observer]], or remove them. Removed players lose access; their characters stay in the cast.
- **Two saves:** [[ui:Campaign.Settings.SaveDetails]] covers the details, [[ui:Campaign.Settings.Packs.Save]] covers the content packs. What is not saved yet is marked next to its button, and leaving the page with unsaved changes asks first.
- **Invite link:** copy it, or make a new one that lasts until replaced, for a week, for a day, or for one player.
- **Backup:** [[ui:Campaign.Settings.Export]] downloads the whole campaign as one file, and [[ui:Campaign.Settings.Import]] restores it, even as a new campaign. Export regularly.

![Campaign settings: details, content packs, members and backup.](shot:settings)

## Language and theme {#language}

TTRPG.Codex speaks English, Russian and Hebrew. Pick the language from the picker in the header or on the sign-in page; it is remembered for your account. The interface, the game system's labels and the SRD rules content all follow it, and Hebrew mirrors the layout right to left. The launcher has its own language setting.

The header also has a theme toggle: dark stone by default, or [[ui:Layout.Theme.ToParchment]].

![The live table in the light parchment theme.](shot:table-light)

You are ready to play. If something does not work, the [install guide](../install/#troubleshooting) has a troubleshooting section, and [issues](https://github.com/myarichuk/TTRPG.Codex/issues) are welcome.
