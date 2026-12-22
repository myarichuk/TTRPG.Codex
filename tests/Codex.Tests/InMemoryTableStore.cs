using Codex.Persistence;
using Codex.Runtime;
using Newtonsoft.Json;
using NSubstitute;

namespace Codex.Tests;

/// <summary>Repositories over dictionaries for a table's tests, with the copy semantics the table relies on (a document goes in and comes out as a JSON
/// clone) and a hook before each write, so a test can make one fail or wait.</summary>
internal sealed class InMemoryTableStore
{
    public Dictionary<string, ActorDocument> Actors { get; } = new();
    public Dictionary<string, SessionDocument> Sessions { get; } = new();
    public Dictionary<string, EncounterDocument> Encounters { get; } = new();

    /// <summary>The ids of the actors written, in order.</summary>
    public List<string> ActorWrites { get; } = new();

    public Func<string, Task>? BeforeActorWrite { get; set; }
    public Func<string, Task>? BeforeSessionWrite { get; set; }
    public Func<string, Task>? BeforeEncounterWrite { get; set; }

    public static T Clone<T>(T value) where T : class => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value))!;

    public IActorRepository ActorRepository()
    {
        var repository = Substitute.For<IActorRepository>();
        repository.UpdateAsync(Arg.Any<string>(), Arg.Any<Action<ActorDocument>>()).Returns(call => ActorAsync(call.ArgAt<string>(0), call.ArgAt<Action<ActorDocument>>(1)));
        repository.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<ActorDocument>>(Actors.Values.Select(Clone).ToList()));
        return repository;
    }

    public ISessionRepository SessionRepository()
    {
        var repository = Substitute.For<ISessionRepository>();
        repository.GetAsync(Arg.Any<string>()).Returns(call => Task.FromResult(Sessions.TryGetValue(call.Arg<string>(), out var found) ? Clone(found) : null));
        repository.SaveAsync(Arg.Any<SessionDocument>()).Returns(call => { var session = call.Arg<SessionDocument>(); Sessions[session.Id] = Clone(session); return Task.CompletedTask; });
        repository.UpdateAsync(Arg.Any<string>(), Arg.Any<Action<SessionDocument>>()).Returns(call => SessionAsync(call.ArgAt<string>(0), call.ArgAt<Action<SessionDocument>>(1)));
        return repository;
    }

    public IEncounterRepository EncounterRepository()
    {
        var repository = Substitute.For<IEncounterRepository>();
        repository.GetAsync(Arg.Any<string>()).Returns(call => Task.FromResult(Encounters.TryGetValue(call.Arg<string>(), out var found) ? Clone(found) : null));
        repository.SaveAsync(Arg.Any<EncounterDocument>()).Returns(call => EncounterAsync(call.Arg<EncounterDocument>()));
        return repository;
    }

    private async Task<ActorDocument?> ActorAsync(string id, Action<ActorDocument> mutate)
    {
        if (BeforeActorWrite is { } before) await before(id);
        ActorWrites.Add(id);
        return Update(Actors, id, mutate);
    }

    private async Task<SessionDocument?> SessionAsync(string id, Action<SessionDocument> mutate)
    {
        if (BeforeSessionWrite is { } before) await before(id);
        return Update(Sessions, id, mutate);
    }

    private async Task EncounterAsync(EncounterDocument encounter)
    {
        if (BeforeEncounterWrite is { } before) await before(encounter.Id);
        Encounters[encounter.Id] = Clone(encounter);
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
