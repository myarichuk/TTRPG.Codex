using Bunit;
using Codex.Core;
using Codex.Core.Components;
using Codex.Core.Rules;
using Codex.Core.Systems;
using Codex.Localization;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>What the table shows in the reader's language and with the reader's numbers: hit points with the resource's short form, a summary
/// number without a trailing zero, and a class feature's counter and rules text from the translated entry.</summary>
public class TableStringsLocalizedTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly ContentRegistry _registry = new();

    public TableStringsLocalizedTests()
    {
        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(new CampaignLibrary(_registry, null!, null!));
    }

    private static SystemDefinition Srd(string culture)
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        return culture == "en" ? system : system.Localize(culture);
    }

    private static SystemDefinition Plain(string resource) => SystemDefinitionLoader.Parse($$"""
        id: plain
        name: Plain
        resources:
          - { key: HP, {{resource}}, maxKey: HP_Max, default: 6, isPrimary: true }
        """);

    private static ActorStateSnapshot Hp(int current = 20, int max = 20) =>
        new(new Dictionary<string, int> { ["HP"] = current, ["HP_Max"] = max }, Array.Empty<EffectSnapshot>());

    private bool _localized;

    /// <summary>The reader's language, set once: bUnit takes no new services after the first render, so a test that draws twice reads in one language.</summary>
    private void Read(string culture)
    {
        if (_localized) return;
        _localized = true;
        Services.AddSingleton(Localizer.For(culture));
    }

    private IRenderedComponent<TableCard> Card(SystemDefinition definition, string culture, Dictionary<string, object>? sheet = null, bool expanded = false,
        SheetEvaluation? evaluation = null, ActorStateSnapshot? state = null)
    {
        Read(culture);
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = definition.Id })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet ?? new Dictionary<string, object>() })
            .Add(x => x.State, state ?? Hp())
            .Add(x => x.Definition, definition)
            .Add(x => x.Evaluation, evaluation)
            .Add(x => x.Expanded, expanded)
            .Add(x => x.CanAct, true)
            .Add(x => x.Full, true));
    }

    private IRenderedComponent<InitiativeRow> Row(SystemDefinition definition, string culture)
    {
        Read(culture);
        return Render<InitiativeRow>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = definition.Id })
            .Add(x => x.Participant, new ParticipantSnapshot("ash", 12, 0, TurnState.Normal, false))
            .Add(x => x.Name, "Ash")
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = new Dictionary<string, object>() })
            .Add(x => x.State, Hp())
            .Add(x => x.Definition, definition)
            .Add(x => x.IsDm, true)
            .Add(x => x.CanSeeExact, true));
    }

    // ---- Hit points ----

    [Theory]
    [InlineData("en", "20/20 HP")]
    [InlineData("ru", "20/20 ОЗ")]
    [InlineData("he", "20/20 נ״ח")]
    public void TheCard_ShortensHitPoints_WithTheResourcesAbbreviation(string culture, string expected)
    {
        var cut = Card(Srd(culture), culture);
        Assert.Equal(expected, cut.WaitForElement(Id("table-card-hp"), Wait).TextContent.Trim());
    }

    [Theory]
    [InlineData("en", "20/20 HP")]
    [InlineData("ru", "20/20 ОЗ")]
    [InlineData("he", "20/20 נ״ח")]
    public void TheInitiativeRow_ShortensHitPoints_WithTheResourcesAbbreviation(string culture, string expected)
    {
        var cut = Row(Srd(culture), culture);
        Assert.Equal(expected, cut.WaitForElement(Id("hp-badge"), Wait).TextContent.Trim());
    }

    [Fact]
    public void TheNumbers_AreIsolated_SoTheyReadAsOnePairInARightToLeftPage()
    {
        var cut = Card(Srd("he"), "he");
        Assert.Equal("20/20", cut.WaitForElement(Id("table-card-hp") + " bdi", Wait).TextContent);
        Assert.Equal("20/20", Row(Srd("he"), "he").WaitForElement(Id("hp-badge") + " bdi", Wait).TextContent);
    }

    [Fact]
    public void ASystemWithoutAnAbbreviation_FallsBackToTheLabel_ThenTheKey()
    {
        Assert.Equal("20/20 Grit", Card(Plain("label: Grit"), "en").WaitForElement(Id("table-card-hp"), Wait).TextContent.Trim());
        Assert.Equal("20/20 Grit", Row(Plain("label: Grit"), "en").WaitForElement(Id("hp-badge"), Wait).TextContent.Trim());
        Assert.Equal("20/20 HP", Card(Plain("label: ''"), "en").WaitForElement(Id("table-card-hp"), Wait).TextContent.Trim());
        Assert.Equal("20/20 HP", Row(Plain("label: ''"), "en").WaitForElement(Id("hp-badge"), Wait).TextContent.Trim());
    }

    [Fact]
    public void ThePlayersBand_IsUnchanged()
    {
        Read("en");
        var cut = Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "srd5e" })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash" })
            .Add(x => x.State, Hp())
            .Add(x => x.Definition, Srd("en"))
            .Add(x => x.Full, false));
        Assert.DoesNotContain("20", cut.WaitForElement(Id("table-card-hp"), Wait).TextContent);
    }

    // ---- The summary line ----

    [Theory]
    [InlineData("en", 3.0, "Level 3")]
    [InlineData("ru", 3.0, "Уровень 3")]
    [InlineData("he", 3.0, "דרגה 3")]
    [InlineData("ru", 2.5, "Уровень 2,5")]
    [InlineData("en", 2.5, "Level 2.5")]
    public void ANumberInTheSummary_ReadsWithoutATrailingZero_AndWithTheReadersDecimalSign(string culture, double level, string expected)
    {
        // A level the store kept as a decimal (3.0): its text carries the zero.
        var stored = level % 1 == 0 ? (object)decimal.Parse(level.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture) : level;
        Assert.EndsWith(level % 1 == 0 ? ".0" : ".5", Convert.ToString(stored, System.Globalization.CultureInfo.InvariantCulture));
        var cut = Card(Srd(culture), culture, new Dictionary<string, object> { ["level"] = stored });
        Assert.Equal(expected, cut.WaitForElement(Id("table-card-summary"), Wait).TextContent.Trim());
    }

    [Fact]
    public void ATextInTheSummary_IsUnchanged()
    {
        var cut = Card(Srd("en"), "en", new Dictionary<string, object> { ["level"] = "3", ["species"] = "human" });
        Assert.StartsWith("Level 3", cut.WaitForElement(Id("table-card-summary"), Wait).TextContent.Trim());
    }

    // ---- A class feature's counter ----

    private static readonly SystemDefinition CounterSystem = SystemDefinitionLoader.Parse("""
        id: counter-text
        name: Counter text
        moments: [{ key: downtime, label: Downtime }]
        sheetKinds:
          - kind: hero
            label: Hero
            features:
              - { list: abilities }
            lists:
              - { key: abilities, label: Abilities, type: ability }
        """);

    private sealed class Entries(params ContentEntry[] entries) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => entries.FirstOrDefault(e => e.Type == type && e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => entries.Where(e => e.Type == type);
    }

    private IRenderedComponent<TableCard> CounterCard(string culture, out List<IRuntimeCommand> sent)
    {
        var foresight = new ContentEntry
        {
            Type = "ability", Id = "foresight", Name = "Foresight", SystemId = "counter-text", PackId = "base",
            Description = "Once a rest, roll again.",
            Properties =
            {
                ["uses"] = new Dictionary<string, object> { ["key"] = "foresight", ["max"] = 2L, ["recoversOn"] = new List<object> { "downtime" } }
            }
        };
        _registry.RegisterEntry(foresight, 0);
        _registry.RegisterTranslation("counter-text", "ability", "foresight", "ru", "base-ru",
            new Dictionary<string, object> { ["name"] = "Предвидение", ["description"] = "Раз за отдых бросьте кость ещё раз." });

        var engine = new SheetRuleEngine(CounterSystem, new Entries(foresight));
        var sheet = new Dictionary<string, object> { ["kind"] = "hero", ["abilities"] = new List<object> { "foresight" } };
        var evaluation = engine.Recompute(sheet);
        Assert.Single(evaluation.Counters);

        var commands = new List<IRuntimeCommand>();
        sent = commands;
        Read(culture);
        return Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "counter-text" })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet })
            .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()))
            .Add(x => x.Definition, CounterSystem)
            .Add(x => x.Evaluation, evaluation)
            .Add(x => x.Expanded, true)
            .Add(x => x.CanAct, true)
            .Add(x => x.Full, true)
            .Add(x => x.Send, command => { commands.Add(command); return Task.CompletedTask; }));
    }

    [Fact]
    public void ACounter_ShowsTheTranslatedNameAndRulesText_InRussian()
    {
        var cut = CounterCard("ru", out _);
        var row = cut.WaitForElement(Id("table-card-counters"), Wait);
        Assert.Contains("Предвидение", row.QuerySelector(".slot-level")!.TextContent);
        Assert.Contains("Раз за отдых бросьте кость ещё раз.", cut.Find(Rules).TextContent);
        Assert.Contains("Предвидение", cut.Find(Use).GetAttribute("aria-label"));
        Assert.Contains("Предвидение", cut.Find(Regain).GetAttribute("aria-label"));
        Assert.DoesNotContain("Foresight", cut.Find(Id("table-card-counters")).TextContent);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("he")] // the pack has no Hebrew: the entry's own words
    public void ACounter_ShowsTheEnglishNameAndRulesText_InEnglish_AndWhereThePackHasNoTranslation(string culture)
    {
        var cut = CounterCard(culture, out _);
        Assert.Contains("Foresight", cut.WaitForElement(Id("table-card-counters") + " .slot-level", Wait).TextContent);
        Assert.Contains("Once a rest, roll again.", cut.Find(Rules).TextContent);
        Assert.Contains("Foresight", cut.Find(Use).GetAttribute("aria-label"));
    }

    [Fact]
    public void TheCommandsACounterSends_StayInTheEntrysOwnWords_WhateverTheReaderReads()
    {
        var cut = CounterCard("ru", out var sent);
        cut.WaitForElement(Use, Wait).Click();
        var spend = Assert.IsType<AdjustResourceCommand>(Assert.Single(sent));
        Assert.StartsWith("uses_", spend.PoolName);
        Assert.Equal(-1, spend.Delta);
        Assert.Equal("Foresight", spend.Label);
    }

    [Theory]
    [InlineData("ru", "У Ash 0 ОЗ.")]
    [InlineData("en", "Ash is at 0 HP.")]
    public void TheCommandPanel_SaysAtZeroWithTheShortName_NotTheKey(string culture, string expected)
    {
        Read(culture);
        var actor = new ActorDocument { Id = "a1", Name = "Ash", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 0L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = new(new Dictionary<string, int> { ["HP"] = 0, ["HP_Max"] = 10 }, Array.Empty<EffectSnapshot>()) });
        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Ash")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true).Add(x => x.Down, true)
            .Add(x => x.Definition, Srd(culture)).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, _ => Task.CompletedTask));
        Assert.Contains(expected, cut.WaitForElement(Id("death-save-success"), Wait).ParentElement!.TextContent);
    }

    private static readonly SystemDefinition RowSystem =SystemDefinitionLoader.Parse("""
        id: row-text
        name: Row text
        moments: [{ key: downtime, label: Downtime }]
        sheetKinds:
          - kind: hero
            label: Hero
            features:
              - { list: classes, property: features }
            lists:
              - { key: classes, label: Classes, type: warrior }
        """);

    [Theory]
    [InlineData("ru", "Второе дыхание", "Восстановите немного очков здоровья.")]
    [InlineData("en", "Second Wind", "Regain some hit points.")]
    public void ACounterOnAClassFeatureRow_ShowsTheTranslatedRowsNameAndText(string culture, string name, string text)
    {
        var warrior = new ContentEntry
        {
            Type = "warrior", Id = "fighter", Name = "Fighter", SystemId = "row-text", PackId = "base", Description = "A class of arms.",
            Properties =
            {
                ["features"] = new List<object>
                {
                    new Dictionary<string, object> { ["name"] = "Fighting Style", ["description"] = "Pick a style." },
                    new Dictionary<string, object>
                    {
                        ["name"] = "Second Wind", ["description"] = "Regain some hit points.",
                        ["uses"] = new Dictionary<string, object> { ["key"] = "wind", ["max"] = 1L, ["recoversOn"] = new List<object> { "downtime" } }
                    }
                }
            }
        };
        _registry.RegisterEntry(warrior, 0);
        _registry.RegisterTranslation("row-text", "warrior", "fighter", "ru", "base-ru", new Dictionary<string, object>
        {
            ["name"] = "Воин", ["description"] = "Класс бойцов.",
            ["features"] = new List<object>
            {
                new Dictionary<string, object> { ["name"] = "Боевой стиль", ["description"] = "Выберите стиль." },
                new Dictionary<string, object> { ["name"] = "Второе дыхание", ["description"] = "Восстановите немного очков здоровья." }
            }
        });
        var sheet = new Dictionary<string, object> { ["kind"] = "hero", ["classes"] = new List<object> { "fighter" } };
        var evaluation = new SheetRuleEngine(RowSystem, new Entries(warrior)).Recompute(sheet);
        Assert.Equal("Second Wind", Assert.Single(evaluation.Counters).Label);

        Read(culture);
        var cut = Render<TableCard>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "camp-1", SystemId = "row-text" })
            .Add(x => x.Actor, new ActorDocument { Id = "ash", Name = "Ash", Sheet = sheet })
            .Add(x => x.State, new ActorStateSnapshot(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()))
            .Add(x => x.Definition, RowSystem).Add(x => x.Evaluation, evaluation)
            .Add(x => x.Expanded, true).Add(x => x.CanAct, true).Add(x => x.Full, true));
        Assert.Contains(name, cut.WaitForElement(Id("table-card-counters") + " .slot-level", Wait).TextContent);
        Assert.Equal(text, cut.Find(Rules + " .rules-text").TextContent.Trim());
    }

    private const string Rules ="[data-testid^='table-counter-rules-']";
    private const string Use = "[data-testid^='table-counter-use-']";
    private const string Regain = "[data-testid^='table-counter-regain-']";
}
