---
title: Set up and manage a campaign
lead: Create it, invite people, share the work, and keep it in order.
description: Managing a campaign in TTRPG.Codex: creating it, invite links, campaign settings, co-GMs, issues to fix, language and theme.
---

## Create your campaign {#start}

1. Sign in and press [[ui:Page.Home.New]]. Give the campaign a name and choose a game system. Systems you do not have yet are listed under it, with [[ui:Page.Systems.Install]] beside each for a server administrator. The system decides which character sheet, conditions and Library content you get.
2. Open [[ui:Page.Campaign.Section.Settings]] to add a tagline, a description players will see on the overview, and cover art.
3. Copy the **invite link** from the Overview (or from Settings) and send it to your players. If a note under the link says it opens only on this computer, turn on [[ui:Launcher.Lan.Toggle]] in the launcher first.

Until the campaign is set up, the Overview shows you a [[ui:Campaign.Setup.Title]] list: describe the campaign, invite players, add a character, write a page, put a place on the map and plan a session. Each step ticks itself off when it is done, however it got done: the pages, places and cast members you accept from the [[ui:Page.Campaign.Section.Build]] count too.

The invite step copies the link; it ticks off once a player joins. The cross puts the list away for good, and so does finishing it.

![The Overview's Getting started list: the campaign described, the players invited and the cast begun; a page, a place and a session still to do.](shot:setup)

When a player opens the link they sign in or create an account and land in the campaign as a player. A link works for anyone who has it, so if it spreads further than you wanted, press [[ui:Campaign.Settings.NewLink]] in Settings: the old link stops working. Before making one, choose how long new links work: [[ui:Campaign.Settings.InviteValidity.Forever]], [[ui:Campaign.Settings.InviteValidity.Week]], [[ui:Campaign.Settings.InviteValidity.Day]], or [[ui:Campaign.Settings.InviteValidity.Once]] (the first player to use it gets in, and nobody after them).

![The Campaigns page, with a campaign card and a New campaign button.](shot:home)

> [!TIP]
> Only people who can reach your computer can open the link at all. See [Let your players join](/install/#players) for Wi-Fi and Tailscale.

## Campaign settings {#settings}

[[ui:Page.Campaign.Section.Settings]] is for the GM and holds:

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

## Share the work {#co-gm}

Two people can run one campaign. Under [[ui:Campaign.Settings.Members]], the owner gives someone the role [[ui:Campaign.Settings.Role.CoGm]]. A co-GM sees every secret, runs the table and changes the world, just as you do. Only the owner can delete the campaign, choose the co-GMs, or press [[ui:Campaign.Settings.PassOn]] to give the campaign to one of them.

## Find what needs fixing {#issues}

As a campaign grows, small things break: a page links to one that is gone, a homebrew item has a number missing. [[ui:Page.Campaign.Section.Issues]] lists what the app finds, for the GM only, with a button to open each one.

Filter by how serious it is or by what it is about. If something is meant to be that way, press [[ui:Campaign.Issues.Dismiss]] and, if you like, note why. It moves to a list of its own, where you can restore it. Tick [[ui:Campaign.Issues.Filter.Noise]] to see minor things too, such as pages nothing links to.

## Language and theme {#language}

TTRPG.Codex speaks English, Russian and Hebrew. Pick the language from the picker in the header or on the sign-in page; it is remembered for your account. The interface, the game system's labels and the SRD rules content all follow it, and Hebrew mirrors the layout right to left. The launcher has its own language setting.

The header also has a theme toggle: dark stone by default, or [[ui:Layout.Theme.ToParchment]].

![The live table in the light parchment theme.](shot:table-light)
