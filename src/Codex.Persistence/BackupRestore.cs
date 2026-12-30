using System.Text.Json;
using Codex.Runtime;
using Raven.Client.Documents.Operations.Attachments;

namespace Codex.Persistence;

/// <summary>A backup in the backups folder. <paramref name="Whole"/> is false for one some campaign failed in.</summary>
public sealed record BackupEntry(string Name, DateTime At, bool Whole);

/// <summary>A campaign in a backup. <paramref name="IsHere"/>: this server still has it, so it comes back as a copy beside it.</summary>
public sealed record RestorableCampaign(string Folder, string Name, string SystemId, bool IsHere);

/// <summary>An account in a backup that this server does not have.</summary>
public sealed record RestorableAccount(string Id, string Username, bool IsAdmin);

/// <summary>The vault characters of one person that this server does not have. They come back only with their owner: an account that is here, comes
/// back too, or is confirmed as the same person.</summary>
public sealed record RestorableVault(string Folder, string? OwnerId, string Username, IReadOnlyList<string> Characters);

/// <summary>An account here (<paramref name="HereId"/>) with the name, but not the id, of one in the backup (<paramref name="Id"/>), and when each was
/// made. Only a person can tell whether they are the same person.</summary>
public sealed record SameNameAccount(string Id, string HereId, string Username, DateTime? Made, DateTime? MadeHere);

/// <summary>What a backup holds, beside what the server has now.</summary>
/// <param name="SameName">Accounts to ask about: what was that person's in the backup, private journals too, becomes theirs only when the admin
/// confirms it (<see cref="RestoreChoice.SamePeople"/>).</param>
/// <param name="Settings">Whether the backup's server settings would be used: only on a server that has none.</param>
/// <param name="Unreadable">Files that could not be read, with what is wrong; what they hold is not offered.</param>
public sealed record RestorePlan(BackupEntry Backup, IReadOnlyList<RestorableCampaign> Campaigns, IReadOnlyList<RestorableAccount> Accounts,
    IReadOnlyList<RestorableVault> Vaults, IReadOnlyList<SameNameAccount> SameName, bool Settings, IReadOnlyList<string> Unreadable)
{
    public bool HasAdmin { get; init; }

    /// <summary>Everything this server does not have; a campaign it has is left out, and nobody is confirmed as the same person.</summary>
    public RestoreChoice Missing() => new(Campaigns.Where(c => !c.IsHere).Select(c => c.Folder).ToHashSet(StringComparer.Ordinal),
        Accounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal), Vaults.Select(v => v.Folder).ToHashSet(StringComparer.Ordinal));
}

/// <summary>What to bring back: campaigns and vaults by folder, accounts by id.</summary>
public sealed record RestoreChoice(IReadOnlySet<string> Campaigns, IReadOnlySet<string> Accounts, IReadOnlySet<string> Vaults)
{
    /// <summary>The accounts a person confirmed as the same: the id in the backup, and the id here.</summary>
    public IReadOnlyDictionary<string, string> SamePeople { get; init; } = new Dictionary<string, string>();

    public int Count => Campaigns.Count + Accounts.Count + Vaults.Count;
}

/// <summary>What came back, and what did not (its name and why).</summary>
public sealed record RestoreResult(int Campaigns, int Images, int Accounts, int VaultCharacters, IReadOnlyList<string> Failures);

/// <summary>
/// Brings back what <see cref="JsonBackups"/> wrote. Nothing stored is ever changed: an account, a vault character or the settings come back only when
/// the server has none, and a campaign it still has comes back as a copy with ids of its own. A document is stored only while its id is free, so
/// not even something made while a restore runs is overwritten. A campaign's own document is stored last: one cut short shows no campaign, and
/// restoring it again goes on from there.
/// </summary>
public sealed class BackupRestore(RavenDbService db, ICampaignRepository campaigns, IUserRepository users, IServerSettingsStore settings)
{
    private const int DocumentsPerSave = 200;

    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task<RestorePlan?> PlanAsync(string root, string name, CancellationToken ct = default)
    {
        if (JsonBackups.Find(root, name) is not { } found) return null;
        var (backup, folder) = found;
        var unreadable = new List<string>();
        var people = await PeopleAsync(folder, unreadable, ct);

        var inBackup = new List<RestorableCampaign>();
        foreach (var path in Folders(folder, "campaigns"))
        {
            if (await TryAsync(path, () => BundleAsync(path, ct), unreadable) is not { Campaign: { } campaign }) continue;
            inBackup.Add(new RestorableCampaign(Path.GetFileName(path), campaign.Name, campaign.SystemId, await campaigns.GetAsync(campaign.Id) != null));
        }

        var vaults = new List<RestorableVault>();
        foreach (var path in Folders(folder, "vaults"))
        {
            if (await TryAsync(path, () => VaultAsync(path, ct), unreadable) is not { Count: > 0 } characters) continue;
            var stored = await campaigns.FindStoredAsync(characters.Select(c => c.Id).ToList());
            var missing = characters.Where(c => !stored.ContainsKey(c.Id)).Select(c => c.Name).ToList();
            if (missing.Count == 0) continue;
            var owner = characters[0].OwnerUserId;
            vaults.Add(new RestorableVault(Path.GetFileName(path), owner, people.InBackup.FirstOrDefault(u => u.Id == owner)?.Username ?? string.Empty, missing));
        }

        return new RestorePlan(backup,
            inBackup.OrderBy(c => c.IsHere).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            people.Missing.Select(u => new RestorableAccount(u.Id, u.Username, u.Roles.Contains(UserRoles.ServerAdmin))).OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).ToList(),
            vaults.OrderBy(v => v.Username, StringComparer.OrdinalIgnoreCase).ToList(),
            people.InBackup.Where(u => people.SameName.ContainsKey(u.Id)).Select(u => (Then: u, Here: people.SameName[u.Id]))
                .Select(p => new SameNameAccount(p.Then.Id, p.Here.Id, p.Here.Username, p.Then.CreatedAt, p.Here.CreatedAt)).ToList(),
            File.Exists(Path.Combine(folder, "server-settings.json")) && !await HasSettingsAsync(ct),
            unreadable)
        {
            HasAdmin = people.InBackup.Any(u => u.Status == AccountStatus.Approved && u.Roles.Contains(UserRoles.ServerAdmin))
        };
    }

    /// <summary>Brings back <paramref name="choice"/>; null when the backup is gone or another restore is running.</summary>
    /// <param name="fallbackOwner">Who gets a campaign whose owner has no account here, not even after this restore.</param>
    /// <param name="copyName">The name of a campaign that comes back beside the one it was copied from.</param>
    public async Task<RestoreResult?> RestoreAsync(string root, string name, RestoreChoice choice, string? fallbackOwner, Func<string, string> copyName, CancellationToken ct = default)
    {
        if (JsonBackups.Find(root, name) is not { } found || !await _one.WaitAsync(0, ct)) return null;
        try
        {
            var folder = found.Folder;
            var failures = new List<string>();
            int campaignCount = 0, imageCount = 0, accountCount = 0, characterCount = 0;

            // The settings before the accounts: a server with accounts and no settings is one from before there were any.
            if (File.Exists(Path.Combine(folder, "server-settings.json")) && !await HasSettingsAsync(ct))
            {
                await TryAsync("server-settings.json", async () =>
                {
                    var kept = await ReadAsync<ServerSettingsDocument>(Path.Combine(folder, "server-settings.json"), null, ct);
                    return await settings.UpdateAsync(s =>
                    {
                        (s.SetupDone, s.SignUp, s.CampaignCreation, s.WebFetch) = (kept.SetupDone, kept.SignUp, kept.CampaignCreation, kept.WebFetch);
                        (s.FetchSites, s.ServerAi, s.StorageLimitMb, s.SystemScripts) = (kept.FetchSites, kept.ServerAi, kept.StorageLimitMb, kept.SystemScripts);
                    });
                }, failures);
            }

            foreach (var user in (await PeopleAsync(folder, failures, ct)).Missing.Where(u => choice.Accounts.Contains(u.Id)))
            {
                await TryAsync(user.Username, async () =>
                {
                    await using var claims = new SignUpClaims(users, user);
                    if (!await users.TryReserveUsernameAsync(user.Username, user.Id)) throw new InvalidOperationException("The name was taken meanwhile.");
                    // A session from before the account went must not come back with it.
                    user.SignInStamp = Guid.NewGuid().ToString("N");
                    await users.CreateUserAsync(user);
                    accountCount++;
                    return user;
                }, failures);
            }

            // Read again: the accounts just made are here now. One with the same name is somebody else unless the admin said otherwise, about this very account.
            var people = await PeopleAsync(folder, new List<string>(), ct);
            people = people with { Renumbered = people.SameName.Where(p => choice.SamePeople.GetValueOrDefault(p.Key) == p.Value.Id).ToDictionary(p => p.Key, p => p.Value.Id, StringComparer.Ordinal) };
            foreach (var path in Folders(folder, "vaults").Where(p => choice.Vaults.Contains(Path.GetFileName(p))))
            {
                await TryAsync(path, async () =>
                {
                    var characters = (await VaultAsync(path, ct)).Where(c => c.OwnerUserId != null && people.IsHere(c.OwnerUserId)).ToList();
                    foreach (var character in characters) character.OwnerUserId = people.Now(character.OwnerUserId!);
                    var stored = await campaigns.FindStoredAsync(characters.Select(c => c.Id).ToList());
                    var documents = characters.Where(c => !stored.ContainsKey(c.Id)).Select(c => new Kept(c.Id, c, c.Id)).ToList();
                    await StoreAsync(documents, ct);
                    foreach (var document in documents) imageCount += await AttachAsync(document, path, null, ct);
                    characterCount += documents.Count;
                    return path;
                }, failures);
            }

            foreach (var path in Folders(folder, "campaigns").Where(p => choice.Campaigns.Contains(Path.GetFileName(p))))
            {
                await TryAsync(path, async () =>
                {
                    imageCount += await RestoreCampaignAsync(path, people, fallbackOwner, copyName, ct);
                    campaignCount++;
                    return path;
                }, failures);
            }

            return new RestoreResult(campaignCount, imageCount, accountCount, characterCount, failures);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Stores one campaign's folder and returns how many images came with it.</summary>
    private async Task<int> RestoreCampaignAsync(string path, People people, string? fallbackOwner, Func<string, string> copyName, CancellationToken ct)
    {
        var original = await BundleAsync(path, ct);
        var oldId = original.Campaign!.Id;
        var journals = await ReadAsync<List<JournalEntryDocument>>(Path.Combine(path, "journals.json"), null, ct);
        var chats = await ReadAsync<List<WorldChatDocument>>(Path.Combine(path, "world-chats.json"), null, ct);
        var requests = await ReadAsync<List<CharacterRequestDocument>>(Path.Combine(path, "character-requests.json"), null, ct);
        var ids = CampaignExportService.IdsIn(original).Concat(journals.Select(j => j.Id)).Concat(chats.Select(c => c.Id)).Concat(requests.Select(r => r.Id))
            .Distinct(StringComparer.Ordinal).ToList();

        // As it was when nothing here is in its way; what an earlier try left behind (this campaign's documents without the campaign) is not.
        var stored = await campaigns.FindStoredAsync(ids);
        var copy = stored.ContainsKey(oldId) || stored.Values.Any(s => s.CampaignId != oldId);
        var renumbered = new Dictionary<string, string>(people.Renumbered, StringComparer.Ordinal);
        if (copy) foreach (var id in ids) renumbered[id] = Guid.NewGuid().ToString();
        string Now(string id) => renumbered.GetValueOrDefault(id, id);

        var bundle = renumbered.Count == 0 ? original : await BundleAsync(path, ct, renumbered);
        var campaign = bundle.Campaign!;
        var documents = new List<Kept>();
        var old = ids.ToDictionary(Now, id => id, StringComparer.Ordinal);
        void Add<T>(IEnumerable<T> some, Func<T, string> id) where T : class =>
            documents.AddRange(some.Select(d => new Kept(id(d), d, old.GetValueOrDefault(id(d), id(d)))));

        Add(bundle.Actors, d => d.Id);
        Add(bundle.Sessions, d => d.Id);
        Add(bundle.Encounters, d => d.Id);
        Add(bundle.Facts, d => d.Id);
        Add(bundle.Notes, d => d.Id);
        Add(bundle.Regions, d => d.Id);
        Add(bundle.Maps, d => d.Id);
        Add(bundle.Homebrew, d => d.Id);
        Add(bundle.Wiki, d => d.Id);
        Add(bundle.PreparedEncounters, d => d.Id);
        Add(await ReadAsync<List<JournalEntryDocument>>(Path.Combine(path, "journals.json"), renumbered, ct), d => d.Id);
        Add(await ReadAsync<List<WorldChatDocument>>(Path.Combine(path, "world-chats.json"), renumbered, ct), d => d.Id);
        Add(await ReadAsync<List<CharacterRequestDocument>>(Path.Combine(path, "character-requests.json"), renumbered, ct), d => d.Id);
        if (bundle.Templates is { } templates) documents.Add(new Kept(CampaignTemplatesDocument.IdFor(campaign.Id), templates));
        if (bundle.Objects is { } objects) documents.Add(new Kept(CampaignObjectsDocument.IdFor(campaign.Id), objects));
        if (bundle.EntryChanges is { } changes) documents.Add(new Kept(EntryChangesDocument.IdFor(campaign.Id), changes));
        if (bundle.Dismissals is { } dismissals) documents.Add(new Kept(ConsistencyDismissalsDocument.IdFor(campaign.Id), dismissals));
        var book = await ReadAsync<BookDrafts>(Path.Combine(path, "book-drafts.json"), renumbered, ct);
        Add(book.Drafts, d => d.Id);
        Add(book.Chapters, d => d.Id);
        Add(await ReadAsync<List<BookThemeDocument>>(Path.Combine(path, "book-themes.json"), renumbered, ct), d => d.Id);
        var art = File.Exists(Path.Combine(path, "book-art.json")) ? await ReadAsync<BookArtDocument>(Path.Combine(path, "book-art.json"), renumbered, ct) : null;
        if (art != null) documents.Add(new Kept(BookArtDocument.IdFor(campaign.Id), art, BookArtDocument.IdFor(oldId)));

        // Its owner's account may be gone for good; a campaign nobody owns could not be opened by anyone.
        if (!people.IsHereNow(campaign.OwnerId) && fallbackOwner != null) campaign.OwnerId = fallbackOwner;
        if (campaign.Members.Find(m => m.UserId == campaign.OwnerId) is { } member) member.Role = CampaignRole.DM;
        else campaign.Members.Add(new CampaignMember { UserId = campaign.OwnerId, Role = CampaignRole.DM });
        // A backup holds no invite, or whoever has the file could join with it.
        campaign.InviteCode = InviteCodes.New();
        if (copy) campaign.Name = copyName(campaign.Name);

        try
        {
            var images = 0;
            await StoreAsync(documents, ct);
            foreach (var document in documents) images += await AttachAsync(document, path, art, ct);
            return images + await StoreCampaignAsync(campaign, path, oldId, ct);
        }
        catch when (copy)
        {
            // Another try would make new ids and never find these again.
            await DeleteAsync(documents);
            throw;
        }
    }

    /// <summary>Stores the campaign's own document and its pictures together: from here on the campaign is there, whole.</summary>
    private async Task<int> StoreCampaignAsync(CampaignDocument campaign, string path, string oldId, CancellationToken ct)
    {
        var pictures = Pictures(path, oldId, null).Select(p => (p.Name, p.ContentType, Content: File.OpenRead(p.File))).ToList();
        try
        {
            using var session = db.Store.OpenAsyncSession();
            await session.StoreAsync(campaign, string.Empty, campaign.Id, ct);
            foreach (var picture in pictures) session.Advanced.Attachments.Store(campaign.Id, picture.Name, picture.Content, picture.ContentType);
            await session.SaveChangesAsync(ct);
        }
        finally
        {
            foreach (var picture in pictures) await picture.Content.DisposeAsync();
        }

        return pictures.Count;
    }

    private async Task DeleteAsync(List<Kept> documents)
    {
        foreach (var some in documents.Chunk(DocumentsPerSave))
        {
            using var session = db.Store.OpenAsyncSession();
            foreach (var document in some) session.Delete(document.Id);
            await session.SaveChangesAsync();
        }
    }

    /// <summary>Stores those whose id is free. The empty change vector has the database refuse one taken since.</summary>
    private async Task StoreAsync(List<Kept> documents, CancellationToken ct)
    {
        foreach (var some in documents.Chunk(DocumentsPerSave))
        {
            using var session = db.Store.OpenAsyncSession();
            var here = await session.LoadAsync<object>(some.Select(d => d.Id), ct);
            session.Advanced.Clear();
            foreach (var document in some.Where(d => here[d.Id] == null)) await session.StoreAsync(document.Document, string.Empty, document.Id, ct);
            await session.SaveChangesAsync(ct);
        }
    }

    /// <summary>Attaches the pictures kept for a document, leaving any it has. One request each: a book holds hundreds.</summary>
    private async Task<int> AttachAsync(Kept document, string path, BookArtDocument? art, CancellationToken ct)
    {
        var pictures = Pictures(path, document.OldId, art);
        if (pictures.Count == 0) return 0;
        HashSet<string> has;
        using (var session = db.Store.OpenAsyncSession())
        {
            var stored = await session.LoadAsync<object>(document.Id, ct);
            has = session.Advanced.Attachments.GetNames(stored).Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var picture in pictures.Where(p => !has.Contains(p.Name)))
        {
            await using var content = File.OpenRead(picture.File);
            await db.Store.Operations.SendAsync(new PutAttachmentOperation(document.Id, picture.Name, content, picture.ContentType), token: ct);
        }

        return pictures.Count;
    }

    private static List<(string File, string Name, string ContentType)> Pictures(string path, string documentId, BookArtDocument? art)
    {
        var folder = Path.Combine(path, "images", JsonBackups.Safe(documentId));
        if (!Directory.Exists(folder)) return [];
        // The file is named after the attachment, less what a file name may not have; only a book picture's name can have any of that.
        var names = (art?.Pictures.Concat(art.Kept) ?? []).Select(p => p.Attachment).Distinct(StringComparer.Ordinal).ToLookup(JsonBackups.Safe, StringComparer.Ordinal);
        return Directory.GetFiles(folder).Order(StringComparer.Ordinal)
            .Select(f => (f, names[Path.GetFileNameWithoutExtension(f)].FirstOrDefault() ?? Path.GetFileNameWithoutExtension(f), JsonBackups.ContentType(Path.GetExtension(f))))
            .ToList();
    }

    private async Task<bool> HasSettingsAsync(CancellationToken ct)
    {
        using var session = db.Store.OpenAsyncSession();
        return await session.Advanced.ExistsAsync(ServerSettingsDocument.DocumentId, ct);
    }

    private async Task<People> PeopleAsync(string folder, List<string> unreadable, CancellationToken ct)
    {
        var inBackup = await TryAsync("users.json", () => ReadAsync<List<UserDocument>>(Path.Combine(folder, "users.json"), null, ct), unreadable) ?? new List<UserDocument>();
        var here = await users.ListAsync();
        var ids = here.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var names = here.GroupBy(u => u.Username.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return new People(inBackup, ids, inBackup.Where(u => !ids.Contains(u.Id) && names.ContainsKey(u.Username.Trim())).ToDictionary(u => u.Id, u => names[u.Username.Trim()], StringComparer.Ordinal));
    }

    /// <summary>The backup's accounts beside this server's. <paramref name="SameName"/>: the account here that has the name of one in the backup and
    /// another id, as when the admin made a new account on a new computer before restoring.</summary>
    private sealed record People(List<UserDocument> InBackup, HashSet<string> Ids, Dictionary<string, UserDocument> SameName)
    {
        /// <summary>The ids here of those confirmed as the same person; nobody until then.</summary>
        public Dictionary<string, string> Renumbered { get; init; } = new();

        /// <summary>Those that can come back: a name in use here can not be had twice.</summary>
        public IEnumerable<UserDocument> Missing => InBackup.Where(u => !Ids.Contains(u.Id) && !SameName.ContainsKey(u.Id));
        public string Now(string id) => Renumbered.GetValueOrDefault(id, id);
        public bool IsHere(string id) => Ids.Contains(Now(id));
        public bool IsHereNow(string id) => Ids.Contains(id);
    }

    /// <summary>A document to store, the id it has in the backup (its pictures' folder is named after it) and the one it gets.</summary>
    private sealed record Kept(string Id, object Document, string OldId)
    {
        public Kept(string id, object document) : this(id, document, id) { }
    }

    private sealed record BookDrafts
    {
        public List<BookDraftDocument> Drafts { get; set; } = new();
        public List<BookDraftChapter> Chapters { get; set; } = new();
    }

    private static IEnumerable<string> Folders(string folder, string kind) =>
        Directory.Exists(Path.Combine(folder, kind)) ? Directory.GetDirectories(Path.Combine(folder, kind)).Order(StringComparer.Ordinal) : [];

    private static async Task<CampaignBundle> BundleAsync(string path, CancellationToken ct, IReadOnlyDictionary<string, string>? ids = null)
    {
        var bundle = await ReadAsync<CampaignBundle>(Path.Combine(path, "campaign.json"), ids, ct);
        if (bundle.Format != CampaignBundle.CurrentFormat || string.IsNullOrEmpty(bundle.Campaign?.Id)) throw new InvalidDataException($"campaign.json is not a {CampaignBundle.CurrentFormat} file.");
        return bundle;
    }

    private static async Task<List<ActorDocument>> VaultAsync(string path, CancellationToken ct)
    {
        var characters = new List<ActorDocument>();
        foreach (var file in Directory.GetFiles(path, "vault*.json").Order(StringComparer.Ordinal)) characters.AddRange((await ReadAsync<VaultBundle>(file, null, ct)).Characters);
        return characters;
    }

    /// <summary>A file of the backup, its ids replaced first. One an older backup did not write yet reads as empty.</summary>
    private static async Task<T> ReadAsync<T>(string file, IReadOnlyDictionary<string, string>? ids, CancellationToken ct) where T : new()
    {
        if (!File.Exists(file)) return new T();
        var json = await File.ReadAllTextAsync(file, ct);
        return JsonSerializer.Deserialize<T>(ids == null ? json : CampaignExportService.WithIds(json, ids), CampaignExportService.ReadOptions) ?? new T();
    }

    /// <summary>Does one part of the work; one that fails is named and does not stop the others.</summary>
    private static async Task<T?> TryAsync<T>(string what, Func<Task<T>> work, List<string> failures) where T : class
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failures.Add($"{Path.GetFileName(what)}: {ex.Message}");
            return null;
        }
    }
}
