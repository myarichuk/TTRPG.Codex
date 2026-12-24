using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Damage a hit or a failed save leaves on its target (<c>use.lasting</c>, a Strike's printed persistent damage).</summary>
public class LastingDamageTests
{
    private static readonly SystemDefinition Degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));

    [Fact]
    public void ASaveOrAHit_TakesItsPart_UnlessTheEntrySaysAnother()
    {
        var usual = new LastingDamage("1d6", "acid");
        Assert.Equal(new[] { 0.0, 0, 1, 2 }, new[] { usual.PartOfSave(Degrees, "criticalSuccess", true), usual.PartOfSave(Degrees, "success", true), usual.PartOfSave(Degrees, "failure", false), usual.PartOfSave(Degrees, "criticalFailure", false) });
        Assert.Equal((1.0, 2.0), (usual.PartOfHit(Degrees, false), usual.PartOfHit(Degrees, true)));

        var worst = usual with { On = new() { ["failure"] = 0, ["criticalFailure"] = 1 } };
        Assert.Equal((0.0, 1.0), (worst.PartOfSave(Degrees, "failure", false), worst.PartOfSave(Degrees, "criticalFailure", false)));
        var critical = usual with { On = new() { [LastingDamage.Hit] = 0, [LastingDamage.CriticalHit] = 1 } };
        Assert.Equal((0.0, 1.0), (critical.PartOfHit(Degrees, false), critical.PartOfHit(Degrees, true)));
    }

    private sealed class PackEntries(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type);
    }

    [Theory]
    [InlineData("1d6", 2, "2d6")]
    [InlineData("2d4+1", 2, "4d4+2")]
    [InlineData("3", 2, "6")]
    [InlineData("1d6", 1, "1d6")]
    [InlineData("1d6", 0, null)]
    public void TwiceTheDamage_IsTwiceTheDice(string dice, double part, string? times) => Assert.Equal(times, new LastingDamage(dice, null).Times(part));

    [Theory]
    [InlineData("1d8+4 fire plus 1d4 persistent fire", "1d4", "fire")]
    [InlineData("2d6 mental plus Grab", null, null)]
    public void AStrikesLine_SaysWhatStays(string line, string? dice, string? type) => Assert.Equal((dice, type), (LastingDamage.InText(line)?.Dice, LastingDamage.InText(line)?.Type));

    /// <summary>A cantrip's persistent damage grows with its dice, a slot adds to it too, and a system with no such condition leaves none.</summary>
    [Fact]
    public async Task ASpellsPersistentDamage_GrowsWithItsRank()
    {
        var registry = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var system = loader.GetDefinition("four-degrees")!;
        var spells = registry.GetEntries("four-degrees", "spell").Where(s => s.Properties.GetValueOrDefault("use") is IDictionary<string, object> use && use.ContainsKey("lasting")).Select(s => s.Id).ToList();
        Assert.Contains("ignition", spells);

        var engine = new SheetRuleEngine(system, new PackEntries(registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = "wizard-class";
        sheet["level"] = 5L;
        sheet["cantrips"] = new List<object> { "ignition" };
        var ignition = engine.Recompute(sheet).Actions.Single(a => a.Entry.Id == "ignition");
        Assert.Equal(("3d4", "fire"), (ignition.Lasting!.Dice, ignition.Lasting.Type)); // used at rank 3: 1d4 and two steps
        Assert.Equal((0.0, 1.0), (ignition.Lasting.PartOfHit(system, false), ignition.Lasting.PartOfHit(system, true)));
    }
}
