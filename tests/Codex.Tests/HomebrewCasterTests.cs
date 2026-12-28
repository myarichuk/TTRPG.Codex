using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A class made at the table casts like a published one: its form asks for the numbers by level, and it says whose spells it may pick.</summary>
public class HomebrewCasterTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;

    public HomebrewCasterTests() => _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry));

    public Task InitializeAsync() => _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Entries(ContentRegistry registry, ContentEntry made) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => Candidates(type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => type == made.Type ? registry.GetEntries("srd5e", type).Append(made) : registry.GetEntries("srd5e", type);
    }

    private SheetEvaluation Evaluate(string spell, params object[] lists)
    {
        var made = new ContentEntry
        {
            Id = "tidecaller", Type = "class", Name = "Tidecaller",
            Properties = new()
            {
                ["casterType"] = "full", ["spellcastingAbility"] = "Wisdom", ["spellLists"] = lists.ToList(),
                ["spellcasting"] = new List<object> { new Dictionary<string, object> { ["level"] = 1L, ["cantrips"] = 3L, ["preparedSpells"] = 4L, ["maxSpellLevel"] = 1L, ["slots"] = "2" } }
            }
        };
        var engine = new SheetRuleEngine(_loader.GetDefinition("srd5e")!, new Entries(_registry, made));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = "tidecaller";
        sheet["level"] = 1L;
        sheet["spells"] = new List<object> { spell };
        return engine.Recompute(sheet);
    }

    [Theory]
    [InlineData("burning-hands", true, "wizard")]
    [InlineData("bless", false, "wizard")]
    [InlineData("bless", true, "wizard", "cleric")]
    [InlineData("burning-hands", false)]
    public void AHomebrewClass_PicksFromTheSpellListsItNames(string spell, bool allowed, params string[] lists)
    {
        var problems = Evaluate(spell, lists).Violations.Select(v => v.Message).Where(m => m.Contains("spell list")).ToList();

        if (allowed) Assert.Empty(problems);
        else Assert.Single(problems);
    }

    [Fact]
    public void EachPublishedCaster_NamesItsOwnList_SoACopyKeepsItsSpells()
    {
        var casters = _registry.GetEntries("srd5e", "class").Where(c => c.Properties.GetValueOrDefault("casterType") is string type && type != "none").ToList();

        Assert.Equal(8, casters.Count);
        Assert.All(casters, c => Assert.Equal(new object[] { c.Id }, Assert.IsAssignableFrom<IEnumerable<object>>(c.Properties["spellLists"])));
    }

    // A column the form lacks could not be written by hand, and one that needs a name would drop the rows an AI writes.
    [Theory]
    [InlineData("srd5e")]
    [InlineData("bfrd")]
    [InlineData("four-degrees")]
    public void EveryTableTheRulesReadByLevel_IsATableInTheForm_WithAllItsNumbers(string id)
    {
        var system = _loader.GetDefinition(id)!;
        var tables = SystemParts.LevelTables(system);
        var checkedTables = 0;
        foreach (var type in system.EntityTypes.Where(t => t.Type is "class" or "subclass"))
        {
            foreach (var field in type.Fields.Where(f => tables.Contains(f.Key)))
            {
                checkedTables++;
                Assert.True(LevelTable.Is(field), $"{type.Type}.{field.Key} has no columns for its rows.");
                var used = _registry.GetEntries(id, type.Type).Select(e => e.Properties.GetValueOrDefault(field.Key)).OfType<IEnumerable<object>>().SelectMany(rows => rows)
                    .OfType<IDictionary<string, object>>().SelectMany(r => r.Keys).Distinct();
                Assert.Empty(used.Except(field.Columns!.Select(c => c.Key)));
                foreach (var tag in new[] { "he", "ru" })
                {
                    var shown = system.Localize(tag).FindType(type.Type)!.Fields.First(f => f.Key == field.Key);
                    Assert.All(field.Columns!, c => Assert.NotEqual(c.Label, shown.Columns!.First(s => s.Key == c.Key).Label));
                }
            }
        }

        Assert.NotEqual(0, checkedTables);
    }

    [Fact]
    public void ANewLevel_IsOneAboveTheHighest_AndStopsAtTheTop()
    {
        var field = _loader.GetDefinition("srd5e")!.FindType("class")!.Fields.First(f => f.Key == "spellcasting");
        static Dictionary<string, object> Row(object level) => new() { ["level"] = level };

        Assert.Equal(1, LevelTable.Next([], field));
        Assert.Equal(4, LevelTable.Next([Row(3L), Row("1")], field));
        Assert.Null(LevelTable.Next([Row(20L)], field));
    }
}
