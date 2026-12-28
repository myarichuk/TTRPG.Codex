---
title: Privacy policy
lead: Your campaigns stay on your computer. The developer collects nothing and cannot see any of it.
description: What TTRPG.Codex stores on the Game Master's computer, what it sends over the internet and when, how to delete your data, and how to report a problem or harmful AI output.
---

Last updated: 28 December 2026.

TTRPG.Codex runs on a computer you control. There is no TTRPG.Codex account in the cloud, no advertising, no analytics and no usage reports. The developer never receives your campaigns, your accounts or anything about how you use the app.

## What is stored, and where {#stored}

Everything is kept on the computer that runs the app, in the user folder of the person running it:

- **Accounts** on that server: name, email address if one was given, and a password kept only as a hash. Someone who signs in with Google or Apple has that account's identifier kept too.
- **Campaigns**: characters, sessions, notes, journals, pictures, books and chats with the AI.
- **AI keys**, stored encrypted and never written into a backup.
- **Backups**, one a day, the last seven.
- **Log files**, which help to find faults.

The person who runs the server controls it and its files, so if you join someone else's table, ask them about your data. The browser keeps a sign-in cookie and a few display choices, and nothing that tracks you.

## What goes over the internet, and when {#sent}

| When | What is sent, and to whom |
| --- | --- |
| Someone clicks an AI button | The text that the task needs (it can include parts of the campaign, or a description of a picture) goes to the AI service set up for it: OpenRouter, OpenAI, Anthropic, Google, Groq, Mistral or an address you entered. That service's own privacy policy applies. With a model on your own computer, nothing leaves it. |
| Someone opens the AI settings | The app may read OpenRouter's public list of models. Nothing about you is sent. |
| Once a day | The app asks GitHub for the number of its latest release, sending only its own name and version. The server admin can turn this off. A copy that the Microsoft Store updates does not ask. |
| You press the update button in the launcher | The new version is downloaded from GitHub. Nothing about you or your campaigns is sent. |
| The server admin looks for game systems | The list and the chosen files are downloaded from GitHub. |
| A book uses pictures, fonts or styles from web addresses | The server downloads them from those addresses, once. |
| Someone signs in with Google or Apple | That company confirms who they are. This works only if the server's owner set it up. |
| The server is opened to the internet | Players connect through the service the owner chose, such as Tailscale. |

As with any connection, the service on the other end sees your internet address. AI features are off until someone adds a key or a model.

## Deleting your data {#delete}

- A campaign: its Game Master can delete it in the campaign's settings.
- An account: the server admin can delete it on the server settings page.
- Everything: quit the app and delete its [data folder](/install/#data). Uninstalling the app leaves that folder in place, so that your campaigns survive.

Older backups keep deleted things until newer ones replace them, up to seven days on a server that runs daily. Delete the Backups folder to remove them at once.

## Report a problem or harmful AI output {#report}

If the AI wrote or drew something harmful or offensive, or you have a question about privacy, [open an issue on GitHub](https://github.com/myarichuk/TTRPG.Codex/issues/new). Say which AI service and model it was. Issues are public, so leave out names and private parts of your campaign.

AI output can be wrong or unsuitable. Read it before you use it or show it to others.

## Children {#children}

The app has no accounts of ours, so we collect nothing from children or anyone else. If a child plays at your table, you decide which AI services, if any, the server uses.

## This website {#website}

The site is hosted on GitHub Pages, and [GitHub may log](https://docs.github.com/en/pages/getting-started-with-github-pages/what-is-github-pages) visitors' internet addresses for security. The home page and the page of game systems ask GitHub for the newest release. Your light or dark choice is remembered in your browser. There are no analytics and no tracking cookies.

## Changes {#changes}

A new version of this policy is published on this page, and [its history](https://github.com/myarichuk/TTRPG.Codex/commits/main/site/src/content/en/privacy.md) is public.
