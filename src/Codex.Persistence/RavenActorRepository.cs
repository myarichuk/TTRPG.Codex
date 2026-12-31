using Codex.Rules;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Raven.Client.Exceptions;
using Raven.Client.Documents;
using Raven.Client.Documents.Session;

namespace Codex.Persistence;

public class ActorRepository(RavenDbService dbService) : IActorRepository
{
    public event Action<string>? RequestsChanged
    {
        add => dbService.RequestsChanged.Add(value);
        remove => dbService.RequestsChanged.Remove(value);
    }

    public async Task<ActorDocument?> GetVisibleAsync(string actorId, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var actor = await session.LoadAsync<ActorDocument>(actorId);
        // A vault character has no campaign: an access without one must not reach it (docs/SERVER_ACCESS_AND_VAULT.md 8).
        if (actor == null || actor.IsVault || actor.CampaignId != access.CampaignId)
        {
            return null;
        }

        DocumentVersions.Track(session, actor);
        return CanSee(actor, access) ? Redact(actor, access, access.IsDm ? null : await OwnedActors.OfAsync(session, access)) : null;
    }

    public async Task<IReadOnlyList<ActorDocument>> GetForRulesAsync(CampaignAccess access, IEnumerable<string> actorIds)
    {
        var ids = actorIds.Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
        if (ids.Count == 0 || string.IsNullOrEmpty(access.CampaignId)) return Array.Empty<ActorDocument>();
        using var session = dbService.Store.OpenAsyncSession();
        var loaded = await session.LoadAsync<ActorDocument>(ids);
        return loaded.Values.Where(a => a != null && !a.IsVault && a.CampaignId == access.CampaignId).ToList();
    }

    // Copies handed to a player that are not theirs to save: a stranger's mask, and another's character read with the blocks
    // revealed to the reader's characters. Saving one would write a player's view over the DM's text; TrySaveAsync refuses.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ActorDocument, object> ReadOnly = new();

    /// <summary>
    /// The actor as <paramref name="access"/> may have it. The DM gets it whole. A player never gets the DM's private notes or
    /// the DM blocks of a history (see <see cref="SecretText"/>), and:
    /// <list type="bullet">
    /// <item>their own character's history comes without the blocks revealed to single characters, since they edit that text
    /// and saving would make such a block everyone's; the ones revealed to their characters come apart, in
    /// <see cref="ActorDocument.RevealedToReader"/>;</item>
    /// <item>someone else's history comes with the blocks revealed to the reader's characters in it (it is read, never saved);</item>
    /// <item>an <see cref="ActorVisibility.Unknown"/> actor comes as a stranger: <see cref="Mask"/>.</item>
    /// </list>
    /// </summary>
    private static ActorDocument Redact(ActorDocument actor, CampaignAccess access, IReadOnlySet<string>? owned)
    {
        if (access.IsDm)
        {
            return actor;
        }

        owned ??= new HashSet<string>();
        if (actor.OwnerUserId == access.UserId)
        {
            RedactSheet(actor, null);
            actor.DmNotes = null;
            actor.RevealedToReader = SecretText.RevealedOnlyTo(actor.Biography, owned) is { Length: > 0 } mine ? mine : null;
            actor.Biography = actor.Biography == null ? null : SecretText.ForPlayers(actor.Biography);
            ActorFieldCopy.GivenHistory.AddOrUpdate(actor, actor.Biography ?? string.Empty);
            return actor;
        }

        if (actor.Visibility == ActorVisibility.Unknown)
        {
            var mask = Mask(actor);
            ReadOnly.AddOrUpdate(mask, mask);
            return mask;
        }

        RedactSheet(actor, owned);
        actor.DmNotes = null;
        actor.Proposals = new();
        actor.WorldIdeas = new();
        actor.News = new();
        actor.Biography = actor.Biography == null ? null : SecretText.ForPlayers(actor.Biography, owned);
        ReadOnly.AddOrUpdate(actor, actor);
        return actor;
    }

    /// <summary>The sheet's own text fields (a Notes box, a backstory) take the same <c>:::dm</c> blocks as the history and are
    /// read the same way (S1). Which keys are long text is the system's business, not this repository's, so every text value
    /// with markers is treated as one. The owner's own character gets <paramref name="owned"/> null, as for its history: they
    /// edit those fields, and a block revealed to one character must not become everyone's on save.</summary>
    private static void RedactSheet(ActorDocument actor, IReadOnlySet<string>? owned)
    {
        if (!actor.Sheet.Values.Any(value => value is string text && SecretText.HasMarkers(text)))
        {
            return;
        }

        var sheet = new Dictionary<string, object>(actor.Sheet);
        foreach (var (key, value) in actor.Sheet)
        {
            if (value is string text && SecretText.HasMarkers(text))
            {
                sheet[key] = SecretText.ForPlayers(text, owned);
            }
        }

        actor.Sheet = sheet;
    }

    /// <summary>
    /// What players are given of an actor the DM keeps <see cref="ActorVisibility.Unknown"/>: someone the party has met but
    /// not identified. Only the id (so mentions, quotes and the table can point at them), whether they are a player character,
    /// the name they go by
    /// (<see cref="ActorDocument.PublicName"/>, or a plain "stranger") and what the party can see of them
    /// (<see cref="ActorDocument.PublicDescription"/>, its own DM blocks taken out). Built new rather than cleared field by
    /// field, so a field added to the document later stays out of it until someone decides it belongs.
    /// </summary>
    internal static ActorDocument Mask(ActorDocument actor) => new()
    {
        Id = actor.Id,
        CampaignId = actor.CampaignId,
        // A hooded stranger labelled "Monster" on the hover card is half identified (S6): every stranger who isn't a player's
        // character reads as an NPC.
        Kind = actor.Kind == ActorKind.PlayerCharacter ? ActorKind.PlayerCharacter : ActorKind.NonPlayerCharacter,
        Visibility = ActorVisibility.Unknown,
        Name = actor.NameFor(isDm: false),
        PublicName = actor.NameFor(isDm: false),
        PublicDescription = string.IsNullOrWhiteSpace(actor.PublicDescription) ? null : SecretText.ForPlayers(actor.PublicDescription),
        CreatedAt = actor.CreatedAt,
        UpdatedAt = actor.UpdatedAt
    };

    public async Task<IEnumerable<ActorDocument>> GetVisibleForCampaignAsync(CampaignAccess access)
    {
        if (string.IsNullOrEmpty(access.CampaignId)) return Array.Empty<ActorDocument>();
        using var session = dbService.Store.OpenAsyncSession();
        var query = session.Query<ActorDocument, ActorsByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(a => a.CampaignId == access.CampaignId);

        if (!access.IsDm)
        {
            // Filters in the Raven query itself (1.4): a Hidden actor never leaves the database for a player's session,
            // rather than being loaded and filtered out in Razor after the fact. An Unknown one is masked by Redact.
            query = query.Where(a => a.Visibility != ActorVisibility.Hidden || a.OwnerUserId == access.UserId);
        }

        var actors = await query.ToListAsync();
        actors.ForEach(a => DocumentVersions.Track(session, a));
        var owned = access.IsDm ? null : actors.Where(a => a.OwnerUserId == access.UserId).Select(a => a.Id).ToHashSet();
        return actors.Select(a => Redact(a, access, owned)).ToList();
    }

    public async Task SaveAsync(ActorDocument actor)
    {
        using var session = dbService.Store.OpenAsyncSession();

        actor.UpdatedAt = DateTime.UtcNow;
        if (string.IsNullOrEmpty(actor.Id))
        {
            actor.CreatedAt = DateTime.UtcNow;
        }

        await session.StoreAsync(actor);
        await session.SaveChangesAsync();
    }

    public Task<ActorDocument?> UpdateAsync(string actorId, Action<ActorDocument> mutate) =>
        RavenUpdate.RunAsync(dbService, actorId, mutate);

    public async Task<bool> TrySaveAsync(ActorDocument actor, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (ReadOnly.TryGetValue(actor, out _))
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var existing = string.IsNullOrEmpty(actor.Id) ? null : await session.LoadAsync<ActorDocument>(actor.Id);

        if (existing == null)
        {
            // Handed out and deleted since: saving the copy would bring it back.
            if (DocumentVersions.Of(actor) != null)
            {
                return false;
            }

            if (access.IsDm)
            {
                actor.CampaignId = access.CampaignId;
            }
            else if (actor.OwnerUserId != access.UserId || actor.CampaignId != access.CampaignId)
            {
                return false;
            }

            actor.CreatedAt = DateTime.UtcNow;
            actor.UpdatedAt = DateTime.UtcNow;
            await session.StoreAsync(actor);
            await session.SaveChangesAsync();
            return true;
        }

        if (existing.CampaignId != access.CampaignId)
        {
            return false;
        }

        if (!access.IsDm && existing.OwnerUserId != access.UserId)
        {
            return false;
        }

        // Copy onto the tracked instance (the passed object is detached): CampaignId never
        // moves, and only the DM can change ownership - a player's OwnerUserId is ignored.
        ActorFieldCopy.CopyEditableFields(existing, actor, access.IsDm);
        // The sheet is written whole, so only over the version the copy was handed out at (D3): the DM fixing notes and a
        // player adding feats between sessions no longer overwrite each other. The editor keeps its text and says so.
        if (await DocumentVersions.SaveIfUnchangedAsync(session, existing, actor) == SaveOutcome.Changed)
        {
            throw new LocalizedException("Actor.Sheet.ChangedMeanwhile");
        }

        return true;
    }

    public async Task<bool> TrySetPortraitAsync(ActorDocument actor, bool hasPortrait, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (ReadOnly.TryGetValue(actor, out _))
        {
            return false;
        }

        var allowed = false;
        var known = DocumentVersions.Of(actor);
        var wasCurrent = false;
        var stored = await RavenUpdate.RunVersionedAsync<ActorDocument>(dbService, actor.Id, (doc, version) =>
        {
            allowed = doc.CampaignId == access.CampaignId && (access.IsDm || doc.OwnerUserId == access.UserId);
            if (!allowed) return false;
            wasCurrent = known != null && known == version;
            doc.HasPortrait = hasPortrait;
            doc.PortraitVersion++;
            doc.UpdatedAt = DateTime.UtcNow;
            return true;
        });
        if (stored is not { } saved || !allowed)
        {
            return false;
        }

        actor.HasPortrait = saved.Document.HasPortrait;
        actor.PortraitVersion = saved.Document.PortraitVersion;
        // Only the portrait moved, so a copy that was the latest before stays the latest: its other edits can still be saved.
        if (wasCurrent && saved.Version != null)
        {
            DocumentVersions.Set(actor, saved.Version);
        }

        return true;
    }

    public Task<bool> TryChangeProposalsAsync(ActorDocument actor, Action<List<HomebrewProposal>> change, CampaignAccess access) =>
        TryChangeAskedAsync(actor, a => a.Proposals, (a, list) => a.Proposals = list, change, HomebrewProposal.MaxPerCharacter, p => p.Entry = RavenHomebrewRepository.ForPlayers(p.Entry), access);

    public Task<bool> TryChangeWorldIdeasAsync(ActorDocument actor, Action<List<WorldIdea>> change, CampaignAccess access) =>
        TryChangeAskedAsync(actor, a => a.WorldIdeas, (a, list) => a.WorldIdeas = list, change, WorldIdea.MaxPerCharacter, idea => idea.Text = SecretText.ForPlayers(idea.Text), access);

    /// <summary>Changes one of the lists of what a character's player asks the GM for. <paramref name="fromPlayer"/> takes a GM's blocks out of what a player wrote.</summary>
    private async Task<bool> TryChangeAskedAsync<T>(ActorDocument actor, Func<ActorDocument, List<T>> of, Action<ActorDocument, List<T>> set, Action<List<T>> change, int most, Action<T> fromPlayer,
        CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        var allowed = false;
        var known = DocumentVersions.Of(actor);
        var wasCurrent = false;
        var stored = await RavenUpdate.RunVersionedAsync<ActorDocument>(dbService, actor.Id, (doc, version) =>
        {
            allowed = !doc.IsVault && doc.CampaignId == access.CampaignId && doc.Kind == ActorKind.PlayerCharacter && (access.IsDm || doc.OwnerUserId == access.UserId);
            if (!allowed) return false;
            wasCurrent = known != null && known == version;
            var asked = of(doc);
            var before = asked.Count;
            change(asked);
            if (asked.Count > before && asked.Count > most) return allowed = false;
            if (!access.IsDm) asked.ForEach(fromPlayer);
            return true;
        });
        if (stored is not { } saved || !allowed) return false;

        set(actor, of(saved.Document));
        if (wasCurrent && saved.Version != null) DocumentVersions.Set(actor, saved.Version);
        dbService.RequestsChanged.Raise(handler => handler(access.CampaignId));
        return true;
    }

    public async Task<bool> TryDeleteAsync(string actorId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        using var session = dbService.Store.OpenAsyncSession();
        var actor = await session.LoadAsync<ActorDocument>(actorId);
        if (actor == null || actor.CampaignId != access.CampaignId)
        {
            return false;
        }

        // The DM deletes anything; a player may retire their own player character and nothing else.
        var ownsPlayerCharacter = actor.Kind == ActorKind.PlayerCharacter && actor.OwnerUserId == access.UserId;
        if (!access.IsDm && !ownsPlayerCharacter)
        {
            return false;
        }

        session.Delete(actorId);
        await session.SaveChangesAsync();
        return true;
    }

    public async Task<ActorDocument?> TryRetireAsync(string actorId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return null;
        access = current;

        var allowed = await LoadInCampaignAsync(actorId, access);
        if (allowed == null || (!access.IsDm && !(allowed.Kind == ActorKind.PlayerCharacter && allowed.OwnerUserId == access.UserId)))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        return await UpdateAsync(actorId, stored =>
        {
            stored.Retired = true;
            stored.RetiredAt ??= now;
        });
    }

    public async Task<ActorDocument?> TryRestoreAsync(string actorId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return null;
        access = current;

        if (!access.IsDm || await LoadInCampaignAsync(actorId, access) == null)
        {
            return null;
        }

        return await UpdateAsync(actorId, stored =>
        {
            stored.Retired = false;
            stored.RetiredAt = null;
        });
    }

    public async Task<ActorDocument?> TrySetVisibilityAsync(string actorId, ActorVisibility visibility, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return null;
        access = current;

        if (!access.IsDm || await LoadInCampaignAsync(actorId, access) == null)
        {
            return null;
        }

        return await UpdateAsync(actorId, stored => stored.Visibility = visibility);
    }

    private async Task<ActorDocument?> LoadInCampaignAsync(string actorId, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var actor = await session.LoadAsync<ActorDocument>(actorId);
        return actor != null && !actor.IsVault && actor.CampaignId == access.CampaignId ? actor : null;
    }


    /// <summary>The most of one item moved at once: enough for a dragon's hoard of coins, not a typo's worth of zeros.</summary>
    public const int MaxItemsMoved = 100_000;

    public async Task<ItemMoveResult> TryMoveItemAsync(ItemMove move, InventoryRules rules, CampaignAccess access, Action<ActorDocument>? settle = null)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return ItemMoveResult.NotAllowed;
        access = current;
        if (move.Quantity is < 1 or > MaxItemsMoved || string.IsNullOrWhiteSpace(move.ItemId) || move.FromActorId == move.ToActorId)
        {
            return ItemMoveResult.NotAllowed;
        }

        // A player hands over only what their own character carries; the DM may also give from the Library (no giver).
        if (!access.IsDm && (move.FromActorId == null || string.IsNullOrEmpty(access.UserId))) return ItemMoveResult.NotAllowed;

        if (move.Coins && rules.Coins?.Fields.Contains(move.ItemId) != true) return ItemMoveResult.NotAllowed;
        var (fromStash, toStash) = (move.FromActorId == ItemMove.Stash, move.ToActorId == ItemMove.Stash);

        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;
            var to = toStash ? null : await session.LoadAsync<ActorDocument>(move.ToActorId);
            var from = move.FromActorId == null || fromStash ? null : await session.LoadAsync<ActorDocument>(move.FromActorId);
            if ((!toStash && !InPlay(to)) || (move.FromActorId != null && !fromStash && !InPlay(from))) return ItemMoveResult.Gone;

            // A player gives what their own character carries, to another player's character the party knows of; and from the stash only to their own.
            if (!access.IsDm && ((from != null && from.OwnerUserId != access.UserId)
                || (to != null && (to.Kind != ActorKind.PlayerCharacter || to.Visibility == ActorVisibility.Hidden || (fromStash && to.OwnerUserId != access.UserId)))))
            {
                return ItemMoveResult.NotAllowed;
            }

            CampaignObjectsDocument? stash = null;
            if (fromStash || toStash)
            {
                var id = CampaignObjectsDocument.IdFor(access.CampaignId);
                stash = await session.LoadAsync<CampaignObjectsDocument>(id);
                if (stash == null) await session.StoreAsync(stash = new CampaignObjectsDocument { Id = id, CampaignId = access.CampaignId }, string.Empty, id);
                stash.UpdatedAt = DateTime.UtcNow;
            }

            if (move.FromActorId != null && !Change(from?.Sheet ?? stash!.Stash, -move.Quantity)) return ItemMoveResult.NotEnough;
            if (!Change(to?.Sheet ?? stash!.Stash, move.Quantity)) return ItemMoveResult.NotAllowed;
            foreach (var changed in new[] { from, to }.OfType<ActorDocument>())
            {
                changed.UpdatedAt = DateTime.UtcNow;
                settle?.Invoke(changed);
            }

            if (to is { OwnerUserId: { } owner } && owner != access.UserId)
            {
                ActorNews.Add(to.News, new ActorNews { Kind = move.Coins ? ActorNews.Coins : ActorNews.Item, Type = move.Type, Id = move.ItemId.Trim(), Name = move.Name, Count = move.Quantity });
            }

            try
            {
                // Both sides in one save: the item is never on both, nor on neither.
                await session.SaveChangesAsync();
                // What its player reads about it, and an item from the GM may answer a request, which leaves the character in the same save.
                dbService.RequestsChanged.Raise(handler => handler(access.CampaignId));
                return ItemMoveResult.Moved;
            }
            catch (ConcurrencyException) when (attempt < 8)
            {
                // A sheet was saved between our load and our save: count again from what it holds now.
            }
        }

        bool InPlay(ActorDocument? actor) => actor is { Retired: false } && actor.CampaignId == access.CampaignId;

        bool Change(Dictionary<string, object> sheet, int count)
        {
            if (move.Coins) return InventoryMoves.ChangeCoins(sheet, move.ItemId, count);
            var raw = SheetRuleEngine.RawList(sheet, rules.Key);
            if (count > 0) InventoryMoves.Add(raw, rules, move.ItemId.Trim(), count);
            else if (!InventoryMoves.Take(raw, rules, move.ItemId, -count)) return false;
            if (raw.Count == 0) sheet.Remove(rules.Key);
            else sheet[rules.Key] = raw.Cast<object>().ToList();
            return true;
        }
    }

    public async Task<int> GrantLevelAsync(CampaignAccess access, string levelField, int maxLevel, bool takeBack = false)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { IsDm: true, SystemMissing: false } current) return 0;
        var concerned = 0;
        foreach (var actor in (await GetVisibleForCampaignAsync(current)).Where(a => a is { Kind: ActorKind.PlayerCharacter, Retired: false }))
        {
            var changed = false;
            await UpdateAsync(actor.Id, stored =>
            {
                var level = YamlValues.GetInt(stored.Sheet, levelField) ?? 1;
                var waiting = stored.News.Any(n => n.Kind == ActorNews.LevelUp && n.Count > level);
                changed = takeBack ? waiting : !waiting && level < maxLevel;
                if (!changed) return;
                if (takeBack) stored.News.RemoveAll(n => n.Kind == ActorNews.LevelUp);
                else ActorNews.Add(stored.News, new ActorNews { Kind = ActorNews.LevelUp, Id = levelField, Count = level + 1 });
            });
            if (changed) concerned++;
        }

        if (concerned > 0) dbService.RequestsChanged.Raise(handler => handler(access.CampaignId));
        return concerned;
    }

    public async Task<bool> DismissNewsAsync(string actorId, CampaignAccess access)
    {
        if (await LoadInCampaignAsync(actorId, access) is not { } actor || (!access.IsDm && actor.OwnerUserId != access.UserId)) return false;
        return await UpdateAsync(actorId, stored => stored.News.RemoveAll(n => n.Kind != ActorNews.LevelUp || n.Count <= (YamlValues.GetInt(stored.Sheet, n.Id) ?? 1))) != null;
    }

    public async Task DeleteAllForCampaignAsync(string campaignId)
    {
        // Every vault character has an empty campaign id: deleting "no campaign" would empty every vault.
        if (string.IsNullOrEmpty(campaignId)) return;
        using var session = dbService.Store.OpenAsyncSession();
        var toDelete = await session.Query<ActorDocument, ActorsByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(a => a.CampaignId == campaignId)
            .ToListAsync();

        foreach (var doc in toDelete)
        {
            session.Delete(doc.Id);
        }

        await session.SaveChangesAsync();
    }

    public async Task<IEnumerable<ActorDocument>> GetRecentForOwnerAsync(string ownerUserId, int limit, bool sortByCreated)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var query = session.Query<ActorDocument, ActorsByCampaignIndex>()
            .Where(a => a.OwnerUserId == ownerUserId && a.CampaignId != string.Empty);

        query = sortByCreated
            ? query.OrderByDescending(a => a.CreatedAt)
            : query.OrderByDescending(a => a.UpdatedAt);

        return await query.Take(limit).ToListAsync();
    }

    private static bool CanSee(ActorDocument actor, CampaignAccess access) =>
        access.IsDm || actor.Visibility != ActorVisibility.Hidden || actor.OwnerUserId == access.UserId;
}
