using Codex.Persistence;
using Codex.Runtime;
using Raven.Client.Documents.Conventions;
using Raven.Client.Documents.Indexes;
using Xunit;

namespace Codex.Tests;

/// <summary>
/// RavenDB stores our own types held in <c>object</c> members (LiveHazard and HazardLedger.Seat in EncounterDocument.ActiveEffects) as
/// <c>"$type": "FullName, Assembly"</c>, and names every document's type in its <c>Raven-Clr-Type</c> metadata. Older builds wrote other
/// names: the fixtures in <c>Fixtures/legacy-type-names</c> are byte for byte what Raven's serializer wrote for the same encounter on the
/// commit before the assembly split (72d9fd8, <c>, Codex.Persistence</c>) and on 74a90e6 (<c>, Codex.Runtime</c>, the old namespace).
/// Every test reads through <see cref="RavenConventions.Create"/>, the conventions the real store is created with.
/// </summary>
public class LegacyTypeNameTests
{
    public static TheoryData<string, string, string> Written => new()
    {
        { "encounter-before-split.json", "Codex.Persistence.Runtime.LiveHazard, Codex.Persistence", "Codex.Persistence.Runtime.HazardLedger+Seat, Codex.Persistence" },
        { "encounter-74a90e6.json", "Codex.Persistence.Runtime.LiveHazard, Codex.Runtime", "Codex.Persistence.Runtime.HazardLedger+Seat, Codex.Runtime" },
    };

    internal static string Fixture(string file) =>
        File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "tests", "Codex.Tests", "Fixtures", "legacy-type-names", file));

    private static Newtonsoft.Json.JsonSerializer Reader() =>
        (Newtonsoft.Json.JsonSerializer)(object)RavenConventions.Create().Serialization.CreateDeserializer();

    private static Newtonsoft.Json.JsonSerializer Writer(DocumentConventions conventions) =>
        (Newtonsoft.Json.JsonSerializer)(object)conventions.Serialization.CreateSerializer();

    private static EncounterDocument Read(string json) =>
        (EncounterDocument)Reader().Deserialize(new StringReader(json), typeof(EncounterDocument))!;

    [Theory]
    [MemberData(nameof(Written))]
    public void An_encounter_an_older_build_stored_still_loads(string file, string hazardType, string seatType)
    {
        var json = Fixture(file);
        Assert.Contains($"\"$type\":\"{hazardType}\"", json);
        Assert.Contains($"\"$type\":\"{seatType}\"", json);

        var encounter = Read(json);

        var hazard = Assert.IsType<LiveHazard>(encounter.ActiveEffects["hazard:Regions/1-A:loc-1"]);
        Assert.Equal(("Regions/1-A", "loc-1", "Pit"), (hazard.RegionId, hazard.LocationId, hazard.Name));
        var seat = Assert.IsType<HazardLedger.Seat>(encounter.ActiveEffects["hazardseat:Actors/7-A"]);
        Assert.Equal((12, 3), (seat.InitiativeRoll, seat.TieBreak));
    }

    [Fact]
    public void The_current_names_are_written_as_Raven_writes_them_and_read_back()
    {
        var encounter = new EncounterDocument { Id = "Encounters/1-A", CampaignId = "Campaigns/1-A" };
        encounter.ActiveEffects["hazard:Regions/1-A:loc-1"] = new LiveHazard { RegionId = "Regions/1-A", LocationId = "loc-1", Name = "Pit" };
        encounter.ActiveEffects["hazardseat:Actors/7-A"] = new HazardLedger.Seat { InitiativeRoll = 12, TieBreak = 3 };

        var ours = new StringWriter();
        Writer(RavenConventions.Create()).Serialize(ours, encounter);
        var ravens = new StringWriter();
        Writer(new DocumentConventions()).Serialize(ravens, encounter);

        // Writing is untouched: the same JSON as Raven's defaults, with the types' current full names and assemblies.
        Assert.Equal(ravens.ToString(), ours.ToString());
        Assert.Contains($"\"$type\":\"{typeof(LiveHazard).FullName}, {typeof(LiveHazard).Assembly.GetName().Name}\"", ours.ToString());
        Assert.Contains($"\"$type\":\"{typeof(HazardLedger.Seat).FullName}, {typeof(HazardLedger.Seat).Assembly.GetName().Name}\"", ours.ToString());

        var back = Read(ours.ToString());
        Assert.IsType<LiveHazard>(back.ActiveEffects["hazard:Regions/1-A:loc-1"]);
        Assert.IsType<HazardLedger.Seat>(back.ActiveEffects["hazardseat:Actors/7-A"]);
    }

    [Fact]
    public void An_old_name_inside_generic_arguments_is_resolved_too()
    {
        // No build is known to have stored one, but a list of a moved type in an object member would be written like this.
        const string json = """
            {"Id":"Encounters/1-A","ActiveEffects":{"list":{"$type":"System.Collections.Generic.List`1[[Codex.Persistence.Runtime.LiveHazard, Codex.Persistence]], System.Private.CoreLib","$values":[{"$type":"Codex.Persistence.Runtime.LiveHazard, Codex.Persistence","Name":"Pit"}]}}}
            """;

        var list = Assert.IsType<List<LiveHazard>>(Read(json).ActiveEffects["list"]);
        Assert.Equal("Pit", Assert.Single(list).Name);
    }

    [Fact]
    public void A_name_that_never_existed_still_fails()
    {
        const string json = """{"Id":"Encounters/1-A","ActiveEffects":{"x":{"$type":"Codex.Persistence.Runtime.NoSuchThing, Codex.Persistence"}}}""";

        var error = Assert.ThrowsAny<Newtonsoft.Json.JsonSerializationException>(() => Read(json));
        Assert.Contains("Error resolving type specified in JSON", error.Message);
    }

    [Theory]
    // What DocumentConventions.FindClrTypeName gave on 72d9fd8 and on 74a90e6: Raven-Clr-Type, which LoadAsync<object> resolves.
    [InlineData("Codex.Persistence.EncounterDocument, Codex.Persistence", typeof(EncounterDocument))]
    [InlineData("Codex.Persistence.EncounterDocument, Codex.Runtime", typeof(EncounterDocument))]
    [InlineData("Codex.Persistence.ActorDocument, Codex.Persistence", typeof(ActorDocument))]
    [InlineData("Codex.Persistence.ActorDocument, Codex.Runtime", typeof(ActorDocument))]
    [InlineData("Codex.Persistence.RegionDocument, Codex.Runtime", typeof(RegionDocument))]
    // Types that never moved resolve as before.
    [InlineData("Codex.Persistence.WikiPageDocument, Codex.Persistence", typeof(WikiPageDocument))]
    [InlineData("Codex.Persistence.MapDocument, Codex.Persistence", typeof(MapDocument))]
    public void An_old_Raven_Clr_Type_resolves_to_the_current_type(string clrType, Type expected)
    {
        Assert.Equal(expected, RavenConventions.Create().ResolveTypeFromClrTypeName(clrType));
    }

    [Theory]
    // No build is known to have stored a Codex.Rules type by name, but one held in an object member would be named like these.
    [InlineData("Codex.Core.Rules.SheetModel, Codex.Core", "SheetModel")]
    [InlineData("Codex.Core.Rules.SheetModel, Codex.Rules", "SheetModel")]
    [InlineData("Codex.Core.Systems.SystemDefinitionLoader, Codex.Core", "SystemDefinitionLoader")]
    [InlineData("Codex.Core.Models.ActorDefinition, Codex.Core", "ActorDefinition")]
    [InlineData("Codex.Core.Components.ActiveEffect, Codex.Rules", "ActiveEffect")]
    [InlineData("Codex.Core.ContentRegistry, Codex.Core", "ContentRegistry")]
    public void An_old_Codex_Core_name_resolves_to_the_type_in_Codex_Rules(string clrType, string name)
    {
        var type = RavenConventions.Create().ResolveTypeFromClrTypeName(clrType);
        Assert.NotNull(type);
        Assert.Equal((name, "Codex.Rules"), (type.Name, type.Assembly.GetName().Name));
    }

    [Fact]
    public void An_old_Codex_Core_name_in_a_type_property_is_read_too()
    {
        const string json = """
            {"Id":"Encounters/1-A","ActiveEffects":{"def":{"$type":"Codex.Core.Models.ActorDefinition, Codex.Core","Name":"Goblin"}}}
            """;

        var read = Read(json).ActiveEffects["def"];
        Assert.Equal(("ActorDefinition", "Codex.Rules"), (read.GetType().Name, read.GetType().Assembly.GetName().Name));
    }

    [Fact]
    public void A_type_that_stayed_in_Codex_Core_is_not_moved()
    {
        Assert.Null(LegacyTypeNames.ResolveClrTypeName("Codex.Core.AI.NoSuchThing, Codex.Core"));
        Assert.Equal(("Codex.Core", "Codex.Core.LiveTemplate"), LegacyTypeNames.Rewrite("Codex.Core", "Codex.Core.LiveTemplate"));
    }

    [Fact]
    public void An_unknown_Raven_Clr_Type_resolves_to_nothing_as_before()
    {
        Assert.Null(RavenConventions.Create().ResolveTypeFromClrTypeName("Codex.Persistence.NoSuchDocument, Codex.Persistence"));
    }

    // Collections and indexes are named from the simple type name, so moving a type to another namespace or assembly must not rename one.
    private static readonly Dictionary<string, string> Collections = new()
    {
        ["ActorDocument"] = "ActorDocuments",
        ["CampaignDocument"] = "CampaignDocuments",
        ["CampaignObjectsDocument"] = "CampaignObjectsDocuments",
        ["CharacterRequestDocument"] = "CharacterRequestDocuments",
        ["EncounterDocument"] = "EncounterDocuments",
        ["LocationDocument"] = "LocationDocuments",
        ["RegionDocument"] = "RegionDocuments",
        ["SessionDocument"] = "SessionDocuments",
        ["UserDocument"] = "UserDocuments",
        ["AdminLogDocument"] = "AdminLogDocuments",
        ["BookArtDocument"] = "BookArtDocuments",
        ["BookBuildDocument"] = "BookBuildDocuments",
        ["BookDraftDocument"] = "BookDraftDocuments",
        ["BookThemeDocument"] = "BookThemeDocuments",
        ["CampaignTemplatesDocument"] = "CampaignTemplatesDocuments",
        ["ConsistencyDismissalsDocument"] = "ConsistencyDismissalsDocuments",
        ["EntryChangesDocument"] = "EntryChangesDocuments",
        ["FactDocument"] = "FactDocuments",
        ["HomebrewEntryDocument"] = "HomebrewEntryDocuments",
        ["JournalEntryDocument"] = "JournalEntryDocuments",
        ["MapDocument"] = "MapDocuments",
        ["NoteDocument"] = "NoteDocuments",
        ["PreparedEncounterDocument"] = "PreparedEncounterDocuments",
        ["ServerSettingsDocument"] = "ServerSettingsDocuments",
        ["WikiPageDocument"] = "WikiPageDocuments",
        ["WorldChatDocument"] = "WorldChatDocuments",
    };

    private static IEnumerable<Type> DocumentTypes() =>
        new[] { typeof(EncounterDocument).Assembly, typeof(RavenDbService).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false, IsNested: false } && t.Name.EndsWith("Document", StringComparison.Ordinal));

    [Fact]
    public void Every_document_keeps_its_collection_name()
    {
        var conventions = RavenConventions.Create();
        var found = DocumentTypes().ToDictionary(t => t.Name, t => conventions.FindCollectionName(t));

        foreach (var (name, collection) in Collections)
        {
            Assert.True(found.TryGetValue(name, out var now), $"{name} is gone");
            Assert.Equal(collection, now);
        }

        // A document type added later is named the same way.
        Assert.All(found, pair => Assert.Equal(pair.Key + "s", pair.Value));
    }

    [Fact]
    public void Every_index_keeps_its_name()
    {
        var indexes = typeof(RavenDbService).Assembly.GetTypes()
            .Where(t => typeof(IAbstractIndexCreationTask).IsAssignableFrom(t) && t is { IsAbstract: false, ContainsGenericParameters: false })
            .Select(t => ((IAbstractIndexCreationTask)Activator.CreateInstance(t)!).IndexName)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
        [
            "ActorsByCampaignIndex", "CharacterRequestsByCampaignIndex", "EncountersByCampaignIndex", "FactsByCampaignIndex",
            "HomebrewByCampaignIndex", "JournalByCampaignIndex", "KnowledgeIndex", "MapsByRegionIndex", "NotesByTargetIndex",
            "PreparedEncountersByCampaignIndex", "RegionsByCampaignIndex", "SessionsByCampaignIndex", "StorageByCampaignIndex",
            "WikiByCampaignIndex", "WorldChatsByOwnerIndex"
        ], indexes);
    }
}

/// <summary>The same, through a real embedded store made by <see cref="RavenDbService"/>: documents whose stored names are an older build's.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class LegacyTypeNameStoreTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _db = fixture.Open("LegacyTypeNames_" + Guid.NewGuid());

    public void Dispose() => _db.Dispose();

    [Theory]
    [MemberData(nameof(LegacyTypeNameTests.Written), MemberType = typeof(LegacyTypeNameTests))]
    public async Task An_encounter_an_older_build_stored_loads_from_the_store(string file, string hazardType, string seatType)
    {
        var id = "Encounters/" + Guid.NewGuid();
        var clrType = file == "encounter-before-split.json" ? "Codex.Persistence.EncounterDocument, Codex.Persistence" : "Codex.Persistence.EncounterDocument, Codex.Runtime";
        await PutAsync(id, "EncounterDocuments", clrType, LegacyTypeNameTests.Fixture(file));

        using var session = _db.Store.OpenAsyncSession();
        var encounter = await session.LoadAsync<EncounterDocument>(id);
        Assert.IsType<LiveHazard>(encounter.ActiveEffects["hazard:Regions/1-A:loc-1"]);
        Assert.IsType<HazardLedger.Seat>(encounter.ActiveEffects["hazardseat:Actors/7-A"]);
        Assert.Contains(hazardType, LegacyTypeNameTests.Fixture(file));
        Assert.Contains(seatType, LegacyTypeNameTests.Fixture(file));

        // Loaded as object (what backups, exports and the media store do), the metadata's old name still gives the document type.
        using var untyped = _db.Store.OpenAsyncSession();
        Assert.IsType<EncounterDocument>(await untyped.LoadAsync<object>(id));
    }

    [Theory]
    [InlineData("Codex.Persistence.ActorDocument, Codex.Persistence")]
    [InlineData("Codex.Persistence.ActorDocument, Codex.Runtime")]
    public async Task An_actor_an_older_build_stored_loads_as_an_actor_when_loaded_as_object(string clrType)
    {
        var id = "Actors/" + Guid.NewGuid();
        await PutAsync(id, "ActorDocuments", clrType, """{"Id":"x","CampaignId":"Campaigns/1-A","Name":"Old hand"}""");

        using var session = _db.Store.OpenAsyncSession();
        var actor = Assert.IsType<ActorDocument>(await session.LoadAsync<object>(id));
        Assert.Equal("Old hand", actor.Name);
    }

    // Stores the JSON as it is, with the metadata an older build gave it (a put of raw JSON, so that Raven does not rewrite the names).
    private async Task PutAsync(string id, string collection, string clrType, string json)
    {
        var document = Newtonsoft.Json.Linq.JObject.Parse(json);
        document["@metadata"] = new Newtonsoft.Json.Linq.JObject { ["@collection"] = collection, ["Raven-Clr-Type"] = clrType };
        using var context = Sparrow.Json.JsonOperationContext.ShortTermSingleUse();
        using var bytes = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(document.ToString(Newtonsoft.Json.Formatting.None)));
        var blittable = await context.ReadForMemoryAsync(bytes, id);
        await _db.Store.GetRequestExecutor().ExecuteAsync(new Raven.Client.Documents.Commands.PutDocumentCommand(_db.Store.Conventions, id, null, blittable), context);

        var get = new Raven.Client.Documents.Commands.GetDocumentsCommand(_db.Store.Conventions, id, includes: null, metadataOnly: true);
        await _db.Store.GetRequestExecutor().ExecuteAsync(get, context);
        var stored = (Sparrow.Json.BlittableJsonReaderObject)get.Result.Results[0];
        Assert.True(stored.TryGet("@metadata", out Sparrow.Json.BlittableJsonReaderObject metadata));
        Assert.True(metadata.TryGet("Raven-Clr-Type", out string storedType));
        Assert.Equal(clrType, storedType);
    }
}
