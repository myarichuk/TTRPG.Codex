using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>Two people changing one fact, or one region, at once: the write that loaded first and saves last must not put back what the other one changed.
/// The second write is made to land exactly between the first one's load and its save, so this does not depend on timing.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class InterleavedWritesTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db;
    private readonly FactRepository _facts;
    private readonly RegionRepository _regions;
    private readonly CampaignAccess _gm = new(Guid.NewGuid().ToString(), "gm", CampaignRole.DM);

    public InterleavedWritesTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("Interleaved_" + Guid.NewGuid());
        _facts = new FactRepository(_db);
        _regions = new RegionRepository(_db);
        Store(new CampaignDocument { Id = _gm.CampaignId, OwnerId = "gm", Name = "Table", SystemId = "s", Members = { new CampaignMember { UserId = "gm", Role = CampaignRole.DM } } });
    }

    public void Dispose() => _db.Dispose();

    private void Store(object document)
    {
        using var session = _db.Store.OpenSession();
        session.Store(document);
        session.SaveChanges();
    }

    private T Load<T>(string id)
    {
        using var session = _db.Store.OpenSession();
        return session.Load<T>(id);
    }

    /// <summary>Runs <paramref name="first"/>, with <paramref name="second"/> made, whole, at the moment the first one is about to save what it loaded.</summary>
    private async Task<T> BetweenAsync<T>(Func<Task<T>> first, Func<Task<bool>> second)
    {
        var landed = 0;
        void OtherWrite(object? sender, Raven.Client.Documents.Session.BeforeStoreEventArgs e)
        {
            if (Interlocked.Exchange(ref landed, 1) == 0) Assert.True(Task.Run(second).GetAwaiter().GetResult());
        }

        _db.Store.OnBeforeStore += OtherWrite;
        try
        {
            return await first();
        }
        finally
        {
            _db.Store.OnBeforeStore -= OtherWrite;
            Assert.Equal(1, landed);
        }
    }

    private FactDocument Fact(params string[] knowers)
    {
        var fact = new FactDocument { Id = Guid.NewGuid().ToString(), CampaignId = _gm.CampaignId, Summary = "The duke lies" };
        fact.KnownBy.AddRange(knowers.Select(Knower));
        Store(fact);
        return fact;
    }

    private static KnowerEntry Knower(string id) => new(id, default);

    [Fact]
    public async Task TwoCharactersToldAtOnce_BothKnow()
    {
        var id = Fact().Id;
        Assert.True(await BetweenAsync(() => _facts.AddKnowerAsync(id, Knower("a"), _gm), () => _facts.AddKnowerAsync(id, Knower("b"), _gm)));

        var fact = Load<FactDocument>(id);
        Assert.Equal(["a", "b"], fact.KnownBy.Select(k => k.EntityId).Order());
        Assert.Equal(FactVisibility.KnowersOnly, fact.Visibility);
    }

    [Fact]
    public async Task SixCharactersToldInParallel_AllKnow()
    {
        var id = Fact().Id;
        var told = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => _facts.AddKnowerAsync(id, Knower("k" + i), _gm))));
        Assert.All(told, Assert.True);
        Assert.Equal(6, Load<FactDocument>(id).KnownBy.Count);
    }

    [Fact]
    public async Task TakingAKnowerOff_KeepsTheOneToldMeanwhile()
    {
        var id = Fact("a").Id;
        Assert.True(await BetweenAsync(() => _facts.RemoveKnowerAsync(id, "a", _gm), () => _facts.AddKnowerAsync(id, Knower("b"), _gm)));
        Assert.Equal("b", Assert.Single(Load<FactDocument>(id).KnownBy).EntityId);
        Assert.False(await _facts.RemoveKnowerAsync(id, "a", _gm)); // no longer there
    }

    [Fact]
    public async Task ShowingAFact_KeepsTheCharacterToldMeanwhile()
    {
        var id = Fact().Id;
        Assert.True(await BetweenAsync(() => _facts.SetVisibilityAsync(id, FactVisibility.Public, _gm), () => _facts.AddKnowerAsync(id, Knower("b"), _gm)));
        var fact = Load<FactDocument>(id);
        Assert.Equal(FactVisibility.Public, fact.Visibility);
        Assert.Single(fact.KnownBy);
    }

    private RegionDocument Region()
    {
        var region = new RegionDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = _gm.CampaignId, Name = "Vale",
            Locations =
            {
                new LocationDocument { Id = "keep", Name = "Keep", HasArt = true, Visibility = ActorVisibility.Hidden },
                new LocationDocument { Id = "hall", Name = "Hall", ParentId = "keep", Visibility = ActorVisibility.Hidden }
            }
        };
        Store(region);
        return region;
    }

    public static TheoryData<string> RegionWrites => new() { "rename", "kind", "upsert", "show", "remove", "restore" };

    [Theory]
    [MemberData(nameof(RegionWrites))]
    public async Task ARegionsWrite_KeepsThePlaceAddedMeanwhile(string write)
    {
        var id = Region().Id;
        var removed = write == "restore" ? await _regions.RemoveLocationAsync(id, "keep", _gm) : null;

        var done = await BetweenAsync(async () => write switch
        {
            "rename" => await _regions.RenameAsync(id, "Dale", _gm),
            "kind" => await _regions.SetKindAsync(id, RegionKind.City, _gm),
            "upsert" => await _regions.UpsertLocationAsync(id, new LocationDocument { Id = "hall", Name = "Great hall", ParentId = "keep" }, _gm),
            "show" => await _regions.SetLocationVisibilityAsync(id, "hall", ActorVisibility.Known, _gm),
            "remove" => await _regions.RemoveLocationAsync(id, "keep", _gm) is { MovedIds: ["hall"] },
            _ => await _regions.RestoreLocationAsync(id, removed!, _gm)
        }, () => _regions.UpsertLocationAsync(id, new LocationDocument { Id = "well", Name = "Well" }, _gm));

        Assert.True(done);
        var region = Load<RegionDocument>(id);
        Assert.Contains(region.Locations, l => l.Id == "well");
        switch (write)
        {
            case "rename": Assert.Equal("Dale", region.Name); break;
            case "kind": Assert.Equal(RegionKind.City, region.Kind); break;
            case "upsert": Assert.Equal("Great hall", region.Locations.Single(l => l.Id == "hall").Name); break;
            case "show": Assert.Equal(ActorVisibility.Known, region.Locations.Single(l => l.Id == "hall").Visibility); break;
            case "remove":
                Assert.DoesNotContain(region.Locations, l => l.Id == "keep");
                Assert.Null(region.Locations.Single(l => l.Id == "hall").ParentId);
                Assert.Contains("keep", region.RemovedArt.Keys);
                break;
            default:
                Assert.True(region.Locations.Single(l => l.Id == "keep").HasArt);
                Assert.Equal("keep", region.Locations.Single(l => l.Id == "hall").ParentId);
                Assert.Empty(region.RemovedArt);
                break;
        }
    }

    [Fact]
    public async Task ArtPastItsUndo_IsStillSwept_WhenAnotherWriteLandsInBetween()
    {
        var id = Region().Id;
        using (var session = _db.Store.OpenAsyncSession())
        {
            var region = await session.LoadAsync<RegionDocument>(id);
            region.RemovedArt["gone"] = DateTime.UtcNow.AddHours(-2);
            session.Advanced.Attachments.Store(region, RavenMediaStore.LocationArtName("gone"), new MemoryStream([1]), "image/png");
            await session.SaveChangesAsync();
        }

        Assert.True(await BetweenAsync(() => _regions.RenameAsync(id, "Dale", _gm), () => _regions.SetKindAsync(id, RegionKind.City, _gm)));

        var swept = Load<RegionDocument>(id);
        Assert.Equal(("Dale", RegionKind.City), (swept.Name, swept.Kind));
        Assert.Empty(swept.RemovedArt);
        using var check = _db.Store.OpenAsyncSession();
        Assert.False(await check.Advanced.Attachments.ExistsAsync(id, RavenMediaStore.LocationArtName("gone")));
    }
}
