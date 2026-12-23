using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>What four simulated people and a random clicker ran into over one evening at the table (December 2026): a number put back by the next tap, a page that
/// ended while a fact was being added, and words and numbers a Hebrew or Russian reader met in English or backwards.</summary>
public class SimulatedEveningTests : ComponentTestBase
{
    private static SystemDefinition Srd(string culture) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).Localize(culture);

    [Fact]
    public void ATypedQuantity_SurvivesATapOnEquipped_BeforeTheRowIsDrawnAgain()
    {
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var rules = new InventoryRules();
        var sheet = new Dictionary<string, object> { ["inventory"] = new List<object> { "javelin" } };
        // The rows as first drawn: over a slow connection both events come from them.
        var items = new[] { new InventoryItem(0, "javelin", new ContentEntry { Id = "javelin", Type = "equipment", Name = "Javelin" }, 1, false) };
        var cut = Render<InventoryPanel>(p => p.Add(x => x.Rules, rules).Add(x => x.Items, items).Add(x => x.Sheet, sheet).Add(x => x.CanEdit, true));

        cut.Find(Id("inventory-qty")).Change("8");
        cut.Find(Id("inventory-equip")).Change(true);

        var held = SheetRuleEngine.ParsePick(SheetRuleEngine.RawList(sheet, "inventory").Single());
        Assert.Equal(8, held.Choices["qty"]);
        Assert.Equal(1, held.Choices["equipped"]);

        cut.Find(Id("inventory-qty")).Change("5");
        held = SheetRuleEngine.ParsePick(SheetRuleEngine.RawList(sheet, "inventory").Single());
        Assert.Equal(5, held.Choices["qty"]);
        Assert.Equal(1, held.Choices["equipped"]);
    }

    [Theory]
    [InlineData("Goblin Warrior 1", "G1")]
    [InlineData("Aria Stonehelm", "AS")]
    [InlineData("Brakka", "B")]
    [InlineData("George (the Hungry)", "GH")]
    [InlineData("Hazel, baker (age 62)", "HA")]
    [InlineData("גורג׳ (George)", "גG")]
    [InlineData("???", "?")]
    [InlineData("", "?")]
    public void Initials_AreLettersOfTheName_NotItsBracketsOrAnAge(string name, string expected)
    {
        var cut = Render<ActorAvatar>(p => p.Add(x => x.Actor, new ActorDocument { Id = "a", Name = name }));
        Assert.Equal(expected, cut.Find(".avatar").TextContent.Trim());
    }

    [Theory]
    [InlineData("he", "מת", "מרוכז")]
    [InlineData("ru", "Мёртв", "Концентрация")]
    [InlineData("en", "Dead", "Concentrating")]
    public void TheStatesTheRulesSet_AreShownInTheReadersLanguage(string culture, string dead, string concentrating)
    {
        var system = Srd(culture);
        Assert.Equal(dead, system.DisplayCondition("Dead"));
        Assert.Contains(ConditionLines.Options(system, null, "", (name, _) => name), o => o.Name == "Concentrating" && o.Shown == concentrating);
    }

    [Fact]
    public void TheDamageTypes_AreOfferedInTheReadersLanguage_AndSentAsTheRulesKnowThem()
    {
        Services.AddSingleton(Localizer.For("he"));
        var actor = new ActorDocument { Id = "a1", Name = "Ash", Sheet = new Dictionary<string, object> { ["HP"] = 9L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = new(new Dictionary<string, int> { ["HP"] = 9, ["HP_Max"] = 10 }, Array.Empty<EffectSnapshot>()) });
        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Ash")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, true)
            .Add(x => x.Definition, Srd("he")).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, _ => Task.CompletedTask));

        var option = cut.Find(Id("damage-type-select")).QuerySelector("option[value='piercing']")!;
        Assert.Equal("דוקר", option.TextContent);
    }

    [Fact]
    public void AnEnglishStatBlock_KeepsItsOwnDirectionOnAHebrewPage()
    {
        Services.AddSingleton(Localizer.For("he"));
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var ogre = new ContentEntry
        {
            Id = "ogre", Type = "monster", Name = "Ogre",
            Properties =
            {
                ["armorClass"] = 11L, ["hitPoints"] = 68L, ["speed"] = "40 ft.",
                ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Greatclub", ["description"] = "Hit: 13 (2d8 + 4) Bludgeoning damage." } }
            }
        };
        var cut = Render<MonsterCard>(p => p.Add(x => x.Entry, ogre));

        Assert.All(cut.FindAll(".ref-row"), row => Assert.Equal("auto", row.GetAttribute("dir")));
        Assert.NotEmpty(cut.FindAll(".ref-row"));
        Assert.Contains(cut.FindAll(".ref-vitals bdi"), b => b.TextContent == "40 ft.");
    }

    [Fact]
    public async Task Lore_DrawnWhileANewFactIsStillBeingRead_DoesNotEndThePage()
    {
        var campaign = new CampaignDocument { Id = "c1", Name = "Table", SystemId = "x", OwnerId = "gm" };
        var facts = Substitute.For<IFactRepository>();
        var pages = Substitute.For<IWikiRepository>();
        facts.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>(), Arg.Any<IReadOnlySet<string>>())
            .Returns(new[] { new FactDocument { Id = "f1", CampaignId = "c1", Summary = "The bell is cracked", Visibility = FactVisibility.DmOnly } });
        // The pages are slow to come, and the page is drawn meanwhile.
        var slow = new TaskCompletionSource<IEnumerable<WikiPageDocument>>();
        pages.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(slow.Task);
        var registry = new ContentRegistry();
        var sessions = Substitute.For<ISessionRepository>();
        var regions = Substitute.For<IRegionRepository>();
        var library = new CampaignLibrary(registry, Substitute.For<IHomebrewRepository>(), Substitute.For<ISystemCatalog>());
        Services.AddSingleton(facts);
        Services.AddSingleton(pages);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new MentionSources(regions, library, sessions, Substitute.For<INoteRepository>(), Substitute.For<IJournalRepository>(), pages, Localizer.For("en")));
        var ctx = new CampaignContext
        {
            Campaign = campaign, Access = new CampaignAccess("c1", "gm", CampaignRole.DM), UserId = "gm", Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
            ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<LoreSection>());

        cut.FindComponent<LoreSection>().Render();
        Assert.Empty(cut.FindAll(Id("fact-card")));

        await cut.InvokeAsync(() => slow.SetResult(Array.Empty<WikiPageDocument>()));
        cut.WaitForAssertion(() => Assert.Contains("The bell is cracked", cut.Find(Id("fact-card")).TextContent), TimeSpan.FromSeconds(10));
    }
}
