---
title: Optional AI
lead: Connect a model if you want help with writing, ideas or pictures. Everything else works without it.
description: Using AI in TTRPG.Codex: connecting a model with your own key, what it can do, the world builder, and what it costs.
---

AI is off until you set it up, and it never runs by itself. Click your name in the header and choose [[ui:Layout.User.AiSettings]].

## Set it up {#ai-setup}

1. Add a **text model**. OpenRouter is pre-selected (one key, most current models), and there are presets for OpenAI, Groq, Mistral, a local Ollama or LM Studio, and any custom `/v1/chat/completions` endpoint.
2. Paste your key. Keys are stored encrypted on your server and tied to your account, and settings are per user. If you set up AI in an older version, enter your keys once more: the page says which ones.
3. Optionally add an **image model** to draw portraits and art. Leaving with a half-filled form or an unsaved picture style asks first.

![AI settings: text and image models, with OpenRouter pre-selected.](shot:ai-settings)

The person running the server can also give the whole server a model and key in its settings file. Anyone without models of their own then uses those, within a daily allowance per account (200 requests and 20 pictures unless the server sets other numbers). AI settings says when this is so and how much you have used today; the server's admin sees everyone's use.

If the AI can't answer, the page says why in your language: the key was refused, the credit ran out, the provider is having trouble, or the model declined. What you typed stays, so you can send it again. An answer that reaches the model's length limit says that it is not finished.

## What it can do {#ai-uses}

- Draft the recap of a session.
- Answer a rules question in the middle of play, from the [quick lookup](#lookup).
- Write or rework a character's history, or your notes about an NPC.
- Build a character from a short idea, answer questions while you make one, and suggest choices when you level up.
- Turn rough wiki notes into a page.
- Suggest and draw pictures, and tidy the text of [the campaign book](#book-ai).
- Talk through your world with you in the [[ui:Page.Campaign.Section.Build]].

## The world builder {#build}

The [[ui:Page.Campaign.Section.Build]] holds chats you can name and come back to. A chat reads your campaign and Library, and proposes places, people, factions, quests, secrets, spells, items, creatures, [campaign conditions](#conditions) and [prepared encounters](#encounters-ai). It can also change or delete the encounters you have.

Each proposal is reviewed entry by entry, and **nothing is saved until you apply it**; everything starts hidden. Every tool call the model makes can be opened, down to the raw JSON.

In a new campaign that says little about its world, it asks you a few short questions before its first proposal, then proposes your answers as a change to the campaign itself (tagline, description, [[ui:Campaign.Settings.WorldNotes]], [[ui:Campaign.Settings.Directions]] and book layout). Apply that change and later chats start from it instead of asking again.

> [!NOTE]
> The world builder needs a model that supports tool calls. Nothing is sent to any model until someone clicks an AI button, and the AI writes in the reader's language.

The game master's chats in the world builder send the same long instructions with every step. With Claude, directly or through OpenRouter, the provider keeps them for an hour and charges much less to read them again; OpenAI and Gemini do this by themselves. To see the real cost under each reply, fill in **[[ui:Page.AiSettings.PriceCached]]** beside the model's other prices.

![The world builder: the chat, and beside it a proposal of a place, a person and a faction, waiting for review.](shot:world-proposal)

### Check what an ability really does {#ai-check}

A model can write a fine sentence that nothing in the app plays. So when a proposal has classes, subclasses, feats or other entries with abilities, the app tries each ability on a sample character, which it throws away. It presses the button, spends the resource, rests and runs the script. Open the entry and read "[[ui:WorldChat.Tryout.Title]]": the text of each ability, and with it what happened.

- **[[ui:WorldChat.Tryout.Mark.Works]]**: the app did something, and found nothing in the text that it doesn't do.
- **[[ui:WorldChat.Tryout.Mark.Partly]]**: something is missing. Conditions, damage types, dice, healing, rests and action costs that the text names and nothing does are marked in the text.
- **[[ui:WorldChat.Tryout.Mark.Broken]]**: something was set up and failed, such as a script with an error. The line beside it says what.
- **[[ui:WorldChat.Tryout.Mark.TextOnly]]**: the app does nothing. That is fine for many abilities, but you play them by hand.

The marked words are a hint, not proof, so compare the two yourself. The model gets the same list and is told to say only what it shows. Spells, items and creatures are not tried.

There are two ways to close a gap before you apply. **[[ui:WorldChat.Tryout.Ask]]** sends the list back to the model. **[[ui:WorldChat.Tryout.ByHandButton]]** opens the proposed entry in the [homebrew form](#homebrew-abilities), where you can change its text, fields and [scripts](#script-start) yourself. Nothing is saved to the Library until you apply. The model is told what you changed.

After you apply, the app reads the homebrew entries again and compares them with what you accepted. The chat says that they are the same, or names what differs.
