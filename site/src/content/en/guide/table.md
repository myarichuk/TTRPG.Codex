---
title: Run the table
lead: Turns, damage, conditions and dice during play, and the recap afterwards.
description: Running a live session in TTRPG.Codex: initiative, damage and conditions, moves the rules do not cover, what players see, and the session recap.
---

This is the part you use at the table.

## An evening, step by step {#table-steps}

1. Open [[ui:Page.Campaign.Section.Table]] and press [[ui:Combat.Console.StartTable]]. Every player's page attaches to the running table; until then they see “[[ui:Combat.Console.WaitingDm]]”. Players press [[ui:Campaign.Overview.JoinTable]].
2. Add combatants with [[ui:Combat.AddToInitiative]]: pick someone, then either roll a d20 for them or type their total and press [[ui:Combat.Set]]. One button above the list rolls for the whole party at once. Use [[ui:Combat.QuickAdd]] to search the Library and drop a monster straight in. While a fight is on, it rolls initiative and takes its place in the order by itself.

   A player can also roll for their own character ([how](#players-view)). To bring in a whole fight you prepared earlier, press [[ui:Combat.Prepared.Open]] instead ([how that works](#encounters-run)). In a system without initiative, such as Forged in the Dark, nothing is rolled: whoever you add joins at the end of the order.

3. Press [[ui:Combat.NextTurn]] to move through the order ([[ui:Combat.Previous]] steps back). The active turn is highlighted, and the round counter advances.
4. Click a combatant to open their controls. Apply damage or healing, add temporary hit points, and add a condition and choose how long it lasts: a number of rounds that counts down by itself, until the creature's next rest, or until you remove it ([how that works](#conditions)). Damage and healing are up front; conditions are under [[ui:Combat.More.Condition]], and the rest under [[ui:Combat.More.Rest]].

   Death saves, hit dice, spell slots and exhaustion are tracked here as well. A rest pressed on a character's own sheet does the same as one at the table: hit points and hit dice come back with the slots.

   Pressed the wrong button? The undo button in the same panel takes back the last change to that creature.

5. The dice tray rolls any expression such as `1d20` or `2d6+3`. Tick **[[ui:Combat.SecretRoll]]** and only you see the result. The dice under it roll one die at a press.
6. The [[ui:Combat.Notes.Tab]] tab on the edge of the screen holds quick notes you can mention people and places in. They flow into the session log. An unfinished note in the notebook waits for you while you move between the campaign's pages. [How the notebook works](#notebook).
7. When the fight is over, press [[ui:Combat.EndEncounter]]. When the evening is over, press [[ui:Combat.EndTable]].

![The live table: initiative order, hit-point bars, condition badges and the buttons that run the fight.](shot:table)

## Moves the rules don't cover {#improvise}

A half-orc picks up a goblin and throws him at his friends. No rule says how, so the GM has two buttons above the order: [[ui:Combat.Improvise]] to play a move as it comes, and [[ui:Combat.Challenge]] to set up its rolls and results first.

Press [[ui:Combat.Improvise]] and a panel opens for the whole table. From then on, everything that happens belongs to the move, in any order.

- **Tell it.** You and the players add lines: what someone does, with dice to roll or the total from real dice if there was a roll. A player speaks for their own character.
- **Change anyone.** Under [[ui:Combat.Improvise.Change]], pick anybody at the table, in the order or not. You get the same controls as in the order: damage and healing, conditions, rests, and what they carry. Only the GM has them.
- **Take a step back.** While the move is open, a creature's undo button goes back one change at a time.

Press [[ui:Combat.Improvise.Done]] and the session log tells the move as one story, under the name you gave it. One press on [[ui:Combat.Challenge.UndoAll]] takes back everything it changed, as long as nothing else has changed those creatures since. The move also ends with the turn, unless you tick [[ui:Combat.Improvise.KeepGoing]]. This works in every system.

![An improvised move: its name, what each character did with the rolls, and the line that adds more.](shot:improvise)

## Plan the rolls first: a challenge {#challenge}

When you already know what has to be rolled, press [[ui:Combat.Challenge]]. The button is there in systems that roll skill checks (the D&D SRD, Four Degrees and Black Flag). A challenge made during an improvised move becomes part of it.

1. Name the move, choose who tries it and what they roll: a skill, a saving throw or an attribute. They roll against a number you set, or against each target's own roll. On a tie the target holds.
2. Tap everyone it hits, then say what happens [[ui:Combat.Challenge.Works]]: damage, a condition, or both. The damage is rolled once for all of them. Open the line below it to say what happens to the one who tries when it goes wrong.
3. For a player's character, press the button that asks for the roll. The player sees the name of the move, what to roll and one button. A player who rolls real dice types what the die showed instead, and the app adds the bonus. Tick [[ui:Combat.Challenge.HideDc]] to keep the number to yourself. For anyone else, or in a hurry, press [[ui:Combat.Challenge.RollNow]].

The damage and conditions land at once, and the session log tells it as one line. [[ui:Combat.Challenge.UndoAll]] takes everything back together, as long as nothing else has changed those creatures since.

A move can take up to four rolls: the monk runs, then leaps off the burning hobgoblin. Press [[ui:Combat.Challenge.AddRoll]] for each. They are made in order, a player presses once for each, and the first miss ends the move. The last roll decides the result.

In a system with more outcomes than success and failure, such as Four Degrees, a critical success multiplies the damage as that system says. Below the form, each such outcome can have a result of its own. A homebrew system that declares its own outcomes gets them here too.

A lasso or a net can hold someone until they get out: choose a check under [[ui:Combat.Challenge.Escape]] and the number to reach. The condition then has a button that rolls it, for you and for the character's player, and a success takes the condition off.

You can also set one up before the session: see [Prepare a challenge](#encounters-challenges).

## Rolling real dice {#real-dice}

You can roll on the table and let the app do the rest. There are four places to type what you rolled:

- **Initiative:** type the total beside the name and press [[ui:Combat.Set]].
- **Damage and healing:** open the creature's controls and type the number.
- **[[ui:Combat.Improvise]]:** type the total where the dice go.
- **[[ui:Combat.Challenge]]:** the player types what the die showed under “[[ui:Combat.Challenge.RealDie]]”, and the app adds the bonus.

For an attack, say your total out loud as usual. The GM compares it with the armor class and types the damage.

## The notebook {#notebook}

The [[ui:Combat.Notes.Tab]] tab sits on the edge of the screen while a table is running. It opens beside whatever page you are on, and players have one too.

**A note.** Choose what it is: [[ui:Combat.Notes.Kind.Note]], [[ui:Combat.Notes.Kind.Clue]], [[ui:Combat.Notes.Kind.Loot]], [[ui:Combat.Notes.Kind.Ruling]] or [[ui:Combat.Notes.Kind.FollowUp]]. Write it and press Ctrl+Enter. Type @ for a character, # for a place and $ for an item, and the note links to them. In a fight, it also keeps the round and whose turn it was.

**A conversation.** Press [[ui:Combat.Notes.Dialogue]] and add whoever is talking. Then type a line and press Enter. The up and down arrows switch between the speakers.

As the GM, tick [[ui:Combat.Notes.SecretDm]] to keep a note from the players. Below the box is everything written this session. The list above it narrows it down, to the clues for example, and the buttons on a note correct or delete it.

Everything you write goes into the session's log, and you can start the [recap](#after) from it.

## Conditions a spell or an ability gives {#conditions-offered}

Hold Person paralyzes, Slow slows, a Monk's Stunning Strike stuns. When one of them is used at the table, its line in the roll log has a button that names the condition, such as “Give Paralyzed”. The GM presses it, picks the targets and rolls their saves, or sets by hand what the players rolled. Whoever failed has the condition ticked; change any of it, then confirm. A spell that also deals damage does both in one box.

The condition counts its rounds, ends when the caster loses concentration, and gets a button for the repeated save where the spell allows one. A condition with a value, such as Frightened 2, never lowers one that is already higher. Its rounds are shown but not counted, so take it off by hand. Nobody gets a condition until the GM confirms it.

## Controls that come from the system {#system-controls}

A system can add controls to a creature's panel, and they appear only when they apply.

- A creature with a shield equipped can raise it on its own turn, and the shield counts for armor class until the start of its next turn. In the four-degrees system a character with Shield Block can stop part of a blow with the raised shield: tick it on the damage, and what the shield does not stop hurts them both. The shield keeps its own hit points, breaks, and is repaired on the character's sheet.
- A melee weapon that can be thrown has a second row for throwing it.
- An attack made as a reaction, such as a Reactive Strike, is a choice beside the number of the attack, and takes no penalty.
- A hero point can be spent to roll a check again, and the second roll must be used. A companion or familiar spends its owner's hero point, and the table says who paid. When a character's dying value rises and it has hero points, its owner and the GM are offered to spend them all to avoid death: that takes back the rise, not the damage.
- In a system with nonlethal damage, the damage box has a [[ui:Combat.Nonlethal]] tick, already ticked after a strike with a nonlethal weapon, so a character brought to 0 is unconscious instead of dying.
- In a system with hit locations, the damage box has a [[ui:Combat.HitLocation]] list.
- A condition that keeps hurting, such as persistent damage in the four-degrees system, asks for [[ui:Combat.Ongoing.Dice]] and [[ui:Combat.Ongoing.Type]] when you add it. Pressing [[ui:Combat.NextTurn]] at the end of that creature's turn then rolls the damage, takes it off, and rolls the flat check that may end it. Fire and bleeding are kept apart, each with its own check, and one undo takes the whole step back.
- A condition that asks for a flat check, such as Concealed or Stupefied, has a button that rolls it.
- In that system typed damage also counts the creature's weaknesses, resistances and immunities; one with an exception, such as “except silver”, is left to the GM.
- A character knocked out on another creature's turn moves in the order to just before that creature.
- A condition that comes from what is carried, such as Encumbered, says so and has no remove button, because it goes when the load does. The GM can [[ui:Combat.Waive]] such a condition for one character, with a reason if they like, and [[ui:Combat.WaiveLift]] later. While it is waived it stays in view, struck through, and changes nothing.

## Give and hand over items {#items}

[[ui:Page.Campaign.Section.Items]] shows what each character carries.

- **The GM** opens [[ui:Campaign.Items.Give]] to give a character something, or moves an item from one character to another, monsters included.
- **A player** hands something their own character carries to another player's character.
- **[[ui:Campaign.Items.Stash]]** holds what nobody has claimed yet. The GM puts loot in it, players take from it for their own characters and put things back.
- **Coins** are handed over the same way in systems that count them, such as fifth edition. The GM types a sum under [[ui:Campaign.Items.Coins]] and presses [[ui:Campaign.Items.Coins.Share]] to split it evenly. What is left over goes to the stash.

A player whose character was given something by somebody else reads what it was at the top of the campaign's pages, until they press [[ui:Campaign.News.Dismiss]].

Whatever arrives is in the inventory but not equipped, so its owner decides whether to wear or wield it. At the table, [[ui:Combat.Card.Pack]] on the character's card opens the same things: put on, put away or use up an item without leaving the table.

When the party earns a level, the GM opens [[ui:Page.Campaign.Section.Cast]], then the party, and presses [[ui:Campaign.Party.LevelUp]]. Every player gets a button that opens their own sheet at the next level.

A game system whose sheets carry no items has nothing to show here.

![The Items page: gold and loot in the party's stash, and what each character carries.](shot:items)

## Show the players something {#show}

The GM presses [[ui:Campaign.Shown.Open]] at the table to hold up a picture, a letter or both. The pictures are the campaign's own: maps, places, wiki pages and portraits, or one [[ui:Campaign.Shown.FromDevice]]. Everyone at the table sees it at once, and a player on another page gets a button that takes them there. Pressing the picture shows it on the whole screen. [[ui:Campaign.Shown.Stop]] ends it.

Showing the picture of a hidden place shows that picture and the words typed with it, and nothing else about the place. If the players do not know its name yet, the title starts empty.

When a fight is in a place, a button beside it opens the map of that place, or of the nearest place around it that has one. A player gets the button only for a map they may see.

![The table while a picture and a few words are held up for the players.](shot:shown)

## Clocks {#clocks}

A clock is a circle cut into segments that fills as something gets closer: the guards find you, the ritual ends. They are there in systems that use them, such as Forged in the Dark.

Under [[ui:Combat.Objects.Clocks]] on the table, press [[ui:Combat.Objects.NewClock]], name it, choose how many segments it has and who sees it: [[ui:Combat.Objects.GmOnly]] or [[ui:Combat.Objects.Shown]]. Then add or take away a segment as the story moves.

## What players see {#players-view}

Players follow the same initiative order and see changes the moment you make them. A player's own character comes first on the page, as a full card above the order, and the card says [[ui:Combat.YourTurn]] when it is. In a system with a sheet of its own, such as Forged in the Dark, the card has its rolls and tracks: action rolls, stress and harm.

They see exact numbers for their own characters, while creatures show only how they look ([[ui:Combat.Hp.Healthy]], [[ui:Combat.Hp.Bloodied]] and so on), and hidden NPCs do not appear in the order at all. While a hidden creature acts, the turn banner reads “[[ui:Combat.SomeoneUnseen]]”, as a GM pauses behind the screen; its name, rolls and place in the order stay hidden.

A roll made from a card shows its result right under the button, as well as in the dice log. Whoever rolled can write a short note beside the roll (what it was for), and so can you, on any roll. Everyone who sees the roll sees the note, who wrote it and whether it was edited; earlier wordings are not kept, and the roll itself never changes.

On a phone the table is laid out for one hand.

Once a fight has begun, a player whose character is not in the order yet has a button on the character's card that rolls its initiative and puts it in. It works once per fight, and never for a dead character. If the GM takes a character out of the order, only the GM can put it back in that fight.

Features that heal, such as Second Wind in the D&D SRD, roll the healing and apply it when the player uses them. A Druid's Wild Shape gives its temporary hit points the same way, and an Orc's Relentless Endurance has a button that works at 0 hit points.

![A player's phone: their own character's card first, above the initiative order.](shot:phone-table)
![A player's phone: the initiative order and a character sheet.](shot:phone-sheet)

## After the session {#after}

Open [[ui:Page.Campaign.Section.Sessions]] and choose the session. Everything that happened at the table is in its event log: rolls, damage, conditions, turns. Game terms in the lines, such as damage types, conditions and feature names, read in each person's own language where the system or its translation has them.

- **Recap.** Write what the party should remember, or press [[ui:Session.Prefill]] to start from the log and the notes written at the table. Secret and private notes stay out of it. If you have already written something, it asks before it replaces it. Once it is saved, the players can read it.
- **GM summary.** A separate, secret summary for you. It can include things the players never saw.
- **Table notes** can be private to their author or shared with the party.
- **My journal** is each person's private notebook, one entry per session or free-standing. Nobody else sees it, not even the GM.

Saving a session as finished while its table is still open asks first, then closes the table too. While a fight is running, end the fight first.

One [[ui:Common.Save]] at the bottom of the page saves everything you changed here, the recap, the summary and your journal alike; Ctrl+S does the same. The GM can remove a session with [[ui:Session.Delete.Label]], though not while the table is running it.

![A session page with the recap editor, the private journal and the event log.](shot:session)

With an AI model set up, [[ui:Session.DraftAi]] writes a first draft of the recap. The player draft is built only from material the players could see; secret rolls and private notes never reach it.
