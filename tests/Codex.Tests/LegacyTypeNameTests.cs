using Codex.Persistence;
using Codex.Persistence.Runtime;
using Raven.Client.Documents.Conventions;
using Xunit;

namespace Codex.Tests;

/// <summary>
/// RavenDB stores our own types held in <c>object</c> members (LiveHazard and HazardLedger.Seat in EncounterDocument.ActiveEffects)
/// as <c>"$type": "FullName, Assembly"</c>. Those types moved from Codex.Persistence to Codex.Runtime, so documents written before
/// the split name the old assembly; Codex.Persistence forwards the type so that they still load (see TypeForwards.cs).
/// </summary>
public class LegacyTypeNameTests
{
    private static Newtonsoft.Json.JsonSerializer Raven() => (Newtonsoft.Json.JsonSerializer)(object)new DocumentConventions().Serialization.CreateSerializer();

    [Fact]
    public void An_encounter_stored_before_the_split_still_loads()
    {
        var serializer = Raven();
        var encounter = new EncounterDocument { Id = "Encounters/1" };
        encounter.ActiveEffects["hazard:r:l"] = new LiveHazard { RegionId = "r", Name = "Pit" };
        encounter.ActiveEffects["hazardseat:a"] = new HazardLedger.Seat { InitiativeRoll = 12, TieBreak = 3 };
        var writer = new StringWriter();
        serializer.Serialize(writer, encounter);
        var current = writer.ToString();

        // The assembly a document written by the previous release names.
        var legacy = current.Replace(", Codex.Runtime\"", ", Codex.Persistence\"");
        Assert.NotEqual(current, legacy); // the $type really carries an assembly name; if Raven stops doing that this test is moot

        var back = (EncounterDocument)serializer.Deserialize(new StringReader(legacy), typeof(EncounterDocument))!;
        Assert.IsType<LiveHazard>(back.ActiveEffects["hazard:r:l"]);
        Assert.IsType<HazardLedger.Seat>(back.ActiveEffects["hazardseat:a"]);
    }

    [Fact]
    public void The_assembly_name_the_previous_release_wrote_is_still_answered_by_Codex_Persistence()
    {
        var forwarded = typeof(ActorRepository).Assembly.GetForwardedTypes();
        Assert.Contains(typeof(LiveHazard), forwarded);
        Assert.Contains(typeof(EncounterDocument), forwarded);
    }
}
