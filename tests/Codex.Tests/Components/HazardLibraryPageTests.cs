using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>A hazard's Library page says what sets it off, what it does and what it takes, however long the text is. It used to drop every text over 160 characters and to
/// show a check or a damage roll as an empty row.</summary>
public class HazardLibraryPageTests : ComponentTestBase
{
    [Fact]
    public void AHazardsCheckAndCondition_AreNamedInTheReadersLanguage()
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("srd5e").Returns(system);
        Services.AddSingleton(catalog);
        Services.AddSingleton(Localizer.For("ru"));
        var entry = new ContentEntry
        {
            Id = "test-wire", Type = "hazard", Name = "Test wire", SystemId = "srd5e", PackId = "test",
            Properties = new Dictionary<string, object>
            {
                ["detect"] = new List<object> { new Dictionary<string, object> { ["name"] = "The wire", ["check"] = "Perception", ["dc"] = 11L } },
                ["conditions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Prone" } },
            },
        };

        var page = Render<EntryDetail>(p => p.Add(c => c.Item, new LibraryItem(entry, null, null)).Add(c => c.Type, system.Localize("ru").EntityTypes.Single(t => t.Type == "hazard")));

        var rows = string.Join(' ', page.FindAll(".feature-list li").Select(li => li.TextContent));
        Assert.Contains("Внимательность", rows);
        Assert.Contains("Лежащий ничком", rows);
    }

    [Fact]
    public void AHazard_ShowsItsTexts_ItsChecksAndItsDamage()
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("srd5e").Returns(system);
        Services.AddSingleton(catalog);
        var effect = "The *ceiling* comes down. " + new string('x', 200);
        static Dictionary<string, object> Row(params (string Key, object Value)[] cells) => cells.ToDictionary(c => c.Key, c => c.Value);
        var entry = new ContentEntry
        {
            Id = "test-roof", Type = "hazard", Name = "Test roof", SystemId = "srd5e", PackId = "test", Description = "A roof.",
            Properties = new Dictionary<string, object>
            {
                ["trigger"] = "A creature crosses a wire.",
                ["effect"] = effect,
                ["detect"] = new List<object> { Row(("id", "wire"), ("name", "The wire"), ("check", "Perception"), ("dc", 11L)) },
                ["damage"] = new List<object> { Row(("dice", "4d10"), ("type", "bludgeoning")) },
                ["conditions"] = new List<object> { Row(("name", "Prone"), ("lasts", "1 minute")) },
            },
        };

        var page = Render<EntryDetail>(p => p.Add(c => c.Item, new LibraryItem(entry, null, null)).Add(c => c.Type, system.EntityTypes.Single(t => t.Type == "hazard")));

        Assert.Contains("A creature crosses a wire.", page.Find("dl").TextContent);
        Assert.Contains("<em>ceiling</em> comes down", page.Markup);
        var rows = page.FindAll(".feature-list li").Select(li => string.Join(' ', li.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToList();
        Assert.Equal(["The wirePerception, DC 11", "4d10 bludgeoning", "Prone (1 minute)"], rows);
    }
}
