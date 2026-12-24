using System.Globalization;
using System.Text.Json;
using Codex.Runtime;
using Raven.Client.Documents;
using Raven.Client.Documents.Session;

namespace Codex.Persistence;

/// <summary>What a backup wrote. <paramref name="Campaigns"/> counts the campaigns written whole; the others are in <paramref name="Failures"/>
/// or, when there was nothing to write, in <paramref name="Skipped"/>.</summary>
public sealed record BackupResult(string Folder, int Campaigns, int Images, int Users, IReadOnlyList<BackupFailure> Failures, IReadOnlyList<BackupSkip> Skipped);

/// <summary>A campaign a backup left out because the export has nothing to give for it, and why. Not a failure: trying again changes nothing.</summary>
public sealed record BackupSkip(string CampaignId, string CampaignName, string Reason)
{
    /// <summary>It was deleted while the backup ran: there is nothing to tell anyone about.</summary>
    public bool Deleted { get; init; }
}

/// <summary>A campaign (or, with no <paramref name="CampaignId"/>, the vaults named) a backup could not write, or only in part.</summary>
public sealed record BackupFailure(string CampaignId, string CampaignName, Exception Error);

/// <summary>
/// The backup the app makes itself (D11). RavenDB's own periodic backup needs a licence the free one is not, so every day
/// the server writes each campaign as the same bundle "Export campaign" makes (with its images beside it, and the players'
/// journals, which an export leaves out), the players' vaults, the server's settings and the accounts, into <c>Backups/&lt;time&gt;/</c>:
/// <code>
/// backup.json                              when, what is in it and what is not
/// users.json                               accounts and their AI settings; never an API key
/// server-settings.json                     the admin's settings; they hold no secret
/// vaults/&lt;user&gt;/vault.json                 a player's vault characters, for the Vault page's import (vault-2.json, ... past its limit)
/// vaults/&lt;user&gt;/images/&lt;document&gt;/&lt;name&gt;.&lt;ext&gt;
/// campaigns/&lt;id&gt;/campaign.json            the campaign as its export has it
/// campaigns/&lt;id&gt;/journals.json
/// campaigns/&lt;id&gt;/book-drafts.json         the GM's edited book (drafts and chapters), which an export leaves out
/// campaigns/&lt;id&gt;/book-art.json            which slot of the book each of its pictures is for; the pictures are under images/
/// campaigns/&lt;id&gt;/book-themes.json
/// campaigns/&lt;id&gt;/world-chats.json         each GM's own world-builder chats
/// campaigns/&lt;id&gt;/character-requests.json  characters waiting for a GM to let them in
/// campaigns/&lt;id&gt;/images/&lt;document&gt;/&lt;name&gt;.&lt;ext&gt;
/// </code>
/// <see cref="BackupRestore"/> brings it back, from the About page or a new server's setup. A backup is written under a ".partial" name and renamed when complete, so a folder with the final name is whole. One campaign
/// that fails does not stop the others: what could be written is then kept under an ".incomplete" name, with the failures in its
/// backup.json. It counts neither as the last backup nor among those kept, so it never pushes out a whole one.
/// </summary>
public sealed class JsonBackups(RavenDbService db, ICampaignRepository campaigns, CampaignExportService export)
{
    public const string FolderFormat = "yyyy-MM-dd_HHmmss";
    private const string Partial = ".partial";
    private const string Incomplete = ".incomplete";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // Written into backup.json, for whoever has only the folder.
    private static readonly string[] Covers =
    [
        "campaigns: characters, sessions, encounters, lore, notes, places, maps, homebrew, wiki, templates, clocks and tables, prepared encounters, set-aside issues",
        "their pictures: covers, portraits, places, maps, homebrew, wiki and book pictures",
        "players' journals, book drafts, book themes, which slot each book picture is for, world-builder chats, waiting character requests",
        "players' vault characters",
        "accounts with their password hashes and AI settings, and the server's settings"
    ];

    private static readonly string[] NotCovered =
    [
        "AI keys (each account enters its own again) and the key ring they are encrypted with",
        "copies of the web files a book or theme stylesheet names (fetched again from their addresses)",
        "what the book's AI help has cost, and the admin log",
        "game systems and content packs added to this server (install them again; a campaign is read-only until its system is there)",
        "invite links (each restored campaign gets a new one)",
        "campaigns named under Skipped or Failed"
    ];

    private static readonly string[] Notes =
    [
        "To restore: put this folder in the server's Backups folder and open About, or the setup page of a server with no accounts yet.",
        "One campaign.json can also be merged in any campaign's Settings (without pictures), and a vault.json on its owner's Vault page."
    ];

    public async Task<BackupResult> WriteAsync(string root, DateTime utcNow, CancellationToken ct = default)
    {
        var name = utcNow.ToString(FolderFormat, CultureInfo.InvariantCulture);
        var final = Path.Combine(root, name);
        var working = final + Partial;
        if (Directory.Exists(working))
        {
            Directory.Delete(working, recursive: true);
        }

        Directory.CreateDirectory(working);
        int campaignCount = 0, imageCount = 0;
        var failures = new List<BackupFailure>();
        var skipped = new List<BackupSkip>();
        foreach (var campaign in await campaigns.GetAllAsync())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await WriteCampaignAsync(campaign, working, ct) is not { } images)
                {
                    var deleted = await campaigns.GetAsync(campaign.Id) == null;
                    skipped.Add(new BackupSkip(campaign.Id, campaign.Name, deleted
                        ? "It was deleted while the backup ran."
                        : "It has no owner who is a GM of it, so there is no one to export it for.") { Deleted = deleted });
                    continue;
                }

                imageCount += images;
                campaignCount++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                failures.Add(new BackupFailure(campaign.Id, campaign.Name, ex));
            }
        }

        var vaults = await WriteVaultsAsync(working, utcNow, failures, ct);
        imageCount += vaults.Images;
        if (await ServerSettingsAsync() is { } settings) await WriteJsonAsync(Path.Combine(working, "server-settings.json"), settings, ct);

        var users = await UsersAsync();
        await WriteJsonAsync(Path.Combine(working, "users.json"), users, ct);
        await WriteJsonAsync(Path.Combine(working, "backup.json"), new { WrittenAt = utcNow, Campaigns = campaignCount, Images = imageCount, Users = users.Count,
            VaultCharacters = vaults.Characters, Covers, NotCovered, Notes,
            Skipped = skipped,
            Failed = failures.Select(f => new { f.CampaignId, f.CampaignName, Error = f.Error.Message }) }, ct);

        if (failures.Count > 0)
        {
            final += Incomplete;
        }

        Directory.Move(working, final);
        return new BackupResult(final, campaignCount, imageCount, users.Count, failures, skipped);
    }

    /// <summary>Writes one campaign's folder; returns how many images it holds, or null when there is nothing to write.</summary>
    private async Task<int?> WriteCampaignAsync(CampaignDocument campaign, string working, CancellationToken ct)
    {
        var bundle = await export.ExportForBackupAsync(campaign);
        if (bundle == null)
        {
            return null;
        }

        var folder = Path.Combine(working, "campaigns", Safe(campaign.Id));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "campaign.json"), CampaignExportService.Serialize(bundle), ct);
        await WriteJsonAsync(Path.Combine(folder, "journals.json"), await JournalsAsync(campaign.Id), ct);
        await WriteJsonAsync(Path.Combine(folder, "book-drafts.json"), await BookDraftsAsync(campaign.Id), ct);
        await WriteBookAndRequestsAsync(campaign.Id, folder, ct);

        var owners = new[] { campaign.Id }
            .Concat(bundle.Actors.Select(a => a.Id))
            .Concat(bundle.Homebrew.Select(h => h.Id))
            .Concat(bundle.Regions.Select(r => r.Id))
            .Concat(bundle.Maps.Select(m => m.Id))
            .Concat(bundle.Wiki.Select(p => p.Id))
            // The GM's book pictures cost money to draw; the export leaves them out, the backup keeps them.
            .Append(BookArtDocument.IdFor(campaign.Id));
        var images = 0;
        foreach (var owner in owners.Where(id => !string.IsNullOrEmpty(id)))
        {
            images += await WriteImagesAsync(owner, Path.Combine(folder, "images", Safe(owner)), ct);
        }

        return images;
    }

    /// <summary>What a campaign holds that its export leaves out and no other file here has: the book's picture record and themes, the world-builder
    /// chats and the characters waiting to join.</summary>
    private async Task WriteBookAndRequestsAsync(string campaignId, string folder, CancellationToken ct)
    {
        using var session = db.Store.OpenAsyncSession();
        if (await session.LoadAsync<BookArtDocument>(BookArtDocument.IdFor(campaignId), ct) is { } art) await WriteJsonAsync(Path.Combine(folder, "book-art.json"), art, ct);

        // The documents holding a theme's web copies share its prefix; a theme's id ends in its key.
        var themes = (await session.Advanced.LoadStartingWithAsync<BookThemeDocument>(BookThemeDocument.PrefixFor(campaignId), pageSize: 1024, token: ct))
            .Where(t => BookThemeDocument.IsKey(t.Key)).ToList();
        await WriteJsonAsync(Path.Combine(folder, "book-themes.json"), themes, ct);

        var chats = await session.Query<WorldChatDocument, WorldChatsByOwnerIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(c => c.CampaignId == campaignId)
            .ToListAsync(ct);
        await WriteJsonAsync(Path.Combine(folder, "world-chats.json"), chats, ct);

        var requests = await session.Query<CharacterRequestDocument, CharacterRequestsByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(r => r.CampaignId == campaignId)
            .ToListAsync(ct);
        await WriteJsonAsync(Path.Combine(folder, "character-requests.json"), requests, ct);
    }

    /// <summary>Every player's vault, in the format the Vault page imports, in files no longer than one import takes. One that fails is named
    /// among <paramref name="failures"/> and does not stop the others.</summary>
    private async Task<(int Characters, int Images)> WriteVaultsAsync(string working, DateTime utcNow, List<BackupFailure> failures, CancellationToken ct)
    {
        int characterCount = 0, imageCount = 0;
        try
        {
            List<ActorDocument> all;
            using (var session = db.Store.OpenAsyncSession())
            {
                all = await session.Query<ActorDocument, ActorsByCampaignIndex>()
                    .Customize(x => x.WaitForNonStaleResults())
                    .Where(a => a.CampaignId == string.Empty)
                    .ToListAsync(ct);
            }

            foreach (var vault in all.Where(a => !string.IsNullOrEmpty(a.OwnerUserId)).GroupBy(a => a.OwnerUserId!, StringComparer.Ordinal))
            {
                try
                {
                    var folder = Path.Combine(working, "vaults", Safe(vault.Key));
                    Directory.CreateDirectory(folder);
                    var file = 0;
                    foreach (var characters in vault.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id, StringComparer.Ordinal).Chunk(PersonalExport.MaxImported))
                    {
                        file++;
                        await WriteJsonAsync(Path.Combine(folder, file == 1 ? "vault.json" : $"vault-{file}.json"),
                            new VaultBundle { ExportedAt = utcNow, Characters = characters.ToList() }, ct);
                        characterCount += characters.Length;
                        foreach (var character in characters) imageCount += await WriteImagesAsync(character.Id, Path.Combine(folder, "images", Safe(character.Id)), ct);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    failures.Add(new BackupFailure(string.Empty, "vault of " + vault.Key, ex));
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            failures.Add(new BackupFailure(string.Empty, "all vaults", ex));
        }

        return (characterCount, imageCount);
    }

    private async Task<ServerSettingsDocument?> ServerSettingsAsync()
    {
        using var session = db.Store.OpenAsyncSession();
        return await session.LoadAsync<ServerSettingsDocument>(ServerSettingsDocument.DocumentId);
    }

    /// <summary>When the newest complete backup under <paramref name="root"/> was written; null when there is none.</summary>
    public static DateTime? LastWrittenAt(string root) => Complete(root).Select(b => (DateTime?)b.At).FirstOrDefault();

    /// <summary>The campaigns the newest complete backup left out because they have no owner who is a GM of them, by name: they are in no backup until someone
    /// gives them one. Read from the backup itself, so it is known after a restart too.</summary>
    public static IReadOnlyList<string> LeftOut(string root)
    {
        if (Complete(root).Select(b => b.Path).FirstOrDefault() is not { } newest) return [];
        try
        {
            using var written = JsonDocument.Parse(File.ReadAllText(Path.Combine(newest, "backup.json")));
            return written.RootElement.TryGetProperty("Skipped", out var skipped) && skipped.ValueKind == JsonValueKind.Array
                ? skipped.EnumerateArray()
                    .Where(s => !(s.TryGetProperty("Deleted", out var deleted) && deleted.ValueKind == JsonValueKind.True))
                    .Select(s => s.TryGetProperty("CampaignName", out var name) ? name.GetString() : null).OfType<string>().ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Deletes all but the newest <paramref name="keep"/> complete backups, any left half-written, and any incomplete one older than the
    /// newest backup, complete or not; returns what it deleted. Only folders this class names are touched.</summary>
    public static IReadOnlyList<string> Prune(string root, int keep)
    {
        var complete = Complete(root).ToList();
        var doomed = complete.Skip(Math.Max(1, keep)).Select(b => b.Path).ToList();
        // A server that lost its data goes on writing backups with no campaign in them: they must not push out the last one that has any.
        if (complete.Take(Math.Max(1, keep)).All(b => !HasCampaigns(b.Path)) && doomed.Find(HasCampaigns) is { } last) doomed.Remove(last);
        if (Directory.Exists(root))
        {
            doomed.AddRange(Directory.GetDirectories(root, "*" + Partial).Where(p => ParseName(Path.GetFileName(p)[..^Partial.Length]) != null));
            var incomplete = Directory.GetDirectories(root, "*" + Incomplete)
                .Select(p => (Path: p, At: ParseName(Path.GetFileName(p)[..^Incomplete.Length])))
                .Where(b => b.At != null).ToList();
            var newest = incomplete.Select(b => b.At).Append(LastWrittenAt(root)).Max();
            doomed.AddRange(incomplete.Where(b => b.At < newest).Select(b => b.Path));
        }

        foreach (var path in doomed)
        {
            Directory.Delete(path, recursive: true);
        }

        return doomed;
    }

    private static bool HasCampaigns(string path) => Directory.Exists(Path.Combine(path, "campaigns"));

    /// <summary>The backups that can be restored from, newest first. An incomplete one holds what could be written.</summary>
    public static IReadOnlyList<BackupEntry> List(string root) =>
        Directory.Exists(root)
            ? Directory.GetDirectories(root).Select(p => Find(root, Path.GetFileName(p))?.Backup).OfType<BackupEntry>().OrderByDescending(b => b.At).ToList()
            : [];

    /// <summary>A backup by its folder's name; null for anything but a folder this class names, so never a path elsewhere.</summary>
    internal static (BackupEntry Backup, string Folder)? Find(string root, string name)
    {
        var whole = !name.EndsWith(Incomplete, StringComparison.Ordinal);
        var folder = Path.Combine(root, name);
        return ParseName(whole ? name : name[..^Incomplete.Length]) is { } at && File.Exists(Path.Combine(folder, "backup.json"))
            ? (new BackupEntry(name, at, whole), folder)
            : null;
    }

    /// <summary>Whether the database holds nothing a backup would keep: no account and no campaign.</summary>
    public async Task<bool> NothingToKeepAsync()
    {
        using var session = db.Store.OpenAsyncSession();
        return !await session.Query<UserDocument>().Customize(x => x.WaitForNonStaleResults()).AnyAsync()
            && !await session.Query<CampaignDocument>().Customize(x => x.WaitForNonStaleResults()).AnyAsync();
    }

    private static IEnumerable<(string Path, DateTime At)> Complete(string root) =>
        !Directory.Exists(root)
            ? Enumerable.Empty<(string, DateTime)>()
            : Directory.GetDirectories(root)
                .Select(p => (Path: p, At: ParseName(System.IO.Path.GetFileName(p))))
                .Where(b => b.At != null && File.Exists(System.IO.Path.Combine(b.Path, "backup.json")))
                .Select(b => (b.Path, b.At!.Value))
                .OrderByDescending(b => b.Value);

    private static DateTime? ParseName(string name) =>
        DateTime.TryParseExact(name, FolderFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    private Task<int> WriteImagesAsync(string documentId, string folder, CancellationToken ct) =>
        AttachmentReader.ForEachAsync(db.Store, documentId, async (name, contentType, content) =>
        {
            Directory.CreateDirectory(folder);
            await using var file = File.Create(Path.Combine(folder, Safe(name) + Extension(contentType)));
            await content.CopyToAsync(file, ct);
        }, ct: ct);

    /// <summary>The GM's book drafts: hand-written work, so the backup keeps it, drafts and their chapters as stored.</summary>
    private async Task<object> BookDraftsAsync(string campaignId)
    {
        using var session = db.Store.OpenAsyncSession();
        var drafts = new List<BookDraftDocument>();
        var chapters = new List<BookDraftChapter>();
        foreach (var edition in new[] { BookDraftDocument.Party, BookDraftDocument.Dm })
        {
            foreach (var language in BookDraftDocument.Languages)
            {
                var id = BookDraftDocument.IdFor(campaignId, edition, language);
                if (await session.LoadAsync<BookDraftDocument>(id) is not { } draft) continue;
                drafts.Add(draft);
                chapters.AddRange(await session.Advanced.LoadStartingWithAsync<BookDraftChapter>(id + "/chapters/", pageSize: 1024));
            }
        }

        return new { Drafts = drafts, Chapters = chapters };
    }

    private async Task<List<JournalEntryDocument>> JournalsAsync(string campaignId)
    {
        using var session = db.Store.OpenAsyncSession();
        return await session.Query<JournalEntryDocument>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(j => j.CampaignId == campaignId)
            .ToListAsync();
    }

    /// <summary>Every account, with its AI settings but never a key: a key is encrypted for this server, and a backup is a file
    /// someone may copy elsewhere. Password hashes stay, or no one could sign in to a restored server.</summary>
    private async Task<List<UserDocument>> UsersAsync()
    {
        using var session = db.Store.OpenAsyncSession();
        var users = await session.Query<UserDocument>().Customize(x => x.WaitForNonStaleResults()).ToListAsync();
        session.Advanced.Clear();
        foreach (var user in users) user.PasswordReset = null;
        foreach (var provider in users.SelectMany(u => u.AiProviders.Concat(u.ImageProviders)))
        {
            provider.ProtectedApiKey = string.Empty;
        }

        return users;
    }

    private static Task WriteJsonAsync<T>(string path, T value, CancellationToken ct) =>
        File.WriteAllTextAsync(path, JsonSerializer.Serialize(value, JsonOptions), ct);

    internal static string Safe(string value) => string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/webp"] = ".webp",
        ["image/gif"] = ".gif",
        ["image/avif"] = ".avif"
    };

    private static string Extension(string contentType) => Extensions.GetValueOrDefault(contentType, ".bin");

    internal static string ContentType(string extension) =>
        Extensions.FirstOrDefault(e => string.Equals(e.Value, extension, StringComparison.OrdinalIgnoreCase)).Key ?? "application/octet-stream";
}
