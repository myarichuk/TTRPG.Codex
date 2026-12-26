using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A campaign's own numbers in place of a system's (<see cref="DifficultyNumbers"/>), and the degrees system's own estimate (ENCOUNTER_BUILDER_DESIGN.md 23).</summary>
public class DifficultyNumbersTests : IAsyncLifetime
{
    private readonly PluginLoader _loader = new(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(new ContentRegistry()));

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private DifficultyRules Rules(string system, string culture = "en") => _loader.GetDefinition(system)!.Localize(culture).Encounters!.Difficulty!;

    private static string? Band(DifficultyRules rules, int size, params (int Level, int Count)[] creatures)
    {
        var rated = EncounterDifficulty.Rate(rules, Enumerable.Repeat(5, size).ToArray(), creatures.Select(c => new RatedLine("Foe", c.Count, c.Level)).ToList());
        return rated.Position == BandPosition.In ? rated.Band!.Key : rated.Position.ToString();
    }

    [Fact]
    public void TheDegreesSystem_CallsAsManyEqualFoesAsCharacters_TheTopOfTheLastBand()
    {
        var rules = Rules("four-degrees");
        Assert.Equal("easy", Band(rules, 4, (5, 1)));
        Assert.Equal("moderate", Band(rules, 4, (5, 2)));
        Assert.Equal("hard", Band(rules, 4, (5, 3)));
        Assert.Equal("Above", Band(rules, 4, (5, 5)));
        foreach (var size in new[] { 1, 3, 4, 6 }) Assert.Equal("deadly", Band(rules, size, (5, size)));
        Assert.Equal("hard", Band(rules, 4, (9, 1))); // one foe four levels up
        // A higher creature is never worth less.
        Assert.Equal(rules.Values.OrderBy(v => v.Delta).Select(v => v.Value), rules.Values.Select(v => v.Value).Order());
    }

    [Theory]
    [InlineData("en", "estimate")]
    [InlineData("ru", "оценка")]
    [InlineData("he", "הערכה")]
    public void TheDegreesSystem_SaysItsNumbersAreAnEstimate_InTheReadersLanguage(string culture, string word)
    {
        Assert.Contains(word, Rules("four-degrees", culture).Note);
        Assert.Null(Rules("srd5e", culture).Note);
    }

    [Theory]
    [InlineData("srd5e", 60)]
    [InlineData("four-degrees", 17)]
    public void EveryNumberOfASystem_CanBeTheCampaignsOwn_AndTheSystemsRulesStayAsTheyAre(string system, int count)
    {
        var rules = Rules(system);
        var before = DifficultyNumbers.Of(rules);
        Assert.Equal(count, before.Count);
        var own = before.ToDictionary(n => n.Key, n => n.Value + 1);

        var changed = DifficultyNumbers.With(rules, own);

        Assert.Equal(own, DifficultyNumbers.Of(changed));
        Assert.Equal(before, DifficultyNumbers.Of(rules));
        Assert.Equal(rules.Bands.Select(b => b.Label), changed.Bands.Select(b => b.Label));
    }

    [Fact]
    public void OnlyTheNumbersThatDiffer_AreKept_AndAKeyTheSystemDoesNotHave_IsPassedOver()
    {
        var rules = Rules("srd5e");
        var typed = DifficultyNumbers.Of(rules);
        typed["budget/3/low"] = 160;
        typed["budget/99/low"] = 5;

        Assert.Equal(new Dictionary<string, int> { ["budget/3/low"] = 160 }, DifficultyNumbers.Changed(rules, typed));
        Assert.Same(rules, DifficultyNumbers.With(rules, new Dictionary<string, int> { ["worth/0"] = 7 }));
    }

    [Theory]
    [InlineData("srd5e", "budget/3/moderate", 149, "budget/3/moderate")]
    [InlineData("four-degrees", "band/moderate", 99, "band/moderate")]
    public void ABandThatWouldEndBelowTheOneBeforeIt_IsFound(string system, string key, int number, string at)
    {
        var rules = Rules(system);
        Assert.Null(DifficultyNumbers.Crossing(rules));
        Assert.Equal(at, DifficultyNumbers.Crossing(DifficultyNumbers.With(rules, new Dictionary<string, int> { [key] = number }))?.Key);
    }
}
