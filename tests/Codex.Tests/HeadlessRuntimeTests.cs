using System.Reflection;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// The rules engine (Codex.Rules) and the live table (Codex.Runtime) are reusable without the server: they reference no
/// database, AI client, image library or web framework, and a host can run a table on repositories of its own.
/// </summary>
public class HeadlessRuntimeTests
{
    private static readonly string[] Forbidden = ["Raven.", "RavenDB.", "Sparrow", "SkiaSharp", "Anthropic", "OpenAI", "Microsoft.Extensions.AI", "Microsoft.AspNetCore.", "Codex.Core", "Codex.Persistence", "Codex.Web"];

    [Theory]
    [InlineData("Codex.Rules")]
    [InlineData("Codex.Runtime")]
    public void TheReusableAssemblies_ReferenceNoDatabaseAiOrWebAssembly(string name)
    {
        var root = Assembly.Load(name);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>([root]);
        while (queue.Count > 0)
        {
            foreach (var reference in queue.Dequeue().GetReferencedAssemblies())
            {
                if (reference.Name is not { } referenced || !seen.Add(referenced)) continue;
                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException)
                {
                    // Not loadable here (a facade the runtime resolves differently): its name is still checked below.
                }
            }
        }

        var leaked = seen.Where(n => Forbidden.Any(f => n.Equals(f.TrimEnd('.'), StringComparison.OrdinalIgnoreCase) || n.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
            .Where(n => n != name)
            .OrderBy(n => n)
            .ToList();
        Assert.Empty(leaked);
    }

    // The compiler drops a reference the code never uses, so a package added to the project but not yet used passes the test
    // above and would still arrive in a consumer's restore. The restore graph is what a package consumer gets.
    [Theory]
    [InlineData("Codex.Rules")]
    [InlineData("Codex.Runtime")]
    public void TheReusableProjects_RestoreNoDatabaseAiOrWebPackage(string name)
    {
        var assets = Path.Combine(TestPaths.RepoRoot, "src", name, "obj", "project.assets.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(assets));
        var libraries = doc.RootElement.GetProperty("libraries").EnumerateObject().Select(p => p.Name.Split('/')[0]).ToList();
        var leaked = libraries.Where(n => n != name && Forbidden.Any(f => n.StartsWith(f, StringComparison.OrdinalIgnoreCase))).OrderBy(n => n).ToList();
        Assert.Empty(leaked);
    }

    [Fact]
    public async Task FourDegrees_RunsAtATable_OnInMemoryRepositories()
    {
        var content = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(content));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var system = loader.GetDefinition("four-degrees")!;

        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();

        var store = new InMemoryStore();
        var campaignId = Guid.NewGuid().ToString();
        var sheet = new Dictionary<string, object>
        {
            ["HP"] = 10L, ["HP_Max"] = 10L, ["level"] = 5L,
            ["str"] = 0L, ["dex"] = 0L, ["con"] = 0L, ["int"] = 0L, ["wis"] = 0L, ["cha"] = 0L
        };
        var brin = new ActorDocument { Id = "actors/brin", CampaignId = campaignId, Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player", Sheet = sheet };
        ActorSheetSync.ApplySheetToState(brin, system, components);
        store.Actors[brin.Id] = InMemoryStore.Clone(brin);
        var session = new SessionDocument { Id = "sessions/1", CampaignId = campaignId, Status = SessionStatus.Live, Title = "Headless" };
        store.Sessions[session.Id] = InMemoryStore.Clone(session);

        var runtime = new CampaignRuntime(campaignId, store.ActorRepository(), components, NullLogger.Instance, store.SessionRepository(), session,
            store.EncounterRepository(), new StandardDiceRoller(new SequenceDiceSource([])), system);
        await using var _ = runtime;
        runtime.Hydrate([brin]);

        await runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal(0, runtime.Snapshot.Actor(brin.Id)!.Pool("HP")!.Value);
        Assert.Equal(1, Condition(runtime, brin, "condition_dying"));

        // The recovery check at the start of the turn: a natural 1 is a critical failure, dying rises by two.
        await runtime.EnqueueAsync(new RaiseEventCommand(brin.Id, "turnStart", new Dictionary<string, object?>(), new SequenceDiceSource([1])));
        Assert.Equal(3, Condition(runtime, brin, "condition_dying"));
        Assert.False(Dead(runtime, brin));

        // Again: dying reaches the death value and the script kills.
        await runtime.EnqueueAsync(new RaiseEventCommand(brin.Id, "turnStart", new Dictionary<string, object?>(), new SequenceDiceSource([1])));
        Assert.True(Dead(runtime, brin));

        // Written through: the stored session holds each event once (a store that shared its instances would hold them twice).
        var stored = store.Sessions[session.Id];
        Assert.NotEmpty(stored.Events);
        Assert.Equal(session.Events.Count, stored.Events.Count);
        Assert.Equal(0L, YamlValues.ToNumber(store.Actors[brin.Id].Sheet.GetValueOrDefault("HP")));
    }

    private static int Condition(CampaignRuntime runtime, ActorDocument actor, string key) =>
        (int)(YamlValues.ToNumber(runtime.GetActorDocument(actor.Id)!.Sheet.GetValueOrDefault(key)) ?? 0);

    private static bool Dead(CampaignRuntime runtime, ActorDocument actor) => CodexWorld.HasStatus(runtime.GetEntity(actor.Id)!.Value, "Dead");

    /// <summary>Repositories over dictionaries, with the copy semantics the table relies on: every document goes in and comes out
    /// as a JSON clone, so no caller ever holds the stored instance.</summary>
    private sealed class InMemoryStore
    {
        public Dictionary<string, ActorDocument> Actors { get; } = new();
        public Dictionary<string, SessionDocument> Sessions { get; } = new();
        public Dictionary<string, EncounterDocument> Encounters { get; } = new();

        public static T Clone<T>(T value) where T : class => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value))!;

        public IActorRepository ActorRepository()
        {
            var repository = Substitute.For<IActorRepository>();
            repository.SaveAsync(Arg.Any<ActorDocument>()).Returns(call => { var actor = call.Arg<ActorDocument>(); Actors[actor.Id] = Clone(actor); return Task.CompletedTask; });
            repository.UpdateAsync(Arg.Any<string>(), Arg.Any<Action<ActorDocument>>()).Returns(call => Task.FromResult(Update(Actors, call.ArgAt<string>(0), call.ArgAt<Action<ActorDocument>>(1))));
            return repository;
        }

        public ISessionRepository SessionRepository()
        {
            var repository = Substitute.For<ISessionRepository>();
            repository.GetAsync(Arg.Any<string>()).Returns(call => Task.FromResult(Sessions.TryGetValue(call.Arg<string>(), out var found) ? Clone(found) : null));
            repository.SaveAsync(Arg.Any<SessionDocument>()).Returns(call => { var session = call.Arg<SessionDocument>(); Sessions[session.Id] = Clone(session); return Task.CompletedTask; });
            repository.UpdateAsync(Arg.Any<string>(), Arg.Any<Action<SessionDocument>>()).Returns(call => Task.FromResult(Update(Sessions, call.ArgAt<string>(0), call.ArgAt<Action<SessionDocument>>(1))));
            return repository;
        }

        public IEncounterRepository EncounterRepository()
        {
            var repository = Substitute.For<IEncounterRepository>();
            repository.GetAsync(Arg.Any<string>()).Returns(call => Task.FromResult(Encounters.TryGetValue(call.Arg<string>(), out var found) ? Clone(found) : null));
            repository.SaveAsync(Arg.Any<EncounterDocument>()).Returns(call => { var encounter = call.Arg<EncounterDocument>(); Encounters[encounter.Id] = Clone(encounter); return Task.CompletedTask; });
            return repository;
        }

        private static T? Update<T>(Dictionary<string, T> documents, string id, Action<T> mutate) where T : class
        {
            if (!documents.TryGetValue(id, out var stored)) return null;
            var copy = Clone(stored);
            mutate(copy);
            documents[id] = Clone(copy);
            return copy;
        }
    }
}
