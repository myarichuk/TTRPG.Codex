using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Where a blow lands (<c>damageLocations</c>): the table's <c>damage</c> and <c>damaged</c> events carry the place the damage input named. The
/// street fixture's scripted armor per location is the first system to use it; the rest are invented.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class DamageLocationTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private readonly RavenDbService _dbService;
    private readonly ComponentRegistry _registry = new();

    private const string Places = """
        damageLocations:
          - { key: torso, label: Torso }
          - { key: head, label: Head }

        """;

    // The table's own damage, then a handler that marks which place the blow named.
    private const string Follows = """
        id: places
        name: Places
        resources:
          - { key: HP, label: Hit Points, maxKey: HP_Max, default: 10, isPrimary: true }
        sheetKinds:
          - kind: hero
            label: Hero
            tracks: [{ key: headHits, max: 9 }, { key: torsoHits, max: 9 }, { key: hits, max: 9 }]
        events:
          damaged:
            - { when: "ev.location == 'head'", intents: [{ adjust: { track: headHits, by: 1 } }] }
            - { when: "ev.location == 'torso'", intents: [{ adjust: { track: torsoHits, by: 1 } }] }
            - { when: "ev.location == null", intents: [{ adjust: { track: hits, by: 1 } }] }

        """;

    public DamageLocationTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("DamageLocation_" + Guid.NewGuid());
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    public void Dispose() => _dbService.Dispose();

    private static string StreetFolder =>
        Path.Combine(AppContext.BaseDirectory.Split(Path.DirectorySeparatorChar + "tests" + Path.DirectorySeparatorChar)[0], "tests", "Codex.Tests", "Fixtures", "reference", "street");

    private static SystemDefinition Street()
    {
        var system = SystemDefinitionLoader.Parse(File.ReadAllText(Path.Combine(StreetFolder, "system.yaml")));
        system.AddScript("rules.js", File.ReadAllText(Path.Combine(StreetFolder, "rules.js")));
        return system;
    }

    private async Task<CampaignRuntime> TableAsync(SystemDefinition system, Dictionary<string, object> sheet)
    {
        var campaignId = Guid.NewGuid().ToString();
        var actor = new ActorDocument { Id = "vega", CampaignId = campaignId, Name = "Vega", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        ActorSheetSync.ApplySheetToState(actor, system, _registry);
        var actors = new ActorRepository(_dbService);
        await actors.SaveAsync(actor);
        var sessions = new RavenSessionRepository(_dbService);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, actors, _registry, NullLogger.Instance, sessions, session, system: system);
        runtime.Hydrate(new[] { actor });
        return runtime;
    }

    private static Dictionary<string, object> Worn(string id, string location) => new() { ["id"] = id, ["location"] = location };

    private sealed class Gear : IEntryResolver
    {
        private static ContentEntry Entry(string id) => new() { Id = id, Type = "gear", Name = id, Properties = new Dictionary<string, object> { ["guard"] = 9 } };
        public ContentEntry? Resolve(string type, string id) => type == "gear" ? Entry(id) : null;
        public IEnumerable<ContentEntry> Candidates(string type) => Array.Empty<ContentEntry>();
    }

    private static int Pool(CampaignRuntime runtime, string key) => runtime.GetEntity("vega")!.Value.Get<ResourcePoolComponent>().Get(key);

    [Theory]
    [InlineData("head", 28, 7, 9)]   // 15 - 9 + 3 for the head = 9 through
    [InlineData("Torso", 31, 9, 7)]  // 15 - 9 = 6 through, and the case of the name does not matter
    [InlineData(null, 31, 9, 7)]     // nobody said: the first place
    [InlineData("tail", 31, 9, 7)]   // not a place of this system
    public async Task AScriptedHandler_ReadsWhereTheBlowLanded_AndOnlyThatArmorWearsDown(string? location, int vigor, int head, int torso)
    {
        var runtime = await TableAsync(Street(), new Dictionary<string, object>
        {
            ["kind"] = "runner", ["might"] = 7L, ["grit"] = 6L, ["Vigor"] = 37L, ["Guard_head"] = 9L, ["Guard_torso"] = 9L,
            ["armor"] = new List<object> { Worn("open-helm", "head"), Worn("padded-coat", "torso") }
        });
        // The armor's guard is what caps each location's track.
        runtime.Resolver = new Gear();

        await runtime.EnqueueAsync(new ApplyDamageCommand("vega", "Vigor", 15, "", Location: location));

        Assert.Equal((vigor, head, torso), (Pool(runtime, "Vigor"), Pool(runtime, "Guard_head"), Pool(runtime, "Guard_torso")));
    }

    [Theory]
    [InlineData(true, "head", 1, 0, 0)]
    [InlineData(true, null, 0, 1, 0)]
    [InlineData(false, "head", 0, 0, 1)] // a system with no places: the event carries none, whatever the command says
    public async Task TheTablesOwnDamage_TellsTheDamagedHandlerWhere(bool declares, string? location, int head, int torso, int nowhere)
    {
        var system = SystemDefinitionLoader.Parse(Follows + (declares ? Places : string.Empty));
        var runtime = await TableAsync(system, new Dictionary<string, object> { ["kind"] = "hero", ["HP"] = 10L, ["HP_Max"] = 10L });

        await runtime.EnqueueAsync(new ApplyDamageCommand("vega", "HP", 3, "", Location: location));

        Assert.Equal(7, Pool(runtime, "HP"));
        Assert.Equal((head, torso, nowhere), (Pool(runtime, "headHits"), Pool(runtime, "torsoHits"), Pool(runtime, "hits")));
    }

    [Fact]
    public void ALocationWithNoKey_OrARepeatedOne_IsALoadProblem()
    {
        const string head = "id: t\nname: T\ndamageLocations:\n";
        Assert.Contains("every damage location needs a key", Assert.ThrowsAny<Exception>(() => SystemDefinitionLoader.Parse(head + "  - { label: Head }\n")).Message);
        Assert.Contains("'Head' is defined twice", Assert.ThrowsAny<Exception>(() => SystemDefinitionLoader.Parse(head + "  - { key: head }\n  - { key: Head }\n")).Message);
    }
}
