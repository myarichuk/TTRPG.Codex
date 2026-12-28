using Codex.Core.AI;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What a writer of homebrew is told of the rules the table runs by itself (<see cref="SystemRuleText"/>, the second half of the world builder's <c>list_parts</c>), and
/// where it finds their text.</summary>
public class SystemRuleTextTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public SystemRuleTextTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));

    public Task InitializeAsync() => _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private string Rules(string system) => SystemRuleText.Describe(_loader.GetDefinition(system)!)!;

    [Fact]
    public void ASystemWithDeathSaves_SaysHowTheyGo()
    {
        var rules = Rules("srd5e");

        Assert.Contains("Death saves: 1d20, 10 or more succeeds; 3 successes: Stable, 3 failures: Dead.", rules);
        Assert.Contains("Concentration: Concentrating; damage asks for a con save", rules);
        Assert.Contains("Long Rest: fills HP; empties TempHP; hit dice back: all", rules);
        Assert.Contains("Poisoned (disadvantage to attack, check, initiative)", rules);
        Assert.DoesNotContain("script", rules);
    }

    [Fact]
    public void ASystemWithDegreesAndScripts_SaysThemToo()
    {
        var rules = Rules("four-degrees");

        Assert.Contains("later attacks of a turn add to the roll: 0, -5, -10; with \"agile\" in traits: 0, -4, -8", rules);
        Assert.Contains("criticalSuccess", rules);
        Assert.Contains("\"heroPoints\" (Hero Points, at most 3) may be spent by an ability too", rules);
        Assert.Contains("\"dailyPrep\" (Daily preparations)", rules);
        Assert.Contains("script acts: A dying creature makes its recovery check", rules);
        Assert.Contains("Frightened (", rules);
        Assert.Contains("Persistent Damage (deals its damage each turn until a flat check of 15)", rules);
        Assert.DoesNotContain("Death saves", rules);
    }

    [Fact]
    public void LuckIsSpentLikeAPool_ByAFeatureToo()
    {
        Assert.Contains("On rolled the game's own script acts: A failed attack or save gives the character 1 Luck", Rules("bfrd"));
        Assert.Contains("\"luck\" (Luck, at most 5) may be spent by an ability too", Rules("bfrd"));

        var spender = new ContentEntry
        {
            Id = "x", Type = "talent", Name = "Lucky", SystemId = "bfrd",
            Properties = new() { ["spends"] = new Dictionary<string, object> { ["key"] = "luck", ["amount"] = 1L } }
        };
        Assert.Empty(SystemParts.UnknownPools(_loader.GetDefinition("bfrd")!, spender, Array.Empty<ContentEntry>()));
    }

    // Read into the model's context, and sent again with each call after it.
    [Fact]
    public void TheRulesStayShort() =>
        Assert.All(new[] { "srd5e", "bfrd", "four-degrees", "fitd-srd" }, id => Assert.InRange(SystemRuleText.Describe(_loader.GetDefinition(id)!)?.Length ?? 0, 0, 7_000));

    [Fact]
    public async Task ThePartsCarryTheRules_AndASearchWithNoTypeFindsTheirText()
    {
        var builder = WorldBuilderTests.ServiceFor(_loader.GetDefinition("srd5e")!, _registry).Service;

        Assert.Contains("Death saves:", await builder.PartsAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm));
        Assert.StartsWith("rule/death-saving-throw: ", await builder.SearchLibraryAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, "death saving throw", null));
        Assert.StartsWith("condition/frightened: ", await builder.SearchLibraryAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, "frightened", null));
        Assert.StartsWith("monster/guard: ", await builder.SearchLibraryAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, "guard", null));
        Assert.All((await builder.SearchLibraryAsync(WorldBuilderTests.Campaign, WorldBuilderTests.Dm, "", null)).Split('\n'), line => Assert.StartsWith("monster/", line));
    }

    // A model leaves out what it does not need; an argument with no default failed the call.
    [Fact]
    public async Task TheSearchToolCanBeCalledWithoutAType()
    {
        string? answer = null;
        var model = new WorldBuilderTests.ScriptedModel(_ => WorldBuilderTests.Calls("c1", "search_library", """{"query": "death saving throw"}"""), messages =>
        {
            answer = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single().Result?.ToString();
            return new ChatMessage(ChatRole.Assistant, "Found.");
        });
        var chat = new WorldChat(WorldBuilderTests.ServiceFor(_loader.GetDefinition("srd5e")!, _registry).Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        await chat.SendAsync("What does a dying character roll?", _ => { }, CancellationToken.None);

        Assert.Contains("rule/death-saving-throw", answer);
    }

    [Fact]
    public void ASpellWrittenByTheGuideOfASystemWithDefenses_RollsOnTheSheet()
    {
        var system = _loader.GetDefinition("four-degrees")!;
        var guide = ActionUseGuide.For(system, "spell")!;
        Assert.Contains("\"defense\": \"Fortitude\", \"use\": {\"damage\": \"8d6\"", guide);
        Assert.Contains("\"lasting\"", guide);
        Assert.DoesNotContain("- \"attack\"", guide);

        var spell = new ContentEntry
        {
            Id = "brine-burst", Name = "Brine Burst", Type = "spell", SystemId = "four-degrees",
            Properties = new()
            {
                ["kind"] = "cantrip", ["rank"] = 1L, ["defense"] = "basic Fortitude",
                ["use"] = new Dictionary<string, object>
                {
                    ["damage"] = "2d6", ["damageType"] = "acid", ["onSave"] = "half", ["perSlot"] = "1d6",
                    ["lasting"] = new Dictionary<string, object> { ["damage"] = "1d4", ["type"] = "acid" }
                }
            }
        };
        var engine = new SheetRuleEngine(system, new One(spell));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["level"] = 3L;
        sheet["cantrips"] = new List<object> { "brine-burst" };

        var cast = engine.Recompute(sheet).Actions.Single(a => a.Entry.Id == "brine-burst");
        Assert.Equal(("con", "half", "3d6"), (cast.SaveAttribute, cast.OnSave, cast.Damage));
    }

    private sealed class One(ContentEntry entry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => type == entry.Type && id == entry.Id ? entry : null;
        public IEnumerable<ContentEntry> Candidates(string type) => type == entry.Type ? new[] { entry } : Array.Empty<ContentEntry>();
    }
}
