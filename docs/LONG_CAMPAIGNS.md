# Long campaigns

How the app holds up after two years of weekly play, how to measure it again, and what keeps it fast.

## Measure it

`tools/Codex.LongCampaign` writes the database of a server on which one campaign has been played for as many evenings as you ask:

```sh
dotnet run -c Release --project tools/Codex.LongCampaign -- /tmp/long/RavenData 100
Codex__DataDirectory=/tmp/long/RavenData ASPNETCORE_ENVIRONMENT=Development \
  dotnet run -c Release --no-launch-profile --project src/Codex.Web
```

It only writes into a new folder, and prints the accounts (`gm`, `player1` to `player5`) and their password. A hundred evenings are
about 3,000 documents: 100 sessions of 220 KB each, 655 characters and creatures, 600 wiki pages, 600 places, 400 facts and 308
pictures. Run it with 10 too: a page that takes longer at 100 is one that reads or draws the whole campaign. It is a tool for a person
to run, not part of CI.

`dotnet-counters`, `dotnet-trace` (`--profile dotnet-sampled-thread-time`) and `dotnet-gcdump` attach to the running server and need no
change to it.

The tool writes documents straight through `Codex.Persistence`, so it can be copied into a checkout of an older release to make an old
save. On 2026-12-24, saves made with v2.1.0 and v2.3.1, and played on in those versions, opened with every page working and all 376
stored documents unchanged.

## Numbers of 2026-12-24

From opening the page to the last change on it, in milliseconds, on a 4-core cloud container with the browser on the same machine; the
median of three or more. A page not listed took under 0.8 s before and after.

| Page | Before | After |
|---|---|---|
| Lore, GM | 8,239 | 933 |
| Places, GM | 5,299 | 577 |
| Places, player | 2,487 | 591 |
| Campaign book | 3,739 | 1,266 |
| Character sheet, GM / player | 1,830 / 1,569 | 758 / 557 |
| Creature sheet, GM | 1,628 | 648 |
| Map, GM / player | 1,407 / 1,714 | 681 / 468 |
| Wiki list, GM / player | 1,376 / 1,487 | 1,041 / 746 |
| Cast, GM | 1,080 | 890 |
| Party, GM | 990 | 1,090 |
| Issues, GM | 1,164 | 1,358 |
| Library, GM / player | 967 / 1,111 | 519 / 571 |
| A letter typed in the place editor | 384 to 1,014 | 8 to 16 |
| 24 wiki pictures together, GM / player | 647 / 1,214 | 70 / 105 |

The live table with a GM and five players was never slow: a roll shows in about 0.1 s, the next turn in 0.13 s, 0.09 s for a player.

Memory (resident) of the app and of the RavenDB process it starts, and the time from starting the process to the first page:

| | App before | App after | RavenDB |
|---|---|---|---|
| Idle, just started | 313 MB | 310 MB | about 550 MB |
| A table of six running | 491 MB | 546 MB | about 750 MB |
| After opening every page | 2,146 MB | 1,411 MB | about 1,050 MB |

A cold start takes 17 to 21 s whatever the size of the campaign: about 10 s for RavenDB, 7 s to read the systems and packs, and 1 to
2 s for the rest. Workstation garbage collection instead of the server kind did not lower the peak (2,833 MB before the changes).

## What keeps it fast

- **Never read the sessions whole for a page.** `ISessionRepository.ListForCampaignAsync` is a list of them,
  `GetWritingForCampaignAsync` what was written in them. `GetAllForCampaignAsync` brings every event and roll too, and is for the export.
- **One page of the wiki is `IWikiRepository.GetVisibleByIdAsync`**, not a search through all of them.
- **Work out what mentions what once a load** (`SessionMentions.NotesByToken`, `MentionWritings`), not once a row.
- **`LazyDetails`** for a closed section of a row in a long list, **`ShowMore`** for a list of hundreds of cards, and **`RenderHold`**
  round a long list behind a dialog somebody types in.
- **Places starts with its regions closed** when the campaign has more than 100 places, and a closed region is not drawn
  (`WorldSection.FoldAbove`). Drawing all 600 took 2.0 to 2.4 s, 26,569 elements and 5 MB; closed it is 920 elements and 0.2 MB. A region
  of 30 opens in 0.08 s. A link to a place opens its region.
- **An icon is one `<path>`** (`LucideIcon`). The circles, lines and boxes it was made of were a third of the elements of Places.

Tried and left out: a shared `<symbol>` with `<use>` for the icons takes the same elements off the page, and made Places 15% slower,
because the browser builds and styles a hidden copy for every use. `content-visibility: auto` on the rows gained nothing.
