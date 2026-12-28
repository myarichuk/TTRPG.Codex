using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Codex.Rules;
using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>A collection whose rows are not a name and a description asks for the fields its system declares. Every Four Degrees creature row used to get a name and a description, so a weakness
/// typed by a GM went to keys that the stat block never reads.</summary>
public class SchemaFormColumnsTests : ComponentTestBase
{
    [Fact]
    public void ARow_AsksForItsColumns_AndKeepsAKeyItDoesNotList()
    {
        var creature = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems/four-degrees/system.yaml")).EntityTypes.Single(t => t.Type == "creature");
        var values = new Dictionary<string, object>
        {
            ["spellcasting"] = new List<object> { new Dictionary<string, object> { ["tradition"] = "divine", ["ranks"] = "kept" } }
        };
        var form = Render<SchemaForm>(p => p
            .Add(x => x.Schema, new UISchema("creature", PreferredEditor.Form, creature.Fields.Where(f => f.Key is "weaknesses" or "spellcasting").ToList()))
            .Add(x => x.Values, values));

        form.Find("[data-rule-key=weaknesses] > .collection-editor > button").Click();
        form.Find("[data-rule-key=weaknesses] [data-rule-key=type] input").Change("cold iron");
        form.Find("[data-rule-key=weaknesses] [data-rule-key=value] input").Change("5");
        form.Find("[data-rule-key=spellcasting] [data-rule-key=dc] input").Change("21");

        var weakness = Assert.IsType<Dictionary<string, object>>(Assert.Single((List<object>)values["weaknesses"]));
        Assert.Equal(["type", "value"], weakness.Keys.Order());
        Assert.Equal("cold iron", weakness["type"]);
        Assert.Equal("5", Convert.ToString(weakness["value"], System.Globalization.CultureInfo.InvariantCulture));
        var spells = Assert.IsType<Dictionary<string, object>>(Assert.Single((List<object>)values["spellcasting"]));
        Assert.Equal("kept", spells["ranks"]);
        Assert.Equal("21", Convert.ToString(spells["dc"], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A class's spell slots could not be written by hand: the form asked each level for a name and a description.</summary>
    [Fact]
    public void ATableByLevel_IsFilledInRowByRow_ANewLevelCopyingTheLast()
    {
        var type = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems/srd5e/system.yaml")).EntityTypes.Single(t => t.Type == "class");
        var values = new Dictionary<string, object>();
        var form = Render<SchemaForm>(p => p
            .Add(x => x.Schema, new UISchema("class", PreferredEditor.Form, type.Fields.Where(f => f.Key == "spellcasting").ToList()))
            .Add(x => x.Values, values));

        form.Find("[data-testid=levels-spellcasting] > button").Click();
        form.Find("input[aria-label^='Cantrips']").Change("3");
        form.Find("input[aria-label^='Slots']").Change("2");
        form.Find("[data-testid=levels-spellcasting] > button").Click();
        form.FindAll("input[aria-label^='Slots']")[1].Change("4/2");

        var rows = ((List<object>)values["spellcasting"]).Cast<Dictionary<string, object>>().ToList();
        Assert.Equal([1L, 2L], rows.Select(r => r["level"]));
        Assert.Equal([3L, 3L], rows.Select(r => r["cantrips"]));
        Assert.Equal(["2", "4/2"], rows.Select(r => r["slots"]));
    }

    /// <summary>A step of 1 made the browser refuse a half pound item when the form was sent.</summary>
    [Fact]
    public void ANumber_TakesAFraction()
    {
        var schema = new UISchema("item", PreferredEditor.Form, [new("weight", "Weight", FieldType.Number)]);
        var values = new Dictionary<string, object>();
        var form = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, values));

        form.Find("input").Change("0.5");

        Assert.Equal("any", form.Find("input").GetAttribute("step"));
        Assert.Equal(0.5, values["weight"]);
    }

    /// <summary>A creature still being written has no stat block card yet: its rows are listed with what they hold, not as empty headings.</summary>
    [Fact]
    public void AnUnfinishedCreature_ListsWhatItsRowsHold()
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems/four-degrees/system.yaml"));
        var type = system.EntityTypes.Single(t => t.Type == "creature");
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("four-degrees").Returns(system);
        Services.AddSingleton(catalog);
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var entry = new ContentEntry
        {
            Id = "mire-hound", Type = "creature", Name = "Mire Hound", SystemId = "four-degrees",
            Properties = new() { ["weaknesses"] = new List<object> { new Dictionary<string, object> { ["type"] = "cold iron", ["value"] = 5L } } }
        };
        var detail = Render<EntryDetail>(p => p.Add(x => x.Item, new Codex.Web.Services.LibraryItem(entry, null, null)).Add(x => x.Type, type));

        Assert.Equal("Type: cold iron, Value: 5", detail.Find("[data-testid=entry-row-columns]").TextContent);
    }
}
