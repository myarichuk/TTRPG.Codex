using System.Text.Json;
using System.Text.Json.Nodes;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Restoring a backup. The proof is a round trip: a full server is backed up, restored into an empty database and backed up again, and the two
/// backups must hold the same files with the same content. The rest is what a restore must never do: change or overwrite anything stored.</summary>
[Collection("RavenDb")]
[Trait("Category", "Slow")]
public class BackupRestoreTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbFixture _fixture;
    private readonly List<Server> _servers = new();

    public BackupRestoreTests(RavenDbFixture fixture) => _fixture = fixture;

    public void Dispose() => _servers.ForEach(s => s.Dispose());

    /// <summary>A database of its own with a backups folder, as one installation of the app has.</summary>
    private sealed class Server : IDisposable
    {
        public readonly RavenDbService Db;
        public readonly CampaignRepository Campaigns;
        public readonly RavenUserRepository Users;
        public readonly RavenServerSettingsStore Settings;
        public readonly JsonBackups Backups;
        public readonly BackupRestore Restore;
        public readonly RegionRepository Regions;
        public readonly RavenMapRepository Maps;
        public readonly string Root = Path.Combine(Path.GetTempPath(), "codex-restore-" + Guid.NewGuid().ToString("N")[..8]);

        public Server(RavenDbFixture fixture)
        {
            Db = fixture.Open("BackupRestore_" + Guid.NewGuid());
            var (actors, sessions, encounters, facts) = (new ActorRepository(Db), new RavenSessionRepository(Db), new RavenEncounterRepository(Db), new FactRepository(Db));
            var (notes, homebrew) = (new RavenNoteRepository(Db), new RavenHomebrewRepository(Db));
            (Regions, Maps, Users, Settings) = (new RegionRepository(Db), new RavenMapRepository(Db), new RavenUserRepository(Db), new RavenServerSettingsStore(Db));
            Campaigns = new CampaignRepository(Db, new NoOpSystemCatalog(), actors, sessions, notes, Regions, facts, homebrew, encounters);
            var export = new CampaignExportService(Campaigns, actors, sessions, encounters, facts, notes, Regions, homebrew, new RavenWikiRepository(Db), new RavenTemplateRepository(Db),
                new RavenCampaignObjectsRepository(Db), new RavenConsistencyDismissalRepository(Db), new RavenPreparedEncounterRepository(Db), Maps);
            Backups = new JsonBackups(Db, Campaigns, export);
            Restore = new BackupRestore(Db, Campaigns, Users, Settings);
        }

        public async Task StoreAsync(object document, string id, params string[] pictures)
        {
            using var session = Db.Store.OpenAsyncSession();
            await session.StoreAsync(document, id);
            foreach (var name in pictures) session.Advanced.Attachments.Store(id, name, new MemoryStream(Picture(name)), "image/webp");
            await session.SaveChangesAsync();
        }

        public async Task<T?> LoadAsync<T>(string id)
        {
            using var session = Db.Store.OpenAsyncSession();
            return await session.LoadAsync<T>(id);
        }

        public async Task<string?> PictureAsync(string id, string name)
        {
            using var session = Db.Store.OpenAsyncSession();
            using var found = await session.Advanced.Attachments.GetAsync(id, name);
            if (found == null) return null;
            using var reader = new StreamReader(found.Stream);
            return found.Details.ContentType + " " + await reader.ReadToEndAsync();
        }

        public async Task<string> BackUpAsync(DateTime? at = null) => Path.GetFileName((await Backups.WriteAsync(Root, at ?? new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc))).Folder);

        public async Task<(RestorePlan Plan, RestoreResult Result)> RestoreMissingAsync(string root, string name)
        {
            var plan = (await Restore.PlanAsync(root, name))!;
            return (plan, (await Restore.RestoreAsync(root, name, plan.Missing(), null, n => n + " (copy)"))!);
        }

        public void Dispose()
        {
            Db.Dispose();
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }

    private Server NewServer()
    {
        var server = new Server(_fixture);
        _servers.Add(server);
        return server;
    }

    private static byte[] Picture(string name) => System.Text.Encoding.UTF8.GetBytes("picture of " + name);

    private const string OddSlot = "book-party-cast.the odd:one-1a2b3c4d";

    /// <summary>A server with one of everything a backup keeps; returns the campaign's id.</summary>
    private static async Task<string> FillAsync(Server on)
    {
        string Id() => Guid.NewGuid().ToString();
        var (camp, hero, session, place, region, map, page, brew, chat) = (Id(), Id(), Id(), Id(), Id(), Id(), Id(), Id(), Id());
        await on.Settings.UpdateAsync(s => { s.SetupDone = true; s.FetchSites = ["fonts.kept.example"]; s.StorageLimitMb = 300; });
        var provider = new AiProviderConfig { Id = "mine", Name = "Mine", ProtectedApiKey = "SECRET", InputPricePerMTok = 1.25m };
        await on.Users.CreateUserAsync(new UserDocument { Id = "gm-id", Username = "Dana", PasswordHash = "gm-hash", Roles = ["Player", "GameMaster", "ServerAdmin"], AiProviders = [provider] });
        await on.Users.CreateUserAsync(new UserDocument { Id = "pl-id", Username = "Robin", PasswordHash = "pl-hash", Roles = ["Player"], Culture = "he" });

        await on.StoreAsync(new CampaignDocument
        {
            Id = camp, OwnerId = "gm-id", Name = "The \"Long\" Vale & более", SystemId = "srd5e", CurrentSessionId = session, HasCover = true, CoverVersion = 4,
            PackArt = { ["spell/fire-bolt"] = 2 }, WorldState = { ["day"] = 12L, ["moon"] = "full", ["rate"] = 1.5 },
            Members = { new CampaignMember { UserId = "gm-id", Role = CampaignRole.DM }, new CampaignMember { UserId = "pl-id" } }
        }, camp, "cover", "art-spell--fire-bolt");
        await on.StoreAsync(new ActorDocument
        {
            Id = hero, CampaignId = camp, OwnerUserId = "pl-id", Name = "Ash", Kind = ActorKind.PlayerCharacter, HasPortrait = true, PortraitVersion = 2, DmNotes = "secretly a duke",
            Sheet = { ["level"] = 3L, ["feats"] = new List<object> { "alert", new Dictionary<string, object> { ["id"] = "lucky", ["uses"] = 2L } }, ["weight"] = 70.5 }
        }, hero, "portrait");
        await on.StoreAsync(new SessionDocument
        {
            Id = session, CampaignId = camp, RollLog = { new RollLogEntry { Replay = new RollReplay { RollKey = "attack", Inputs = { ["bonus"] = 4L, ["note"] = "high ground" } } } }
        }, session);
        var encounter = Id();
        await on.StoreAsync(new EncounterDocument { Id = encounter, CampaignId = camp, SessionId = session, Round = 3, ActiveEffects = { ["fog"] = new Dictionary<string, object> { ["rounds"] = 2L } } }, encounter);
        var fact = Id();
        await on.StoreAsync(new FactDocument { Id = fact, CampaignId = camp, Metadata = { ["weight"] = 2L } }, fact);
        var note = Id();
        await on.StoreAsync(new NoteDocument { Id = note, CampaignId = camp }, note);
        await on.StoreAsync(new RegionDocument
        {
            Id = region, CampaignId = camp, Name = "The Vale", Locations = { new LocationDocument { Id = place, Name = "Tower", HasArt = true, ArtVersion = 1, Metadata = { ["blueprintId"] = "tower" } } }
        }, region, "location-" + place);
        await on.StoreAsync(new MapDocument
        {
            Id = map, CampaignId = camp, RegionId = region, Name = "Vale at war", Current = true, Image = new MapImage { Width = 8, Height = 6, ContentType = "image/webp", Version = 1 },
            Markers = { new MapMarker { Id = "m1", LocationId = place, Points = { new MapPoint(1, 2.5) } } }
        }, map, "map");
        await on.StoreAsync(new HomebrewEntryDocument { Id = brew, CampaignId = camp, Name = "Ash blade", HasArt = true, ArtVersion = 1, Properties = { ["cost"] = 5L } }, brew, "art");
        await on.StoreAsync(new WikiPageDocument { Id = page, CampaignId = camp, HasArt = true, ArtVersion = 1 }, page, "art");
        await on.StoreAsync(new CampaignTemplatesDocument { Id = CampaignTemplatesDocument.IdFor(camp), CampaignId = camp }, CampaignTemplatesDocument.IdFor(camp));
        await on.StoreAsync(new CampaignObjectsDocument
        {
            Id = CampaignObjectsDocument.IdFor(camp), CampaignId = camp,
            State = { ["clocks"] = new List<object> { new Dictionary<string, object> { ["name"] = "The siege", ["filled"] = 3L } } }
        }, CampaignObjectsDocument.IdFor(camp));
        await on.StoreAsync(new ConsistencyDismissalsDocument { Id = ConsistencyDismissalsDocument.IdFor(camp), CampaignId = camp }, ConsistencyDismissalsDocument.IdFor(camp));
        await on.StoreAsync(new EntryChangesDocument
        {
            Id = EntryChangesDocument.IdFor(camp), CampaignId = camp,
            Entries = { new ChangedEntry { Type = "monster", EntryId = "goblin-warrior", Name = "Goblin Warrior", Changes = { new EntryChange { Field = "hitPoints", Was = "10", Now = "15", By = "gm-id" } } } }
        }, EntryChangesDocument.IdFor(camp));
        var plan = Id();
        await on.StoreAsync(new PreparedEncounterDocument { Id = plan, CampaignId = camp, Name = "Ambush", RegionId = region, FromChatId = chat }, plan);
        var entry = Id();
        await on.StoreAsync(new JournalEntryDocument { Id = entry, CampaignId = camp, OwnerUserId = "pl-id", SessionId = session, Title = "Dear diary", Body = $"[[actor:{hero}|Ash]] lies" }, entry);
        await on.StoreAsync(new WorldChatDocument
        {
            Id = chat, CampaignId = camp, OwnerUserId = "gm-id", Title = "About the vale", History = { new WorldChatMessage { Role = "user", Text = "More towers" } }
        }, chat);
        var draft = BookDraftDocument.IdFor(camp, BookDraftDocument.Party, "he");
        await on.StoreAsync(new BookDraftDocument { Id = draft, CampaignId = camp, Language = "he", Chapters = ["cast"], CreatedBy = "gm-id", Css = ".x{}" }, draft);
        await on.StoreAsync(new BookDraftChapter { Id = draft + "/chapters/cast" }, draft + "/chapters/cast");
        await on.StoreAsync(new BookArtDocument
        {
            Id = BookArtDocument.IdFor(camp), CampaignId = camp, Pictures = { new BookArtPicture { Slot = "cast.the odd:one", Attachment = OddSlot } }, Kept = { new BookArtPicture { Attachment = "book-party-old" } }
        }, BookArtDocument.IdFor(camp), OddSlot, "book-party-old");
        var theme = BookThemeDocument.IdFor(camp, new string('a', 32));
        await on.StoreAsync(new BookThemeDocument { Id = theme, CampaignId = camp, Name = "Parchment" }, theme);
        var vaulted = Id();
        await on.StoreAsync(new ActorDocument
        {
            Id = vaulted, OwnerUserId = "pl-id", SystemId = "srd5e", Name = "Vault hero", HasPortrait = true, Sheet = { ["level"] = 9L },
            Carried = { new CarriedEntry { Type = "feat", EntryId = "own", Name = "Own", Properties = { ["uses"] = 1L } } }
        }, vaulted, "portrait");
        var ask = Id();
        await on.StoreAsync(new CharacterRequestDocument { Id = ask, CampaignId = camp, UserId = "pl-id", VaultActorId = vaulted, Name = "May I", Sheet = { ["level"] = 9L } }, ask);
        return camp;
    }

    /// <summary>Every file of a backup and what is in it, less the time it was written and the two things a restore changes on purpose: the sign-in stamp
    /// (ends old sessions) and nothing else.</summary>
    private static SortedDictionary<string, string> Contents(string folder)
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            var text = File.ReadAllText(file);
            if (name.EndsWith(".json", StringComparison.Ordinal))
            {
                var json = JsonNode.Parse(text)!;
                if (json is JsonObject o) foreach (var key in new[] { "WrittenAt", "ExportedAt", "UpdatedAt" }.Where(o.ContainsKey)) o.Remove(key);
                if (name == "users.json") foreach (var user in json.AsArray()) user!.AsObject().Remove("SignInStamp");
                text = json is JsonArray list ? string.Join("\n", list.Select(i => i!.ToJsonString()).Order(StringComparer.Ordinal)) : json.ToJsonString();
            }

            all[name] = text;
        }

        return all;
    }

    [Fact]
    public async Task ABackupRestoredIntoAnEmptyServer_BacksUpTheSame()
    {
        var (old, fresh) = (NewServer(), NewServer());
        await FillAsync(old);
        var name = await old.BackUpAsync();

        var (plan, result) = await fresh.RestoreMissingAsync(old.Root, name);

        Assert.True(plan is { HasAdmin: true, Settings: true });
        Assert.Empty(result.Failures);
        Assert.Equal((1, 2, 1), (result.Campaigns, result.Accounts, result.VaultCharacters));
        var again = await fresh.BackUpAsync();
        var (before, after) = (Contents(Path.Combine(old.Root, name)), Contents(Path.Combine(fresh.Root, again)));
        Assert.Equal(before.Keys, after.Keys);
        Assert.All(before, f => Assert.Equal(f.Value, after[f.Key]));
        Assert.Equal(10, before.Keys.Count(k => k.Contains("/images/", StringComparison.Ordinal)));
        Assert.Equal(10, result.Images);
    }

    [Fact]
    public async Task AFetchSiteTheAdminRemoved_StaysRemoved_AfterARestart()
    {
        var server = NewServer();
        await server.Settings.UpdateAsync(s => s.FetchSites = ["fonts.kept.example"]);
        Assert.Equal(["fonts.kept.example"], (await new RavenServerSettingsStore(server.Db).GetAsync()).FetchSites);
    }

    [Fact]
    public async Task WhatABackupDoesNotShow_ComesBackToo()
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        await fresh.RestoreMissingAsync(old.Root, await old.BackUpAsync());

        // The picture's own name, not the file's, and its type.
        Assert.Equal("image/webp picture of " + OddSlot, await fresh.PictureAsync(BookArtDocument.IdFor(camp), OddSlot));
        // Values in open maps are plain ones: a clock ticks on.
        var clock = Assert.IsAssignableFrom<System.Collections.IEnumerable>((await fresh.LoadAsync<CampaignObjectsDocument>(CampaignObjectsDocument.IdFor(camp)))!.State["clocks"]);
        Assert.Contains("The siege", Newtonsoft.Json.JsonConvert.SerializeObject(clock));
        Assert.NotEmpty((await fresh.Campaigns.GetAsync(camp))!.InviteCode);
        // The names are taken, the admin seat too, and the key is gone.
        Assert.False(await fresh.Users.TryReserveUsernameAsync("robin", "someone-else"));
        Assert.False(await fresh.Users.TryClaimFirstAdminAsync("someone-else"));
        var gm = (await fresh.Users.GetUserByIdAsync("gm-id"))!;
        Assert.Equal(("gm-hash", string.Empty), (gm.PasswordHash, gm.AiProviders[0].ProtectedApiKey));
        Assert.NotNull(gm.SignInStamp);
    }

    [Fact]
    public async Task ACampaignStillThere_ComesBackAsACopy_AndNothingStoredChanges()
    {
        var server = NewServer();
        var camp = await FillAsync(server);
        var name = await server.BackUpAsync();
        await server.Campaigns.UpdateAsync(camp, c => c.Tagline = "Newer than the backup");
        await server.Users.UpdateUserAsync("pl-id", u => u.PasswordHash = "newer");
        var before = Contents(Path.Combine(server.Root, await server.BackUpAsync(new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc))));

        var plan = (await server.Restore.PlanAsync(server.Root, name))!;
        Assert.Equal(0, plan.Missing().Count);
        Assert.False(plan.Settings);
        var all = plan.Missing() with { Campaigns = plan.Campaigns.Select(c => c.Folder).ToHashSet() };
        var result = (await server.Restore.RestoreAsync(server.Root, name, all, "gm-id", n => n + " (copy)"))!;

        Assert.Empty(result.Failures);
        var after = Path.Combine(server.Root, await server.BackUpAsync(new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc)));
        var now = Contents(after);
        Assert.All(before.Where(f => f.Key != "backup.json"), f => Assert.Equal(f.Value, now[f.Key]));

        // The copy is whole, and holds none of the original's ids.
        var copy = (await server.Campaigns.GetAllAsync()).Single(c => c.Id != camp);
        Assert.EndsWith("(copy)", copy.Name);
        var (first, second) = (Path.Combine(after, "campaigns", camp), Path.Combine(after, "campaigns", copy.Id));
        Assert.Equal(Directory.GetFiles(first, "*", SearchOption.AllDirectories).Length, Directory.GetFiles(second, "*", SearchOption.AllDirectories).Length);
        var ids = CampaignExportService.IdsIn(CampaignExportService.Deserialize(await File.ReadAllTextAsync(Path.Combine(first, "campaign.json")))!).ToList();
        foreach (var file in Directory.GetFiles(second, "*.json"))
        {
            var text = await File.ReadAllTextAsync(file);
            Assert.All(ids, id => Assert.DoesNotContain(id, text));
        }

        // The journal's mention and the plan's chat follow to the copy's own.
        var journal = JsonSerializer.Deserialize<List<JournalEntryDocument>>(await File.ReadAllTextAsync(Path.Combine(second, "journals.json")))!.Single();
        var bundle = CampaignExportService.Deserialize(await File.ReadAllTextAsync(Path.Combine(second, "campaign.json")))!;
        Assert.Contains(bundle.Actors.Single().Id, journal.Body);
        Assert.Contains(bundle.PreparedEncounters.Single().FromChatId!, await File.ReadAllTextAsync(Path.Combine(second, "world-chats.json")));
    }

    [Fact]
    public async Task AnAccountWithTheSameName_ConfirmedAsTheSamePerson_GetsWhatWasItsOwn()
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        var name = await old.BackUpAsync();
        // A new computer: the admin signed up again before restoring.
        await fresh.Users.TryReserveUsernameAsync("dana", "new-dana");
        await fresh.Users.CreateUserAsync(new UserDocument { Id = "new-dana", Username = "dana", PasswordHash = "new", Roles = ["Player", "GameMaster", "ServerAdmin"] });

        var plan = (await fresh.Restore.PlanAsync(old.Root, name))!;
        var same = Assert.Single(plan.SameName);
        Assert.Equal(("gm-id", "new-dana", "dana"), (same.Id, same.HereId, same.Username));
        var choice = plan.Missing() with { SamePeople = new Dictionary<string, string> { [same.Id] = same.HereId } };
        var result = (await fresh.Restore.RestoreAsync(old.Root, name, choice, null, n => n))!;

        Assert.Equal("Robin", Assert.Single(plan.Accounts).Username);
        Assert.Empty(result.Failures);
        var campaign = (await fresh.Campaigns.GetAsync(camp))!;
        Assert.Equal("new-dana", campaign.OwnerId);
        Assert.Equal(["new-dana", "pl-id"], campaign.Members.Select(m => m.UserId));
        Assert.Equal("new", (await fresh.Users.GetUserByIdAsync("new-dana"))!.PasswordHash);
        Assert.Null(await fresh.Users.GetUserByIdAsync("gm-id"));
    }

    /// <summary>Someone else may have taken the name: without the admin's word, or with a word about another account, nothing of the backup's person is theirs.</summary>
    [Theory]
    [InlineData(null, "new-robin")]
    [InlineData("an-earlier-robin", "new-robin")]
    [InlineData("new-robin", "robin-again")]
    public async Task AnAccountWithTheSameName_NotConfirmed_GetsNothing(string? confirmed, string hereId)
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        var name = await old.BackUpAsync();
        await fresh.Users.CreateUserAsync(new UserDocument { Id = hereId, Username = "robin", Roles = ["Player"] });
        await fresh.Users.CreateUserAsync(new UserDocument { Id = "boss", Username = "Boss", Roles = ["ServerAdmin"] });

        var plan = (await fresh.Restore.PlanAsync(old.Root, name))!;
        Assert.Empty(plan.Missing().SamePeople);
        var choice = confirmed == null ? plan.Missing() : plan.Missing() with { SamePeople = new Dictionary<string, string> { ["pl-id"] = confirmed } };
        var result = (await fresh.Restore.RestoreAsync(old.Root, name, choice, "boss", n => n))!;

        Assert.Empty(result.Failures);
        Assert.Equal((1, 0), (result.Campaigns, result.VaultCharacters));
        // The journal is kept, under the id nobody here has; no document of the backup names the account here.
        var after = Path.Combine(fresh.Root, await fresh.BackUpAsync(), "campaigns", camp);
        Assert.Contains("pl-id", await File.ReadAllTextAsync(Path.Combine(after, "journals.json")));
        Assert.All(Directory.GetFiles(after, "*.json", SearchOption.AllDirectories), f => Assert.DoesNotContain(hereId, File.ReadAllText(f)));
        Assert.DoesNotContain((await fresh.Campaigns.GetAsync(camp))!.Members, m => m.UserId == hereId);
    }

    [Fact]
    public async Task ARestoreCutShort_GoesOnWhereItStopped_AndLeavesWhatIsThere()
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        var name = await old.BackUpAsync();
        var hero = CampaignExportService.Deserialize(await File.ReadAllTextAsync(Path.Combine(old.Root, name, "campaigns", camp, "campaign.json")))!.Actors.Single();
        await fresh.StoreAsync(new ActorDocument { Id = hero.Id, CampaignId = camp, Name = "Already back" }, hero.Id);

        var (_, result) = await fresh.RestoreMissingAsync(old.Root, name);

        Assert.Empty(result.Failures);
        Assert.NotNull(await fresh.Campaigns.GetAsync(camp));
        Assert.Equal("Already back", (await fresh.LoadAsync<ActorDocument>(hero.Id))!.Name);
        Assert.Equal("image/webp picture of portrait", await fresh.PictureAsync(hero.Id, "portrait"));
    }

    [Fact]
    public async Task AnIdAnotherCampaignHas_IsLeftToIt()
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        var name = await old.BackUpAsync();
        var hero = CampaignExportService.Deserialize(await File.ReadAllTextAsync(Path.Combine(old.Root, name, "campaigns", camp, "campaign.json")))!.Actors.Single();
        await fresh.StoreAsync(new ActorDocument { Id = hero.Id, CampaignId = "another", Name = "Theirs" }, hero.Id);

        var (_, result) = await fresh.RestoreMissingAsync(old.Root, name);

        Assert.Empty(result.Failures);
        Assert.Equal("Theirs", (await fresh.LoadAsync<ActorDocument>(hero.Id))!.Name);
        Assert.NotEqual(camp, Assert.Single(await fresh.Campaigns.GetAllAsync()).Id);
    }

    [Fact]
    public async Task ACampaignWhoseOwnerIsGone_GoesToTheAdmin_AndADamagedFileStopsNothingElse()
    {
        var (old, fresh) = (NewServer(), NewServer());
        var camp = await FillAsync(old);
        await old.StoreAsync(new CampaignDocument { Id = "broken", OwnerId = "gm-id", Name = "Broken", SystemId = "srd5e", Members = { new CampaignMember { UserId = "gm-id", Role = CampaignRole.DM } } }, "broken");
        var name = await old.BackUpAsync();
        await File.WriteAllTextAsync(Path.Combine(old.Root, name, "campaigns", "broken", "campaign.json"), "{ not json");
        await fresh.Users.CreateUserAsync(new UserDocument { Id = "boss", Username = "Boss", Roles = ["ServerAdmin"] });

        var plan = (await fresh.Restore.PlanAsync(old.Root, name))!;
        Assert.StartsWith("broken:", Assert.Single(plan.Unreadable));
        var only = new RestoreChoice(new HashSet<string> { camp, "broken" }, new HashSet<string>(), new HashSet<string>());
        var result = (await fresh.Restore.RestoreAsync(old.Root, name, only, "boss", n => n))!;

        Assert.StartsWith("broken:", Assert.Single(result.Failures));
        Assert.Equal((1, 0), (result.Campaigns, result.Accounts));
        var campaign = (await fresh.Campaigns.GetAsync(camp))!;
        Assert.Equal("boss", campaign.OwnerId);
        Assert.Contains(campaign.Members, m => m is { UserId: "boss", Role: CampaignRole.DM });
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../2026-12-23_080000")]
    [InlineData("2026-12-23_080000.partial")]
    [InlineData("")]
    public async Task OnlyABackupsOwnFolder_IsRead(string name)
    {
        var server = NewServer();
        await FillAsync(server);
        var real = await server.BackUpAsync();
        Assert.Equal(real, Assert.Single(JsonBackups.List(server.Root)).Name);
        Directory.CreateDirectory(Path.Combine(server.Root, "inner"));
        Assert.Null(await server.Restore.PlanAsync(Path.Combine(server.Root, "inner"), name));
    }

    [Fact]
    public async Task AnEmptyServer_WritesNoBackup_AndEmptyBackupsNeverPushOutTheLastRealOne()
    {
        var server = NewServer();
        var service = new BackupService(server.Backups, new BackupStatus { Folder = server.Root }, NullLogger<BackupService>.Instance);
        Assert.False(await service.RunIfDueAsync(DateTime.UtcNow));
        Assert.Empty(JsonBackups.List(server.Root));

        void Write(string name, bool campaigns)
        {
            Directory.CreateDirectory(Path.Combine(server.Root, name));
            File.WriteAllText(Path.Combine(server.Root, name, "backup.json"), "{}");
            if (campaigns) Directory.CreateDirectory(Path.Combine(server.Root, name, "campaigns"));
        }

        Write("2026-12-01_030000", true);
        Write("2026-12-02_030000", true);
        foreach (var day in new[] { 3, 4, 5 }) Write($"2026-12-0{day}_030000", false);
        JsonBackups.Prune(server.Root, keep: 2);
        Assert.Equal(["2026-12-05_030000", "2026-12-04_030000", "2026-12-02_030000"], JsonBackups.List(server.Root).Select(b => b.Name));
    }
}
