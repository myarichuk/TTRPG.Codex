using System.Diagnostics;
using Codex.Core;
using Codex.LongCampaign;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Raven.Client.Documents.BulkInsert;
using Raven.Client.Documents.Operations;
using SkiaSharp;

// Usage: dotnet run -c Release --project tools/Codex.LongCampaign -- <new data folder> [sessions, default 100]
//
// Writes the database of a server on which one campaign has been played for two years (a hundred evenings), to measure the app
// with. Everything grows with the number of sessions, so 10 gives the same campaign young. The same arguments always write the same
// campaign. Start the app on it with Codex__DataDirectory=<the folder>; the accounts are gm and player1 to player5, the password is below.
// It writes documents straight into the store, not through the app, so it also builds against an older release (to make an old save).

const string Password = "Long-Campaign-1";
const string CampaignId = "long-campaign";

if (args.Length == 0 || (args.Length > 1 && (!int.TryParse(args[1], out var asked) || asked < 1)))
{
    Console.Error.WriteLine("usage: <new data folder> [sessions, default 100]");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
{
    Console.Error.WriteLine($"{folder} is not empty; this tool only writes a new database.");
    return 2;
}

var sessions = args.Length > 1 ? int.Parse(args[1]) : 100;
var clock = Stopwatch.StartNew();

var components = new ComponentRegistry();
var registry = new ContentRegistry();
var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, components, new YamlContentPackLoader(registry));
await loader.LoadAndInitializeAsync(Path.Combine(RepositoryRoot(), "content", "systems", "srd5e"));
var system = loader.GetDefinition("srd5e")!;
var creatures = registry.GetActorsBySystem("srd5e").OrderBy(a => a.Id, StringComparer.Ordinal).ToList();

Directory.CreateDirectory(folder);
using var db = new RavenDbService(folder);
var store = db.Store;
var write = new Prose(20260101);
var start = DateTime.UtcNow.Date.AddDays(-7 * sessions).AddHours(18);

// ---- accounts and the campaign ----
var users = new[] { "gm", "player1", "player2", "player3", "player4", "player5" };
var userRepository = new RavenUserRepository(db);
foreach (var name in users)
{
    var user = new UserDocument { Id = $"user-{name}", Username = name, Roles = name == "gm" ? [UserRoles.ServerAdmin, UserRoles.GameMaster] : [UserRoles.Player] };
    user.PasswordHash = new PasswordHasher<UserDocument>().HashPassword(user, Password);
    await userRepository.TryReserveUsernameAsync(name, user.Id);
    await userRepository.CreateUserAsync(user);
}

var players = users[1..].Select(n => $"user-{n}").ToArray();
var sessionIds = Enumerable.Range(1, sessions).Select(i => $"session-{i:D4}").ToArray();
using (var session = store.OpenAsyncSession())
{
    await session.StoreAsync(new ServerSettingsDocument { SetupDone = true, SignUp = SignUpRule.Open, CampaignCreation = CampaignCreationRule.Anyone });
    await session.StoreAsync(new CampaignDocument
    {
        Id = CampaignId, OwnerId = "user-gm", Name = "The Long Road to Greyharbour", SystemId = "srd5e", Tagline = "Two years at the same table.",
        Description = write.Text(4), InviteCode = "long-campaign-invite-code-1234567890", CurrentSessionId = sessionIds[^1], CreatedAt = start,
        Members = players.Select(p => new CampaignMember { UserId = p, Role = CampaignRole.Player }).Prepend(new CampaignMember { UserId = "user-gm", Role = CampaignRole.DM }).ToList()
    });
    await session.SaveChangesAsync();
}

// ---- places: a region every five sessions, thirty places in each ----
var regions = new List<RegionDocument>();
for (var r = 0; r < Math.Max(1, sessions / 5); r++)
{
    var region = new RegionDocument { Id = $"region-{r:D3}", CampaignId = CampaignId, Name = write.Name(), Kind = (RegionKind)(r % 5) };
    for (var p = 0; p < 30; p++)
    {
        region.Locations.Add(new LocationDocument
        {
            Id = $"place-{r:D3}-{p:D2}", Name = write.Name(), Description = write.Text(1), Kind = p < 6 ? PlaceKind.Settlement : p < 18 ? PlaceKind.Site : PlaceKind.Room,
            ParentId = p < 6 ? null : $"place-{r:D3}-{(p < 18 ? p % 6 : 6 + p % 12):D2}",
            Visibility = p % 3 == 0 ? ActorVisibility.Hidden : ActorVisibility.Known, HasArt = p < 4, ArtVersion = p < 4 ? 1 : 0
        });
    }

    regions.Add(region);
}

var places = regions.SelectMany(r => r.Locations).ToList();

// ---- the cast: five characters, two and a half named people and four creatures a session, most of the creatures long dead ----
var actors = new List<ActorDocument>();
var party = new List<ActorDocument>();
var classes = new[] { "fighter", "rogue", "cleric", "wizard", "ranger" };
for (var i = 0; i < players.Length; i++)
{
    var pc = Actor($"pc-{i}", ActorKind.PlayerCharacter, write.Name(), ActorVisibility.Known, start);
    pc.OwnerUserId = players[i];
    pc.Biography = write.Text(6);
    pc.HasPortrait = true;
    foreach (var (key, value) in new Dictionary<string, object>
             {
                 ["class"] = classes[i], ["species"] = "human", ["background"] = "soldier", ["level"] = 12L, ["armorClass"] = 17L, ["speed"] = 30L,
                 ["str"] = 14L, ["dex"] = 14L, ["con"] = 14L, ["int"] = 12L, ["wis"] = 12L, ["cha"] = 10L, ["HP"] = 80L, ["HP_Max"] = 95L
             }) pc.Sheet[key] = value;
    ActorSheetSync.ApplySheetToState(pc, system, components);
    party.Add(pc);
}

actors.AddRange(party);
var npcs = new List<ActorDocument>();
for (var i = 0; i < sessions * 5 / 2; i++)
{
    var npc = Actor($"npc-{i:D4}", ActorKind.NonPlayerCharacter, write.Name(), (ActorVisibility)(i % 3), When(i, sessions * 5 / 2));
    npc.Biography = write.Text(2, Mention) + "\n\n:::dm\n" + write.Text(1) + "\n:::";
    npc.DmNotes = write.Text(1, Mention);
    npc.PublicName = "A stranger in " + write.Word();
    npc.PublicDescription = write.Text(1);
    npc.HasPortrait = i % 4 == 0;
    if (i % 2 == 0) FromBlock(npc, creatures[i % creatures.Count]);
    npcs.Add(npc);
}

actors.AddRange(npcs);
for (var i = 0; i < sessions * 4; i++)
{
    var block = creatures[i * 7 % creatures.Count];
    var monster = Actor($"monster-{i:D4}", ActorKind.Monster, $"{block.Name} {i % 4 + 1}", ActorVisibility.Known, When(i, sessions * 4));
    FromBlock(monster, block);
    monster.Retired = i < sessions * 4 - 40 && i % 4 != 0;
    monster.RetiredAt = monster.Retired ? monster.CreatedAt : null;
    actors.Add(monster);
}

var living = actors.Where(a => !a.Retired).ToList();

// ---- the wiki: six pages a session, linked to each other ----
var pages = Enumerable.Range(0, sessions * 6).Select(i => new WikiPageDocument
{
    Id = $"wiki-{i:D4}", CampaignId = CampaignId, Title = $"{write.Name()} {i}", Kind = (WikiPageKind)(i % 5), AuthorUserId = "user-gm",
    Visibility = i % 5 < 3 ? WikiVisibility.Party : WikiVisibility.DmOnly, Tags = [write.Word(), write.Word()], HasArt = i % 5 == 0, ArtVersion = i % 5 == 0 ? 1 : 0,
    CreatedAt = When(i, sessions * 6), UpdatedAt = When(i, sessions * 6)
}).ToList();
foreach (var page in pages) page.Slug = WikiText.Slugify(page.Title);
foreach (var page in pages)
{
    page.Body = $"# {page.Title}\n\n" + write.Text(6, () => write.Chance(3) ? Mention() : $"[[{write.Pick(pages).Title}]]") + "\n\n:::dm\n" + write.Text(1) + "\n:::";
    page.Links = WikiText.ExtractLinks(page.Body).Select(WikiText.Slugify).Distinct().ToList();
}

var images = new List<(string Id, string Name, byte[] Bytes)>();
var small = Enumerable.Range(0, 8).Select(i => Picture(768, 768, i)).ToArray();
var large = Enumerable.Range(0, 3).Select(i => Picture(3000, 2400, 100 + i)).ToArray();
images.AddRange(actors.Where(a => a.HasPortrait).Select((a, i) => (a.Id, RavenMediaStore.ActorPortrait, small[i % 8])));
images.AddRange(pages.Where(p => p.HasArt).Select((p, i) => (p.Id, RavenMediaStore.EntryArt, small[i % 8])));
images.AddRange(regions.SelectMany(r => r.Locations.Where(l => l.HasArt).Select((l, i) => (r.Id, RavenMediaStore.LocationArtName(l.Id), small[i % 8]))));

// ---- everything else, straight into the store ----
await using (var bulk = store.BulkInsert())
{
    foreach (var region in regions) await bulk.StoreAsync(region, region.Id);
    foreach (var actor in actors) await bulk.StoreAsync(actor, actor.Id);
    foreach (var page in pages) await bulk.StoreAsync(page, page.Id);

    for (var i = 0; i < sessions; i++)
    {
        var (evening, fights) = Evening(i);
        await bulk.StoreAsync(evening, evening.Id);
        foreach (var fight in fights) await bulk.StoreAsync(fight, fight.Id);

        foreach (var (player, n) in players.Select((p, n) => (p, n)))
        {
            await Store(new JournalEntryDocument
            {
                Id = $"journal-{i:D4}-{n}", CampaignId = CampaignId, OwnerUserId = player, SessionId = evening.Id, Title = $"Evening {i + 1}",
                Body = write.Text(3, Mention), CreatedAt = evening.Date, UpdatedAt = evening.Date
            }, d => d.Id);
        }

        for (var n = 0; n < 4; n++)
        {
            await Store(new FactDocument
            {
                Id = $"fact-{i:D4}-{n}", CampaignId = CampaignId, Summary = write.Sentence(), Details = write.Text(1, Mention),
                Visibility = (FactVisibility)(n % 3), KnownBy = n % 3 == 1 ? [new KnowerEntry(write.Pick(party).Id, KnowledgeLevel.Heard)] : []
            }, d => d.Id);
        }

        for (var n = 0; n < 3; n++)
        {
            await Store(new NoteDocument
            {
                Id = $"note-{i:D4}-{n}", CampaignId = CampaignId, TargetId = n == 0 ? $"session:{evening.Id}" : $"wiki:{write.Pick(pages).Id}", AuthorId = write.Pick(players),
                Content = write.Sentence() + " " + Mention(), Visibility = n == 1 ? CommentVisibility.Private : CommentVisibility.Public, CreatedAt = evening.Date
            }, d => d.Id);
        }

        await Store(new PreparedEncounterDocument
        {
            Id = $"{PreparedEncounterDocument.IdPrefix}{i:D4}", CampaignId = CampaignId, Name = write.Name(), Notes = write.Text(2, Mention), Status = i < sessions - 3 ? PreparedStatus.Ran : PreparedStatus.Ready,
            CreatedBy = "user-gm", UpdatedAt = evening.Date,
            Lines = Enumerable.Range(0, 3).Select(_ => write.Pick(creatures)).Select(c => new PreparedLine { EntryId = c.Id, Name = c.Name, Count = 2 }).ToList()
        }, d => d.Id);

        await Store(new HomebrewEntryDocument
        {
            Id = $"homebrew-{i:D4}", CampaignId = CampaignId, SystemId = "srd5e", Type = "magic-item", EntryId = $"relic-{i}", Name = write.Name(), Description = write.Text(1),
            IsPublished = i % 3 != 0, AuthorUserId = "user-gm", CreatedAt = evening.Date, UpdatedAt = evening.Date
        }, d => d.Id);
    }

    for (var m = 0; m < Math.Max(1, sessions * 2 / 5); m++)
    {
        var region = regions[m % regions.Count];
        var map = new MapDocument
        {
            Id = $"map-{m:D3}", CampaignId = CampaignId, RegionId = region.Id, LocationId = m < regions.Count ? null : region.Locations[m % 30].Id, Name = write.Name(), Current = true, ShownToPlayers = m % 2 == 0,
            Image = new MapImage { Width = 3000, Height = 2400, ContentType = "image/jpeg", Version = 1 },
            Markers = region.Locations.Take(20).Select((l, n) => new MapMarker { Id = $"marker-{m}-{n}", LocationId = l.Id, Points = [new MapPoint(140 * n + 50, 110 * n + 50)] }).ToList()
        };
        await bulk.StoreAsync(map, map.Id);
        images.Add((map.Id, MapDocument.ImageAttachment, large[m % 3]));
    }

    foreach (var (id, name, bytes) in images)
    {
        await bulk.AttachmentsFor(id).StoreAsync(name, new MemoryStream(bytes), "image/jpeg");
    }

    async Task Store<T>(T document, Func<T, string> id) where T : class => await bulk.StoreAsync(document, id(document));
}

while ((await store.Maintenance.SendAsync(new GetStatisticsOperation())).StaleIndexes.Length > 0) await Task.Delay(200);
var stats = await store.Maintenance.SendAsync(new GetStatisticsOperation());
var logged = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Evening(0).Session).Length / 1024;
Console.WriteLine($"{sessions} sessions (about {logged} KB each), {actors.Count} characters and creatures ({living.Count} in play), {pages.Count} wiki pages, {places.Count} places, " +
                  $"{stats.CountOfDocuments} documents, {images.Count} pictures of {images.Sum(i => (long)i.Bytes.Length) / 1024 / 1024} MB, in {clock.Elapsed.TotalSeconds:F0} s.");
Console.WriteLine($"Campaign: /campaigns/{CampaignId}. Accounts: {string.Join(", ", users)}. Password: {Password}");
return 0;

DateTime When(int i, int of) => start.AddDays(7.0 * sessions * i / of);

string Mention() => write.Next(3) switch
{
    0 => $"[[place:{write.Pick(places).Id}]]",
    1 => $"[[actor:{write.Pick(party).Id}]]",
    _ => npcs.Count > 0 ? $"[[actor:{write.Pick(npcs).Id}]]" : $"[[actor:{write.Pick(party).Id}]]"
};

ActorDocument Actor(string id, ActorKind kind, string name, ActorVisibility visibility, DateTime at) =>
    new() { Id = id, CampaignId = CampaignId, Kind = kind, Name = name, Visibility = visibility, CreatedAt = at, UpdatedAt = at };

void FromBlock(ActorDocument actor, IActorDefinition block)
{
    actor.BlueprintId = $"{block.SystemId}:{block.Id}";
    ActorSheetSync.SeedFromBlueprint(actor, block, system, components);
}

// One evening: two fights, some three hundred lines in the log, a hundred and fifty rolls, forty notes, a recap.
(SessionDocument Session, List<EncounterDocument> Fights) Evening(int i)
{
    var date = start.AddDays(7 * i);
    var evening = new SessionDocument
    {
        Id = sessionIds[i], CampaignId = CampaignId, Title = $"Evening {i + 1}: {write.Name()}", Date = date, Status = SessionStatus.Completed,
        Recap = write.Text(5, Mention), DmSummary = write.Text(4, Mention)
    };
    var foes = Enumerable.Range(i * 4, 4).Select(n => actors[players.Length + npcs.Count + n]).ToList();
    var fighters = party.Concat(foes).ToList();
    var fights = Enumerable.Range(0, 2).Select(n => new EncounterDocument
    {
        Id = $"encounter-{i:D4}-{n}", CampaignId = CampaignId, SessionId = evening.Id, Round = 6, EndedAt = date.AddHours(n + 1),
        Participants = fighters.Select(f => new EncounterParticipant { ActorId = f.Id, InitiativeRoll = write.Next(20) + 1 }).ToList()
    }).ToList();
    evening.EncounterIds.AddRange(fights.Select(f => f.Id));

    for (var n = 0; n < 300; n++)
    {
        var who = write.Pick(fighters);
        var term = new EventTerm("actor", who.Id, who.Name);
        var hit = write.Next(20) + 1;
        var line = n % 3 == 0
            ? SessionEvent.From("Damage", [EventMessage.Of("Damage.TookTyped", term, hit, new EventTerm(EventTerm.DamageTypeKind, "slashing", "slashing"))], [who.Id], [EventMessage.Of("Damage.Player", term)])
            : SessionEvent.From("TurnAdvance", [EventMessage.Of("Turn.Ended", term)], [who.Id]);
        line.Timestamp = date.AddSeconds(45 * n);
        evening.Events.Add(line);
    }

    for (var n = 0; n < 150; n++)
    {
        var who = write.Pick(fighters);
        var die = write.Next(20) + 1;
        evening.RollLog.Add(new RollLogEntry
        {
            Id = $"roll-{i:D4}-{n:D3}", ActorId = who.Id, RollerUserId = who.OwnerUserId ?? "user-gm", Expression = "1d20+7", Result = $"[{die}]+7", Total = die + 7, Label = "Longsword attack",
            Kept = [die], Modifier = 7, CheckDieIndex = 0, IsSecret = n % 15 == 0, Timestamp = date.AddSeconds(90 * n), Replay = new RollReplay { RollKind = "attack" }
        });
    }

    for (var n = 0; n < 40; n++)
    {
        evening.Notes.Add(new SessionNote
        {
            Id = $"table-note-{i:D4}-{n:D2}", AuthorId = n % 2 == 0 ? "user-gm" : write.Pick(players), Text = write.Sentence() + " " + Mention(), IsSecret = n % 8 == 0, Kind = (NoteKind)(n % 5),
            SpeakerActorId = n % 6 == 0 && npcs.Count > 0 ? write.Pick(npcs).Id : null, Timestamp = date.AddMinutes(5 * n)
        });
    }

    return (evening, fights);
}

static byte[] Picture(int width, int height, int seed)
{
    using var bitmap = new SKBitmap(width, height);
    using (var canvas = new SKCanvas(bitmap))
    using (var paint = new SKPaint { Shader = SKShader.CreatePerlinNoiseFractalNoise(0.02f, 0.02f, 4, seed) })
    {
        canvas.DrawRect(0, 0, width, height, paint);
    }

    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
    return data.ToArray();
}

static string RepositoryRoot()
{
    var at = new DirectoryInfo(AppContext.BaseDirectory);
    while (at != null && !File.Exists(Path.Combine(at.FullName, "TTRPG.Codex.sln"))) at = at.Parent;
    return at?.FullName ?? throw new InvalidOperationException("Run this from inside the repository: it reads the game system from content/.");
}

namespace Codex.LongCampaign
{
    /// <summary>Made-up names and paragraphs, the same for the same seed.</summary>
    internal sealed class Prose(int seed)
    {
        private static readonly string[] Words = ("ash bell black bone bridge candle cloak coin crown deep door ember fallen ferry field fog forest gate ghost gold grave harbour hollow iron keep " +
            "king lantern letter marsh mill moon night oak oath old raven red river road ruin salt sea silver stone storm sword thorn tide tower veil war watch well winter wolf").Split(' ');

        private readonly Random random = new(seed);

        public int Next(int max) => random.Next(max);
        public bool Chance(int oneIn) => random.Next(oneIn) == 0;
        public T Pick<T>(IReadOnlyList<T> from) => from[random.Next(from.Count)];
        public string Word() => Pick(Words);
        public string Name() => string.Join(' ', Enumerable.Range(0, 2 + random.Next(2)).Select(_ => Word()).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

        public string Sentence()
        {
            var text = string.Join(' ', Enumerable.Range(0, 10 + random.Next(10)).Select(_ => Word()));
            return char.ToUpperInvariant(text[0]) + text[1..] + ".";
        }

        /// <summary>Paragraphs of four sentences, each paragraph with one <paramref name="link"/> in it.</summary>
        public string Text(int paragraphs, Func<string>? link = null) =>
            string.Join("\n\n", Enumerable.Range(0, paragraphs).Select(_ => string.Join(' ', Enumerable.Range(0, 4).Select(_ => Sentence())) + (link == null ? "" : " " + link())));
    }
}
