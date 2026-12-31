---
title: The Library and homebrew
lead: Look up the rules, and add creatures, spells and items of your own.
description: The TTRPG.Codex Library: the rules reference, homebrew of your own, content packs, player requests and campaign conditions.
---

[[ui:Page.Campaign.Section.Library]] is your rules reference: classes, subclasses, species, backgrounds, feats, spells, creatures, conditions, languages, equipment, magic items and a rules glossary, where you find things like cover, concentration, death saves and rests. Search by name, tag or text, and filter by type.

![The Library showing creatures, with a creature's entry open on the right.](shot:library)

The GM can extend it:

- [[ui:Campaign.Library.NewHomebrew]] walks you through writing an equipment item, class, subclass, feat, spell or creature of your own, or, in a system that allows them, a [condition](#conditions). Homebrew starts hidden from players.

  For a weapon, a spell or a feat, the [[ui:Wizard.Step.Rolls]] step asks for its dice, damage type, magic bonus and saving throw, so the sheet and the table roll it as they roll a published one. If a successful save takes half the damage, tick that box. In Four Degrees, the spell's Defense field says which save it asks for, or `AC` for an attack. Under “[[ui:Actor.Grants.Title]]” a feature can change the character's numbers or train a skill: choose the skills list and press the skills.

   In Four Degrees a creature's spells are picked rank by rank. Your own creatures can be added straight to a running fight by name, like any other.

- [[ui:Library.Changes.Change]] on a creature, a spell or an item adjusts the book's own entry for this campaign. You can [see what you changed and undo it](#changes).
- [[ui:Campaign.Library.HomebrewCopy]] on any entry makes your own editable variant of it.
- [[ui:Campaign.Library.ImportFromCampaign]] brings homebrew over from another campaign you run.
- [[ui:Campaign.Library.ExportPack]] saves homebrew as a pack file, all of it or only entries carrying a tag you choose, and [[ui:Campaign.Library.ImportPack]] loads one. That is how you share a set of rules with another GM.
- [[ui:Library.Word.Recommended]] or [[ui:Library.Word.OffLimits]] on the page of a class, a spell, an item or anything else a character picks tells players what fits your campaign, with a line on why. They see what you recommend first, and can't pick what is off limits. A character who already has it keeps it.

To add a whole new game system, or a setting pack, write YAML files and drop them in your `content` folder. The format is described in [the content pack documentation](https://github.com/myarichuk/TTRPG.Codex/blob/main/docs/CONTENT_PACKS.md). Systems released with the app, such as the four-degrees d20 system with its player book and its monster book, are installed from the app: see [More game systems](/install/#systems).

## Change what the book says {#changes}

Goblins in your world are tougher, or fireball is cold? Open the entry in the Library and press [[ui:Library.Changes.Change]]. It works for creatures, spells and items, and only in this campaign: your other campaigns still follow the book.

- **What counts, and when.** A changed spell or item counts for everyone as soon as you save, even during a fight. Creatures already in play keep their numbers, and new ones get yours.
- **See what you changed.** The entry gets a “[[ui:Library.Changed]]” mark, and its page shows the book's value beside yours, with who changed it and when. The “[[ui:Library.Changes.Title]]” filter in the Library lists every entry you changed.
- **Undo it.** Press [[ui:Common.Undo]] beside one change, or [[ui:Library.Changes.UndoAll]], and the book's version is back. Creatures already in play still keep their numbers.
- **When the book is updated.** Corrections to anything you didn't touch simply arrive. If an update changes the very thing you changed, yours still applies, and the entry asks whether to keep it or use the book's.

Players see the entry as you changed it, with a line saying “[[ui:Library.Changed.ByGm]]”. In a creature's description you may find the text empty: it only repeated the numbers that are now in the form's own fields.

To make a separate variant and keep the original beside it, use [[ui:Campaign.Library.HomebrewCopy]].

## Give your homebrew working abilities {#homebrew-abilities}

An ability you write can count its uses, refill them on a rest and spend the same resources as a published one. Open “[[ui:Actor.Grants.Title]]” under a feature in the homebrew form:

- **A limit of its own.** “[[ui:Actor.Grants.AddUses]]” sets how many uses there are, as a number or a formula such as `classLevel`. Under “[[ui:Actor.Grants.Refills]]” you choose what each rest gives back.
- **A pool for a whole class.** Give one feature a counter with a “[[ui:Actor.Grants.UsesKey]]”, such as `tide`. In the class's other features press “[[ui:Actor.Grants.AddSpend]]” and write the same name.
- **A resource the game already has.** Write its key in “[[ui:Actor.Grants.SpendKey]]”. In SRD 5.2.1, `focus-points` is the Monk's ki, `sorcery-points` belongs to the Sorcerer, and `slots_1` is a level 1 spell slot. The character needs to have that resource, so a Monk subclass can spend ki but a Fighter's can't.
- **The character's own points.** The same field takes Luck in Black Flag and Hero Points in Four Degrees: `luck`, `heroPoints`. It suggests the names your system has.
- **A condition for the target.** “[[ui:Actor.Grants.AddImposes]]” asks what the target saves with, the number to reach and which conditions it gets. At the table, the GM confirms who gets them ([how that works](#conditions-offered)). A spell has the same list in the [[ui:Wizard.Step.Rolls]] step.
- **What it costs of a turn.** In the SRD 5.2.1 and Black Flag systems, “[[ui:Actor.Grants.Takes]]” shows an action, a bonus action or a reaction beside the ability's button.

The ability then has a button on the sheet and at the table, and rests refill it like any other. If the sheet has nothing by that name, it says so instead.

**When a counter isn't enough,** such as an ability that answers when its character is hurt or starts a turn, [give it a small script](#script-start).

For a new class that casts spells, fill in the spellcasting table in the form, a row for each level. Each new level starts as a copy of the one before it, so you change only what grows. Slots are written from spell level 1 up: `4/3/2` is four of level 1, three of level 2 and two of level 3. In SRD 5.2.1, also choose the class or classes whose spell lists yours picks from. If a published class already casts the way yours should, [[ui:Campaign.Library.HomebrewCopy]] on it brings its table and its spell list along.

**A class and its subclasses.** Save the class first. Then write each subclass and choose the class in it, a published one or your own. The form tells you while the class is still empty, because no character is offered such a subclass. The [world builder](#build) can write a class and its subclasses together. It writes two to five subclasses, unless you ask for another number: the ones it remembers if the class is a known homebrew, otherwise ones that fit the lore of the class. What it remembers may differ from the original, so check it. If you leave the class out, its subclasses are left out too.

Or ask the [world builder](#build). It can look up which resources and tables your system has, build a class on them, and is warned when an ability spends or changes something that doesn't exist. It also reads which rules the game runs by itself, such as death saves, rests and conditions, so it doesn't write them again. It can't change those rules. Systems that don't describe abilities this way, such as Forged in the Dark, get the text only.

**The text and what the ability does are separate.** The app plays the fields and the script; the text is for people. The form's last step tries the abilities and shows both, as it does for [a proposal](#ai-check). If you change what an ability does and leave its text alone, the form points it out once before it saves.

![The homebrew form: a feat with two uses that come back on a long rest, and the entry as players will read it.](shot:homebrew)

## Look something up without leaving the page {#lookup}

In a campaign, press [[ui:Library.Lookup.Title]] at the top of the menu (on a phone, the magnifying glass beside the campaign's name) or Ctrl+K (Cmd+K on a Mac), and type a word or two. The box searches the same Library over whatever page you are on, so your notes and the table stay where you left them. Press Enter for the first result, or choose another. Escape closes the box, and the next time you open it, your last search is still there.

Players have it too. They find only what they can open in the Library: the creatures stay with the GM.

With [an AI model](#ai-setup) set up, the box also offers to ask it what you typed ("does a tree give cover?"). It searches the Library, answers in a few sentences, and lists the entries it read, so you can open the exact rule. Nothing is sent until you press that line.

![The lookup box over the table, open on the rules of a condition.](shot:lookup)

## What your players ask for {#requests}

Your players can bring ideas too, and all of them wait for you under [[ui:Page.Campaign.Section.Requests]].

[[ui:Actor.Own.Ask]] in a character's inventory sends you an item they made up, in their own words and with whatever numbers they know. It waits there, where you approve it, change it first, or turn it down and say why. Until you approve it, it changes no numbers on the sheet. Once approved, it joins your homebrew and goes into the character's inventory. A new request and your answer show at once on pages that are already open.

[[ui:Actor.Ideas.Add]], under a character's history, does the same for the world: an old teacher, a gang they left, the street they grew up on. With an AI model set up, [[ui:Actor.Ideas.Suggest]] offers the player a few to choose from.

Approve one, changed if you like, and it becomes a wiki page. You decide who reads it: only that player, or the whole party. If the wiki already has a page by that name, hidden or not, only you are told.

## Campaign conditions {#conditions}

A **campaign condition** is a condition you make up for your table: a curse, a haunting, the cold a ghost leaves behind. The SRD system and the four-degrees system allow them.

- **Make one.** Press [[ui:Campaign.Library.NewHomebrew]] and choose the condition type. After the basics there are three steps: what it does, what it brings and how it ends.

  A condition can be text only. Only effects the character sheet can apply are offered, and a problem shows beside its field and stops you saving. A condition can also have a value that counts up and down and steps down by itself. While someone holds a condition, it cannot be renamed or deleted.

- **Or ask the AI.** A chat in the [[ui:Page.Campaign.Section.Build]] can propose one. As always, you review it and nothing is saved until you apply it.
- **Put it on a creature.** At the table, the condition list in a creature's panel shows campaign conditions after the book ones.

  [[ui:Combat.Lasts.Label]] says how long it stays: [[ui:Combat.Lasts.Rounds]], until that creature's next rest or moment (you can ask for it to come more than once), or [[ui:Combat.Lasts.UntilRemoved]]. It starts at the ending you wrote. A condition with a value has no such choice: it ends when its value reaches 0.

   [[ui:Combat.Reason.Label]] adds a few words that show on the condition and in the log. You can remove it early, as with any condition.

- **Players see what it does.** Anyone who can see the creature can open its condition and read the name, the text, the effects and the ending. Nothing about an applied condition is hidden. The condition stays out of the players' Library until you publish it.
- **Suggest it where it fits.** A place has a [[ui:Campaign.World.Conditions]] list, and a prepared encounter has [[ui:Encounters.Field.Conditions]]. While a fight is set at that place, or at a place inside it, or runs from that encounter, the table shows them first as buttons above the condition field, and one press adds the condition with its own ending. Nothing is added by itself, and players never see these lists.
- **Text that is no condition.** A name that matches nothing is still added as a mark that changes nothing on the sheet. [[ui:Combat.FreeText.Make]] opens the form with that name filled in.
