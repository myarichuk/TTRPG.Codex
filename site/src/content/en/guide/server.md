---
title: Look after the server
lead: For whoever installed the app: accounts, forgotten passwords and who can join.
description: Running a TTRPG.Codex server: approving accounts, who can sign up, resetting forgotten passwords, storage limits and a shared AI key.
---

The first account made on the server is its administrator. If you installed the app, that is you. The administrator has one more page, [[ui:Layout.Nav.Admin]], in the bar at the top.

## Who has an account {#accounts}

[[ui:Layout.Nav.Admin]] lists everyone. For each person you can:

- approve or reject them, if they are waiting,
- turn on [[ui:Admin.Accounts.GameMaster]], so they can make campaigns of their own, or [[ui:Admin.Accounts.Admin]], so they can use this page,
- turn the account off for a while, or delete it for good. If they own campaigns, you choose who takes each one.

A log on the same page says who changed what.

## Who can join {#sign-up}

[[ui:Admin.Settings]], on the same page, holds the choices from the first start. The ones worth knowing:

- [[ui:Admin.Settings.SignUp]]: by default a new account waits for you to approve it. Someone who opens a campaign's invite link is let in at once, as a player.
- [[ui:Admin.Settings.Campaigns]]: Game Masters by default. Everyone else plays in campaigns they are invited to.

While your server is [open to the internet](/install/#remote), a new account always needs a campaign invite, whatever you choose here.

## Forgotten passwords {#passwords}

**A player forgot theirs.** In the launcher, press [[ui:Launcher.Reset]], choose the person and copy the link. Send it to them privately, because whoever opens it can set the password. It works once, for 24 hours. On a server without the launcher, use [[ui:Admin.Accounts.Reset]] beside the person on the admin page.

**You forgot your own.** Do the same in the launcher, and choose [[ui:Launcher.Reset.Open]]. Without the launcher, start the server once with `--Codex:ResetPassword=NAME`, with your account's name in place of `NAME`. It writes a link in its log.

**You only want to change it.** Open [[ui:Vault.Title]] and press [[ui:Vault.Password.Open]]. Every other device signed in to your account is signed out.

## Space for pictures {#storage}

Covers, portraits and maps take up space on your disk. The admin page shows how much each account uses, and [[ui:Admin.Settings.StorageLimit]] sets a limit. Everything in a campaign counts for its owner, whoever added it. You can give one person a limit of their own.

## An AI key for everyone {#server-ai}

You can give the server a model and key in its settings file, so people need none of their own. [[ui:Admin.Settings.ServerAi]] decides who may use it, and each account has a daily allowance. You pay for what they use. How to set it up is in the [README](https://github.com/myarichuk/TTRPG.Codex#ai-features), which also lists [every other setting of the server](https://github.com/myarichuk/TTRPG.Codex#run-it).

## Your own account {#my-data}

Anyone can download their data or delete their account under [[ui:Vault.Title]], without asking you. For backups of the whole server, see [Your data, backups and updates](/install/#data).
