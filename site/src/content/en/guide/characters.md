---
title: Characters and their sheets
lead: Make heroes, NPCs and monsters, and know what each part of the sheet does.
description: Characters in TTRPG.Codex: player characters, NPCs and monsters, the character sheet, spells, inventory, levelling up, and characters you keep between campaigns.
---

## Characters, NPCs and monsters {#cast}

Open [[ui:Page.Campaign.Section.Cast]].

### Make a player character {#cast-player}

**Players** press [[ui:Campaign.Cast.NewPlayer]] and build their own character. In the D&D SRD, Four Degrees, Black Flag and Forged in the Dark, [[ui:Campaign.Cast.CreateGuided]] walks through what the system builds a character from (class, people, background, scores, feats and spells, and equipment, or a scoundrel's action dots and special ability) one step at a time, says what each step still needs, and ends with a list of anything left open.

Each step is saved as you go on to the next. [[ui:Campaign.Cast.CreateSheet]] skips the steps. You can stop halfway: the sheet of an unfinished level 1 character offers [[ui:Actor.Guide.Resume]]. Each class and people has a line that says what it is like to play. A step gets its tick once you have put something in it; one you left empty says so in the review.

![Creating a character step by step: the class step, with a short word on what each class is like to play.](shot:creation)

In the D&D SRD, the [[ui:Actor.Kits.Title]] panel in the equipment step adds a class or background kit and its coins to the inventory in one press; "of your choice" items stay for you to add. A skill, cantrip or spell you picked twice gets a note, so you can pick something else.

With an AI model set up, [[ui:Actor.Advice.Title]] at the foot of each step takes your question, or one of a few ready ones. It is a conversation: you can ask on, and it stays open from step to step. Each answer marks what it means on the page above, such as a class card or a line of the rules. It never picks for you. The last step before the review can suggest a history, which you put in yourself.

The GM can steer all of this: the [[ui:Campaign.Settings.CharacterNote]] in [[ui:Page.Campaign.Section.Settings]] opens the first step, and [marks in the Library](#library) show what is recommended or off limits.

Each player can keep their own characters and retire them with [[ui:Campaign.Cast.Retire]]. A retired character leaves the cast and the table, but notes and pages that mention it keep its name, and the GM can press [[ui:Campaign.Cast.Restore]] in the retired list at the foot of the cast to put it back.

### Add an NPC or a monster {#cast-npc}

**The GM** presses [[ui:Campaign.Cast.NewDm]] for an NPC or monster, or [[ui:Campaign.Cast.CreateWithAi]] to turn a one-line concept into a draft sheet that uses only classes, species and backgrounds in your Library.

Every NPC and monster has a visibility, and this is how you keep secrets:

| State | What players see |
| --- | --- |
| [[ui:Campaign.Cast.HiddenFromPlayers]] | Nothing at all, not even a name. |
| [[ui:Actor.Sheet.VisLabelUnknown]] | A stranger: only the public name and description you give on the sheet, such as "A figure in a wet cloak". Never the real name, history, portrait or sheet, though the stranger can still be mentioned, speak, and take part in a fight. |
| [[ui:Actor.Sheet.VisLabelKnown]] | The full character, name and public bio. |

Use [[ui:Campaign.Cast.Stranger]], [[ui:Campaign.Cast.Reveal]] and [[ui:Campaign.Cast.Hide]] on a row to move a character between states as the story demands.

![The cast: player characters on the left, NPCs and monsters on the right, with Reveal and Hide controls.](shot:cast)

To turn a Library creature into someone the story can remember, open it in the [[ui:Page.Campaign.Section.Library]] and press [[ui:Campaign.Library.AddNamed]]. Type a name, and you get a hidden NPC with that creature's stat block and a sheet of their own. The Library entry never changes.

The [[ui:Page.Campaign.Section.Bestiary]] is a shortlist of Library creatures you expect to need, each with a note and a count. When the fight starts, add them to the cast in one click. [[ui:Campaign.Bestiary.NewHomebrew]] writes a creature of your own in any game system, such as a constable or a gang member, and the [[ui:WorldChat.Title]] can write a set of them for you.

### See the party in one place {#party}

Press [[ui:Campaign.Party.Title]] at the top of the cast. Each player's character gets a card: their history, best attributes and skills, and the wiki pages that mention them. A character your world says nothing about yet is marked, and [[ui:Campaign.Party.Write]] opens a new page beside the cards that already mentions them, so the histories stay in view while you write.

[[ui:Campaign.Party.Mention]] on another card brings that character into the page too. On a phone you switch between the page and the cards with a tap.

With an AI model set up, [[ui:Campaign.Party.BuildAll]] opens the [[ui:Page.Campaign.Section.Build]] and asks for people, places and secrets that grow out of the histories, or you start from one character. The same cards stay there beside the conversation, on a tab next to the proposal. Only the GM sees the party. The model reads the histories, never your notes or a player's journal.

## The character sheet {#sheet}

Click any character to open their sheet. It is drawn from the game system's definition, so a homebrew system gets its own sheet. At the top, a plate shows the portrait, name, class and level, and the numbers that matter: hit points, armor class, proficiency bonus, initiative and speed. Point at a number, reach it with Tab or tap it, and it says how it was worked out.

![A character sheet with the stat plate, the status line and the attribute scores.](shot:sheet)

Below it, tabs hold the attributes and skills, the picks (feats, spells and so on), the inventory, the history and, for the GM only, private notes about the character. Press [[ui:Actor.Sheet.SaveChanges]] when you are done; a counter next to it shows how many edits are unsaved. Ctrl+S (Cmd+S on a Mac) saves too, here and in every other editor; on a phone, Save stays at the bottom of the screen while you write.

**On a phone or in a narrow window.** The sheet opens on [[ui:Actor.Sheet.Vitals]]: hit points, armor class, actions and features, the things you reach for in play. On a wider screen the same panels stand beside the tabs.

### Creatures and their stat blocks {#sheet-creature}

A creature's sheet opens on its [[ui:Actor.Sheet.StatBlock]] instead: traits, actions and reactions as printed, with the printed proficiency bonus, saving throws and skills used for its rolls. Press [[ui:Actor.Sheet.StatBlock.Edit]] to change, add or remove an action for this creature only. Only the GM sees the stat block, here and on the creature's card at the table.

At the table and on this tab, each action has a button for every roll it prints: the attack, the damage and the recharge. The buttons read the action's own text, so one you write yourself rolls too when it is worded like a stat block (`+7 to hit`, `15 (2d10 + 4) piercing damage`). A creature of another system has buttons for its saves, its perception and every Strike it prints.

To add an action, press [[ui:Actor.Build.Open]], here or in the homebrew editor. Three steps ask what it does (an attack, a saving throw, a spell from the Library or plain text), its numbers, and its name and how often it can be used. The attack bonus and the save DC are worked out from the creature's scores, and you can type over them. If you have set up an AI service, describe the action in your own words and [[ui:Actor.Build.Write]] fills in the steps for you to check.

### The status line {#sheet-status}

Under the numbers, one line gathers what needs your eye: how many rules are broken, how many warnings do not block saving, the conditions that hold, and how your next roll is made (normal, with advantage or with disadvantage). Press a count to open its list, and [[ui:Actor.Sheet.ShowRule]] to go to the place that fixes it. Away from a live table the GM adds a condition there with [[ui:Combat.AddCondition]]. Your latest roll appears under the line; on a phone it waits at the bottom of the screen until you close it.

The camera on the portrait opens a menu to upload a picture, draw one with AI or remove it. Without a picture, a character shows the symbol of their class, and a creature the symbol of its kind.

When a condition or a feature gives advantage or disadvantage, the line says on which rolls and why, and your rolls follow it. An advantage and a disadvantage cancel. If a rule does not apply right now, choose “[[ui:Actor.Sheet.RollPlain]]”.

### Rule checks {#sheet-rules}

Point buy, class spell lists, subclass and feat limits come from the system. Under [[ui:Page.Campaign.Section.Settings]] you set **[[ui:Campaign.Settings.Rules.Label]]** to *Strict* (players cannot save a sheet that breaks a rule), *Warn only*, or *Off*. The GM can always enter scores by hand.

A character with several classes prepares spells against each class's own limit, so a wizard 5 / cleric 1 cannot spend the cleric's share on wizard spells. A homebrew class with no hit die, or with spell slots but no spellcasting ability, is named in a warning, and so are skills chosen beyond what the class offers.

### Attacks, spells and armor {#sheet-attacks}

Where a system describes them, a weapon's strike rolls its attack and its damage, with Strength added as the rules say, and casting a spell rolls its attack or shows its save and spends a slot of the right rank. The spell's damage or healing grows with the slot, and a cantrip's with your level, wherever the system carries the dice. A spell that makes several attacks, such as a high-level Warlock's Eldritch Blast, says how many: roll each one with its own damage.

A D&D character with Weapon Mastery picks the weapons on the sheet, in the list “Weapon masteries”, and their attacks then say what the mastery does, with its saving throw DC or damage. When a feature trains a character with more weapons or armor, as a Cleric's Divine Order does, the sheet counts it; training from elsewhere goes in “Other Training”.

When a spell depends on how many actions you spend, casting it spends the slot, and you then press the button for the number of actions. Some spells hurt or heal later, not when they are cast, such as a wall of fire: casting spends the slot, and the spell keeps a button for those dice.

Damage that only sometimes applies, such as sneak attack dice, is a tick box on the damage roll. A system that says what a critical hit does to damage has a tick, “[[ui:Actor.Actions.CriticalNext]]”. An attack that comes out critical ticks it for you, the next damage roll doubles what the rules double and adds what the weapon adds, and the tick is gone.

Armor class counts a shield only while it is raised, and worn armor's penalties apply, eased by enough Strength. The saving throws have buttons on the card at the table too.

### Dealing damage to several creatures at once {#sheet-damage}

Under a damage roll at the table, the GM has “[[ui:Combat.Deal]]”: pick who it hits, roll all their saves with one button (or the creatures' alone, when your players roll their own), and each takes none, half, all or double, as the rules say for their result.

When one roll deals two types of damage, such as Thunderstrike's electricity and sonic, each part meets the target's resistances by itself. A weapon that can deal another type, or a spell whose caster picks the energy: choose the type in the same panel. A weakness or resistance that depends on what struck, such as “physical 5, except silver”, is a tick beside the target.

Persistent damage, such as a spell's acid or a creature's bleeding bite, goes on each target with it, twice as much on a critical result. When someone helps, such as by pouring water on a fire, the help buttons beside the condition roll one more check to end it.

Any of it can be changed by hand first, and each creature has its own undo.

### Spell slots {#sheet-slots}

A system can name its own word for the slot's level, such as rank. Where a caster prepares a spell into each slot, the sheet lists every slot with its spell: choose the spell from the list ([[ui:Actor.Slots.PreparedNone]] is the empty choice). A slot reads [[ui:Actor.Slots.PreparedReady]] or [[ui:Actor.Slots.PreparedSpent]], and [[ui:Actor.Slots.Use]] and [[ui:Actor.Slots.Regain]] change it.

Casting offers only a prepared slot that is ready, at that slot's rank. A rest that refills slots makes them ready again and keeps the spells.

Where a feature lets a caster trade slots (the Spell Blending thesis of a Four Degrees wizard), the trades are under the slots: choose which slots you give up for the bonus slot, and choose [[ui:Actor.Slots.TradeNone]] to take it back.

### Carried weight {#sheet-weight}

The inventory adds up what the character carries and shows it against what they can carry (for the SRD, Strength × 15 pounds). Carrying more is a warning, not a block.

A system that counts Bulk instead of pounds adds it up in the same place and shows its limits. If it counts coins, they add to the load, and a character's size can change what counts and what they can carry.

Past the first limit the sheet applies Encumbered by itself, with its penalties, and drops it when the load is back under. The GM can switch this off for the whole campaign (see [Campaign settings](#settings)).

### Archetypes {#sheet-archetypes}

Where a system has archetypes, a class feat slot can take a feat of the character's class or of an archetype. The sheet warns, and still lets you save, when an archetype feat comes before its first feat (the dedication), when the archetype belongs to your own class, or when you start a new archetype before finishing the last one.

An archetype's spells are kept apart from the class's: its first feat asks which cantrips you take, and its spellcasting feats open that archetype's own list of spells, of its tradition only, with slots that only those spells use. A character with two archetypes has two lists and two sets of slots.

### Languages {#sheet-languages}

Where a system has languages, the sheet picks them from the Library's list, as the SRD sheet does. A name typed on an older sheet still shows.

### Levelling up {#sheet-level}

The [[ui:Actor.Sheet.LevelUp]] panel explains what the next level brings from the Library's class entries and which choices it forces, new feats and skill increases included. With an AI model set up, it can also suggest picks that fit the character and the story.

### Live hit points {#sheet-hp}

Hit points on the sheet and on the live table are the same number: change one and the other follows.

## The crew {#crew}

In Forged in the Dark, the group has a sheet of its own.

1. In [[ui:Page.Campaign.Section.Cast]], press [[ui:Campaign.Cast.NewDm]] (a player's button says [[ui:Campaign.Cast.NewPlayer]]). Type the crew's name, and under [[ui:Campaign.Cast.SheetKind]] choose “Crew”.
2. Fill in the crew's tier, turf and hold, and pick its special abilities and upgrades. Reputation, coin, heat and wanted level are boxes you tick as the story goes. When heat runs over nine, the wanted level goes up by one.
3. On each scoundrel's sheet, choose the crew in the “Crew” list. The step-by-step creation asks for it too.

The crew's sheet then lists its [[ui:Actor.Members.Heading]]. Whatever the crew has that helps everyone reaches each member's sheet by itself: with the upgrade Composed, for example, every member gets one more stress box. If the crew is deleted, those bonuses wait until it is back or you choose another crew.

Only the GM and the player the crew's sheet belongs to can change it, so agree on who keeps it. If the GM makes it, everyone sees it once it is revealed, like any other member of the cast.

## Animal companions and familiars {#companions}

In Four Degrees, a companion or a familiar has a sheet of its own, tied to its character.

1. In [[ui:Page.Campaign.Section.Cast]], press [[ui:Campaign.Cast.NewPlayer]] ([[ui:Campaign.Cast.NewDm]] for the GM). Type a name, and under [[ui:Campaign.Cast.SheetKind]] choose “Animal companion” or “Familiar”.
2. Choose whose it is: “Owner” for a companion, “Bonded to” for a familiar. Its level now follows that character.
3. **A companion:** pick its type, then its stage (young, mature, nimble or savage). A nimble or savage one can also have a specialization. Hit points, armor class, saves, skills and attacks are worked out from these.
4. **A familiar:** pick its abilities for the day. It has two, and more if its master's feats give more. Armor class and saves come from its master. Type the master's spellcasting modifier once, for Perception and a few skills.

At the table it takes its place in the order like anyone else, and it spends its owner's hero points. The stage and the specialization are yours to set: the app does not check them against the owner's feats.

## Characters you keep {#vault}

A character in a campaign belongs to that campaign. [[ui:Vault.Title]], in the bar at the top, is where you keep characters of your own, outside any campaign, so you can play them again somewhere else.

- **Make one.** Press [[ui:Vault.New]] and choose the game system. A character can only join campaigns of that system, and the system cannot be changed later. Start from a blank sheet, or let the AI draft one if you have a model set up.
- **Bring it to a campaign.** Open the campaign's [[ui:Page.Campaign.Section.Cast]], press [[ui:Campaign.Vault.Bring]], choose the character and press [[ui:Campaign.Vault.Send]]. If the character uses something the campaign does not have, you see a list and can leave things out.
- **The GM decides.** The request waits at the top of the cast. The GM presses [[ui:Campaign.Vault.Review]], looks at the sheet and at any homebrew it brings, and accepts it or turns it down.

What joins the campaign is a copy, so what happens there does not change the character you keep. When you want them to match, open the copy's sheet: [[ui:Actor.Vault.Push]] takes the campaign's version home, and [[ui:Actor.Vault.Pull]] offers the GM your newer one.

[[ui:Vault.Data.Export]] on the same page saves your characters, your journals and the campaigns you run as one file. [[ui:Vault.Data.Import]] reads characters back from it, on this server or another.
