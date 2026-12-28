using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What a writer of homebrew is shown of a system's working parts (<see cref="SystemParts"/>, the world builder's <c>list_parts</c>), and what
/// a proposal is told when an ability would do nothing on the sheet.</summary>
public class SystemPartsTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public SystemPartsTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));

    public Task InitializeAsync() => _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private List<ContentEntry> Entries(string system) =>
        SystemParts.CarrierTypes(_loader.GetDefinition(system)!).SelectMany(t => _registry.GetEntries(system, t)).ToList();

    [Fact]
    public void TheParts_NameEachPoolWithItsNumbersItsSpendersAndItsNote()
    {
        var parts = SystemParts.Describe(_loader.GetDefinition("srd5e")!, Entries("srd5e"))!;

        var ki = parts.Split('\n').Single(l => l.StartsWith("- \"focus-points\"", StringComparison.Ordinal));
        Assert.Contains("(Focus Points): given by class/monk, maximum classLevel, back: all on Short Rest, all on Long Rest.", ki);
        Assert.Contains("Stunning Strike (1)", ki);
        Assert.Contains("The Monk's ki", ki);
        Assert.Contains("\"slots_1\" is a slot of level 1", parts);
        Assert.Contains("\"heals\"", parts);
        Assert.Contains("\"free\"", parts);
        Assert.Contains("\"where\"", parts);
        Assert.Contains("- \"spellcasting\" on a class", parts);
        Assert.Contains("\"slots\":", parts);
    }

    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    [InlineData("four-degrees")]
    public void EveryNoteIsOnAPoolTheSystemHas_AndThePartsStayShort(string id)
    {
        var system = _loader.GetDefinition(id)!;
        var parts = SystemParts.Describe(system, Entries(id))!;

        Assert.NotEmpty(system.SheetRules!.PoolNotes);
        Assert.All(system.SheetRules.PoolNotes, note => Assert.Contains(note.Value, parts));
        // Read into the model's context, and sent again with each call after it.
        Assert.InRange(parts.Length, 1, 12_000);
    }

    // What the checks warn a model about must be wrong in fact: nothing the shipped packs do is.
    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    [InlineData("four-degrees")]
    public void NothingShippedIsWarnedAbout(string id)
    {
        var system = _loader.GetDefinition(id)!;
        var entries = Entries(id);

        Assert.Empty(entries.SelectMany(e => SystemParts.UnknownPools(system, e, entries).Select(u => $"{e.Id}: {u}")));
        Assert.Empty(entries.SelectMany(e => SystemParts.UnknownTargets(system, e).Select(u => $"{e.Id}: {u}")));
    }

    [Fact]
    public async Task AModifierOfSomethingNoRuleReads_IsAWarning()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm,
            Class("""[{"name": "Salt Skin", "level": 1, "modifiers": [{"target": "toughness", "amount": 2}]}]"""));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Contains("Salt Skin changes \"toughness\", which no rule here reads", Assert.Single(check.Warnings));
    }

    [Fact]
    public void ASystemThatReadsNoFeaturesFromEntries_HasNoPartsToList()
    {
        var system = _loader.GetDefinition("fitd-srd")!;

        Assert.Empty(SystemParts.CarrierTypes(system));
        Assert.Null(SystemParts.Describe(system, Array.Empty<ContentEntry>()));
    }

    private WorldBuilderTests.Saving Builder() => WorldBuilderTests.ServiceFor(_loader.GetDefinition("srd5e")!, _registry);

    private static string Class(string features, string spellcasting = "[]") =>
        $$$"""{"entries": [{"ref": "c", "kind": "homebrew", "type": "class", "name": "Tidecaller", "text": "A class.", "properties": {"casterType": "full", "features": {{{features}}}, "spellcasting": {{{spellcasting}}}}}]}""";

    [Fact]
    public async Task AClassTableFromAModel_KeepsItsRows_ThoughTheyHaveNoName()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm,
            Class("[]", """[{"level": 1, "cantrips": 3, "preparedSpells": 4, "maxSpellLevel": 1, "slots": "2"}, {"level": 2, "slots": "3"}]"""));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Empty(check.Warnings);
        var rows = Assert.IsType<List<object>>(check.Bundle.Drafts.Single().Properties["spellcasting"]);
        Assert.Equal(2, rows.Count);
    }

    [Theory]
    [InlineData("tide")]         // the class's own pool
    [InlineData("focus-points")] // the Monk's
    [InlineData("slots_1")]
    public async Task AnAbilityThatSpendsWhatIsThere_IsNotWarnedAbout(string key)
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm,
            Class($$$"""[{"name": "Tide Pool", "level": 1, "uses": {"key": "tide", "max": "classLevel", "recoversOn": ["Long Rest"]}}, {"name": "Undertow", "level": 1, "spends": {"key": "{{{key}}}", "amount": 1}}]"""));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Empty(check.Warnings);
    }

    [Theory]
    [InlineData("""{"name": "Undertow", "level": 1, "spends": {"key": "spell-slots", "amount": 1}}""", "spell-slots")]
    [InlineData("""{"name": "Undertow", "level": 1, "modifiers": [{"target": "damage", "amount": "1d6", "optIn": {"label": "Undertow", "spends": {"key": "tolls", "amount": 1}}}]}""", "tolls")]
    public async Task AnAbilityThatSpendsAPoolNothingHas_IsAWarning(string feature, string key)
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, Class($"[{feature}]"));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Contains($"Undertow spends from \"{key}\", which nothing has", Assert.Single(check.Warnings));
    }

    // The form's column headings are for people; the keys the rows are saved under must reach the model some other way.
    [Fact]
    public async Task AModel_IsToldTheKeysOfATablesRows()
    {
        var fields = await Builder().Service.HomebrewFieldsAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, "class");

        Assert.Contains("Keys of a row: level, cantrips, preparedSpells, maxSpellLevel, slots.", fields);
    }

    [Fact]
    public async Task ATickedBonusInsideAnOption_KeepsWhatItSpends()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm,
            Class("""[{"name": "Tides", "level": 1, "options": [{"name": "Ebb", "modifiers": [{"target": "damage", "amount": "1d6", "optIn": {"label": "Ebb", "spends": {"key": "focus-points", "amount": 2}}}], "adds": [{"to": "grantedSpells", "entries": ["jump"], "free": {"max": 1, "recovers": [{"on": "Long Rest"}]}}]}]}]"""));

        var kept = System.Text.Json.JsonSerializer.Serialize(check.Bundle.Drafts.Single().Properties["features"]);
        Assert.Contains("""{"key":"focus-points","amount":2}""", kept);
        Assert.Contains("""{"on":"Long Rest"}""", kept);
    }

    [Fact]
    public async Task AChoiceTheFormWouldRefuse_IsAWarning()
    {
        var check = await Builder().Service.CheckAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm,
            Class("""[{"name": "Salt Lore", "level": 1, "adds": [{"to": "skills", "choose": 1, "from": "any"}]}]"""));

        Assert.True(check.Ok, string.Join("; ", check.Errors));
        Assert.Contains("Salt Lore: a choice needs a \"choice\" id", Assert.Single(check.Warnings));
    }
}
