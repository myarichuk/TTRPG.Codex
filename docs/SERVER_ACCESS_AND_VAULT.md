# Server access, roles and the character vault

Design agreed 2026-11-07. Steps 1 to 6 are built (11 to 15), and what step 6 left (16). It covers who may use a server and what for: the first-time setup, server roles and approval,
co-GMs, where the server may fetch from, players' own AI keys, and characters that live outside any campaign.

## 1. What is there today

- **First admin**: the first account made from this computer takes the ServerAdmin seat, never while the server is open to the internet
  (`ExposurePolicy.MayClaimFirstAdmin`, `IUserRepository.TryClaimFirstAdminAsync`). `Codex:AdminUsername` names an admin from anywhere.
- **Server roles**: `UserRoles.Player` and `UserRoles.ServerAdmin`. Anyone signed in may create a campaign.
- **Sign-up**: open, except while the server is open to the internet, when a new account needs a real campaign invite
  (`ExposurePolicy.MaySignUpAsync`). External sign-in exists.
- **Campaign roles**: `CampaignRole.DM` and `Player` per member; `CampaignDocument.OwnerId` is the campaign's creator. Several members could
  already hold `DM` in the data, but nothing offers it, and some code reads `OwnerId` as "the GM".
- **AI**: every user keeps their own providers and keys (`AiProviderService`, `/ai-settings`); the server's own key is admin-only while open
  to the internet (`ExposurePolicy.MayUseServerAi`), with a daily allowance (`ServerAiUsage`). Players can already, on their own key: create
  their character from a concept in a campaign (`AiFeatures.CreateCharacterAsync`), rewrite its history (`RewriteAsync`) and ask what the
  next level brings (`LevelUpAsync`). GMs create NPCs from a Library creature's stat block, an AI draft or a blank sheet
  (`CastService.AddNpcAsync`), and can lay a stat block over a character (`CastService.Restat`).
- **Web fetching** for book stylesheets (docs/BOOK_EXPORT.md 41.14): any GM, any public https address, bounded.
- **Characters**: an `ActorDocument` always has a `CampaignId`.

## 2. First-time setup

Shown while the server has no accounts, and only on this computer (the same rule as the first admin seat). Each step after the first has a
default and can be skipped; all of it can be changed later on the admin's server settings page.

1. **The admin account.**
2. **Server name and language.**
3. **Who can sign up**: open, needs approval (preselected), or invite only.
4. **Who may create campaigns**: anyone approved, or only Game Masters (preselected).
5. **Where book stylesheets may fetch from**: a list of sites (preselected, with the defaults in 5, editable right here) or any public site.
6. **The server's AI key** (optional), and which roles may use it.
7. **Game systems** to install.

**Since 2026-12-31** the setup asks only for the account, who can sign up and who may create campaigns, and ends in "Create your first campaign". The AI key's rule and
the font and picture sites keep their safe defaults and are changed on the admin page: a new GM has no opinion on either before there is a campaign.

A forgotten admin password has no email to recover it: the launcher offers "reset the admin's password", run on this computer only.

## 3. Roles and approval

- **Server roles**: Admin, Game Master (may create campaigns), Player (may join campaigns). An admin is also a Game Master.
- **Sign-up rule** (setup step 3): open, approval, invite only.
  - With approval, a new account can sign in but sees only "waiting for approval" until an admin approves or rejects it.
  - Arriving with a campaign invite from an approved Game Master counts as approval as a Player.
  - External sign-in goes through the same rule.
  - While the server is open to the internet, "open" behaves as "approval".
- **Admin page**: accounts (waiting first), approve, reject, change role, disable, delete; a badge in the app when someone is waiting.
- **Existing servers**: every existing account is approved; everyone who owns a campaign becomes a Game Master.
- **Admin log**: approvals, rejections, role changes, deletions, settings changes, with who and when.

## 4. Co-GMs

- A campaign's GM can make one of its players a **co-GM** (and take it back). It is a campaign role, so it needs no server role: a Player can
  be a co-GM in someone else's campaign without being allowed to create campaigns.
- A co-GM can do what the GM does (sees GM notes, hidden pages and characters; runs the table; edits the world and the book), except:
  delete the campaign, pass it to someone else, make or remove co-GMs, and remove the owner.
- The GM is told plainly, when promoting, that a co-GM sees every secret.
- `OwnerId` stays the one owner; checks that mean "may GM" move to the role, checks that mean "owns" stay on `OwnerId`.
- Passing a campaign to another GM (also needed when deleting an account, 9) uses the same role change.

## 5. Where stylesheets may fetch from

- Setup step 5 chooses a **site list** (the default) or **any public site**. The list is matched by domain suffix and checked at every
  redirect, on top of the existing checks (https, public addresses only, bounds, sniffing).
- **Default list**: `fonts.googleapis.com`, `fonts.gstatic.com`, `use.typekit.net`, `i.imgur.com`, `cdn.jsdelivr.net`,
  `raw.githubusercontent.com`.
- An address not on the list fails with its own reason ("this site is not on the server's list; the admin can add it").
- Open: whether "any public site" should still fall back to the list while the server is open to the internet. Until decided, the admin's
  choice stands either way.

## 6. Players' own AI keys

Players already bring their own key; this widens what it is for, always built from what that player may see.

- **Notes**: a "tidy up" on a player's own notes (formatting, spelling, structure), never adding facts.
- **Character creation**, in a campaign and in the vault (8): the same flow as NPC creation. Start from a blank sheet, a concept (AI draft)
  or, for NPCs, a Library creature's stat block. Then tweak by hand or ask the AI for a change ("add a fire power", "make them a better
  climber"): the AI proposes changes to the sheet, picking Library entries where the system has them and homebrew text where it does not,
  and the person accepts or drops each one before anything is saved.
- **Structured, like the world builder chat**: character work runs on tools rather than one free-text answer. The model reads the sheet
  and the system's schema, lists the Library's real options (classes, species, skills, powers, items), and ends with a proposal of
  changes, each one a field and a value with a one-line reason. The same tools serve the companion MCP server when it comes.
- **Highlights** (on request): for a concept like "former pirate" or "ex-smuggler turned priest", the model marks what matters for the
  story (the attributes to favour, the skills, languages, tools and gear that fit) with a short reason each, shown on the sheet as
  suggestions the person can take or ignore. Highlights change nothing by themselves.
- **The server's key per role** (setup step 6): for example "Game Masters may use it", with the daily allowance.

## 7. Bringing a character into a campaign: a copy

- A vault character is brought in as a **copy** that remembers where it came from. The campaign's copy collects what belongs to that
  campaign (GM notes, history the GM revealed, items the GM moved, the table's state), so it must not flow into other campaigns.
- The player can **update the vault character from the campaign copy** at any time, only from the parts the player owns (sheet, history,
  portrait; never GM notes or revealed blocks). Pulling the vault version into a campaign later needs the GM's approval.
- **Before the copy**: the campaign must use the same system, and everything the character uses (class, species, items, homebrew) must be
  available in the campaign. What is missing is listed first, with the choice to leave it out or ask the GM to add it.
- **The GM accepts** a brought-in character before it joins the party.

## 8. The vault

- A vault character is an actor with no campaign and a system id, owned by the player. The vault page lists them, filtered by system.
- Created and edited like any character (6), against the content installed on the server for that system (the server's packs, no campaign
  homebrew).
- Rules and sheets come from the system, so a vault character needs no campaign to be a full sheet.

## 9. Also needed

- **Storage limits per account**: portraits, art, uploads, book copies; a total per account the admin sets, and a page showing who uses what.
- **Deleting an account**: campaigns it owns are passed to a co-GM or archived; its vault goes with it.
- **Exporting your own data**: a player's vault, a GM's campaigns.

## 10. Order of building

1. Setup wizard, server roles, approval, the admin page and log, migration of existing servers. Built (11).
2. Co-GMs. Built (12).
3. The fetch list. Built with step 1 (11).
4. The vault and bringing characters in. Built (13).
5. AI: notes, character creation and tweaks in both places, the server key per role. Built (14).
6. Storage limits, account deletion, export. Built (15).

## 11. Step 1 as built (2026-11-07)

- **Data**: `UserDocument.Status` (`AccountStatus`: Approved, Pending, Disabled; a stored account with no value reads as Approved),
  `UserDocument.CreatedAt`, `UserRoles.GameMaster`; one `ServerSettingsDocument` (`server/settings`: setup done, sign-up rule, campaign
  rule, fetch rule and list) and `AdminLogDocument`s, through `IServerSettingsStore` (`RavenServerSettingsStore`, which keeps a copy).
- **Setup**: `/setup` (static, this computer only, no accounts yet) makes the admin (Player, Game Master, ServerAdmin) through the same
  first-admin seat as before, and stores the safe defaults (approval, Game Masters, the site list) at once; `/setup/server` (admin only)
  is three steps (sign-up, campaigns, fetching) and a last page linking AI settings, the Library and the admin page. A step is saved as it
  is passed; "Keep the rest as they are" finishes with what is set. `/login` and `/register` send to `/setup` while there are no
  accounts; elsewhere they say to open it on the server's computer. Server name, language, the AI key and game systems are not steps:
  the language is the launcher's, the AI key and systems have their own pages.
- **Sign-up** (`ServerAccess.NewAccount`): an invite approves at once; open to the internet, nothing else may sign up (as before); at
  home, Open approves, Approval waits, Invite only refuses. External sign-in follows the same rule.
- **Waiting**: a waiting account carries a `codex:status` claim; the fallback policy refuses it everywhere but `/waiting`, `/logout`,
  `/set-culture`, sign-in pages and an invite link (`/campaigns/join/…`, now a static page), which joins and approves it, logged as the
  campaign GM's approval.
- **Staying true**: the cookie's `OnValidatePrincipal` (`AccountCheck`) re-reads the account (cached ten seconds, forgotten when the admin
  changes it): disabled or deleted is signed out, a changed status or role gets a new principal. An open page re-checks every 30 seconds
  (`AccountRevalidation`) and ends on disabled, deleted or waiting; a role change shows on the next page load.
- **Campaigns**: `ServerAccess.MayCreateCampaigns` reads the stored account, on Home (button, empty state, create) and on restoring a
  campaign file as a new campaign.
- **Admin page** (`/admin`, header link with the waiting count): approve; reject (deletes the waiting account and frees its name);
  turn off and on; Game Master and admin checkboxes; delete only an account in no campaign (passing campaigns on is step 6); never the
  last admin, and not yourself. Settings (same form as the setup), and the last 100 log entries. Setting changes are logged in English
  setting names (`sign-up: Approval → Open`).
- **Existing servers** (`MoveExistingServerAsync`, at start-up, once): accounts stay approved, campaign owners and admins become Game
  Masters, fetching stays "any public site", sign-up becomes "needs approval", setup counts as done.
- **Fetch list**: `BookWebFetcher` asks the settings at every hop (`BookWebProblem.NotListed`, "x is not on the server's list of sites");
  whole-label suffix match; defaults include `rawcdn.githack.com` and `raw.githack.com`, which Tasha's Style uses.
- **Tests**: `ServerAccessTests` (rules, invite, principal, list matching, the fetcher at a redirect, the cookie check),
  `ServerSettingsStoreTests` (defaults, the move of an existing server and that it runs once, the list cleaned, the log order, a deleted
  name freed). Mutants caught: no cookie check; anyone creates; suffix match without the dot; the list checked at the first hop only; an
  invite ignored. The E2E fixture seeds an admin, which also makes the test server permissive (`/test/seed/settings` changes it).
- **Not done**: the launcher's "reset the admin's password" (built in 17); the admin log shows setting changes in English; an open page shows a new role
  only after a reload; deleting an account that is in a campaign.

## 12. Step 2 as built (2026-11-07)

- **Most of it was there**: a campaign member could already hold the GM role (`CampaignRole.DM`), every GM check already read the
  role (`CampaignAccess.IsDm`, `CampaignAccessResolver.RoleOf`, which counts the owner as a GM whatever the member list says), and
  deleting the campaign already checked `OwnerId`. Step 2 adds the owner's limits on a co-GM and passing the campaign on.
- **The rule, in the store**: `CampaignRepository.UpdateAsDmAsync` compares the campaign before and after the change; when the caller
  is not the owner and the owner or the set of GMs (`CampaignAccessResolver.GameMasters`) changed, it refuses with
  `Campaign.OwnerOnly`. So a co-GM can rename the campaign, change players' roles and remove players, but cannot make or remove
  co-GMs, demote one, or take the campaign. Restoring a backup over a campaign already keeps its stored members and owner.
- **Settings page**: the owner's role list offers Co-GM, with a confirmation that says what a co-GM sees and what only the owner can
  do; a co-GM's row has "Make owner". A co-GM sees the owner and the other co-GMs without controls, can only choose Player for a
  player, and reads "Only the owner can change who is a co-GM." A member holding the GM role who is not the owner is labelled Co-GM.
- **Passing the campaign on**: the owner makes a co-GM the owner and stays a co-GM. The new owner needs no server role: owning a
  campaign is not creating one.
- **Stepping down**: a co-GM's own row has "Step down to player". The store's rule lets a non-owner take away their own GM role and
  no one else's, in the same change or another; the page then loads afresh as a player's.
- **Leaving**: any member but the owner leaves from the settings page (`ICampaignRepository.LeaveAsync`, `CampaignLeaveResult`):
  their membership goes, their characters stay in the cast as a removal leaves them, and coming back takes a new invite. The owner
  is told to make a co-GM the owner first.
- **Labels**: the owner shows as GM and every other GM-role member as Co-GM on Home, the campaign header, the overview's member list
  and the settings page.
- **Roll log**: a co-GM's own rolls are labelled as the GM's, as the owner's were.
- **Tests**: `ACoGm_ManagesPlayers_ButOnlyTheOwnerChangesWhoGms_OrPassesTheCampaignOn_Async`,
  `ACoGm_StepsDownThemselvesOnly_AndAnyoneButTheOwnerMayLeave_Async`. Mutants caught: only the owner change checked; only the GM set
  checked; any shrink of the GM set allowed; the owner allowed to leave.
- **Left for step 6**: passing campaigns on when an account is deleted (the admin page still deletes only accounts in no campaign).

## 13. Step 4 as built (2026-11-07)

- **The vault**: "My characters" (`/vault`) lists the caller's characters, filtered by system when there are several, with New and
  Delete. A vault character is an `ActorDocument` with no `CampaignId`, a `SystemId` and the caller as owner, read and written only
  through `IVaultRepository` (`RavenVaultRepository`), which checks the owner on every call. Deleting it takes its waiting requests
  with it; copies already in campaigns stay.
- **The sheet**: `/vault/{id}` is the campaign sheet (`ActorSheet`) with `Vault` set. It is built against the server's packs for the
  system and no campaign's homebrew (`CampaignAccess.Vault`, `VaultService.CampaignFor`), its Library links go to `/library/{system}`,
  it saves through the vault repository with the same "changed meanwhile" check, and it leaves out what belongs to a campaign: lore,
  table quotes and mentions, the wiki page, and the portrait and its drawing. Its AI buttons came with step 5 (14).
- **Isolation**: every campaign-side actor read and write refuses a vault character, including an access with no campaign;
  `DeleteAllForCampaignAsync("")` does nothing; `RavenCampaignAccess.NowAsync` refuses an empty campaign id.
- **Bringing one in**: Cast has "Bring a character". It lists the caller's characters for the campaign's system and what each uses
  that the campaign does not have (`SheetReferences`, read through the system's rules: entry fields, pick lists, the inventory, other
  classes and subclasses). The player ticks what to leave out; the rest is asked of the GM. The request (`CharacterRequestDocument`)
  waits in Cast, where only GMs and the asker see it. No actor exists until a GM accepts, so a waiting character is in no list, table
  or book. Accepting adds a copy played by the asker, with `VaultSourceId` set. Requests go with a player who leaves and a campaign
  that is deleted. Secret blocks typed into a vault history come in as a player reads them.
- **Back to the vault**: on the player's own copy, "Update my character from this sheet" takes the saved sheet, name and history as a
  player reads them (no GM notes, no secret or revealed blocks), with mentions turned into plain names.
- **A newer vault version**: "Ask to bring my newer version here" is a request the GM accepts; it replaces the copy's name and sheet
  and keeps the GM's secret blocks in the history (`SecretText.KeepSecrets`), through the live table when there is one.
- **Removing from the cast** stays "Retire" (D17): a GM retires anyone, a player their own character, and a GM restores from the
  retired list. A retired copy cannot take a newer vault version.
- **Tests**: `VaultTests` (owner-only access and campaign isolation; requests, GM accept and who sees them; updates only to the
  asker's own copy; leaving and deleting take requests away; `SheetReferences`). Mutants caught: the vault check in
  `GetVisibleAsync`, the empty-campaign guards in delete-all and the cast list, the vault filter on recent characters, the GM check
  on accept, the owner check, the same-system check, the own-copy check on updates, the asker filter on requests, and stripping
  secret blocks from a request's history.
- **Left**: vault portraits (and copying a portrait in either direction); picking which missing entries to leave out on an update
  request (everything missing is asked for); AI in the vault (step 5); exporting a vault (step 6).

## 14. Step 5 as built (2026-11-08)

- **The server's key per role**: `ServerSettingsDocument.ServerAi` (`ServerAiRule`: Admins, Game Masters, Everyone), on the admin
  page and as setup step 4 (fetching moved to 5). One rule (`ExposurePolicy.MayUseServerAi`) decides every path to the key: the
  chat client, the picture model, reservations for long jobs, and whether AI buttons show at all (`IsConfiguredForAsync`). It reads
  the settings without waiting (`IServerSettingsStore.Get`, the kept copy).
  - **Decided**: the admin's choice stands while the server is open to the internet too, where every account is invited or approved.
  - **Existing servers** have no value stored and keep the rule they had (everyone at home, the admin alone on the internet) until the
    admin chooses; a new server's setup stores Game Masters.
  - **Game Masters** means the server role: a player who is a co-GM in someone else's campaign does not qualify.
  - AI settings says who may use the key, and tells someone outside the rule that they need a model of their own.
  - Tests: the rule per role, open and not; the provider refusing a player and serving a GM, then the player once opened to
    everyone; the copy and the log line. Mutants caught: the stored choice ignored, Game Masters refused, the copy dropping the
    value, the log missing the change. The setup default was checked in the browser on a new server.
- **AI in the vault**: New offers a blank sheet or a concept, as Cast does. The draft is made against the server's packs for the
  system (`VaultService.CampaignFor`, no homebrew), only for someone with a model (their own, or the server's key under its rule).
  A new vault character starts on the system's starting sheet (`CastService.NewSheet`) either way; `IVaultRepository.CreateAsync`
  takes what the draft fills and then sets what makes it a vault character (owner, no campaign, no source, player character), so a
  draft cannot change those. The sheet's history rewrite (written for players) and the level-up suggestion are on in the vault.
  Checked in the browser with a local fake model: the draft's options came from the server's packs, and a player outside the key's
  rule was not offered the concept start. Mutants caught: the campaign or the owner taken from what the draft filled.
- **Tidy up**: on a player's own journal (the journal page and the session page's "My journal"), `TidyNotesButton` sends only that
  text (`AiPrompts.Tidy`: spelling, layout, structure; nothing added or dropped; the notes' own language; mentions as written). The
  reply is refused (`Service.Ai.TidyLostMention`) when it is empty or names other people, places or items than the notes did, read
  through the page's mention directory. It replaces the box only if the box still holds what was sent, and "Put my text back" undoes
  it. Not on table notes or the GM's texts. Tests: the prompt carries only the notes; a reply that keeps every mention is taken, one
  that loses or changes one (or is empty) is refused. Mutants caught: no mention check, items not compared, an empty reply taken.
- **Asking the AI about a character** (`CharacterAssist`, `CharacterAssistPanel`), on any sheet the caller may edit, in a campaign
  and in the vault. **Decided**: one request at a time (a box and two buttons, "Propose changes" and "Highlight what fits"), not a
  stored chat; what it shares with the world builder is the tools and a proposal that saves nothing.
  - **Tools**: `read_sheet` (a player gets the history without secret blocks and never the GM's notes), `sheet_fields`,
    `search_library` and `get_entry` (the caller's own Library: in the vault the server's packs only; a player sees no type that is
    not player-facing and no GM draft), and `propose_changes` or `highlight`. What the campaign wrote reaches the model fenced
    (`WorldChat.Fenced`). At most 12 model round trips a request.
  - **A change** is a field, an operation, a value and a reason: `set` a field or an attribute's base score, `append` a paragraph to a
    long text (never replacing it), `add` or `remove` one entry of a pick list, the inventory (with a quantity) or the skills. A list
    is never set whole. Other classes, collections, images, resources and derived values are not offered.
  - **Checked before anyone sees it**: the field may be changed, the value fits (range, options, type), the entry is in the caller's
    Library (by id, or by exact name), no field is set twice, and the rules still hold with all of them: a new violation goes back to
    the model to fix; a new warning goes with its change. "Homebrew where the system has none" is the model's own words appended to
    a text field; it never makes Library or homebrew entries.
  - **Taking**: the person ticks what to take, seeing live what the rules say about the ticked set; taken changes go on the sheet
    unsaved and the sheet's Save stores them. A `set` whose field changed since the proposal, or an entry already added or gone, is
    left out and named.
  - **Highlights** point at a field, and maybe an entry or a skill, with a reason, and "Go there". They change nothing and are not
    stored.
  - Tests (`CharacterAssistTests`): a player's read; refusals (unknown and derived fields, ranges, options, operations, a GM draft, a
    type players can't open, no reason); the vault sees no campaign homebrew; a rule broken goes back; taking keeps a list's picks and
    skips a stale set; the tool loop fixing a refused proposal; highlights. Mutants caught: secrets or GM notes in a player's read,
    no rules check, no stale check, a search or a pick ignoring what players may open, any operation on any field, the sheet unfenced,
    an add replacing the list. Checked in the browser with a local fake model making tool calls: propose, untick one, take, save, and
    highlights.
- **In the guided creation** the same reading tools serve `CreationAdvisor`, which only points and never proposes (CHARACTER_CREATION_DESIGN.md).
- **Left**: highlights are not kept on the sheet; other classes are not offered for change; requests show no step-by-step progress.

## 15. Step 6 as built (2026-11-08)

- **Deleting an account** (`AccountDeletion`, the admin page's delete button). A dialog lists every campaign the account owns with
  who takes it: one of its co-GMs (the first unless the admin picks another) or the admin. **Decided**: "archived" became "passed to
  the admin". There is no archived state for every write path to respect; the admin who takes a campaign can pass it on, export it
  or delete it from its settings, so nothing is lost by default. A pick who is not a co-GM as stored now is not obeyed (the campaign
  goes to the admin). The account leaves every other campaign as a player who leaves does: its characters stay in those casts and
  its requests go. Its vault (and the requests for it), private journals, world-builder chats and book builds are deleted. The admin
  log keeps the name as written. Order: the account is turned off first and deleted last, and a hand-over moves only a campaign its
  owner still owns, so an attempt that stops half way is run again from the admin page. Not yourself, not the last admin.
- **Storage limit per account** (`StorageQuota`, `StorageByCampaignIndex`, the admin's "Storage per account, in MB"; none until set).
  **Decided**: a campaign's pictures and files count against its owner, whoever added them. Attachments record no uploader, and
  every one sits on a document that names its campaign (or on the campaign), so this needs no migration; the owner can take away
  what a player added. The index adds up attachment sizes from metadata over every collection, so a new document kind is counted
  without a change. Checked on every write: covers, portraits, Library, homebrew, place and wiki art (`RavenMediaStore`), book
  pictures (`RavenBookArtRepository`) and the book's copies of web files (`RavenBookDraftRepository`, refused as too large). A file
  replaced counts net of the old one. AI drawing is refused before the model is paid (`ArtService.GenerateAsync`,
  `BookArtDrawing`, which also stops a run at the limit). The reason is said: `Service.Storage.Full`, the book's "no storage left".
  The admin page shows each account's use (and of the limit).
- **Your data** (the vault page's panel, `GET /account/export`, `PersonalExport`): one zip of the vault (`vault.json`,
  `codex-vault/1`), the caller's private journals (`journals.json`; the campaign export leaves them out, being each player's own),
  and every campaign the caller is a GM of as stored (owner or co-GM), as the campaign export makes it, with its pictures (not the
  book's: the campaign export leaves those out too). No account data, keys or passwords. "Import characters" takes the zip or its
  `vault.json` and adds the characters as new ones, owned by the importer; those of a system the server does not have are left out.
- **Fixed on the way**: the campaign export read the GM role from the page's access, so a GM made a player after the page loaded
  could still download it; it reads the role as stored now. Wiki and homebrew saves said "failed" for any refused picture; a full
  storage now says why.
- Tests: `AccountDeletionTests` (pass-on to the picked co-GM, to the admin with none or with a pick who is no co-GM, leaving, what
  goes and what stays, running again), `StorageQuotaTests` (owner counting, net of a replaced file, book pictures, per owner, no
  limit), `PersonalExportTests` (contents, a demoted GM's export, the import round trip).
- **Index timing**: the counts wait for the index, and while it is still catching up (the first start of a large server after the
  upgrade) take what it has counted so far: an upload is never failed for that, and the admin page shows "counting…". The campaign
  written to is always counted, even one made a moment ago. Deleting an account checks, last, that it owns no campaign; one made
  meanwhile leaves the account turned off, to be deleted again.
- **Left**: before drawing, the check is only that some room is left, so a picture larger than what is left is still drawn (and
  paid for) and then refused. The rest of what was left here is built in 16.

## 16. What step 6 left, as built (2026-11-08)

- **Deleting your own account** (the vault page's "Your data" panel, `POST /account/delete`, `OwnDeletion`). A dialog lists every
  campaign you own with a co-GM to pick for each, and what goes. **Decided**: a campaign with no co-GM blocks the deletion ("make a
  player a co-GM, or delete the campaign, first"); it is never handed to an admin who did not choose to take it, and a pick who is
  not a co-GM as stored now refuses it too (`AccountDeletionResult.NeedsNewOwner`), before anything changes. The password confirms it
  (an account that signs in only elsewhere types its name); the post is antiforgery-checked and rationed like the sign-in page. The
  server's only admin cannot delete their account, by either way (`LastAdmin`). On success the account is signed out to the sign-in
  page, which says it was deleted, and the admin log says who deleted their own account. `AccountDeletion` now hands over first and
  deletes the account's own things only once it owns nothing: if a campaign appears meanwhile, your own deletion turns the account back
  on as it was and says so (an admin's still leaves it off, to delete again). Appearing only after the vault and the rest went, the
  account stays with them gone; it cannot be put back, and the message does not say nothing was deleted.
- **Storage limit per account** (`UserDocument.StorageLimitMb`; the admin page's pencil beside each account's use). Null follows the
  server's limit, 0 is no limit for that account, a number is its own limit in MB, larger or smaller than the server's. It counts
  even when the server has none. `StorageQuota` reads the campaign owner's limit on every check (`LimitFor`, `LimitBytesFor`), and the
  check before drawing is one call (`EnsureRoomBeforeDrawingAsync`) for the art and book drawing. A change goes in the admin log with
  from what to what. The account column says "(own limit)".
- **Characters played elsewhere** in the export (`played.json`, the vault's format, with portraits under `played/`; `about.json` names
  them with their campaigns). Each comes as its player reads it, through `PlayedCharacters`, which taking a copy to the vault now uses
  too: no GM notes, no secret or revealed blocks, mentions as plain names. `played.json` imports on its own; importing the whole zip
  takes only `vault.json`, so nothing comes twice.
- **Books** in the export: each campaign run has `book.json` (every draft, each edition and language, with its chapters, and the
  pictures' record) and its pictures under `book-images/`. **Decided**: the book's copies of web files are left out: they are other
  sites' files, fetched again from the addresses the stylesheet names.
- **Fixed on the way**: the book panel's "open the draft" button asked for an icon the app does not have ("pencil") and drew an
  empty circle; it uses "edit-3", as every other edit button does. The server's only admin sees why their account stays in the
  dialog itself, before typing a password. An account set to "no limit" reads "of no limit", not "of 0 MB". The tests' database
  fixture deleted the embedded server's own folder when the first test class ended, under every class still running in it: their
  indexes lost their journal files and were marked errored, so a class failed at random depending on which one ended first (seen as
  "index is marked as errored" in the step 6 classes). The folder now stays until the process ends.
- Tests: `AccountDeletionTests` (your own: no co-GM or a wrong pick changes nothing, picked co-GMs take them; the only admin; the
  confirmation), `StorageQuotaTests` (the limit table; an own limit with and without the server's), `PersonalExportTests` (played
  characters without the GM's secrets, imported on their own; the book).
- **Left**: the Russian and Hebrew text added in 15 and 16 was machine-drafted and wants a reader of each; the picture larger than the
  room left (above).

## 17. Resetting a password, as built (2026-12-22)

- **A one-time link** (`PasswordResets`, `/reset-password`), since there is no email: 128 random bits, stored only as a SHA-256 hash on
  the account (`UserDocument.PasswordReset`), good for 24 hours. A newer link replaces an older one, and the old password works until
  the link is used. Opening the link changes nothing (chat apps preview links); the form does, and the code is checked again inside the
  stored update, so it works once. A wrong, used and old link read the same. The page is rationed like the sign-in page.
- **Who makes one**: an admin, for any account, on the admin page (the lock button; hidden when local sign-in is off); or whoever starts
  the server, with `Codex:ResetPassword=<name>`, which writes the link to the log. **Decided**: no page that lets "this computer" reset
  without proof, since a local proxy (Tailscale Funnel) or a web site using DNS rebinding also arrives from loopback.
- **Sessions end**: a reset changes `UserDocument.SignInStamp`, which the cookie carries (`codex:stamp`); `AccountCheck` signs out a
  cookie with another value, and an open page ends within 30 seconds or so. Accounts never reset have no stamp, so nobody is signed
  out by the update. The reset also forgets that address's wrong guesses for the account (`LoginAttempts`).
- **In the launcher**: "Reset a password", enabled while the server runs, lists the accounts (admins first) and makes a link for the one
  chosen, to open here or to copy for a player at the address they use. **Decided**: any account, not only the admin's; whoever runs
  the launcher owns the computer and its database already. It asks over the server's stdin and reads the answer on stdout
  (`LauncherCommands`), pipes only the launcher holds: no restart, so nobody is disconnected, and nothing new to reach over the
  network. Answers are kept out of the log.
- It does not approve or turn on an account, and the admin log has both the making and the use of a link.
- **Fixed on the way**: the links between sign-in and sign-up seemed stuck until a refresh. Blazor's enhanced navigation merged the next
  page into the open one, which put the loading splash back over it and dropped the theme; `app-startup.js` turns that navigation off.
- Tests: `LauncherResetTests` (the launcher against a server it starts), `PasswordResetTests` (one use, also of several at once; old, replaced and another account's links; sessions),
  `ServerAccessTests` (the cookie check), `SignInPagesE2ETests` (the links between the pages; a reset from the admin page to sign-in).
- **Changing your own password** (the vault page's "Your data" panel, `POST /account/password`, `OwnPassword`): the current password, then
  the new one twice. Wrong guesses count with the sign-in page's. It ends every other session and any unused reset link; this browser
  gets a new cookie. An account that signs in only elsewhere is told so.
- **Left**: the Russian and Hebrew text wants a reader of each.

## 18. Restoring a backup, as built (2026-12-24)

- **Where**: the About page (`RestorePanel`, server admins only) shows what a backup holds that the server lacks, and the admin ticks
  what comes back. A new server offers the same on `/setup` (this computer only, no accounts yet), all or nothing, then sends to the
  sign-in page. Both use `BackupRestore`. The backup format did not change, so backups written before this can be restored.
- **Never over anything**: every document is stored with an empty change vector, so RavenDB refuses one that exists. A campaign that is
  still here, or shares an id with another campaign here, comes back as a copy with new ids. The campaign document is stored last: a
  restore that was cut short leaves nothing in the lists, and running it again finishes it. A copy that fails removes what it stored.
- **People**: a missing account comes back with its password hash and a new `SignInStamp`, so old cookies stay out. A
  campaign whose owner is gone goes to the admin who restores it.
- **The same name, another id** (someone signed up again, or somebody else took the name): the panel asks the admin about each such
  account, with nothing ticked, and shows when both were made. **Decided** (Michael, 2026-12-24): only a yes gives that account what was
  the person's in the backup, private journals first of all. Without one the journals come back under the old id, which nobody here has,
  the characters have no player and the vault stays away. The yes names both ids (`RestoreChoice.SamePeople`), so it never passes to an
  account that took the name since, and the admin log records it.
- **What stays away**: AI keys, installed systems and packs, invite codes (each restored campaign gets a new one), the admin log. Server
  settings come back only where none are stored.
- **Backups themselves**: none is written while the server has no accounts and no campaigns, and pruning keeps the last one that holds
  campaigns while the newer ones hold none, so a wiped data folder cannot push out the backup it needs.
- **What a backup left out** (2026-12-24): a campaign whose owner is not one of its GMs can't be exported, so it is in no backup. The About page
  names such campaigns (`BackupStatus.LeftOut`, read from the newest backup's `backup.json` after a restart) instead of leaving it to the log.
  A backup where a campaign failed is tried again every 6 hours, not every hour (a campaign that always fails would rewrite everything hourly);
  a backup that failed as a whole is still tried again within the hour. "Back up now" on the About page writes one at once.
- **Not done**: no upload; a backup from another computer is a folder to copy into `Backups`.
- Tests: `BackupRestoreTests` (the round trip backs up, restores into an empty database, backs up again and compares the two).
