using Codex.ContentImport;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>The conditions a spell or a feature offers for its targets, what a use costs of a turn, and the counts of a character (Luck, hero points) an ability may spend.</summary>
public class ImposedConditionTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public ImposedConditionTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));

    public Task InitializeAsync() => _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Entries(ContentRegistry registry, string system, params ContentEntry[] homebrew) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => Candidates(type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => homebrew.Where(h => h.Type == type).Concat(registry.GetEntries(system, type));
    }

    private static Dictionary<string, object> Map(params (string Key, object Value)[] cells) => cells.ToDictionary(c => c.Key, c => c.Value);

    private SheetEvaluation Run(string id, Dictionary<string, object> picks, params ContentEntry[] homebrew)
    {
        var engine = new SheetRuleEngine(_loader.GetDefinition(id)!, new Entries(_registry, id, homebrew));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = id == "four-degrees" ? 2L : 14L;
        foreach (var (key, value) in picks) sheet[key] = value;
        return engine.Recompute(sheet);
    }

    private static ContentEntry Homebrew(string system, string type, params (string Key, object Value)[] cells) =>
        new() { Id = "mine", Type = type, Name = "Mine", SystemId = system, Properties = Map(cells) };

    [Fact]
    public void AMonksStunningStrike_OffersStunnedAgainstTheMonksOwnNumber()
    {
        var strike = Run("srd5e", Map(("class", "monk"), ("level", 5L))).Spenders.Single(s => s.Feature.Name == "Stunning Strike");

        Assert.Equal(("con", 8 + 3 + 2), (strike.Imposes!.Save, strike.Imposes.SaveDc));
        var stunned = Assert.Single(strike.Imposes.Conditions);
        Assert.Equal(("Stunned", 1), (stunned.Name, stunned.Rounds));
    }

    [Fact]
    public void ASpell_CarriesItsConditionsItsConcentrationAndItsCastingTime()
    {
        var actions = Run("srd5e", Map(("class", "bard"), ("level", 5L), ("spells", new List<object> { "hold-person", "bless", "healing-word" }))).Actions;

        var hold = actions.Single(a => a.Entry.Id == "hold-person");
        Assert.True(hold is { Concentrates: true, Takes: "Action", SaveAttribute: "wis", OnlyConditions: true });
        Assert.True(Assert.Single(hold.Conditions) is { Name: "Paralyzed", Rounds: 10, RepeatSave: true });
        Assert.Equal("Bless", Assert.Single(actions.Single(a => a.Entry.Id == "bless").Conditions).Name);
        Assert.Equal("Bonus Action", actions.Single(a => a.Entry.Id == "healing-word").Takes);
    }

    [Theory]
    [InlineData("bfrd", "talent", "backgroundTalent", "luck")]
    [InlineData("four-degrees", "feat", "feats", "heroPoints")]
    public void AHomebrewAbility_SpendsACountOfTheCharacter(string id, string type, string list, string pool)
    {
        var mine = Homebrew(id, type, ("spends", Map(("key", pool), ("amount", 1L))));
        var system = _loader.GetDefinition(id)!;

        Assert.Empty(SystemParts.UnknownPools(system, mine, Array.Empty<ContentEntry>()));
        var evaluation = Run(id, Map(("level", 3L), (list, type == "talent" ? "mine" : new List<object> { "mine" }), (pool, 2L)), mine);
        var cost = evaluation.Spenders.Single(s => s.Feature.Name == "Mine").Cost;
        Assert.Equal((pool, 1), (cost.Key, cost.Amount));
        Assert.True(cost.CanPay(key => key == pool ? 2 : null));
        Assert.False(cost.CanPay(key => key == pool ? 0 : null));
    }

    [Fact]
    public void AnAbilityWithOnlyAConditionIsUsedAtWill_AndItsNumberMayNameTheClassDc()
    {
        var mine = Homebrew("four-degrees", "feat", ("takes", "Action"), ("imposes", Map(("save", "wis"), ("dc", "classDc"), ("conditions", new List<object> { Map(("name", "Frightened"), ("value", 2L)) }))));
        var evaluation = Run("four-degrees", Map(("level", 3L), ("class", "fighter-class"), ("feats", new List<object> { "mine" })), mine);

        var use = evaluation.Spenders.Single(s => s.Feature.Name == "Mine");
        Assert.True(use.Cost.Free);
        Assert.True(use.Imposes!.SaveDc > 10, $"{use.Imposes.SaveDc}");
        Assert.Equal(2, Assert.Single(use.Imposes.Conditions).OfSave("failure", false));
    }

    [Fact]
    public void AConditionGoesByTheResultOfTheSave()
    {
        var slow = _registry.GetEntries("four-degrees", "spell").Single(e => e.Id == "slow");
        var slowed = Assert.Single(ImposedCondition.Read(_loader.GetDefinition("four-degrees")!, ((IDictionary<string, object>)slow.Properties["use"])["conditions"]));

        Assert.Equal(new[] { 0, 1, 1, 2 }, new[] { slowed.OfSave("criticalSuccess", true), slowed.OfSave("success", true), slowed.OfSave("failure", false), slowed.OfSave("criticalFailure", false) });
        Assert.Equal((1, 10), (slowed.RoundsOf("success"), slowed.RoundsOf("failure")));

        var confused = ImposedCondition.Read(_loader.GetDefinition("four-degrees")!, new List<object> { Map(("name", "confused"), ("repeatSave", "failure")) }).Single();
        Assert.True(confused.RepeatsAfter("failure"));
        Assert.False(confused.RepeatsAfter("criticalFailure"));
    }

    // Every row the importers add names a spell of the pack, and what the pack holds is what the row says.
    [Fact]
    public void EveryWrittenRow_IsInItsPack_WithConditionsTheSystemHas()
    {
        Assert.InRange(SpellConditions.Ids.Count(), 130, 200);
        foreach (var (id, spellId) in SpellConditions.Ids)
        {
            var spell = _registry.GetEntries(id, "spell").FirstOrDefault(e => e.Id == spellId);
            Assert.True(spell != null, $"{id}: {spellId}");
            Assert.True(spell!.Properties.GetValueOrDefault("use") is IDictionary<string, object> use && ImposedCondition.Read(_loader.GetDefinition(id)!, use.TryGetValue("conditions", out var rows) ? rows : null).Count > 0, spellId);
        }
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    [InlineData("four-degrees")]
    public void NoShippedEntry_NamesAConditionOrACostTheSystemHasNot(string id)
    {
        var system = _loader.GetDefinition(id)!;
        var entries = system.EntityTypes.SelectMany(t => _registry.GetEntries(id, t.Type)).ToList();

        Assert.Empty(entries.SelectMany(e => SystemParts.UnknownConditions(system, e).Select(c => $"{e.Id}: {c}")));
        Assert.Empty(entries.SelectMany(e => FeatureGrantCheck.Problems(system, e).Where(p => p.Contains("takes") || p.Contains("imposes"))));
    }

    [Fact]
    public void AProposal_IsToldWhatIsWrongWithItsCostAndItsCondition()
    {
        var system = _loader.GetDefinition("srd5e")!;
        var mine = Homebrew("srd5e", "feat", ("takes", "Free Action"), ("imposes", Map(("save", "luck"), ("dc", 12L), ("conditions", new List<object> { "Prone", "Bewildered" }))));

        var problems = string.Join("\n", FeatureGrantCheck.Problems(system, mine));
        Assert.Contains("\"takes\" is one of Action, Bonus Action, Reaction, not \"Free Action\"", problems);
        Assert.Contains("saves with \"luck\"", problems);
        Assert.Equal("Bewildered", Assert.Single(SystemParts.UnknownConditions(system, mine)));
    }

    // What a script does is code; its line says it to whoever cannot read it.
    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    [InlineData("four-degrees")]
    [InlineData("fitd-srd")]
    public void EveryScript_SaysWhatItDoes(string id)
    {
        foreach (var (name, handler) in _loader.GetDefinition(id)!.Events)
        {
            if (YamlValues.Normalize(handler) is IDictionary<string, object> map && map.ContainsKey("script")) Assert.True(map.TryGetValue("about", out var about) && about is string { Length: > 20 }, $"{id}: {name}");
        }
    }

    [Fact]
    public async Task AnOffer_IsLoggedWithoutANumber_AndAValueIsOnlyRaised()
    {
        await using var t = ChallengeTests.Open();
        var offer = new OfferConditionsCommand(t.Grog.Id, ChallengeTests.Gm, "Hold", new RollHarm { Save = "wis", SaveDc = 13, Conditions = { new ImposedCondition("Paralyzed", Rounds: 10) } });
        await t.Runtime.EnqueueAsync(offer);

        var entry = t.Runtime.Snapshot.RollLog[^1];
        Assert.True(entry.NothingRolled);
        Assert.Equal(offer.EntryId, entry.Id);

        // Exhaustion adds up; any other value is only raised to.
        await t.Runtime.EnqueueAsync(new AdjustConditionCommand(t.Snik.Id, "Exhaustion", 2) { AtLeast = true });
        await t.Runtime.EnqueueAsync(new AdjustConditionCommand(t.Snik.Id, "Exhaustion", 1) { AtLeast = true });
        Assert.Equal(3, t.Runtime.Snapshot.Actor(t.Snik.Id)!.Pool("Exhaustion")!.Value);

        await using var d = ChallengeTests.Open(_loader.GetDefinition("four-degrees")!);
        foreach (var (much, left) in new[] { (2, 2), (1, 2), (3, 3) })
        {
            await d.Runtime.EnqueueAsync(new AdjustConditionCommand(d.Snik.Id, "Frightened", much) { AtLeast = true });
            Assert.Equal(left, d.Runtime.Snapshot.Actor(d.Snik.Id)!.Pool(SheetConditions.KeyOf("Frightened", SheetConditions.EffectOf(_loader.GetDefinition("four-degrees")!, "Frightened")!.Value.Effect.Value!))!.Value);
        }
    }
}
