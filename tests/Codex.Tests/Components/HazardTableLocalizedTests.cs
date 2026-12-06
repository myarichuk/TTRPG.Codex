using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Models;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The hazard panel at the table in the reader's language: the status lines under it, the ways to find and disarm, the other methods and the routine's steps, and the
/// quick-add list. What a command sends and what the shared session log stores stay the entry's own words (every viewer reads that log).</summary>
public class HazardTableLocalizedTests : ComponentTestBase
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly IRegionRepository _regions = Substitute.For<IRegionRepository>();
    private readonly ContentRegistry _registry = new();

    private static SystemDefinition System()
    {
        var system = new SystemDefinition
        {
            EntityTypes =
            {
                new ContentTypeDefinition
                {
                    Type = "hazard",
                    Hazard = new HazardDefinition
                    {
                        Routine = "routine", Complex = "complex", Initiative = "initiative", Methods = "methods",
                        Notice = new HazardNotice { Routes = "detect" }, Disable = new HazardDisable { Routes = "disarm" },
                        Effect = new HazardEffect { Damage = "damage", Conditions = "conditions" }
                    }
                }
            }
        };
        // The system's own Russian words for a damage type and a condition, as a system.ru.yaml gives them.
        system.Translations["ru"] = new SystemTranslation
        {
            Values = { ["bludgeoning"] = "дробящий" },
            Conditions = { ["Poisoned"] = "Отравлен" }
        };
        return system;
    }

    private static Dictionary<string, object> Row(params (string Key, object Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static ContentEntry Stone() => new()
    {
        Id = "stone", Type = "hazard", Name = "Rolling Stone", SystemId = "t", PackId = "p",
        Properties =
        {
            ["complex"] = true,
            ["initiative"] = 8L,
            ["damage"] = new List<object> { Row(("dice", "1d4"),("type", "bludgeoning")) },
            ["conditions"] = new List<object> { Row(("name", "Poisoned")) },
            ["routine"] = new List<object>
            {
                Row(("name", "Roll"), ("description", "Moves.")),
                Row(("name", "Crush"), ("description", "Hits."), ("strikes", true))
            },
            ["detect"] = new List<object>
            {
                Row(("id", "look"), ("name", "Look closely"), ("needs", "A lantern")),
                Row(("id", "listen"), ("name", "Listen"), ("needs", "Silence")),
                Row(("id", "probe"), ("name", "Probe"), ("needs", "A pole"))
            },
            ["disarm"] = new List<object> { Row(("id", "wedge"), ("name", "Wedge it"), ("needs", "An iron spike")) },
            ["methods"] = new List<object> { Row(("id", "run"), ("name", "Outrun it"), ("action", "Run")), Row(("id", "break"), ("name", "Shatter it")) }
        }
    };

    private const string RussianName = "Катящийся камень";

    /// <summary>The pack's Russian text for the stone: its name and the words of its ways, other methods and steps. <paramref name="withoutListen"/> leaves the Listen route out of
    /// the translated list.</summary>
    private void Translate(bool withoutListen = false)
    {
        var detect = new List<object>
        {
            Row(("id", "look"), ("name", "Осмотреть"), ("needs", "Фонарь")),
            Row(("id", "listen"), ("name", "Прислушаться"), ("needs", "Тишина")),
            Row(("id", "probe"), ("name", "Прощупать"), ("needs", "Шест"))
        };
        if (withoutListen) detect.RemoveAt(1);
        _registry.RegisterTranslation("t", "hazard", "stone", "ru", "p-ru", new Dictionary<string, object>
        {
            ["name"] = RussianName,
            ["detect"] = detect,
            ["disarm"] = new List<object> { Row(("id", "wedge"), ("name", "Заклинить"), ("needs", "Железный клин")) },
            ["methods"] = new List<object> { Row(("id", "run"), ("name", "Убежать"), ("action", "Бег")), Row(("id", "break"), ("name", "Разбить")) },
            ["routine"] = new List<object>
            {
                Row(("name", "Катиться"), ("description", "Движется.")),
                Row(("name", "Давить"), ("description", "Бьёт."), ("strikes", true))
            }
        });
    }

    private static readonly ActorDocument Hero = new() { Id = "hero", Name = "Aria", Kind = ActorKind.PlayerCharacter };
    private static readonly ActorDocument StoneActor = new() { Id = "stone1", Name = "Rolling Stone", Kind = ActorKind.Monster, Hazard = new HazardActorLink { RegionId = "r", LocationId = "p1", Entry = "hazard/stone" } };

    private static RuntimeSnapshot Running() => RuntimeSnapshot.Empty with
    {
        Encounter = new EncounterSnapshot("e1", 1, 0, new[]
        {
            new ParticipantSnapshot("stone1", 20, 0, TurnState.Normal, false), new ParticipantSnapshot("hero", 10, 0, TurnState.Normal, false)
        }, "p1")
    };

    private sealed record Table(IRenderedComponent<HazardsTable> Panel, SessionDocument Session);

    private async Task<Table> DrawAsync(string culture)
    {
        _registry.RegisterEntry(Stone(), 0);
        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(Localizer.For(culture));
        Services.AddSingleton(new CampaignLibrary(_registry, Substitute.For<IHomebrewRepository>(), Substitute.For<ISystemCatalog>()));
        Services.AddSingleton<ILogger<HazardsTable>>(NullLogger<HazardsTable>.Instance);
        _regions.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(new[]
        {
            new RegionDocument
            {
                Id = "r", CampaignId = "c", Name = "Dungeon",
                Locations = { new LocationDocument { Id = "p1", Name = "Passage", Feature = new PlaceFeature { Hazard = new PlacedHazard { Entry = "hazard/stone" } } } }
            }
        });
        Services.AddSingleton(_regions);

        var session = new SessionDocument { Id = "s1", CampaignId = "c", Status = SessionStatus.Live };
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var hero = new ActorDocument { Id = "hero", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = new Dictionary<string, object> { ["HP"] = 30L, ["HP_Max"] = 30L } };
        ActorSheetSync.ApplySheetToState(hero, System(), components);
        var runtime = new CampaignRuntime("c", Substitute.For<IActorRepository>(), components, NullLogger.Instance, Substitute.For<ISessionRepository>(), session,
            system: System());
        runtime.Hydrate(new[] { hero });
        var cut = Render<HazardsTable>(p => p
            .Add(x => x.Campaign, new CampaignDocument { Id = "c", SystemId = "t" })
            .Add(x => x.Access, new CampaignAccess("c", "user-1", CampaignRole.DM))
            .Add(x => x.CurrentUserId, "user-1")
            .Add(x => x.Runtime, runtime)
            .Add(x => x.Definition, System())
            .Add(x => x.Actors, new[] { Hero, StoneActor })
            .Add(x => x.Snapshot, Running()));
        cut.WaitForState(() => cut.FindAll(Id("hazard-0")).Count > 0, Patience);
        await Task.CompletedTask;
        return new Table(cut, session);
    }

    private static string Said(IRenderedComponent<HazardsTable> cut) => string.Join(" | ", cut.FindAll(Id("hazard-status")).Select(e => e.TextContent));

    // ---- The status lines ----

    [Fact]
    public async Task AStepSaidInRussian_NamesTheHazardAndTheStepInRussian_ButTheSharedLogKeepsTheEntrysWords()
    {
        Translate();
        var table = await DrawAsync("ru");

        table.Panel.Find(Id("hazard-0-step-0-note")).Click();

        table.Panel.WaitForAssertion(() => Assert.Contains($"{RussianName} делает свой шаг: Катиться.", table.Panel.Markup), Patience);
        Assert.DoesNotContain("делает свой шаг: Roll", table.Panel.Markup);
        // The log line the command wrote: the entry's own hazard name and step, read by every viewer in their language.
        var logged = Assert.Single(table.Session.Events, e => e.Type == "Hazard");
        var step = Assert.Single(logged.Parts);
        Assert.Equal("Hazard.Step", step.Key);
        Assert.Equal(new[] { "Rolling Stone", "Roll" }, step.Args);
    }

    [Fact]
    public async Task AFindInRussian_SaysTheRouteInRussian_AndStillSendsTheEntrysOwnRouteKey()
    {
        Translate();
        var table = await DrawAsync("ru");
        table.Panel.Find(Id("hazard-who-hero")).Change(true);
        table.Panel.Find(Id("hazard-0-find-way")).Change("listen");

        table.Panel.Find(Id("hazard-0-find")).Click();

        // The route "listen" was found by its key (a translated key would be refused as no route), and the line says it in Russian.
        table.Panel.WaitForAssertion(() => Assert.Contains("Прислушаться", Said(table.Panel)), Patience);
        var lines = Said(table.Panel);
        Assert.Contains(RussianName, lines);
        Assert.DoesNotContain("Listen", lines);
        Assert.DoesNotContain("Rolling Stone", lines);
        var noticed = table.Session.Events.Single(e => e.Type == "Hazard").Parts.Single(p => p.Key == "Hazard.Noticed");
        Assert.Equal("Rolling Stone", noticed.Args[0]);
        Assert.Equal("Listen", noticed.Args[2]);
    }

    [Fact]
    public async Task InEnglish_TheStatusLineIsTheEntrysOwnWords()
    {
        Translate();
        var table = await DrawAsync("en");

        table.Panel.Find(Id("hazard-0-step-0-note")).Click();

        table.Panel.WaitForAssertion(() => Assert.Contains("Rolling Stone", Said(table.Panel)), Patience);
        Assert.DoesNotContain(RussianName, table.Panel.Markup);
    }

    [Fact]
    public async Task AStrikeInRussian_NamesTheDamageTypeAndTheConditionInRussian_ButTheSharedLogKeepsTheEnglishKeys()
    {
        Translate();
        var table = await DrawAsync("ru");
        table.Panel.Find(Id("hazard-who-hero")).Change(true);

        table.Panel.Find(Id("hazard-0-step-1-on")).Click();

        table.Panel.WaitForAssertion(() => Assert.Contains("дробящий", Said(table.Panel)), Patience);
        var lines = Said(table.Panel);
        Assert.Contains("Отравлен", lines);
        Assert.DoesNotContain("bludgeoning", lines);
        Assert.DoesNotContain("Poisoned", lines);
        // What the command stored: the damage type as a term keyed by the English type, the conditions as the entry's own joined text.
        var parts = table.Session.Events.Single(e => e.Type == "Hazard").Parts;
        var typed = parts.Single(p => p.Key == "Hazard.DamageTyped");
        Assert.Equal("bludgeoning", typed.Args[^1]);
        Assert.Equal($"{EventTerm.DamageTypeKind}:bludgeoning", typed.Kinds[^1]);
        Assert.Equal("Poisoned", parts.Single(p => p.Key == "Hazard.Conditions").Args[2]);
    }

    private static SystemDefinition Ranked()
    {
        var system = System();
        system.SheetRules = new SheetRules { Skills = new SkillRules { Ranks = { new RankDefinition { Key = "trained", Label = "Trained" }, new RankDefinition { Key = "expert", Label = "Expert" } } } };
        system.Translations["ru"].SheetRules.Ranks["trained"] = "Обучен";
        return system;
    }

    private static Dictionary<string, object> Poisoning(params string[] names) => new()
    {
        ["conditions"] = names.Select(n => (object)Row(("name", n))).ToList()
    };

    [Fact]
    public void ARankRefusal_NamesTheRankInRussian_AndTheStoredMessageKeepsTheEnglishLabel()
    {
        var system = Ranked();
        var ru = Localizer.For("ru");
        var shown = HazardShown.Of(new Dictionary<string, object>(), null, Def());
        var stored = EventMessage.Of("Hazard.Refused.RankTooLow", EventTerm.GmOnly("Rolling Stone"), "Listen", "Trained", EventTerm.Actor("hero", "Aria"));

        var line = shown.Lines(new[] { stored }, ru, "Rolling Stone", RussianName, HazardAction.Find, EventTerms.For(system, ru, new Dictionary<string, string>())).Single();

        Assert.Contains("«Обучен»", line);
        Assert.DoesNotContain("Trained", line);
        Assert.Equal("Trained", stored.Args[2]);
        Assert.Empty(stored.Kinds[2]);
    }

    [Fact]
    public void ARankWithNoTranslation_OrANameTheSystemDoesNotHave_StaysAsStored()
    {
        var system = Ranked();
        var ru = Localizer.For("ru");
        var shown = HazardShown.Of(new Dictionary<string, object>(), null, Def());
        var terms = EventTerms.For(system, ru, new Dictionary<string, string>());
        IReadOnlyList<string> Say(string rank) => shown.Lines(new[] { EventMessage.Of("Hazard.Refused.RankTooLow", EventTerm.GmOnly("Rolling Stone"), "Listen", rank, "Aria") }, ru, "Rolling Stone", RussianName, null, terms);

        Assert.Contains("«Expert»", Say("Expert").Single());
        Assert.Contains("«Master»", Say("Master").Single());
        // Without the terms (or in English) the rank is as stored.
        Assert.Contains("«Trained»", shown.Lines(new[] { EventMessage.Of("Hazard.Refused.RankTooLow", EventTerm.GmOnly("Rolling Stone"), "Listen", "Trained", "Aria") }, ru, "Rolling Stone", RussianName).Single());
    }

    [Fact]
    public void AConditionsLine_SaysEachConditionInRussian_OnlyWhenTheTextIsTheEntrysOwnList()
    {
        var system = System();
        var ru = Localizer.For("ru");
        var terms = EventTerms.For(system, ru, new Dictionary<string, string>());
        var shown = HazardShown.Of(Poisoning("Poisoned", "Prone"), null, Def());
        IReadOnlyList<string> Say(string joined) => shown.Lines(new[] { EventMessage.Of("Hazard.Conditions", EventTerm.GmOnly("Rolling Stone"), "Aria", joined) }, ru, "Rolling Stone", RussianName, null, terms);

        // "Prone" has no Russian word in the fixture, so it stays as it is; the list is read name by name.
        Assert.Contains("Отравлен, Prone", Say("Poisoned, Prone").Single());
        // Text that is not exactly the entry's list is left as stored (never guessed at).
        Assert.Contains("Poisoned and Prone", Say("Poisoned and Prone").Single());
    }

    [Fact]
    public void ALockedRefusal_NamesTheRouteItComesAfterByItsShownName_NotItsId()
    {
        var english = Numbers("detect", R(("id", "look"), ("name", "Look closely")));
        var translated = Numbers("detect", R(("id", "look"), ("name", "Осмотреть")));
        var shown = HazardShown.Of(english, translated, Def());
        var ru = Localizer.For("ru");

        var line = shown.Lines(new[] { EventMessage.Of("Hazard.Refused.Locked", EventTerm.GmOnly("Rolling Stone"), "Wedge it", "look") }, ru, "Rolling Stone", RussianName, HazardAction.Disable).Single();

        Assert.Contains("«Осмотреть»", line);
        Assert.DoesNotContain("«look»", line);
    }

    [Fact]
    public void ARouteTerm_IsReadByThePanelOnlyForItsOwnEntryAndLevels_AndOnlyWithAKnownList()
    {
        var english = Numbers("detect", R(("id", "look"), ("name", "Look closely")));
        var translated = Numbers("detect", R(("id", "look"), ("name", "Осмотреть")));
        var shown = HazardShown.Of(english, translated, Def()).For("hazard", "stone", null);
        var ru = Localizer.For("ru");
        string Say(EventTerm route) => shown.Lines(new[] { EventMessage.Of("Hazard.Refused.Locked", EventTerm.GmOnly("Rolling Stone"), route, "x") }, ru, "Rolling Stone", RussianName, HazardAction.Find).Single();

        Assert.Contains("«Осмотреть»", Say(EventTerm.Route("hazard", "stone", null, "look", "Look closely")));
        // Another entry, other levels, or a list the panel does not know: not read here, so the stored English stays.
        Assert.Contains("«Look closely»", Say(EventTerm.Route("hazard", "other", null, "look", "Look closely")));
        Assert.Contains("«Look closely»", Say(EventTerm.Route("hazard", "stone", "5-10", "look", "Look closely")));
        Assert.Contains("«Look closely»", Say(EventTerm.Route("hazard", "stone", null, "look", "Look closely", "methods")));
    }

    [Fact]
    public void ALockedRefusalOnARouteWithNoId_NamesTheRouteItComesAfterByItsShownName()
    {
        // The command stores the English route's key: with no id, its name.
        var english = Numbers("detect", R(("name", "Look closely"), ("check", "Perception"), ("dc", 12L)), R(("name", "Listen"), ("check", "Perception"), ("dc", 14L)));
        var translated = Numbers("detect", R(("name", "Осмотреть"), ("check", "Perception"), ("dc", 12L)), R(("name", "Прислушаться"), ("check", "Perception"), ("dc", 14L)));
        var shown = HazardShown.Of(english, translated, Def());
        var ru = Localizer.For("ru");

        var line = shown.Lines(new[] { EventMessage.Of("Hazard.Refused.Locked", EventTerm.GmOnly("Rolling Stone"), "Wedge it", "Listen") }, ru, "Rolling Stone", RussianName, HazardAction.Disable).Single();

        Assert.Contains("«Прислушаться»", line);
        Assert.DoesNotContain("«Listen»", line);
    }

    [Fact]
    public void ADegreeAndASystemWordInAStatusLine_AreSaidInRussian_ThroughTheLogsOwnTerms()
    {
        var system = System();
        system.Translations["ru"].Values["Perception"] = "Восприятие";
        var ru = Localizer.For("ru");
        var shown = HazardShown.Of(new Dictionary<string, object>(), null, Def());
        var terms = EventTerms.For(system, ru, new Dictionary<string, string>());

        // A roll's line as a hazard command adds it: the check's name is a word of the system and the outcome a degree.
        var roll = EventMessage.Of("Roll.Degree", "Aria", new EventTerm(EventTerm.SystemKind, "Perception", "Perception"), "1d20+3", 17, EventTerm.Degree("success"), "DC 15");

        var line = shown.Lines(new[] { roll }, ru, "Rolling Stone", RussianName, null, terms).Single();

        Assert.Contains("Восприятие", line);
        Assert.DoesNotContain("success", line);
        Assert.Equal("Perception", roll.Args[1]);
    }

    // ---- Ways, methods and steps ----

    [Fact]
    public async Task InRussian_TheWaysTheMethodsAndTheRoutineReadInRussian_WhileTheKeysStayTheEntrys()
    {
        Translate();
        var table = await DrawAsync("ru");
        var cut = table.Panel;

        var detect = cut.FindAll(Id("hazard-0-find-way") + " option");
        Assert.Equal(new[] { "look", "listen", "probe" }, detect.Select(o => o.GetAttribute("value")));
        Assert.Collection(detect.Select(o => o.TextContent),
            l => Assert.True(l.Contains("Осмотреть") && l.Contains("Фонарь") && !l.Contains("Look") && !l.Contains("lantern")),
            l => Assert.True(l.Contains("Прислушаться") && l.Contains("Тишина")),
            l => Assert.True(l.Contains("Прощупать") && l.Contains("Шест")));
        var disarm = cut.FindAll(Id("hazard-0-disable-way") + " option");
        Assert.Equal("wedge", disarm.Single().GetAttribute("value"));
        Assert.Contains("Заклинить", disarm.Single().TextContent);
        Assert.Contains("Убежать", cut.Markup);
        Assert.Contains("Разбить", cut.Markup);
        Assert.DoesNotContain("Outrun it", cut.Markup);
        Assert.Contains("Катиться", cut.Find(Id("hazard-0-step-0")).TextContent);
        Assert.Contains("Движется.", cut.Find(Id("hazard-0-step-0")).TextContent);
        Assert.Contains("Давить", cut.Find(Id("hazard-0-step-1")).TextContent);
        Assert.DoesNotContain("Roll", cut.Find(Id("hazard-0-step-0")).TextContent);
    }

    [Fact]
    public async Task ATranslationThatLacksARoute_LeavesThatRouteInEnglish_AndMovesNoOtherRoutesWords()
    {
        Translate(withoutListen: true);
        var table = await DrawAsync("ru");

        var options = table.Panel.FindAll(Id("hazard-0-find-way") + " option").ToDictionary(o => o.GetAttribute("value")!, o => o.TextContent);
        Assert.Contains("Осмотреть", options["look"]);
        Assert.Contains("Listen", options["listen"]);
        Assert.DoesNotContain("Прислушаться", options["listen"]);
        Assert.Contains("Прощупать", options["probe"]);
        Assert.DoesNotContain("Probe", options["probe"]);
    }

    [Fact]
    public async Task ARoutineWhoseTranslationHasADifferentNumberOfSteps_ReadsInEnglishWholly()
    {
        _registry.RegisterTranslation("t", "hazard", "stone", "ru", "p-ru", new Dictionary<string, object>
        {
            ["name"] = RussianName,
            ["routine"] = new List<object> { Row(("name", "Катиться"), ("description", "Движется.")) }
        });
        var table = await DrawAsync("ru");

        // The translation did load (the name is Russian), yet the routine, whose step count differs, reads English.
        Assert.Contains(RussianName, table.Panel.Find(Id("hazard-0")).TextContent);
        Assert.Contains("Roll", table.Panel.Find(Id("hazard-0-step-0")).TextContent);
        Assert.Contains("Crush", table.Panel.Find(Id("hazard-0-step-1")).TextContent);
    }

    [Fact]
    public void ThePanelPrintsTheShownStep_AndAStepButtonSendsTheEntrysOwnName()
    {
        HazardRequest? sent = null;
        Services.AddSingleton(Localizer.For("ru"));
        var turn = new HazardTurn("stone1", new[] { new HazardStep("Roll", "Moves."), new HazardStep("Crush", "Hits.", true) }, true, false, true,
            new[] { new HazardStep("Катиться", "Движется."), new HazardStep("Давить", "Бьёт.", true) });
        var site = new HazardSite("r", "p1", "Rolling Stone", new PlacedHazard { Entry = "hazard/stone" }, Stone(), System().EntityTypes[0]);
        var view = new HazardView("r|p1", site, RussianName, "Passage", HazardState.Hidden, 0, Array.Empty<string>(), Array.Empty<HazardWay>(), Array.Empty<HazardWay>(),
            Array.Empty<string>(), 0, Turn: turn);
        var cut = Render<HazardsPanel>(p => p
            .Add(x => x.Hazards, new[] { view })
            .Add(x => x.Who, new[] { new HazardWho("hero", "Aria") })
            .Add(x => x.OnRequest, (HazardRequest r) => sent = r));

        Assert.Contains("Катиться", cut.Find(Id("hazard-0-step-0")).TextContent);
        cut.Find(Id("hazard-0-step-0-note")).Click();

        Assert.Equal("Roll", sent!.Route);
    }

    // ---- Quick add ----

    [Fact]
    public void QuickAdd_ListsAComplexHazardInRussian_WithItsAriaLabel_AndAddsTheOneTheDefinitionIs()
    {
        _registry.RegisterEntry(Stone(), 0);
        _registry.RegisterActor(new ActorDefinition { Id = "goblin", SystemId = "t", Name = "Goblin", Tags = new List<string> { "monster" } }, 0);
        _registry.RegisterActor(new ActorDefinition
        {
            Id = "stone", SystemId = "t", Name = "Rolling Stone", Tags = new List<string> { "hazard" },
            Properties = new Dictionary<string, object> { ["initiative"] = 8L }
        }, 0);
        Translate();
        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(Localizer.For("ru"));
        HazardOffer? added = null;
        var cut = Render<QuickAddPanel>(p => p
            .Add(x => x.SystemId, "t")
            .Add(x => x.OnAdd, _ => Task.FromResult(true))
            .Add(x => x.OnAddHazard, o =>
            {
                added = o;
                return Task.FromResult(true);
            })
            .Add(x => x.HazardType, System().EntityTypes[0]));

        // Found by the Russian name as well as the English one.
        cut.Find("#monster-search").Input("катящ");

        var list = cut.Find("ul[aria-labelledby=quick-add-hazards-heading]");
        Assert.Contains(RussianName, list.TextContent);
        Assert.DoesNotContain("Rolling Stone", list.TextContent);
        Assert.Contains(RussianName, list.QuerySelector("button")!.GetAttribute("aria-label"));
        list.QuerySelector("button")!.Click();
        // The offer is the registry's own definition: the actor it becomes is named as a prepared encounter's start names it.
        Assert.Equal("Rolling Stone", added!.Definition.Name);
    }

    [Fact]
    public void QuickAdd_ListsACreatureInRussianToo_AndInEnglishAsItIs()
    {
        _registry.RegisterEntry(new ContentEntry { Id = "goblin", Type = "monster", Name = "Goblin", SystemId = "t", PackId = "p" }, 0);
        _registry.RegisterActor(new ActorDefinition { Id = "goblin", SystemId = "t", Name = "Goblin", Tags = new List<string> { "monster" } }, 0);
        _registry.RegisterTranslation("t", "monster", "goblin", "ru", "p-ru", new Dictionary<string, object> { ["name"] = "Гоблин" });
        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(Localizer.For("ru"));
        var cut = Render<QuickAddPanel>(p => p.Add(x => x.SystemId, "t").Add(x => x.OnAdd, _ => Task.FromResult(true)));

        cut.Find("#monster-search").Input("gob");

        Assert.Contains("Гоблин", cut.Find("ul[aria-labelledby=quick-add-creatures-heading]").TextContent);
    }

    [Fact]
    public void QuickAdd_FindsACreatureByItsRussianName()
    {
        _registry.RegisterEntry(new ContentEntry { Id = "goblin", Type = "monster", Name = "Goblin", SystemId = "t", PackId = "p" }, 0);
        _registry.RegisterActor(new ActorDefinition { Id = "goblin", SystemId = "t", Name = "Goblin", Tags = new List<string> { "monster" } }, 0);
        _registry.RegisterTranslation("t", "monster", "goblin", "ru", "p-ru", new Dictionary<string, object> { ["name"] = "Гоблин" });
        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(Localizer.For("ru"));
        var cut = Render<QuickAddPanel>(p => p.Add(x => x.SystemId, "t").Add(x => x.OnAdd, _ => Task.FromResult(true)));

        cut.Find("#monster-search").Input("гобл");

        Assert.Contains("Гоблин", cut.Find("ul[aria-labelledby=quick-add-creatures-heading]").TextContent);
    }

    // ---- Pairing and status words, on HazardShown itself ----

    private static HazardDefinition Def() => System().EntityTypes[0].Hazard!;

    private static IReadOnlyDictionary<string, object> Numbers(string key, params Dictionary<string, object>[] rows) =>
        new Dictionary<string, object> { [key] = rows.Cast<object>().ToList() };

    private static Dictionary<string, object> R(params (string Key, object Value)[] pairs) => Row(pairs);

    [Fact]
    public void ARouteTranslatedWithADifferentDcOrCheck_StaysEnglish_AndOnlyThatRoute()
    {
        var english = Numbers("detect", R(("id", "a"), ("name", "Look"), ("check", "Perception"), ("dc", 15L)), R(("id", "b"), ("name", "Listen"), ("check", "Perception"), ("dc", 12L)),
            R(("id", "c"), ("name", "Probe"), ("check", "Investigation"), ("dc", 10L)));
        var translated = Numbers("detect", R(("id", "a"), ("name", "Смотреть"), ("check", "Perception"), ("dc", 99L)), R(("id", "b"), ("name", "Слушать"), ("check", "Perception"), ("dc", 12L)),
            R(("id", "c"), ("name", "Щупать"), ("check", "Survival"), ("dc", 10L)));

        var shown = HazardShown.Of(english, translated, Def());

        Assert.Equal(new[] { "Look", "Слушать", "Probe" }, shown.Detect.Select(r => r.Shown));
    }

    [Fact]
    public void ATranslationWithItsRoutesInAnotherOrder_StillPairsById()
    {
        var english = Numbers("detect", R(("id", "a"), ("name", "Look")), R(("id", "b"), ("name", "Listen")));
        var translated = Numbers("detect", R(("id", "b"), ("name", "Слушать")), R(("id", "a"), ("name", "Смотреть")));

        var shown = HazardShown.Of(english, translated, Def());

        Assert.Equal(new[] { "Смотреть", "Слушать" }, shown.Detect.Select(r => r.Shown));
    }

    [Fact]
    public void TwoRoutesWithNoIdAndTheSameData_AreNotPairedByOrder_AndReadEnglish()
    {
        var english = Numbers("detect", R(("name", "Look"), ("check", "Perception"), ("dc", 12L)), R(("name", "Listen"), ("check", "Perception"), ("dc", 12L)));
        var translated = Numbers("detect", R(("name", "Слушать"), ("check", "Perception"), ("dc", 12L)), R(("name", "Смотреть"), ("check", "Perception"), ("dc", 12L)));

        var shown = HazardShown.Of(english, translated, Def());

        Assert.Equal(new[] { "Look", "Listen" }, shown.Detect.Select(r => r.Shown));
    }

    [Fact]
    public void ADetectAndADisarmRouteSharingAnEnglishName_EachStatusLineUsesItsOwnWord()
    {
        var english = new Dictionary<string, object>
        {
            ["detect"] = new List<object> { R(("id", "d1"), ("name", "Study")) },
            ["disarm"] = new List<object> { R(("id", "x1"), ("name", "Study")) },
            ["routine"] = new List<object> { R(("name", "Study"), ("description", "")) }
        };
        var translated = new Dictionary<string, object>
        {
            ["detect"] = new List<object> { R(("id", "d1"), ("name", "Изучить")) },
            ["disarm"] = new List<object> { R(("id", "x1"), ("name", "Разобрать")) },
            ["routine"] = new List<object> { R(("name", "Шаг"), ("description", "")) }
        };
        var shown = HazardShown.Of(english, translated, Def());
        var ru = Localizer.For("ru");
        IReadOnlyList<EventMessage> Said(string key, params object[] args) => new[] { EventMessage.Of(key, new object[] { EventTerm.GmOnly("Rolling Stone") }.Concat(args).ToArray()) };

        var find = shown.Lines(Said("Hazard.Missed", EventTerm.Actor("hero", "Aria"), "Study"), ru, "Rolling Stone", RussianName, HazardAction.Find);
        var disable = shown.Lines(Said("Hazard.Refused.RankTooLow", "Study", "trained", EventTerm.Actor("hero", "Aria")), ru, "Rolling Stone", RussianName, HazardAction.Disable);
        var step = shown.Lines(Said("Hazard.Step", "Study"), ru, "Rolling Stone", RussianName, HazardAction.Routine);

        Assert.Contains("Изучить", find.Single());
        Assert.DoesNotContain("Разобрать", find.Single());
        Assert.Contains("Разобрать", disable.Single());
        Assert.DoesNotContain("Изучить", disable.Single());
        Assert.Contains("Шаг", step.Single());
        Assert.All(find.Concat(disable).Concat(step), line => Assert.Contains(RussianName, line));
    }

    [Fact]
    public void ALockedRefusalAndTheUndoLine_ReadTheRussianNameAndWord()
    {
        var shown = HazardShown.Of(Numbers("detect", R(("id", "listen"), ("name", "Listen"))), Numbers("detect", R(("id", "listen"), ("name", "Прислушаться"))), Def());
        var ru = Localizer.For("ru");

        var locked = shown.Lines(new[] { EventMessage.Of("Hazard.Refused.Locked", EventTerm.GmOnly("Rolling Stone"), "Listen", "look") }, ru, "Rolling Stone", RussianName, HazardAction.Find);
        var undone = shown.Lines(new[] { EventMessage.Of("Hazard.Undone", EventTerm.GmOnly("Rolling Stone")) }, ru, "Rolling Stone", RussianName);

        Assert.Contains(RussianName, locked.Single());
        Assert.Contains("Прислушаться", locked.Single());
        Assert.Contains(RussianName, undone.Single());
        Assert.DoesNotContain("Rolling Stone", undone.Single());
    }

    [Fact]
    public void AShownStepWithNoShownList_OrAShorterOne_IsTheEnglishStep()
    {
        var steps = new[] { new HazardStep("Roll", "Moves."), new HazardStep("Crush", "Hits.", true) };

        var plain = new HazardTurn("a", steps, true, false, true);
        var shorter = new HazardTurn("a", steps, true, false, true, new[] { new HazardStep("Катиться", "Движется.") });

        Assert.Equal("Roll", plain.ShownStep(0).Name);
        Assert.Equal("Катиться", shorter.ShownStep(0).Name);
        Assert.Equal("Crush", shorter.ShownStep(1).Name);
    }

    // ---- Hebrew ----

    [Fact]
    public async Task InHebrew_TheStatusLineAndTheWayLabelNameTheHazardAndRouteInHebrew()
    {
        _registry.RegisterTranslation("t", "hazard", "stone", "he", "p-he", new Dictionary<string, object>
        {
            ["name"] = "אבן מתגלגלת",
            ["detect"] = new List<object>
            {
                Row(("id", "look"), ("name", "לבחון"), ("needs", "פנס")),
                Row(("id", "listen"), ("name", "להקשיב"), ("needs", "שקט")),
                Row(("id", "probe"), ("name", "לדקור"), ("needs", "מוט"))
            }
        });
        var table = await DrawAsync("he");

        Assert.Contains("להקשיב", table.Panel.Find(Id("hazard-0-find-way") + " option[value=listen]").TextContent);
        table.Panel.Find(Id("hazard-0-step-0-note")).Click();

        table.Panel.WaitForAssertion(() => Assert.Contains("אבן מתגלגלת", Said(table.Panel)), Patience);
        Assert.DoesNotContain("Rolling Stone", Said(table.Panel));
    }
}
