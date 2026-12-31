using Codex.Core;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Codex.Web.Services;

// The world builder's save: the entries the DM keeps, stored hidden from players, and the links between them.
public sealed partial class WorldBuilderService
{
    private static WikiPageKind PageKindOf(WorldDraft draft) => draft.Kind switch
    {
        DraftKinds.Npc => WikiPageKind.Person,
        DraftKinds.Place => WikiPageKind.Place,
        _ => draft.PageKind switch
        {
            "faction" => WikiPageKind.Faction,
            "quest" => WikiPageKind.Quest,
            _ => WikiPageKind.General
        }
    };

    // The tag a saved page gets, in the DM's words: what kind of page it is, when that says more than "lore".
    private static string? TagKey(WorldDraft draft) => draft.Kind switch
    {
        DraftKinds.Npc => "npc",
        DraftKinds.Place => draft.PlaceKind == "settlement" ? "settlement" : "place",
        _ => draft.PageKind is "faction" or "quest" ? draft.PageKind : null
    };

    // Only what the game master accepted, as they accepted it. The check found each ability, and an entry that changed since is refused before this.
    private static void PutScripts(SystemDefinition? system, HomebrewEntryDocument entry, WorldDraft draft)
    {
        foreach (var script in draft.Scripts.Where(s => !string.IsNullOrWhiteSpace(s.Accepted)))
        {
            entry.Properties = (system == null ? null : AbilityScripts.With(system.Canonical, entry.ToEntry(), script.Ability, script.Accepted!)) ?? throw new LocalizedException("WorldBuilder.Error.EditChanged", draft.Name);
        }
    }

    /// <summary>Picks what each person of the proposal would carry into the cast, for those not picked for yet (an earlier check
    /// picked for the rest), so the DM sees it while reviewing and applying needs no model. Nothing is picked when the system has
    /// no inventory or no model is set up; a pick that fails leaves that person without gear.</summary>
    public async Task PickGearAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle, CancellationToken ct = default, Action<ChatResponse>? answered = null)
    {
        var wanting = bundle.Drafts.Where(d => d.Kind == DraftKinds.Npc && d.Gear == null && !d.SavedAs.ContainsKey("cast")).ToList();
        if (wanting.Count == 0) return;
        var characters = wanting
            .Select(d => $"{d.Name.Trim()}: {TextFormatting.Summary(WorldBundleParser.ResolveLinks(d.Body ?? d.Pitch, bundle, keepLinks: false), 800)}")
            .ToList();
        var picks = await ai.PickGearAsync(characters, campaign, await SystemOfAsync(campaign), access.UserId, ItemsFor(campaign, access), ct, answered);
        for (var i = 0; i < wanting.Count; i++)
        {
            wanting[i].Gear = picks?[i] ?? new List<DraftGear>();
        }
    }

    private Func<string, Task<IReadOnlyList<ContentEntry>>> ItemsFor(CampaignDocument campaign, CampaignAccess access) =>
        async type => (await library.OptionsAsync(campaign, access, type)).Select(i => i.Entry).ToList();

    /// <summary>Saves the selected entries: wiki pages and people's and places' pages first (DM-only), so their titles are settled
    /// before links are rewritten, then homebrew entries (unpublished; creatures ticked for it also on the Bestiary shortlist), the
    /// people ticked for the cast (hidden, their page as their history, with the gear picked when the proposal was checked), the places (hidden, nested as
    /// proposed) and the secrets (DM-only in Lore, related to what they link to). Retrying after a failure skips what was stored.</summary>
    /// <param name="onStored">Called after each entry is stored (its <see cref="WorldDraft.SavedAs"/> set), so the caller can keep that at
    /// once: an apply cut short by a crash or a closed tab then still knows what it made, and a retry does not make it twice.</param>
    /// <param name="chatId">The chat that proposed the entries, which a prepared encounter records as the chat it came from.</param>
    public async Task<WorldBuildResult> SaveAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle, CancellationToken ct = default, Func<Task>? onStored = null, string? chatId = null)
    {
        DmOnly(access);
        var l = Localizer.For(Lang);
        // What each saved draft became, so a secret can point at the pages and cast members it is about.
        // A retry after a failed save starts from what the first attempt stored (WorldDraft.SavedAs) and skips those steps.
        var savedIds = Kept(bundle).ToDictionary(d => d.Ref, d => d.SavedAs.Values.ToList());
        var earlier = Kept(bundle).SelectMany(d => d.SavedAs.Select(s => (Draft: d, Step: s.Key, Id: s.Value))).ToList();
        async Task Saved(WorldDraft draft, string step, string id)
        {
            draft.SavedAs[step] = id;
            savedIds[draft.Ref].Add(id);
            if (onStored != null) await onStored();
        }

        IEnumerable<WorldDraft> Pending(string step) => Kept(bundle).Where(d => !d.SavedAs.ContainsKey(step));

        // Every condition is checked before anything is stored, so a bundle known to be bad does not half-apply. (Each is checked again right before its own save, for a race.)
        var toCheck = Kept(bundle).Where(d => d.Kind == DraftKinds.Edit || (d.Kind == DraftKinds.Homebrew && !d.SavedAs.ContainsKey("homebrew")));
        if (await ConditionProblemsAsync(campaign, await SystemOfAsync(campaign), toCheck) is { Count: > 0 } refusals)
        {
            throw ConditionRefused(refusals[0].Draft.Name, refusals.Where(p => p.Draft == refusals[0].Draft).Select(p => p.Problem));
        }

        var pages = new List<WikiPageDocument>();
        var newPages = Pending(PageStep).Where(d => DraftKinds.IsPage(d.Kind)).ToList();
        if (newPages.Count > 0)
        {
            await UniqueTitlesAsync(newPages, Kept(bundle).Where(d => d.SavedAs.ContainsKey(PageStep)), access);
        }

        foreach (var draft in newPages)
        {
            var page = new WikiPageDocument
            {
                Title = draft.PageTitle ?? draft.Name.Trim(),
                // What it links to beside its text goes in a GM block: sharing the page must not tell the players what the text does not.
                Body = WorldBundleParser.ResolveLinks(draft.Body ?? draft.Pitch, bundle) +
                       (WorldBundleParser.SeeAlso(draft, bundle) is { Count: > 0 } also ? $"\n\n:::dm\n{l["WorldChat.SeeAlso", string.Join(", ", also)]}\n:::" : string.Empty),
                Visibility = WikiVisibility.DmOnly,
                Kind = PageKindOf(draft),
                Tags = (TagKey(draft) is { } tag ? new[] { Tag(l, tag) } : Array.Empty<string>()).Concat(draft.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                AuthorUserId = access.UserId
            };
            if (await wiki.TrySaveAsync(page, access) != SaveOutcome.Saved)
            {
                throw new LocalizedException("WorldBuilder.Error.OnlyDm");
            }

            pages.Add(page);
            await Saved(draft, PageStep, page.Id);
        }

        var system = await SystemOfAsync(campaign);
        var entries = new List<HomebrewEntryDocument>();
        var shortlist = new List<BestiaryEntry>();
        var existing = (await homebrew.GetVisibleForCampaignAsync(access)).ToList();
        // Every id is given before anything is stored, so an entry can name another of the proposal (a subclass its class) whichever is saved first.
        var entryIds = Kept(bundle).Where(d => d.Kind == DraftKinds.Homebrew && d.SavedAs.ContainsKey("homebrew"))
            .Select(d => (d.Ref, Entry: existing.FirstOrDefault(e => e.Id == d.SavedAs["homebrew"]))).Where(d => d.Entry != null).ToDictionary(d => d.Ref, d => d.Entry!.EntryId);
        var unsaved = Pending("homebrew").Where(d => d.Kind == DraftKinds.Homebrew && !string.IsNullOrEmpty(d.Type)).ToList();
        var taken = new List<HomebrewEntryDocument>(existing);
        foreach (var draft in unsaved)
        {
            entryIds[draft.Ref] = library.NewEntryId(campaign, taken, draft.Type!, draft.Name);
            taken.Add(new HomebrewEntryDocument { Type = draft.Type!, EntryId = entryIds[draft.Ref] });
        }

        // An entry others name goes first: if saving stops half-way, no subclass is left without its class.
        foreach (var draft in unsaved.OrderBy(d => d.Properties.Values.Any(v => bundle.Proposed(v) != null) ? 1 : 0))
        {
            var entry = new HomebrewEntryDocument
            {
                CampaignId = campaign.Id,
                SystemId = campaign.SystemId,
                Type = draft.Type!,
                Name = draft.Name.Trim(),
                EntryId = entryIds[draft.Ref],
                Description = WorldBundleParser.ResolveLinks(draft.Body ?? draft.Pitch, bundle, keepLinks: false),
                Tags = new List<string>(draft.Tags),
                Properties = bundle.SettleReferences(draft.Properties, d => entryIds.GetValueOrDefault(d.Ref)),
                IsPublished = false,
                AuthorUserId = access.UserId,
                ImportedFrom = draft.ImportedFrom
            };
            PutScripts(system, entry, draft);
            await CheckConditionAsync(campaign, system, entry, editing: false);
            if (!await homebrew.TrySaveAsync(entry, access))
            {
                throw new LocalizedException("WorldBuilder.Error.OnlyDm");
            }

            entries.Add(entry);
            await Saved(draft, "homebrew", entry.Id);
        }

        // Creatures an earlier attempt stored are shortlisted too: that attempt may have failed before it got this far.
        var stored = existing.Concat(entries).ToDictionary(e => e.Id);
        foreach (var draft in Kept(bundle).Where(d => d.Bestiary && d.SavedAs.ContainsKey("homebrew")))
        {
            if (stored.TryGetValue(draft.SavedAs["homebrew"], out var entry) && system?.FindType(entry.Type)?.ActorBlueprint == true)
            {
                shortlist.Add(new BestiaryEntry { EntryType = entry.Type, EntryId = entry.EntryId, IsHomebrew = true, Name = entry.Name });
            }
        }

        // Library creatures picked for the Bestiary by an entry of their own; one already there is left as it is.
        var picks = Pending("bestiary").Where(d => d is { Kind: DraftKinds.Bestiary, Stats: not null }).ToList();
        foreach (var draft in picks)
        {
            var creature = draft.Stats!;
            shortlist.Add(new BestiaryEntry { EntryType = creature.Type, EntryId = creature.Id, IsHomebrew = creature.Homebrew, Name = creature.Name });
        }

        var shortlisted = await ShortlistAsync(campaign, access, shortlist);
        foreach (var draft in picks) await Saved(draft, "bestiary", $"{draft.Stats!.Type}/{draft.Stats.Id}");

        var actors = new List<ActorDocument>();
        var castDrafts = Pending("cast").Where(d => d.Kind == DraftKinds.Npc && d.Cast).ToList();
        var allPages = castDrafts.Count == 0 ? new List<WikiPageDocument>() : (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        foreach (var draft in castDrafts)
        {
            // The sheet starts from the creature picked for the person, or blank.
            // A creature that has gone since (its pack switched off, the homebrew deleted) leaves the blank sheet.
            var creature = draft.Stats is { } stats ? await library.GetAsync(campaign, access, stats.Type, stats.Id, stats.Homebrew)
                : ProposedCreature(bundle, draft, system)?.SavedAs.GetValueOrDefault("homebrew") is { } brewId && stored.TryGetValue(brewId, out var brew) ? await library.GetAsync(campaign, access, brew.Type, brew.EntryId, true)
                : null;
            var text = WorldBundleParser.ResolveLinks(draft.Body ?? draft.Pitch, bundle, keepLinks: false);
            // The gear the DM saw in the proposal; picking it was part of checking the proposal, so applying asks the model nothing.
            var npc = new NewNpc(draft.Name) { Creature = creature, Equipment = await ai.StoredGearAsync(draft.Gear, system, ItemsFor(campaign, access)) };
            // The person's page becomes their history, as promoting a page from the wiki does; revealing them warns the DM first.
            var page = draft.SavedAs.TryGetValue(PageStep, out var pageId) ? allPages.FirstOrDefault(p => p.Id == pageId) : null;
            var actor = (page != null
                    ? await cast.PromotePageAsync(page, npc, campaign, system, access)
                    : await cast.AddNpcAsync(npc with { Biography = text }, campaign, system, access))
                ?? throw new LocalizedException("WorldBuilder.Error.OnlyDm");
            actors.Add(actor);
            await Saved(draft, "cast", actor.Id);
        }

        // Each place is recorded as soon as it is stored, so a failure further on does not make a retry store it twice (D10).
        var places = await PlacesAsync(bundle, Pending("place").ToList(), l, access, (draft, id) => Saved(draft, "place", id));

        await LinkPagesToPlacesAsync(places.Select(p => p.Place), access);

        // Prepared encounters come last among the new things: every place, homebrew creature and cast member they name is stored by now.
        var plans = await SaveEncountersAsync(campaign, access, bundle, Pending(EncounterStep).Where(d => d.Kind == DraftKinds.Encounter).ToList(), chatId, (draft, id) => Saved(draft, EncounterStep, id));

        var edited = new List<WorldEdit>();
        // A region goes last: whatever else the proposal changed in it is then done with before it is gone.
        foreach (var draft in Pending("edit").Where(d => d.Kind == DraftKinds.Edit && d.Target != null).OrderBy(d => d.Remove && WorldBundle.ParseTarget(d.Target!, out _) == EditTarget.Region ? 1 : 0))
        {
            edited.Add(await ApplyEditAsync(draft, bundle, campaign, access, entryIds));
            await Saved(draft, "edit", draft.Target!);
        }

        var retagged = 0;
        foreach (var draft in Pending("tags").Where(d => d.Kind == DraftKinds.Tags))
        {
            retagged += await RetagAsync(draft, access);
            await Saved(draft, "tags", string.Join(",", draft.Targets));
        }

        var saved = new List<FactDocument>();
        var known = Kept(bundle).Any(d => d.Kind == DraftKinds.Fact)
            ? (await wiki.GetVisibleForCampaignAsync(access)).ToDictionary(p => p.Slug, p => p.Id, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>();
        foreach (var draft in Pending("fact").Where(d => d.Kind == DraftKinds.Fact))
        {
            var details = draft.Body ?? (string.Equals(draft.Pitch.Trim(), draft.Name.Trim(), StringComparison.OrdinalIgnoreCase) ? null : draft.Pitch);
            var fact = new FactDocument
            {
                Id = Guid.NewGuid().ToString(),
                CampaignId = campaign.Id,
                Summary = draft.Name.Trim(),
                Details = string.IsNullOrWhiteSpace(details) ? null : WorldBundleParser.ResolveLinks(details, bundle, keepLinks: false).Trim(),
                Visibility = FactVisibility.DmOnly,
                RelatedEntityIds = draft.Links
                    .SelectMany(link => link.StartsWith(WorldBundle.ExistingPrefix, StringComparison.Ordinal)
                        ? known.TryGetValue(link[WorldBundle.ExistingPrefix.Length..], out var id) ? new List<string> { id } : new List<string>()
                        : savedIds.GetValueOrDefault(link) ?? new List<string>())
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Distinct()
                    .ToList()
            };
            if (!await facts.SaveAsync(fact, access))
            {
                throw new LocalizedException("WorldBuilder.Error.OnlyDm");
            }

            saved.Add(fact);
            await Saved(draft, "fact", fact.Id);
        }

        // A retry reports the whole save, the earlier attempt's documents first, so the count is right and "open the first
        // saved page" opens the proposal's first page even when the first attempt stored it.
        var ids = earlier.ToLookup(e => e.Step, e => e.Id);
        if (ids.Count > 0)
        {
            if (ids.Contains(PageStep))
            {
                var all = (await wiki.GetVisibleForCampaignAsync(access)).ToDictionary(page => page.Id);
                pages.InsertRange(0, ids[PageStep].Where(all.ContainsKey).Select(id => all[id]));
            }

            entries.InsertRange(0, ids["homebrew"].Where(stored.ContainsKey).Select(id => stored[id]));
            foreach (var id in ids["cast"].Reverse())
            {
                if (await actorRepository.GetVisibleAsync(id, access) is { } actor) actors.Insert(0, actor);
            }

            if (ids.Contains("place"))
            {
                var all = (await regions.GetVisibleForCampaignAsync(access)).SelectMany(r => r.Locations).ToDictionary(place => place.Id);
                places.InsertRange(0, earlier.Where(e => e.Step == "place" && all.ContainsKey(e.Id)).Select(e => (e.Draft, all[e.Id])));
            }

            if (ids.Contains("fact"))
            {
                var all = (await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).ToDictionary(fact => fact.Id);
                saved.InsertRange(0, ids["fact"].Where(all.ContainsKey).Select(id => all[id]));
            }

            if (ids.Contains(EncounterStep) && encounters != null)
            {
                foreach (var id in ids[EncounterStep].Reverse())
                {
                    if (await encounters.GetAsync(access, id) is { } plan) plans.Insert(0, plan);
                }
            }
        }

        // Edits an earlier attempt made are reported too, first.
        edited.InsertRange(0, earlier.Where(e => e.Step == "edit").Select(e => EditOf(e.Draft)));
        retagged += earlier.Where(e => e.Step == "tags").Sum(e => e.Draft.Targets.Count);
        var picked = Kept(bundle).Count(d => d.Kind == DraftKinds.Bestiary && d.SavedAs.ContainsKey("bestiary"));
        return new WorldBuildResult(entries, pages, actors, saved, places.Select(p => p.Place).ToList(), shortlisted, edited, retagged, picked, Encounters: plans)
        {
            Stored = await ReadBackAsync(campaign, access, bundle, entryIds)
        };
    }

    /// <summary>What an apply that stopped part way already made of <paramref name="bundle"/>, as links the conversation keeps: the
    /// entries a discard leaves behind.</summary>
    public async Task<List<WorldChatLink>> SavedLinksAsync(WorldBundle bundle, CampaignAccess access)
    {
        var links = new List<WorldChatLink>();
        var saved = bundle.Drafts.Where(d => d.SavedAs.Count > 0).ToList();
        if (saved.Count == 0) return links;
        var pages = saved.Any(d => d.SavedAs.ContainsKey(PageStep))
            ? (await wiki.GetVisibleForCampaignAsync(access)).ToDictionary(p => p.Id)
            : new Dictionary<string, WikiPageDocument>();
        var entries = saved.Any(d => d.SavedAs.ContainsKey("homebrew"))
            ? (await homebrew.GetVisibleForCampaignAsync(access)).ToDictionary(h => h.Id)
            : new Dictionary<string, HomebrewEntryDocument>();
        var facts = 0;
        var retagged = 0;
        foreach (var draft in saved)
        {
            foreach (var (step, id) in draft.SavedAs)
            {
                switch (step)
                {
                    case PageStep when pages.TryGetValue(id, out var page):
                        links.Add(new WorldChatLink { Kind = "page", Id = page.Slug, Name = page.Title });
                        break;
                    case "homebrew" when entries.TryGetValue(id, out var entry):
                        links.Add(new WorldChatLink { Kind = "homebrew", Id = $"{entry.Type}/{entry.EntryId}", Name = entry.Name });
                        break;
                    case "cast":
                        links.Add(new WorldChatLink { Kind = "actor", Id = id, Name = draft.Name });
                        break;
                    case "place" when !draft.SavedAs.ContainsKey(PageStep):
                        links.Add(new WorldChatLink { Kind = "place", Id = id, Name = draft.Name });
                        break;
                    case "bestiary":
                        links.Add(new WorldChatLink { Kind = "bestiary", Id = id, Name = draft.Stats?.Name ?? draft.Name });
                        break;
                    case "edit":
                        var change = EditOf(draft);
                        if (change.Removed) break; // nothing left to open
                        links.Add(new WorldChatLink { Kind = "change-" + change.Target.ToString().ToLowerInvariant(), Id = change.Id, Name = change.Name });
                        break;
                    case "fact":
                        facts++;
                        break;
                    case EncounterStep:
                        links.Add(new WorldChatLink { Kind = "encounter", Id = PreparedEncounterService.RouteOf(id), Name = draft.Name });
                        break;
                    case "tags":
                        retagged += draft.Targets.Count;
                        break;
                }
            }
        }

        if (retagged > 0) links.Add(new WorldChatLink { Kind = "tags", Name = retagged.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (facts > 0) links.Add(new WorldChatLink { Kind = "lore", Name = facts.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return links;
    }

    /// <summary>True when two field values say the same, however each was stored (a long from the model, a double from the database).</summary>
    internal static bool Same(object? a, object? b) => PropertyJson(a, asStored: true) == PropertyJson(b, asStored: true);

    private static WorldEdit EditOf(WorldDraft draft)
    {
        var target = WorldBundle.ParseTarget(draft.Target ?? string.Empty, out var id);
        return new WorldEdit(target, id, draft.Name, draft.SharedWithPlayers, draft.Remove, draft.Body != null);
    }

    /// <summary>The check of docs/CAMPAIGN_CONDITIONS_DESIGN.md, 5.4, again right before a condition is stored: the repository saves what it is given, and the campaign may have changed since the
    /// proposal was checked (a condition made meanwhile, one saved earlier in this very apply). The first problem is refused, in the reader's words, with the names isolated. An entry
    /// of any other type, or a builder with no conditions service, is not checked here.</summary>
    private async Task CheckConditionAsync(CampaignDocument campaign, SystemDefinition? system, HomebrewEntryDocument entry, bool editing)
    {
        if (conditions == null || system == null || CampaignConditions.TypeOf(system) is not { } type || !string.Equals(type.Type, entry.Type, StringComparison.OrdinalIgnoreCase)) return;
        if ((await conditions.CheckAsync(campaign, entry, editing)) is { Count: > 0 } problems) throw ConditionRefused(entry.Name, problems);
    }

    /// <summary>The refusal of a condition at save: its name, and every problem, in the reader's words with the names isolated.</summary>
    private static LocalizedException ConditionRefused(string name, IEnumerable<CampaignConditionProblem> problems)
    {
        var said = Localizer.For(Lang);
        return new LocalizedException("WorldBuilder.Error.ConditionRefused", CampaignConditionsService.HeldNames(new[] { name }), string.Join(" ", problems.Select(p => CampaignConditionsService.Say(said, p))));
    }

    /// <summary>Replaces the text an edit targets with its complete new text. The text is the DM's to review beforehand, so a target
    /// that has gone since is an error rather than something to skip quietly.</summary>
    private async Task<WorldEdit> ApplyEditAsync(WorldDraft draft, WorldBundle bundle, CampaignDocument campaign, CampaignAccess access, IReadOnlyDictionary<string, string> entryIds)
    {
        var target = WorldBundle.ParseTarget(draft.Target!, out var id);
        var gone = new LocalizedException("WorldBuilder.Error.EditTargetGone", draft.Name);
        var body = draft.Body ?? string.Empty;
        var changed = new LocalizedException("WorldBuilder.Error.EditChanged", draft.Name);
        // The text the DM reviewed must still be the text there: someone may have edited it since (another tab, a co-DM).
        // Nor may it lose or expose a hidden block. The check refused such an edit already; this holds even if that was skipped.
        void Unchanged(string? stored, bool keepLinks)
        {
            // A rename, a move or a delete leaves the text alone, so a text edited since does not matter to it.
            if (draft.Body == null) return;
            if (draft.BeforeStamp != null && draft.BeforeStamp != Stamp(stored)) throw changed;
            if (LostSecrets(draft, bundle, stored, keepLinks).Count > 0) throw new LocalizedException("WorldBuilder.Error.EditLosesSecret", draft.Name);
        }

        switch (target)
        {
            case EditTarget.Homebrew:
                {
                    var entry = (await homebrew.GetVisibleForCampaignAsync(access)).FirstOrDefault(h => string.Equals($"{h.Type}/{h.EntryId}", id, StringComparison.OrdinalIgnoreCase)) ?? throw gone;
                    // A campaign condition that someone holds is neither renamed nor deleted (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.4): the same guard as the homebrew form's.
                    async Task NotHeldAsync(string? newName)
                    {
                        // A delete is the call with no new type; an edit's type and entry id are the stored ones (this edit renames, it does not retype).
                        if (Conditions != null && await Conditions.HeldAgainstChangeAsync(campaign, entry.Id, newName == null ? null : entry.Type, entry.EntryId, newName) is { Count: > 0 } holders)
                        {
                            var (heldKey, heldArgs) = await Conditions.HeldMessageAsync(campaign, holders);
                            throw new LocalizedException(heldKey, heldArgs);
                        }
                    }

                    if (draft.Remove)
                    {
                        await NotHeldAsync(null);
                        // The places and prepared encounters that list it lose it with it (the same sweep as the homebrew form's delete); the review card named them.
                        var listed = Conditions == null ? null : await Conditions.ListedByAsync(campaign, entry.Id);
                        if (!await homebrew.TryDeleteAsync(entry.Id, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        // The entry is gone; a sweep that fails is said, not thrown: the apply must still report the delete it made, with what still lists it.
                        IReadOnlyList<string>? stillListed = null;
                        if (listed != null)
                        {
                            try
                            {
                                await Conditions!.TakeOffListsAsync(campaign, listed.EntryId);
                            }
                            catch (Exception ex)
                            {
                                log?.LogError(ex, "Campaign {CampaignId}: the condition '{EntryId}' was deleted, but taking it off the places and encounters that list it failed", campaign.Id, listed.EntryId);
                                stillListed =listed.Places.Concat(listed.Encounters).ToList();
                            }
                        }

                        return new WorldEdit(target, $"{entry.Type}/{entry.EntryId}", entry.Name, entry.IsPublished, Removed: true, Text: false, StillListedBy: stillListed);
                    }

                    if (draft.BeforeStamp != null && draft.BeforeStamp != HomebrewStamp(entry)) throw changed;
                    if (draft.Rename is { Length: > 0 } rename)
                    {
                        await NotHeldAsync(rename.Trim());
                        entry.Name = rename.Trim();
                    }

                    // Rules text, not wiki text: links become plain names.
                    if (draft.Body != null) entry.Description = WorldBundleParser.ResolveLinks(draft.Body, bundle, keepLinks: false).Trim();
                    foreach (var (name, value) in bundle.SettleReferences(draft.Properties, d => entryIds.GetValueOrDefault(d.Ref)).Where(p => draft.BeforeProperties == null || !Same(draft.BeforeProperties.GetValueOrDefault(p.Key), p.Value)))
                    {
                        entry.Properties[name] = value;
                    }

                    foreach (var name in draft.Cleared) entry.Properties.Remove(name);
                    PutScripts(await SystemOfAsync(campaign), entry, draft);

                    // Gaining or losing a value changes what a holder stores of it, so it is guarded as a rename is (the stored entry's own properties are the "before").
                    if (Conditions != null && await Conditions.HeldAgainstChangeAsync(campaign, entry.Id, entry.Type, entry.EntryId, entry.Name, CampaignConditionsService.IsValued(entry.ToEntry())) is { Count: > 0 } valueHolders)
                    {
                        var (heldKey, heldArgs) = await Conditions.HeldMessageAsync(campaign, valueHolders);
                        throw new LocalizedException(heldKey, heldArgs);
                    }

                    if (draft.Retag) entry.Tags = new List<string>(draft.Tags);
                    await CheckConditionAsync(campaign, await SystemOfAsync(campaign), entry, editing: true);
                    if (!await homebrew.TrySaveAsync(entry, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    return new WorldEdit(target, $"{entry.Type}/{entry.EntryId}", entry.Name, entry.IsPublished);
                }
            case EditTarget.Place:
                {
                    var allRegions = (await regions.GetVisibleForCampaignAsync(access)).ToList();
                    foreach (var region in allRegions)
                    {
                        if (region.Locations.FirstOrDefault(p => p.Id == id) is not { } place) continue;
                        var shared = place.Visibility == ActorVisibility.Known;
                        if (draft.Remove)
                        {
                            // The places inside it move up to its parent (the repository's rule), so nothing is lost with it.
                            if (await regions.RemoveLocationAsync(region.Id, id, access) == null) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                            return new WorldEdit(target, id, place.Name, shared, Removed: true, Text: false);
                        }

                        Unchanged(place.Description, keepLinks: false);
                        // What players read once the place is revealed: plain text, no wiki links (mentions stay).
                        if (draft.Body != null) place.Description = ResolveEditText(body, bundle, keepLinks: false).Trim();
                        if (draft.Rename is { Length: > 0 } rename) place.Name = rename.Trim();
                        if (Enum.TryParse<PlaceKind>(draft.PlaceKind, ignoreCase: true, out var kind)) place.Kind = kind;
                        // An edit that leaves "conditions" out keeps the stored list; one that gives it replaces the list.
                        if (draft.ConditionsGiven) place.Conditions = await ListedConditionsAsync(draft, bundle, access);
                        var (parentId, into) = draft.MoveTo ? MoveParent(draft, bundle, allRegions, region, id) : (null, region);
                        var target0 = region;
                        if (draft.MoveTo)
                        {
                            place.ParentId = parentId;
                            if (into != region)
                            {
                                // Into another region: the place and what it holds go over together, in one stored change, before the
                                // rest is written, so a move that fails leaves the place and its text exactly as they were.
                                if (!await regions.MoveLocationAsync(region.Id, into.Id, id, parentId, access)) throw new LocalizedException("WorldBuilder.Error.MoveFailed", draft.Name);
                                target0 = into;
                            }
                        }

                        if (!await regions.UpsertLocationAsync(target0.Id, place, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, id, place.Name, shared, Text: draft.Body != null);
                    }

                    throw gone;
                }
            case EditTarget.Actor:
                {
                    var actor = await actorRepository.GetVisibleAsync(id, access) ?? throw gone;
                    if (draft.Remove)
                    {
                        // Retired, as the cast list does it: out of play and off the live table, the document kept so mentions and facts still name them.
                        if (!await cast.RetireAsync(actor.Id, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, id, actor.Name, actor.Visibility == ActorVisibility.Known, Removed: true, Text: false);
                    }

                    Unchanged(actor.Biography, keepLinks: false);
                    if (draft.Body != null) actor.Biography = ResolveEditText(body, bundle, keepLinks: false).Trim();
                    if (draft.Rename is { Length: > 0 } rename) actor.Name = rename.Trim();
                    if (draft.Stats is { } creature)
                    {
                        // The creature's stat block is laid over the sheet: what it prints replaces the same entries, and the rest of the sheet stays.
                        var system = await SystemOfAsync(campaign);
                        var item = await library.GetAsync(campaign, access, creature.Type, creature.Id, creature.Homebrew) ?? throw new LocalizedException("WorldBuilder.Error.StatsGone", draft.Name);
                        // The sheet as stored before the block is laid over it (Restat sets keys in place and removes none), the baseline a live table
                        // merges against: what the block prints wins, a key it leaves alone keeps the table's live value, a pool moves by the difference.
                        var before = new Dictionary<string, object>(actor.Sheet ?? new Dictionary<string, object>());
                        if (!cast.Restat(actor, item, campaign, system)) throw new LocalizedException("WorldBuilder.Error.StatsGone", draft.Name);
                        // As a sheet edit is saved: a creature at a live table through the table (it holds the creature's sheet and live state, and would write
                        // its stale copy back), anyone else with an ordinary guarded save.
                        if (!await cast.SaveSheetAsync(actor, before, access, system)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, id, actor.Name, actor.Visibility == ActorVisibility.Known, Text: draft.Body != null);
                    }

                    if (!await actorRepository.TrySaveAsync(actor, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    return new WorldEdit(target, id, actor.Name, actor.Visibility == ActorVisibility.Known, Text: draft.Body != null);
                }
            case EditTarget.Sheet:
                {
                    // Only the keys the review card showed, only if the sheet still holds what it showed, and only if the Library and the sheet's rules
                    // still allow it: the same check the proposal passed, run again against the sheet as it is now.
                    var actor = await actorRepository.GetVisibleAsync(id, access) ?? throw gone;
                    var system = await SystemOfAsync(campaign) ?? throw gone;
                    // As the proposal was checked: not a retired character, and not a bestiary creature or a hazard (the actor may have become one since).
                    if (actor.Retired || ConsistencySnapshots.RoleOf(actor) == Codex.Core.Consistency.ActorRole.Monster) throw gone;
                    var current = actor.Sheet ?? new Dictionary<string, object>();
                    if (draft.BeforeSheet != null && !SheetProposal.Unchanged(current, draft.BeforeSheet)) throw changed;
                    var resolver = await CachedEntryResolver.LoadAsync(library, campaign, access, system);
                    var linked = await LinkedSheetsAsync(system, access, current);
                    var (refused, _) = SheetProposal.Check(system, resolver, SheetRuleEngine.EffectiveEnforcement(system, campaign.RulesEnforcement), current, draft.SheetSet, draft.SheetClear, draft.Name, linked);
                    if (refused.Count > 0) throw new LocalizedException("WorldBuilder.Error.SheetRefused", draft.Name);
                    var next = SheetProposal.Apply(current, draft.SheetSet, draft.SheetClear);
                    // What the sheet page runs after every edit, so what the rules derive (hit points, bonuses) follows the change.
                    new SheetRuleEngine(system, resolver).Recompute(next, linked);
                    actor.Sheet = next;
                    cast.SyncState(actor, system);
                    // As the sheet page saves: a character at a live table goes through the table (merged with its state, so the edit is not written back
                    // over by the table's copy at its next event), anyone else is an ordinary save. The baseline is the sheet as stored before the edit.
                    if (!await cast.SaveSheetAsync(actor, current, access, system)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    return new WorldEdit(target, id, actor.Name, actor.Visibility == ActorVisibility.Known || actor.Kind == ActorKind.PlayerCharacter, Text: false);
                }
            case EditTarget.Encounter:
                return await ApplyEncounterEditAsync(draft, bundle, campaign, access, id);
            case EditTarget.Campaign:
                {
                    var change = draft.Campaign ?? throw gone;
                    var stored = await campaigns.UpdateAsDmAsync(access, c =>
                    {
                        // Only what this edit replaces has to be as it was reviewed.
                        if (draft.BeforeCampaign is { } was)
                        {
                            var now = Now(c);
                            if ((change.Tagline != null && was.Tagline != now.Tagline) || (change.Description != null && was.Description != now.Description)
                                || (change.WorldNotes != null && was.WorldNotes != now.WorldNotes) || (change.BookLayout != null && was.BookLayout != now.BookLayout)
                                || (change.Directions != null && !(was.Directions ?? []).SequenceEqual(now.Directions!))) throw changed;
                        }

                        if (change.Tagline != null) c.Tagline = CampaignDocument.CleanTagline(change.Tagline);
                        // The overview shows no wiki links, so a link becomes the name it shows.
                        if (change.Description != null) c.Description = WorldBundleParser.ResolveLinks(change.Description, bundle, keepLinks: false).Trim();
                        if (change.WorldNotes != null) c.WorldNotes = WorldBundleParser.ResolveLinks(change.WorldNotes, bundle, keepLinks: false).Trim();
                        if (change.Directions != null) c.Directions = change.Directions.ToList();
                        if (change.BookLayout != null) c.BookTemplate = change.BookLayout;
                    }) ?? throw gone;
                    // The caller's copy follows, as it does for the Bestiary.
                    (campaign.Tagline, campaign.Description, campaign.WorldNotes, campaign.Directions, campaign.BookTemplate) = (stored.Tagline, stored.Description, stored.WorldNotes, stored.Directions, stored.BookTemplate);
                    return new WorldEdit(target, id, stored.Name, change.PlayersRead(), Text: false);
                }
            case EditTarget.Region:
                {
                    var region = (await regions.GetVisibleForCampaignAsync(access)).FirstOrDefault(r => r.Id == id) ?? throw gone;
                    if (draft.Remove)
                    {
                        // Every place in it goes too; the review card said so.
                        if (!await regions.DeleteAsync(region.Id, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, id, region.Name, false, Removed: true, Text: false);
                    }

                    if (draft.Rename is { Length: > 0 } regionName && !await regions.RenameAsync(region.Id, regionName.Trim(), access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    if (Enum.TryParse<RegionKind>(draft.RegionKind, ignoreCase: true, out var regionKind) && !await regions.SetKindAsync(region.Id, regionKind, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    return new WorldEdit(target, id, draft.Rename ?? region.Name, false, Text: false);
                }
            case EditTarget.Fact:
                {
                    var fact = (await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).FirstOrDefault(f => f.Id == id) ?? throw gone;
                    if (draft.Remove)
                    {
                        if (!await facts.DeleteAsync(fact.Id, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, id, fact.Summary, fact.Visibility != FactVisibility.DmOnly, Removed: true, Text: false);
                    }

                    if (draft.BeforeStamp != null && draft.Body != null && draft.BeforeStamp != Stamp(fact.Details)) throw changed;
                    if (draft.Body != null) fact.Details = ResolveEditText(body, bundle, keepLinks: false).Trim();
                    if (draft.Rename is { Length: > 0 } summary) fact.Summary = summary.Trim();
                    if (!await facts.SaveAsync(fact, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    return new WorldEdit(target, id, fact.Summary, fact.Visibility != FactVisibility.DmOnly, Text: draft.Body != null);
                }
            default:
                {
                    var page = (await wiki.GetVisibleForCampaignAsync(access)).FirstOrDefault(p => string.Equals(p.Slug, id, StringComparison.OrdinalIgnoreCase)) ?? throw gone;
                    if (draft.Remove)
                    {
                        if (!await wiki.TryDeleteAsync(page.Id, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                        return new WorldEdit(target, page.Slug, page.Title, page.Visibility == WikiVisibility.Party, Removed: true, Text: false);
                    }

                    Unchanged(page.Body, keepLinks: true);
                    if (draft.Body != null) page.Body = ResolveEditText(body, bundle, keepLinks: true).Trim();
                    if (draft.Rename is { Length: > 0 } rename) page.Title = rename.Trim();
                    switch (await wiki.TrySaveAsync(page, access))
                    {
                        case SaveOutcome.Changed: throw changed;
                        case SaveOutcome.Refused: throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                    }

                    return new WorldEdit(target, page.Slug, page.Title, page.Visibility == WikiVisibility.Party, Text: draft.Body != null);
                }
        }
    }

    // Where an edit moves a place: inside its new parent, in whatever region that is (the top of its own region when there is none),
    // and not inside itself or what it holds.
    private static (string? ParentId, RegionDocument Region) MoveParent(WorldDraft draft, WorldBundle bundle, List<RegionDocument> all, RegionDocument region, string id)
    {
        if (draft.Parent == null) return (null, region);
        var existing = WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix;
        var parentId = draft.Parent.StartsWith(existing, StringComparison.OrdinalIgnoreCase)
            ? draft.Parent[existing.Length..]
            : bundle.Find(draft.Parent)?.SavedAs.GetValueOrDefault("place");
        if (parentId == null || all.FirstOrDefault(r => r.Locations.Any(p => p.Id == parentId)) is not { } into)
        {
            throw new LocalizedException("WorldBuilder.Error.MoveParentMissing", draft.Name);
        }

        if (into == region && !PlaceTree.CanParent(region.Locations, id, parentId)) throw new LocalizedException("WorldBuilder.Error.MoveLoop", draft.Name);
        if (into != region && PlaceTree.Subtree(region.Locations, id).Any(p => p.HasArt)) throw new LocalizedException("WorldBuilder.Error.MoveHasArt", draft.Name);
        return (parentId, into);
    }

    /// <summary>Adds and takes off a tags entry's tags on each page and homebrew entry it names. Returns how many changed; one
    /// that has gone since is skipped (its tags no longer matter).</summary>
    private async Task<int> RetagAsync(WorldDraft draft, CampaignAccess access)
    {
        static List<string>? Changed(List<string> tags, WorldDraft draft)
        {
            var next = tags.Where(t => !draft.TagsRemoved.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
            next.AddRange(draft.TagsAdded.Where(t => !next.Contains(t, StringComparer.OrdinalIgnoreCase)));
            return next.SequenceEqual(tags) ? null : next;
        }

        var changed = 0;
        var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        var brews = (await homebrew.GetVisibleForCampaignAsync(access)).ToList();
        foreach (var target in draft.Targets)
        {
            var kind = WorldBundle.ParseTarget(target, out var id);
            if (kind == EditTarget.Page && pages.FirstOrDefault(p => string.Equals(p.Slug, id, StringComparison.OrdinalIgnoreCase)) is { } page && Changed(page.Tags, draft) is { } pageTags)
            {
                page.Tags = pageTags;
                switch (await wiki.TrySaveAsync(page, access))
                {
                    case SaveOutcome.Changed: throw new LocalizedException("WorldBuilder.Error.EditChanged", draft.Name);
                    case SaveOutcome.Refused: throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                }

                changed++;
            }
            else if (kind == EditTarget.Homebrew && brews.FirstOrDefault(h => string.Equals($"{h.Type}/{h.EntryId}", id, StringComparison.OrdinalIgnoreCase)) is { } brew && Changed(brew.Tags, draft) is { } brewTags)
            {
                brew.Tags = brewTags;
                if (!await homebrew.TrySaveAsync(brew, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                changed++;
            }
        }

        return changed;
    }

    /// <summary>Puts the creatures ticked for the Bestiary on the campaign's shortlist (reload-then-mutate, as the Bestiary page
    /// does, so a concurrent edit is not overwritten) and refreshes the caller's copy of the campaign.</summary>
    private async Task<IReadOnlyList<BestiaryEntry>> ShortlistAsync(CampaignDocument campaign, CampaignAccess access, List<BestiaryEntry> shortlist)
    {
        if (shortlist.Count == 0)
        {
            return shortlist;
        }

        var stored = await campaigns.UpdateAsDmAsync(access, c =>
        {
            foreach (var entry in shortlist.Where(e => c.Bestiary.All(b => b.Key != e.Key)))
            {
                c.Bestiary.Add(entry);
            }
        });
        if (stored != null)
        {
            campaign.Bestiary = stored.Bestiary;
        }

        return shortlist;
    }

    /// <summary>The proposal's places on the Places list, hidden, each inside its parent: another place of the proposal (saved now
    /// or by an earlier attempt) or one the campaign has, whose region it joins. A place with no parent goes into the proposal's
    /// region (found by name, made when missing), else the campaign's first region, else a new one. A place's description is its
    /// pitch, links flattened: players read it once the place is revealed, and the page's text tells what the place hides.
    /// <paramref name="stored"/> is told each place as soon as it is stored, before the next region is written.</summary>
    private async Task<List<(WorldDraft Draft, LocationDocument Place)>> PlacesAsync(WorldBundle bundle, List<WorldDraft> pending, Localizer l, CampaignAccess access,
        Func<WorldDraft, string, Task> stored)
    {
        var ticked = pending.Where(d => d.Kind == DraftKinds.Place && d.OnMap).ToList();
        if (ticked.Count == 0)
        {
            return new List<(WorldDraft, LocationDocument)>();
        }

        // A hazard made by this proposal is placed once its homebrew entry is stored (homebrew is saved before places); a hazard whose entry was
        // not ticked (so not made) is left off the place.
        var madeHazards = ticked.Any(d => d.Feature?.HazardRef != null)
            ? (await homebrew.GetVisibleForCampaignAsync(access)).GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<string, HomebrewEntryDocument>();
        PlacedHazard? HazardOf(DraftFeature feature)
        {
            if (feature.HazardEntry != null) return new PlacedHazard { Entry = feature.HazardEntry, IsHomebrew = feature.HazardIsHomebrew };
            return feature.HazardRef is { } made && bundle.Find(made) is { } draft && draft.SavedAs.TryGetValue("homebrew", out var id) && madeHazards.TryGetValue(id, out var entry)
                ? new PlacedHazard { Entry = $"{entry.Type}/{entry.EntryId}", IsHomebrew = true }
                : null;
        }

        var all = (await regions.GetVisibleForCampaignAsync(access)).ToList();
        var regionOfPlace = all.SelectMany(r => r.Locations.Select(p => (p.Id, Region: r))).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Region);
        var existingPlaces = all.SelectMany(r => r.Locations).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var made = new Dictionary<string, LocationDocument>();
        var regionOfDraft = new Dictionary<string, RegionDocument?>();
        RegionDocument? fallback = null;
        var newRegions = new List<RegionDocument>();

        // Parents before children: a place's id and region are known before the places inside it are made.
        var placed = new List<(WorldDraft Draft, LocationDocument Place)>();
        var open = ticked.ToList();
        while (open.Count > 0)
        {
            var ready = open.Where(d => d.Parent == null || bundle.Find(d.Parent) is not { } p || !open.Contains(p)).ToList();
            if (ready.Count == 0) ready = open.ToList(); // a loop the check let through: put the rest at the top
            foreach (var draft in ready)
            {
                open.Remove(draft);
                LocationDocument? parent = null;
                RegionDocument? region = null;
                if (draft.Parent?.StartsWith(WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix, StringComparison.Ordinal) == true)
                {
                    var id = draft.Parent[(WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix).Length..];
                    parent = existingPlaces.GetValueOrDefault(id);
                    region = regionOfPlace.GetValueOrDefault(id);
                }
                else if (draft.Parent != null && bundle.Find(draft.Parent) is { } parentDraft)
                {
                    if (made.TryGetValue(parentDraft.Ref, out var madeParent))
                    {
                        parent = madeParent;
                        region = regionOfDraft.GetValueOrDefault(parentDraft.Ref);
                    }
                    else if (parentDraft.SavedAs.TryGetValue("place", out var savedId) && existingPlaces.TryGetValue(savedId, out var savedParent))
                    {
                        parent = savedParent;
                        region = regionOfPlace.GetValueOrDefault(savedId);
                    }
                }

                if (region == null)
                {
                    parent = null;
                    region = fallback ??= Region(bundle.Region) ?? NewRegion(bundle.Region ?? l["Campaign.Wiki.DefaultRegion"]);
                }

                var place = new LocationDocument
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = draft.Name.Trim(),
                    Description = string.IsNullOrWhiteSpace(draft.Pitch) ? null : WorldBundleParser.ResolveLinks(draft.Pitch, bundle, keepLinks: false),
                    Visibility = ActorVisibility.Hidden,
                    Kind = Enum.TryParse<PlaceKind>(draft.PlaceKind, ignoreCase: true, out var kind) ? kind : PlaceTree.ChildKind(parent, region.Kind),
                    ParentId = parent?.Id,
                    // GM only, as the place's feature notes are: stored by the rules name, or homebrew:<EntryId> for a campaign condition (a ref of this proposal follows to the entry saved before places).
                    Conditions = await ListedConditionsAsync(draft, bundle, access),
                    Feature = draft.Feature is { } feature
                        ? PlaceFeature.Tidy(new PlaceFeature
                        {
                            Container = feature.Container, Lock = feature.Lock, Trap = feature.Trap, Concealment = feature.Concealment, Contents = feature.Contents, Creature = feature.Creature,
                            // Hidden, as a placement starts (HazardState.Hidden): nothing about it reaches a player.
                            Hazard = HazardOf(feature)
                        })
                        : null,
                    // The page written for this draft is the place's page.
                    WikiPageId = draft.SavedAs.GetValueOrDefault(PageStep)
                };
                made[draft.Ref] = place;
                regionOfDraft[draft.Ref] = region;
                placed.Add((draft, place));
            }
        }

        foreach (var region in placed.Select(p => regionOfDraft[p.Draft.Ref]!).Distinct())
        {
            var inRegion = placed.Where(p => regionOfDraft[p.Draft.Ref] == region).ToList();
            if (newRegions.Contains(region))
            {
                region.Locations = inRegion.Select(p => p.Place).ToList();
                if (!await regions.SaveAsync(region, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                foreach (var (draft, place) in inRegion) await stored(draft, place.Id);
                continue;
            }

            foreach (var (draft, place) in inRegion)
            {
                if (!await regions.UpsertLocationAsync(region.Id, place, access)) throw new LocalizedException("WorldBuilder.Error.OnlyDm");
                await stored(draft, place.Id);
            }
        }

        return placed;

        RegionDocument? Region(string? name) =>
            string.IsNullOrWhiteSpace(name)
                ? all.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                : all.FirstOrDefault(r => string.Equals(r.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

        RegionDocument NewRegion(string name)
        {
            var region = new RegionDocument
            {
                Id = Guid.NewGuid().ToString(), CampaignId = access.CampaignId, Name = name.Trim(),
                Kind = Enum.TryParse<RegionKind>(bundle.RegionKind, ignoreCase: true, out var kind) ? kind : RegionKind.General
            };
            newRegions.Add(region);
            return region;
        }
    }

    private const string PageStep = "page";

    /// <summary>The list a place or an encounter draft is saved with: a book condition by its rules name, a campaign condition as <c>homebrew:&lt;EntryId&gt;</c> (the one this proposal made, followed to the
    /// entry saving stored, or one the campaign had). A condition entry of this proposal that was not saved (unticked, or left out of the apply) is an error that names the draft, never a name left dangling.</summary>
    private async Task<List<string>> ListedConditionsAsync(WorldDraft draft, WorldBundle bundle, CampaignAccess access)
    {
        var items = new List<string>();
        Dictionary<string, HomebrewEntryDocument>? made = null;
        foreach (var condition in draft.Conditions)
        {
            if (condition.Book != null) items.Add(condition.Book);
            else if (condition.EntryId != null) items.Add(CampaignConditions.ListReference(condition.EntryId));
            else if (condition.Ref != null)
            {
                made ??= (await homebrew.GetVisibleForCampaignAsync(access)).GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.First());
                if (bundle.Find(condition.Ref)?.SavedAs.GetValueOrDefault("homebrew") is not { } entryDoc || !made.TryGetValue(entryDoc, out var entry)) throw new LocalizedException("WorldBuilder.Error.ConditionRefMissing", draft.Name);
                items.Add(CampaignConditions.ListReference(entry.EntryId));
            }
        }

        return ConditionLists.Tidy(items);
    }

    /// <summary>Points each page at the place that names it, so the page shows the place's picture and sharing it reveals the place.</summary>
    private async Task LinkPagesToPlacesAsync(IEnumerable<LocationDocument> places, CampaignAccess access)
    {
        var linked = places.Where(p => !string.IsNullOrEmpty(p.WikiPageId)).ToList();
        if (linked.Count == 0) return;
        var pages = (await wiki.GetVisibleForCampaignAsync(access)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var place in linked)
        {
            if (pages.TryGetValue(place.WikiPageId!, out var page) && page.PlaceId != place.Id)
            {
                page.PlaceId = place.Id;
                await wiki.TrySaveAsync(page, access);
            }
        }
    }

    /// <summary>Gives each new page a title of its own: "Name (2)" when an existing page or another entry has the name, so links
    /// (which go by title) reach it. The entry keeps its name, which a cast member or a place uses.</summary>
    private async Task UniqueTitlesAsync(List<WorldDraft> drafts, IEnumerable<WorldDraft> saved, CampaignAccess access)
    {
        var taken = (await wiki.GetVisibleForCampaignAsync(access))
            .SelectMany(p => new[] { p.Slug, WikiText.Slugify(p.Title) })
            .Concat(saved.Select(d => WikiText.Slugify(d.PageTitle ?? d.Name.Trim())))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var draft in drafts)
        {
            var name = draft.Name.Trim();
            for (var n = 2; taken.Contains(WikiText.Slugify(name)); n++)
            {
                name = $"{draft.Name.Trim()} ({n})";
            }

            draft.PageTitle = name;
            taken.Add(WikiText.Slugify(name));
        }
    }
}
