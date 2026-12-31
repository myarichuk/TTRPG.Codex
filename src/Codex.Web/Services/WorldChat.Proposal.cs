using System.Text;
using System.Text.Json;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Microsoft.Extensions.AI;

namespace Codex.Web.Services;

// What the DM does with the chat's proposal: apply what they kept, or discard it.
public sealed partial class WorldChat
{
    /// <summary>Saves the proposal's ticked entries and tells the model what they became, so the conversation can build on them.</summary>
    public async Task<WorldBuildResult> ApplyAsync(CancellationToken ct = default)
    {
        if (IsBusy) throw new InvalidOperationException("A turn or an apply is under way.");
        claimed = true;
        try
        {
            return await ApplyNowAsync(ct);
        }
        finally
        {
            claimed = false;
        }
    }

    private async Task<WorldBuildResult> ApplyNowAsync(CancellationToken ct)
    {
        var proposal = Proposal ?? throw new LocalizedException("WorldChat.Error.NoProposal");
        await StillDmAsync();
        if (Document.ApplyingSince is { } since && DateTime.UtcNow - since < ApplyClaim)
        {
            throw new LocalizedException("WorldChat.Error.ApplyingElsewhere");
        }

        // Stored first: if another tab changed this chat (or applied this very proposal) since it was loaded, the save is refused
        // here, before anything is made, rather than making it all twice. It says an apply is under way, so a tab that opens the
        // chat after it, before the first entry is stored, does not start another (D10).
        Document.ApplyingSince = DateTime.UtcNow;
        try
        {
            await SaveAsync();
        }
        catch
        {
            Document.ApplyingSince = null;
            throw;
        }

        // What the proposal says it resolves is read before it is cleared. Only entries that are saved count, and the checks only run
        // (two snapshots) when something was claimed: the claim is what is checked, never what decides.
        var claimedIds = WorldBuilderService.Kept(proposal).SelectMany(d => d.Resolves).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
        // What the DM reviewed: entries, not the records they become (a person is a page and a cast member).
        var applied = WorldBuilderService.Kept(proposal).Count();
        IReadOnlyList<Codex.Core.Consistency.Issue>? before = null;
        WorldBuildResult result;
        try
        {
            before = await BeforeApplyAsync(claimedIds, ct);
            // The ids open before the first attempt are kept with the chat until the proposal is done: a retry after a part was saved takes its own
            // "before" after that part, where the fixed issues are already gone and their claims would read as "never an issue".
            if (before != null)
            {
                Document.ApplyBeforeIssueIds = before.Select(i => i.Id).Concat(Document.ApplyBeforeIssueIds ?? new List<string>()).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
            }

            // Each entry is kept in the chat the moment it is stored, so an apply cut short by anything (a failure, a closed tab,
            // a restart) leaves a chat that knows what it made: Apply again only adds the rest.
            result = await builder.SaveAsync(campaign, access, proposal, ct, SaveAsync, Document.Id);
        }
        catch (Exception ex) when (!IsStale(ex))
        {
            Document.ApplyingSince = null;
            await SaveAsync();
            throw;
        }

        Document.ApplyingSince = null;
        // The save went through; nothing about the re-check can turn it into a failure.
        if (claimedIds.Count > 0)
        {
            result = result with { Recheck = await RecheckAsync(before, Document.ApplyBeforeIssueIds, claimedIds) };
        }

        Document.ApplyBeforeIssueIds = null;

        Proposal = null;
        Held = null;
        Document.ProposalWarnings = new List<string>();
        Document.Decided = new List<string>();

        // Everything new starts hidden; a change to something players can already see is not hidden, so the model is told which.
        var note = new StringBuilder("(A note from the app, not from the game master: the game master applied your proposal.");
        var made = new List<string>();
        made.AddRange(result.Pages.Select(page => $"page existing:{page.Slug} \"{page.Title}\""));
        made.AddRange(result.Places.Select(place => $"place existing:{WorldBundle.PlacePrefix}{place.Id} \"{place.Name}\""));
        made.AddRange(result.Actors.Select(actor => $"cast member \"{actor.Name}\""));
        made.AddRange(result.Entries.Select(entry => $"homebrew existing:{WorldBundle.HomebrewPrefix}{entry.Type}/{entry.EntryId} \"{entry.Name}\""));
        if (result.Facts.Count > 0) made.Add($"{result.Facts.Count} secret(s) in Lore");
        made.AddRange(result.Plans.Select(plan => $"prepared encounter existing:{WorldBundle.EncounterPrefix}{PreparedEncounterService.RouteOf(plan.Id)} \"{plan.Name}\" ({(plan.Status == PreparedStatus.Ready ? "ready" : "a draft")}, not started)"));
        if (made.Count > 0) note.Append(" New, and hidden from the players until the game master reveals them: " + string.Join("; ", made) + ".");
        foreach (var change in result.Changes)
        {
            var what = change.Target switch
            {
                EditTarget.Place => "description of the place", EditTarget.Actor => "history of the cast member", EditTarget.Homebrew => "homebrew entry",
                EditTarget.Region => "region", EditTarget.Fact => "secret in Lore", EditTarget.Sheet => "sheet of the cast member",
                EditTarget.Encounter => "prepared encounter", _ => "text of the page"
            };
            if (change.Removed)
            {
                var gone = change.Target switch
                {
                    EditTarget.Place => "place \"{0}\" is gone; the places inside it moved up to its parent.",
                    EditTarget.Region => "region \"{0}\" is gone, with every place in it.",
                    EditTarget.Actor => "cast member \"{0}\" was retired: out of play, but their page and mentions remain.",
                    EditTarget.Homebrew => "homebrew entry \"{0}\" is gone.",
                    EditTarget.Fact => "secret \"{0}\" is gone from Lore.",
                    EditTarget.Encounter => "prepared encounter \"{0}\" is gone; its creatures, its place and any fight already started from it are untouched.",
                    _ => "page \"{0}\" is gone."
                };
                note.Append(" Deleted: the " + string.Format(System.Globalization.CultureInfo.InvariantCulture, gone, change.Name));
                if (change.StillListedBy is { Count: > 0 } still) note.Append(" It is still listed by " + string.Join(", ", still.Select(n => $"\"{n}\"")) + ": taking it off those lists failed.");
                continue;
            }

            if (change.Target == EditTarget.Campaign)
            {
                note.Append(" Changed: the campaign's own settings now hold what you proposed, and these instructions give them to you in every chat, so do not ask about them again." +
                            (change.Shared ? " Players can read the tagline and the description." : string.Empty));
                continue;
            }

            note.Append($" Changed: the {what} \"{change.Name}\" " + (change.Text ? "now reads as you wrote it" : change.Target == EditTarget.Sheet ? "now holds the sheet values you set (the sheet's own rules recomputed what they derive)" : "was renamed, moved or retyped as you asked") + "; " +
                        (change.Shared ? "the players can see it, so they read the change, all but its hidden blocks." : "it is hidden from the players."));
        }

        if (proposal.Drafts.Where(d => d.Selected).SelectMany(d => d.Scripts.Select(s => (Name: s.Ability.Length > 0 ? s.Ability : d.Name, s.Script, s.Accepted))).ToList() is { Count: > 0 } scripts)
        {
            note.Append(" Scripts: " + string.Join("; ", scripts.Select(s => $"\"{s.Name}\" " + (s.Accepted == null ? "was not accepted, so nothing of it was saved" : s.Accepted == s.Script ? "was accepted" : "was accepted with changes of the game master's (read the entry before you change it)"))) + ".");
        }

        if (result.Shortlisted.Count > 0) note.Append(" On the Bestiary shortlist (the game master's own): " + string.Join("; ", result.Shortlisted.Select(c => $"\"{c.Name}\"")) + ".");
        if (result.Retagged > 0) note.Append($" Tags changed on {result.Retagged} page(s) or entries.");
        if (result.Recheck is { } recheck) note.Append(recheck.Describe());
        if (result.Stored.Count > 0)
        {
            note.Append(" The app read the homebrew again after saving: ").Append(result.Stored.All(s => s.Differs is { Count: 0 })
                ? "every entry is stored exactly as the game master accepted it."
                : string.Join(" ", result.Stored.Where(s => s.Differs is not { Count: 0 }).Select(s => s.Differs == null ? $"\"{s.Name}\" could not be read." : $"\"{s.Name}\" differs from what was accepted in: {string.Join(", ", s.Differs)}.")) + " Tell the game master, and read those entries before you say anything about them.");
        }

        history.Add(new ChatMessage(ChatRole.User, note.Append(')').ToString()));
        Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, Localizer.For(Lang)[result.Changes.Any(c => c.Shared) ? "WorldChat.AppliedShared" : "WorldChat.Applied", applied], icon: "circle-check") { Links = Links(result) });
        if (result.Stored.Count(s => s.Differs is { Count: 0 }) is > 0 and var exact)
        {
            Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, Localizer.For(Lang)["WorldChat.Tryout.Kept", exact], icon: "shield-check"));
        }

        foreach (var wrong in result.Stored.Where(s => s.Differs is not { Count: 0 }))
        {
            Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, wrong.Differs == null ? Localizer.For(Lang)["WorldChat.Tryout.Gone", wrong.Name] : Localizer.For(Lang)["WorldChat.Tryout.NotKept", wrong.Name, string.Join(", ", wrong.Differs)], icon: "triangle-alert"));
        }

        foreach (var change in result.Changes.Where(c => c.StillListedBy is { Count: > 0 }))
        {
            Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, Localizer.For(Lang)["WorldChat.DeletedStillListed", CampaignConditionsService.HeldNames(new[] { change.Name }), CampaignConditionsService.HeldNames(change.StillListedBy!)], icon: "triangle-alert"));
        }

        await SaveAsync();
        return result;
    }

    // The issues before the save, when the proposal claims to resolve any. A check that fails is not a reason to refuse the apply: null
    // says there is no "before", and the re-check then reports that it could not run.
    private async Task<IReadOnlyList<Codex.Core.Consistency.Issue>?> BeforeApplyAsync(List<string> claimedIds, CancellationToken ct)
    {
        if (claimedIds.Count == 0) return null;
        try
        {
            ct.ThrowIfCancellationRequested();
            return await builder.OpenIssuesAsync(campaign, access);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    // The checks again, after the save, set against the checks before it. The model's claim is the thing being checked.
    private async Task<ApplyRecheck> RecheckAsync(IReadOnlyList<Codex.Core.Consistency.Issue>? before, IReadOnlyList<string>? earlierIds, List<string> claimedIds)
    {
        if (before == null) return ApplyRecheck.Couldnt;
        try
        {
            return await builder.OpenIssuesAsync(campaign, access) is { } after
                ? ApplyRecheck.From(Codex.Core.Consistency.ConsistencyChecker.Compare(before.Select(i => i.Id).Concat(earlierIds ?? Array.Empty<string>()), after, claimedIds))
                : ApplyRecheck.Couldnt;
        }
        catch (Exception)
        {
            return ApplyRecheck.Couldnt;
        }
    }

    /// <summary>A link as the model reads it: what it is, and the key to use for it.</summary>
    private static string Described(WorldChatLink link) => link.Kind switch
    {
        "page" => $"page existing:{link.Id} \"{link.Name}\"",
        "place" => $"place existing:{WorldBundle.PlacePrefix}{link.Id} \"{link.Name}\"",
        "actor" => $"cast member \"{link.Name}\"",
        "homebrew" => $"homebrew existing:{WorldBundle.HomebrewPrefix}{link.Id} \"{link.Name}\"",
        "bestiary" => $"\"{link.Name}\" on the Bestiary",
        "encounter" => $"prepared encounter existing:{WorldBundle.EncounterPrefix}{link.Id} \"{link.Name}\"",
        "lore" => $"{link.Name} secret(s) in Lore",
        "tags" => $"tags changed on {link.Name} page(s) or entries",
        _ => $"the change to \"{link.Name}\""
    };

    /// <summary>What an applied proposal made or changed, as links the conversation keeps.</summary>
    private static List<WorldChatLink> Links(WorldBuildResult result)
    {
        var links = new List<WorldChatLink>();
        links.AddRange(result.Pages.Select(p => new WorldChatLink { Kind = "page", Id = p.Slug, Name = p.Title }));
        // A new person's or place's page is linked already, and the page leads to the person or place.
        links.AddRange(result.Actors.Where(a => result.Pages.All(page => page.Id != a.WikiPageId)).Select(a => new WorldChatLink { Kind = "actor", Id = a.Id, Name = a.Name }));
        links.AddRange(result.Places.Where(p => result.Pages.All(page => page.Id != p.WikiPageId)).Select(p => new WorldChatLink { Kind = "place", Id = p.Id, Name = p.Name }));
        links.AddRange(result.Entries.Select(e => new WorldChatLink { Kind = "homebrew", Id = $"{e.Type}/{e.EntryId}", Name = e.Name }));
        links.AddRange(result.Changes.Where(c => !c.Removed).Select(c => new WorldChatLink { Kind = "change-" + c.Target.ToString().ToLowerInvariant(), Id = c.Id, Name = c.Name }));
        links.AddRange(result.Plans.Select(p => new WorldChatLink { Kind = "encounter", Id = PreparedEncounterService.RouteOf(p.Id), Name = p.Name }));
        links.AddRange(result.Shortlisted.Select(b => new WorldChatLink { Kind = "bestiary", Id = $"{b.EntryType}/{b.EntryId}", Name = b.Name }));
        if (result.Retagged > 0) links.Add(new WorldChatLink { Kind = "tags", Name = result.Retagged.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (result.Facts.Count > 0) links.Add(new WorldChatLink { Kind = "lore", Name = result.Facts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return links;
    }

    /// <summary>Takes the game master's own version of a waiting homebrew entry, and tells the model, which would otherwise go on from what it wrote itself.</summary>
    public async Task EditByHandAsync(WorldDraft draft, HomebrewEntryDocument edited)
    {
        if (IsBusy) throw new InvalidOperationException("A turn or an apply is under way.");
        if (Proposal?.Drafts.Contains(draft) != true) return;
        await builder.TakeHandAsync(campaign, Proposal, draft, edited);
        var now = JsonSerializer.Serialize(new { name = draft.Rename ?? draft.Name, text = draft.Body, properties = draft.Properties, removedFields = draft.Cleared }, ProposalJson);
        if (now.Length > MaxHandNote) now = now[..MaxHandNote] + "...";
        history.Add(new ChatMessage(ChatRole.User, $"(A note from the app: the game master changed the waiting entry {draft.Ref} by hand. If you propose it again, start from their version and keep what they changed. It now holds:\n{Fenced(now)}\n)"));
        Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, Localizer.For(Lang)["WorldChat.ByHand.Done", draft.Rename ?? draft.Name], icon: "edit-3"));
        await SaveAsync();
    }

    private const int MaxHandNote = 12_000;

    /// <summary>Drops the proposal without saving it, and tells the model so.</summary>
    public async Task DiscardAsync()
    {
        if (Proposal is not { } proposal) return;
        if (IsBusy) throw new InvalidOperationException("A turn or an apply is under way.");
        // An apply that stopped part way already made some of it; that stays, and both the DM and the model are told what it is.
        var kept = await builder.SavedLinksAsync(proposal, access);
        Proposal = null;
        Held = null;
        Document.ApplyBeforeIssueIds = null;
        Document.ProposalWarnings = new List<string>();
        Document.Decided = new List<string>();
        var l = Localizer.For(Lang);
        if (kept.Count == 0)
        {
            history.Add(new ChatMessage(ChatRole.User, "(A note from the app: the game master discarded your last proposal; nothing from it was saved.)"));
            Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, l["WorldChat.Discarded"], icon: "x"));
        }
        else
        {
            history.Add(new ChatMessage(ChatRole.User, "(A note from the app: the game master discarded the rest of your last proposal. An earlier apply that stopped " +
                $"part way had already saved some of it, which still exists, hidden from the players: {string.Join("; ", kept.Select(Described))}.)"));
            Document.Lines.Add(new WorldChatLine(WorldChatSpeaker.Tool, l["WorldChat.DiscardedRest"], icon: "x") { Links = kept });
        }
        await SaveAsync();
    }
}
