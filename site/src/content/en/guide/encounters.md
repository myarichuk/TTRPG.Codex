---
title: Prepare encounters
lead: Set up a fight before the session and start it with one press at the table.
description: Preparing encounters in TTRPG.Codex: creatures, the difficulty readout, hazards, challenges, and starting a prepared fight at the table.
---

A **prepared encounter** is a fight you set up before the session: where it happens, which creatures are in it, how many, and what to remember when it starts. Only you see it. Players see nothing until you start it at the table, and then only what the table always shows them.

Open [[ui:Page.Campaign.Section.Encounters]] (it is for the GM only). Each row shows the encounter's name, its place, its creatures, a difficulty band when the system can give one, and its status: [[ui:Encounters.Status.Draft]], [[ui:Encounters.Status.Ready]] or [[ui:Encounters.Status.Ran]], with how many times it ran. Search by name, or filter by place and by status. Press [[ui:Encounters.New]] to prepare one.

![The Encounters page: three prepared encounters with their place, creatures, a difficulty band and a status.](shot:encounters)

## Write the encounter {#encounters-editor}

1. Give it a name, choose its place from your [[ui:Page.Campaign.Section.Places]] and set its status. Leave it as [[ui:Encounters.Status.Draft]] while you are still working: the table offers only the ready ones.
2. Write notes that only you see: tactics, terrain, what sets it off and how it can end.
3. Add creatures from the add panel. The [[ui:Encounters.Add.Library]] tab searches the Library's creatures and your homebrew. The [[ui:Encounters.Add.Cast]] tab adds someone already in your cast, such as a named NPC. [[ui:Encounters.Add.Shortlist]] adds every creature on your Bestiary shortlist. Adding the same creature again raises its count.
4. Set how many of each in the count box (up to 20), and add a short note, such as where it waits. Tick [[ui:Encounters.StartsHidden]] on a creature that should be hidden when the fight starts, like an ambusher.
5. Press [[ui:Encounters.Save]].

A cast member is one person, so its count stays at 1. Player characters cannot be in an encounter. If a creature or place is later deleted, the encounter keeps its name and warns you instead of dropping it.

![The editor: the lineup with counts, one creature starting hidden, and the Difficulty readout below it.](shot:encounter-editor)

## The difficulty readout {#encounters-difficulty}

When the game system has a rule for rating a fight, the [[ui:Encounters.Difficulty.Title]] panel reads your lineup against your party and names a band, and it follows the lineup as you edit, before you save. It follows that system's own rule.

For the bundled 5e SRD system it is the SRD's XP budget: every character of the party has a budget for their level, the budgets are added up, and the creatures' XP is counted against the total. The panel shows the result ("Moderate: 2350 XP for 4 characters of level 5") and where each band ends. A lineup past the last band reads "Above High".

The party is the campaign's player characters, at the level on each sheet (companions do not count). To try another party without changing anything, press [[ui:Encounters.Difficulty.Different]] and set a number of characters and a level; it is only for looking and is not saved.

A creature with no XP value, as a homebrew one may be, is named and left out of the total. The list and the table's picker show the band as a small tag, but only when the campaign has characters to rate for. A system with no rule for it shows no readout at all.

[[ui:Encounters.Numbers.Edit]] opens every number behind the readout, in any system that has one. What you save counts for the whole campaign; a number you leave as it is follows the system. [[ui:Encounters.Numbers.Fill]] brings the system's back. Some systems come with an estimate because their book's numbers are not imported yet: the readout then says [[ui:Encounters.Numbers.Estimate]], and pressing that tells you more.

## Hazards at the encounter's place {#encounters-hazards}

The [[ui:Encounters.Hazards]] panel of the editor lists the hazards placed at the encounter's place or inside it, with their state. A complex hazard, one that takes its own turn, has a tick, [[ui:Encounters.Hazards.JoinsOrder]], on by default: untick it to leave that hazard out of this encounter. A hazard that is disabled or already set off cannot join, and the editor says so. A simple hazard never joins the order.

To place a complex hazard from here, open the [[ui:Encounters.Add.Hazards]] tab of the add panel, pick one from the Library or your homebrew, and save: it is placed on the encounter's place (a place holds one hazard). Other hazards are placed on the place's page in [[ui:Page.Campaign.Section.Places]].

## Prepare a challenge {#encounters-challenges}

In a system that rolls skill checks, the editor has a [[ui:Encounters.Challenges]] panel for moves you expect: crossing a rope bridge, stopping a runaway cart. Press [[ui:Encounters.Challenges.Add]], name it, and set the rolls and what comes of them, as in [a challenge at the table](#challenge). Then press [[ui:Combat.Challenge.Keep]] and save the encounter. You choose who tries it at the table. An encounter can hold challenges and no creatures at all.

For a trap that can be noticed, disarmed or set off, place a hazard instead.

At the table, press [[ui:Combat.Challenge]] and pick it under [[ui:Combat.Challenge.Prepared]]. The form fills in: choose who tries it and ask for the roll. The encounter does not have to be running, or even ready. Players see nothing of it until you ask.

## Start it at the table {#encounters-run}

1. Start the table, then press [[ui:Combat.Prepared.Open]] beside [[ui:Combat.StartEncounter]]. The list shows the ready encounters and the ones that already ran, those at the place you used last first, each with its place, creatures and band.
2. Press the encounter's name. The table asks first how many creatures and hazards will join; press [[ui:Combat.Prepared.Start]].
3. Its creatures join the cast and roll initiative by the system's own rule, as if you had rolled for them yourself. Creatures set to start hidden stay hidden from the players.

   Complex hazards at its place join the order too, hidden, with a roll only you see. The table's place is set, so the Hazards panel shows that place, and the encounter's notes wait in a folded panel on the table that only you can open.

4. Player characters are not rolled for you: add them with [[ui:Combat.AddToInitiative]], where one button rolls for the whole party.

The encounter is then marked as run, and the list says when. You can run it again. From the editor, [[ui:Encounters.Start]] does the same while a table is running; save your changes first. If a fight is already on, the encounter joins it.

To bring another prepared encounter into a fight that is already running, press [[ui:Combat.Prepared.OpenAdd]]. The fight keeps its place.

The confirmation counts only the creatures who are not in the fight yet, and names those who already are; when nobody new would join, it does not ask and tells you why. A complex hazard that joins from a plan at another place is listed on the Hazards panel, with its place, for as long as it is in the order.

![The table's list of prepared encounters, opened beside the usual way to start a fight, with each one's place, creatures and difficulty band.](shot:encounter-start)

## Build one with AI {#encounters-ai}

[[ui:Encounters.BuildWithAi]], on the list and in the editor, opens a chat in the [[ui:Page.Campaign.Section.Build]]. Describe the fight; the model reads the place, its hazards, your party and the Library, and proposes an encounter. It can also change or delete the ones you have. As everywhere in the world builder, you review each proposal and **nothing is saved until you apply it**. The AI never starts an encounter. See [Optional AI](#ai).
