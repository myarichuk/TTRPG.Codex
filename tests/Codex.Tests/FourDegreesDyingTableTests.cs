using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The dying condition at the live table, on the real four-degrees system and its <c>rules.js</c> (rules getting-knocked-out, dying-rule, wounded,
/// instant-death and hero-points): damage and healing raise <c>damaged</c> and <c>healed</c>, a hazard raises one <c>damaged</c> for a whole blow,
/// and heroic recovery is a button. A scripted die stands in for the host's.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class FourDegreesDyingTableTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private const string Gm = "dm-user";

    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly RavenEncounterRepository _encounters;
    private readonly RegionRepository _regions;
    private readonly ComponentRegistry _registry;
    private readonly ContentRegistry _content = new();
    private readonly PluginLoader _loader;

    public FourDegreesDyingTableTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("FourDegreesDying_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _encounters = new RavenEncounterRepository(_dbService);
        _regions = new RegionRepository(_dbService);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_content));
    }

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _dbService.Dispose();

    private SystemDefinition System => _loader.GetDefinition("four-degrees")!;

    private sealed class ScriptedRoller : IDiceRoller
    {
        public Queue<int> Faces { get; } = new();

        public DiceRollResult Roll(string expression)
        {
            var kept = new List<int>();
            var modifier = 0;
            var total = 0;
            foreach (var term in Regex.Matches(expression, @"[+-]?[^+-]+").Select(m => m.Value))
            {
                var sign = term.StartsWith('-') ? -1 : 1;
                var body = term.TrimStart('+', '-');
                if (body.Contains('d'))
                {
                    var face = Faces.Count > 0 ? Faces.Dequeue() : 1;
                    kept.Add(face);
                    total += sign * face;
                }
                else
                {
                    modifier += sign * int.Parse(body, CultureInfo.InvariantCulture);
                    total += sign * int.Parse(body, CultureInfo.InvariantCulture);
                }
            }

            return new DiceRollResult(expression, kept, Array.Empty<int>(), modifier, total) { CheckDieIndex = 0 };
        }
    }

    private sealed record Table(CampaignRuntime Runtime, ScriptedRoller Dice, SessionDocument Session);

    private async Task<(Table Table, ActorDocument Actor)> OneAsync(int hp, int max, ActorKind kind = ActorKind.PlayerCharacter, int dying = 0, int wounded = 0, int heroPoints = 0, int doomed = 0)
    {
        var campaignId = Guid.NewGuid().ToString();
        var sheet = new Dictionary<string, object>
        {
            ["HP"] = (long)hp, ["HP_Max"] = (long)max, ["level"] = 5L,
            ["str"] = 0L, ["dex"] = 0L, ["con"] = 0L, ["int"] = 0L, ["wis"] = 0L, ["cha"] = 0L
        };
        if (dying > 0) sheet["condition_dying"] = (long)dying;
        if (wounded > 0) sheet["condition_wounded"] = (long)wounded;
        if (doomed > 0) sheet["condition_doomed"] = (long)doomed;
        if (heroPoints > 0) sheet["heroPoints"] = (long)heroPoints;
        var doc = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Brin", Kind = kind, OwnerUserId = "player-brin", Sheet = sheet };
        ActorSheetSync.ApplySheetToState(doc, System, _registry);
        await _actors.SaveAsync(doc);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var dice = new ScriptedRoller();
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, _encounters, dice, System) { Places = _regions };
        runtime.Hydrate(new[] { doc });
        return (new Table(runtime, dice, session), doc);
    }

    private static int Hp(Table table, ActorDocument actor) => table.Runtime.Snapshot.Actor(actor.Id)!.Pool("HP")!.Value;

    private static int Condition(Table table, ActorDocument actor, string key) =>
        (int)(YamlValues.ToNumber(table.Runtime.GetActorDocument(actor.Id)!.Sheet.GetValueOrDefault(key)) ?? 0);

    private static int Dying(Table table, ActorDocument actor) => Condition(table, actor, "condition_dying");

    private static bool Dead(Table table, ActorDocument actor) => CodexWorld.HasStatus(table.Runtime.GetEntity(actor.Id)!.Value, "Dead");

    private async Task<List<string>> LogAsync(Table table) => (await _sessions.GetAsync(table.Session.Id))!.Events.Select(e => e.Description).ToList();

    // ---- Damage ----

    [Fact]
    public async Task BroughtToZero_APlayerCharacterIsDying1_AndOnACriticalHitDying2()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal((0, 1), (Hp(table, brin), Dying(table, brin)));

        var (second, vex) = await OneAsync(10, 10);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(vex.Id, "HP", 12, "dm", IsCritical: true));
        Assert.Equal((0, 2), (Hp(second, vex), Dying(second, vex)));
    }

    [Fact]
    public async Task Wounded_AddsItsValueToTheDyingValueOfAKnockOut()
    {
        var (table, brin) = await OneAsync(10, 10, wounded: 1);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));

        Assert.Equal((2, 1), (Dying(table, brin), Condition(table, brin, "condition_wounded")));
    }

    [Fact]
    public async Task AHitWhileDying_RaisesItByOne_ACriticalByTwo_AndTheDeathValueKills()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 2);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 3, "dm"));
        Assert.Equal((3, false), (Dying(table, brin), Dead(table, brin)));

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 3, "dm", IsCritical: true));
        Assert.True(Dead(table, brin));
        Assert.Equal(0, Dying(table, brin));
    }

    [Fact]
    public async Task DoomedLowersTheValueAHitKillsAt()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 1, doomed: 1);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 2, "dm"));
        Assert.Equal((2, false), (Dying(table, brin), Dead(table, brin)));

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 2, "dm"));
        Assert.True(Dead(table, brin));
    }

    [Fact]
    public async Task MassiveDamage_KillsAtTwiceTheMaximum_AndNotBelowIt()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 19, "dm"));
        Assert.Equal((false, 1), (Dead(table, brin), Dying(table, brin)));

        var (second, vex) = await OneAsync(10, 10);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(vex.Id, "HP", 20, "dm"));
        Assert.True(Dead(second, vex));
        Assert.Contains(await LogAsync(second), l => l.Contains("Massive damage", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AHitAtZero_OnACharacterThatIsNotDying_GivesDying1()
    {
        var (table, brin) = await OneAsync(0, 10);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 2, "dm"));

        Assert.Equal(1, Dying(table, brin));
    }

    [Fact]
    public async Task ACreatureThatIsNotAPlayerCharacter_DiesAtZero_AndTheScriptAddsNothing()
    {
        var (table, wolf) = await OneAsync(5, 5, ActorKind.Monster);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(wolf.Id, "HP", 6, "dm"));

        Assert.True(Dead(table, wolf));
        Assert.Equal(0, Dying(table, wolf));
    }

    [Fact]
    public async Task OneUndo_TakesBackTheKnockOutTheDyingAndTheHitPoints()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));

        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(brin.Id));

        Assert.Equal((10, 0), (Hp(table, brin), Dying(table, brin)));
    }

    // ---- Healing ----

    [Fact]
    public async Task HealedToOneHitPoint_WhileDying_LosesTheCondition_AndWoundedRises()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 2, wounded: 1);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyHealingCommand(brin.Id, "HP", 4, "dm"));

        Assert.Equal((4, 0, 2), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "condition_wounded")));
    }

    // ---- Hazards ----

    private static ContentEntry Blast(string save = "Constitution") => new()
    {
        Id = "two-part-blast", Type = "hazard", Name = "two-part-blast", Description = string.Empty, PackId = "test",
        Properties = new Dictionary<string, object>
        {
            ["saveAttribute"] = save, ["saveDc"] = 19L, ["onSave"] = "half",
            ["damage"] = new List<object>
            {
                new Dictionary<string, object> { ["dice"] = "2d6", ["type"] = "fire" },
                new Dictionary<string, object> { ["dice"] = "1d6", ["type"] = "piercing" }
            }
        }
    };

    private async Task TriggerAsync(Table table, ActorDocument target)
    {
        var entry = Blast();
        var place = new LocationDocument { Id = "room", Name = "Room", Description = "Dim.", Feature = new PlaceFeature { Hazard = new PlacedHazard { Entry = PlacedHazard.Reference("hazard", entry.Id) } } };
        var region = new RegionDocument { Id = "regions/" + Guid.NewGuid(), CampaignId = table.Runtime.CampaignId, Name = "Hold", Locations = { place } };
        using (var session = _dbService.Store.OpenAsyncSession())
        {
            await session.StoreAsync(region);
            await session.SaveChangesAsync();
        }

        var site = new HazardSite(region.Id, place.Id, entry.Name, place.Feature!.Hazard!, entry, System.FindType("hazard")!);
        await table.Runtime.EnqueueAsync(new HazardCommand(site, HazardAction.Trigger, new[] { target.Id }, Gm));
    }

    [Fact]
    public async Task ATwoPartHazard_ThatKnocksACharacterOut_GivesOneDying_AndACriticalFailedSaveMakesItTwo_AndOneUndoTakesItBack()
    {
        var (table, brin) = await OneAsync(8, 8);
        await using var _ = table.Runtime;
        // Two damage parts (3 and 1), then the Constitution save: a 2 against DC 19 is a critical failure, which doubles them.
        foreach (var face in new[] { 3, 1, 2 }) table.Dice.Faces.Enqueue(face);

        await TriggerAsync(table, brin);

        Assert.Equal((0, 2), (Hp(table, brin), Dying(table, brin)));
        // The hazard's own log line carries what the system's rule did (the dying value), said once.
        Assert.Single((await LogAsync(table)).Where(l => l.Contains("Dying", StringComparison.Ordinal) && l.Contains('2')));
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(brin.Id));
        Assert.Equal((8, 0), (Hp(table, brin), Dying(table, brin)));
    }

    [Fact]
    public async Task ATwoPartHazard_OnADyingCharacter_RaisesTheDyingValueByOneForTheWholeBlow()
    {
        var (table, brin) = await OneAsync(0, 8, dying: 1);
        await using var _ = table.Runtime;
        // The parts (6 and 3), then a save of 12: a failure, not a critical one.
        foreach (var face in new[] { 6, 3, 12 }) table.Dice.Faces.Enqueue(face);

        await TriggerAsync(table, brin);

        Assert.Equal((2, false), (Dying(table, brin), Dead(table, brin)));
    }

    // ---- Heroic recovery ----

    [Fact]
    public async Task HeroicRecovery_ClearsDying_KeepsWounded_AndSpendsAllTheHeroPoints()
    {
        var (table, brin) = await OneAsync(10, 10, wounded: 1, heroPoints: 2);
        await using var _ = table.Runtime;
        // Knocked out first: dying 1 plus wounded 1, and unconscious.
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal(2, Dying(table, brin));

        await table.Runtime.EnqueueAsync(new MomentCommand(brin.Id, "heroicRecovery"));

        Assert.Equal((0, 1, 0), (Dying(table, brin), Condition(table, brin, "condition_wounded"), Condition(table, brin, "heroPoints")));
        Assert.Equal(0, Hp(table, brin));
        Assert.True(CodexWorld.HasStatus(table.Runtime.GetEntity(brin.Id)!.Value, "Unconscious"));
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(brin.Id));
        Assert.Equal((2, 2), (Dying(table, brin), Condition(table, brin, "heroPoints")));
    }

    [Fact]
    public async Task HeroicRecovery_WithNoHeroPoint_ChangesNothing()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 3, wounded: 1);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new MomentCommand(brin.Id, "heroicRecovery"));

        Assert.Equal((3, 1), (Dying(table, brin), Condition(table, brin, "condition_wounded")));
        Assert.Contains(await LogAsync(table), l => l.Contains("No hero points", StringComparison.Ordinal));
    }

    [Fact]
    public void TheHeroicRecoveryButton_IsOfferedOnlyWhileDying_AndIsNoPartyMoment()
    {
        var moment = SystemMoments.Find(System, "heroicRecovery")!;
        var well = new Dictionary<string, object> { ["HP"] = 10L, ["HP_Max"] = 10L };
        var dying = new Dictionary<string, object> { ["HP"] = 0L, ["HP_Max"] = 10L, ["condition_dying"] = 1L };

        Assert.True(moment.ActorOnly);
        Assert.Equal("Dying", moment.While);
        Assert.False(SystemMoments.Offered(System, well, "heroicRecovery"));
        Assert.True(SystemMoments.Offered(System, dying, "heroicRecovery"));
        Assert.DoesNotContain("heroicRecovery", SystemMoments.RefillWords(System));
        Assert.DoesNotContain("heroicRecovery", SystemMoments.ChangeMoments(System));
        Assert.DoesNotContain("heroicRecovery", SystemMoments.PartyMoments(System).Select(m => m.Key));
        Assert.Contains("dailyPrep", SystemMoments.PartyMoments(System).Select(m => m.Key));
    }

    // ---- A party in the initiative order ----

    private ActorDocument Member(string campaignId, string name, int hp = 10, ActorKind kind = ActorKind.PlayerCharacter, int dying = 0, int wounded = 0, int heroPoints = 0, int doomed = 0)
    {
        var sheet = new Dictionary<string, object>
        {
            ["HP"] = (long)hp, ["HP_Max"] = (long)hp, ["level"] = 5L,
            ["str"] = 0L, ["dex"] = 0L, ["con"] = 0L, ["int"] = 0L, ["wis"] = 0L, ["cha"] = 0L
        };
        if (dying > 0) sheet["condition_dying"] = (long)dying;
        if (wounded > 0) sheet["condition_wounded"] = (long)wounded;
        if (doomed > 0) sheet["condition_doomed"] = (long)doomed;
        if (heroPoints > 0) sheet["heroPoints"] = (long)heroPoints;
        var doc = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = name, Kind = kind, OwnerUserId = "player-" + name.ToLowerInvariant(), Sheet = sheet };
        ActorSheetSync.ApplySheetToState(doc, System, _registry);
        return doc;
    }

    /// <summary>A table with these creatures hydrated and, when <paramref name="rolls"/> are given, in the initiative order at those rolls (highest first), the first one acting.</summary>
    private async Task<Table> TableOfAsync(string campaignId, IReadOnlyList<ActorDocument> actors, params int[] rolls)
    {
        foreach (var actor in actors) await _actors.SaveAsync(actor);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var dice = new ScriptedRoller();
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, _encounters, dice, System) { Places = _regions };
        runtime.Hydrate(actors);
        for (var i = 0; i < rolls.Length; i++) await runtime.EnqueueAsync(new SetInitiativeCommand(actors[i].Id, rolls[i]));
        return new Table(runtime, dice, session);
    }

    private static string Order(Table table, params ActorDocument[] actors) =>
        string.Join(",", table.Runtime.Snapshot.Encounter!.Participants.Select(p => actors.First(a => a.Id == p.ActorId).Name));

    private static string Acting(Table table, params ActorDocument[] actors) =>
        actors.First(a => a.Id == table.Runtime.Snapshot.Encounter!.Current!.ActorId).Name;

    /// <summary>Three characters A, B and C in that order, and the turn passed on until it is C's.</summary>
    private async Task<(Table Table, ActorDocument A, ActorDocument B, ActorDocument C)> TrioOnCsTurnAsync(int heroPointsOfA = 0, int woundedOfA = 0)
    {
        var campaignId = Guid.NewGuid().ToString();
        var a = Member(campaignId, "A", heroPoints: heroPointsOfA, wounded: woundedOfA);
        var b = Member(campaignId, "B");
        var c = Member(campaignId, "C");
        var table = await TableOfAsync(campaignId, new[] { a, b, c }, 20, 15, 10);
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        return (table, a, b, c);
    }

    // ---- Knocked-out initiative (getting-knocked-out: "move your initiative position to directly before the turn in which you were reduced to 0 HP") ----

    [Fact]
    public async Task AKnockOutDuringAnotherTurn_MovesTheCreatureJustBeforeThatTurn_AndTheTurnStaysWithTheActingOne()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        Assert.Equal(("A,B,C", "C"), (Order(table, a, b, c), Acting(table, a, b, c)));

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));

        // A acts just before C next round; B keeps its place, and it is still C's turn.
        Assert.Equal(("B,A,C", "C"), (Order(table, a, b, c), Acting(table, a, b, c)));
        Assert.Equal(1, Dying(table, a));
        Assert.Contains(await LogAsync(table), l => l.Contains("directly before the current turn", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneUndo_TakesBackTheKnockOut_AndTheMoveInTheOrderWithIt()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        Assert.Equal("B,A,C", Order(table, a, b, c));

        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(a.Id));

        Assert.Equal(("A,B,C", "C", 10, 0), (Order(table, a, b, c), Acting(table, a, b, c), Hp(table, a), Dying(table, a)));
    }

    [Fact]
    public async Task AnImprovisedMove_ThatKnocksTwoOut_PutsTheOrderBackWithItsOneUndo()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new StartStoryCommand());
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(b.Id, "HP", 1, "dm"));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(b.Id, "HP", 9, "dm")); // not twice its maximum: that kills, and the dead are not moved
        Assert.Equal("A,B,C", Order(table, a, b, c)); // A was put behind B, then B behind A
        Assert.Equal((1, 1), (Dying(table, a), Dying(table, b)));
        await table.Runtime.EnqueueAsync(new AddStatusEffectCommand(a.Id, "Prone", "", 0, EffectExpiry.EndOfTurn, a.Id));
        await table.Runtime.EnqueueAsync(new FinishStoryCommand(table.Runtime.Snapshot.Story!.Id));

        await table.Runtime.EnqueueAsync(new UndoStoryCommand(table.Runtime.Snapshot.StoryTold!.Id));

        Assert.Equal(("A,B,C", "C", 10, 0), (Order(table, a, b, c), Acting(table, a, b, c), Hp(table, a), Dying(table, a)));
        Assert.Equal(0, Dying(table, b));
    }

    [Fact]
    public async Task AnImprovisedMove_ThatKnocksTheSameTwoOutTwice_PutsTheOrderBackWithItsOneUndo()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new StartStoryCommand());
        foreach (var hit in new[] { a, b, a, b })
        {
            await table.Runtime.EnqueueAsync(new ApplyHealingCommand(hit.Id, "HP", 1, "dm"));
            await table.Runtime.EnqueueAsync(new ApplyDamageCommand(hit.Id, "HP", 10, "dm"));
        }

        await table.Runtime.EnqueueAsync(new FinishStoryCommand(table.Runtime.Snapshot.Story!.Id));
        Assert.NotEqual(new[] { 20, 15, 10 }, table.Runtime.Snapshot.Encounter!.Participants.Select(p => p.InitiativeRoll));

        await table.Runtime.EnqueueAsync(new UndoStoryCommand(table.Runtime.Snapshot.StoryTold!.Id));

        Assert.Equal(("A,B,C", "C", 10, 10), (Order(table, a, b, c), Acting(table, a, b, c), Hp(table, a), Hp(table, b)));
        Assert.Equal(new[] { 20, 15, 10 }, table.Runtime.Snapshot.Encounter!.Participants.Select(p => p.InitiativeRoll));
    }

    [Fact]
    public async Task UndoAfterTheTurnMovedOn_StillPutsTheOrderBack_AndKeepsTheTurnWhereItIs()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        Assert.Equal("B", Acting(table, a, b, c));

        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(a.Id));

        // The creature's own undo point survived a turn that was not its own; the order comes back and B is still acting.
        Assert.Equal(("A,B,C", "B", 10), (Order(table, a, b, c), Acting(table, a, b, c), Hp(table, a)));
    }

    [Fact]
    public async Task AKnockOutOfTheCreatureAlreadyJustBeforeTheActingOne_ChangesNothing()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        var rolls = table.Runtime.Snapshot.Encounter!.Participants.Select(p => (p.InitiativeRoll, p.TieBreak)).ToList();

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(b.Id, "HP", 10, "dm"));

        Assert.Equal(("A,B,C", "C"), (Order(table, a, b, c), Acting(table, a, b, c)));
        Assert.Equal(rolls, table.Runtime.Snapshot.Encounter!.Participants.Select(p => (p.InitiativeRoll, p.TieBreak)).ToList());
        Assert.Equal(1, Dying(table, b));
    }

    [Fact]
    public async Task AKnockOutOnItsOwnTurn_MovesNothing_AndOneOutsideTheOrderOrAtNoEncounterIsLeftAlone()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(c.Id, "HP", 10, "dm"));
        Assert.Equal(("A,B,C", "C"), (Order(table, a, b, c), Acting(table, a, b, c)));

        var outsider = Member(table.Runtime.CampaignId, "D");
        await _actors.SaveAsync(outsider);
        await table.Runtime.EnqueueAsync(new HydrateActorCommand(outsider));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(outsider.Id, "HP", 10, "dm"));
        Assert.Equal(("A,B,C", 1), (Order(table, a, b, c), Dying(table, outsider)));

        // No encounter at all: the blow is as it always was.
        var (solo, brin) = await OneAsync(10, 10);
        await using var _2 = solo.Runtime;
        await solo.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal((0, 1), (Hp(solo, brin), Dying(solo, brin)));
    }

    // ---- Nonlethal damage (getting-knocked-out: "you don't gain the dying condition; you're instead unconscious with 0 Hit Points") ----

    [Fact]
    public async Task ANonlethalBlow_LeavesACharacterUnconsciousAt0_WithNoDying_AndMovesItsInitiative()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 12, "dm", Nonlethal: true));

        Assert.Equal((0, 0, true, false), (Hp(table, a), Dying(table, a), CodexWorld.HasStatus(table.Runtime.GetEntity(a.Id)!.Value, "Unconscious"), Dead(table, a)));
        Assert.Equal("B,A,C", Order(table, a, b, c));
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(a.Id));
        Assert.Equal(("A,B,C", 10), (Order(table, a, b, c), Hp(table, a)));
    }

    [Fact]
    public async Task ANonlethalBlow_KnocksOutAMonsterInsteadOfKillingIt_AndALethalOneStillKills()
    {
        var (table, wolf) = await OneAsync(5, 5, ActorKind.Monster);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(wolf.Id, "HP", 6, "dm", Nonlethal: true));
        Assert.Equal((false, true, 0), (Dead(table, wolf), CodexWorld.HasStatus(table.Runtime.GetEntity(wolf.Id)!.Value, "Unconscious"), Dying(table, wolf)));

        var (second, boar) = await OneAsync(5, 5, ActorKind.Monster);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(boar.Id, "HP", 6, "dm"));
        Assert.True(Dead(second, boar));
    }

    [Fact]
    public async Task ANonlethalBlow_OnACharacterAlreadyDying_RaisesDyingAsAnyBlowDoes()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 1);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 3, "dm", Nonlethal: true));

        Assert.Equal(2, Dying(table, brin));
    }

    [Fact]
    public async Task ANonlethalBlowOfTwiceTheMaximum_StillKills_BecauseInstantDeathNamesNoException()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 20, "dm", Nonlethal: true));

        Assert.True(Dead(table, brin));
    }

    [Fact]
    public async Task TheNonlethalFlag_IsIgnoredWhereTheSystemDeclaresNoNonlethalDamage()
    {
        System.Vitals!.Nonlethal = null;
        var (table, wolf) = await OneAsync(5, 5, ActorKind.Monster);
        await using var _ = table.Runtime;

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(wolf.Id, "HP", 6, "dm", Nonlethal: true));

        Assert.True(Dead(table, wolf));
    }

    // ---- Spending hero points when the dying value would rise (hero-points: "you can do this when your dying condition would increase") ----

    private static IReadOnlyList<string> Offers(Table table, ActorDocument actor) => table.Runtime.Snapshot.Actor(actor.Id)!.Offers;

    private static bool Unconscious(Table table, ActorDocument actor) => CodexWorld.HasStatus(table.Runtime.GetEntity(actor.Id)!.Value, "Unconscious");

    [Fact]
    public async Task AKnockOut_OffersAvoidingDeath_AndTakingItLeavesTheHitPointsAt0_WithNoDying_AllHeroPointsSpent_AndWoundedAsItWas()
    {
        var (table, brin) = await OneAsync(10, 10, wounded: 1, heroPoints: 2);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal(("avoidDeath", 2), (Assert.Single(Offers(table, brin)), Dying(table, brin)));

        var take = new TakeOfferCommand(brin.Id, "avoidDeath");
        await table.Runtime.EnqueueAsync(take);

        Assert.True(take.Taken);
        Assert.Equal((0, 0, 1, 0, true), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "condition_wounded"), Condition(table, brin, "heroPoints"), Unconscious(table, brin)));
        Assert.Empty(Offers(table, brin));
        Assert.Contains(await LogAsync(table), l => l.Contains("Avoid death: spend all hero points", StringComparison.Ordinal));

        // One undoable step: it takes back the choice and brings the rise back.
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(brin.Id));
        Assert.Equal((0, 2, 2, 1), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "heroPoints"), Condition(table, brin, "condition_wounded")));
    }

    [Fact]
    public async Task AHitWhileDying_OffersAvoidingDeath_AndTheRiseIsTakenBackBeforeTheDyingIsLost()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 2, heroPoints: 1);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 3, "dm"));
        Assert.Equal(3, Dying(table, brin));

        await table.Runtime.EnqueueAsync(new TakeOfferCommand(brin.Id, "avoidDeath"));

        Assert.Equal((0, 0, 0, false), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "heroPoints"), Dead(table, brin)));
    }

    [Fact]
    public async Task ARiseThatKills_StillOffersIt_AndTakingItBringsTheCreatureBackAlive_WithItsDoomedValue()
    {
        var (table, brin) = await OneAsync(10, 10, wounded: 1, doomed: 1, heroPoints: 1);
        await using var _ = table.Runtime;
        // Doomed 1: it dies at dying 3. The knock-out is dying 2 (1 and its wounded 1); the next hit makes 3, and that kills.
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Equal((2, false), (Dying(table, brin), Dead(table, brin)));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 3, "dm"));
        Assert.Equal((true, "avoidDeath"), (Dead(table, brin), Assert.Single(Offers(table, brin))));

        await table.Runtime.EnqueueAsync(new TakeOfferCommand(brin.Id, "avoidDeath"));

        Assert.Equal((false, 0, 1, 0), (Dead(table, brin), Dying(table, brin), Condition(table, brin, "condition_doomed"), Condition(table, brin, "heroPoints")));
        Assert.True(Unconscious(table, brin));
        Assert.Equal(0, Hp(table, brin));
    }

    [Fact]
    public async Task NoOffer_ForMassiveDamage_ForNoHeroPoint_OrForADropOfTheDyingValue()
    {
        var (table, brin) = await OneAsync(10, 10, heroPoints: 1);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 20, "dm"));
        Assert.True(Dead(table, brin));
        Assert.Empty(Offers(table, brin));

        var (second, vex) = await OneAsync(10, 10);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(vex.Id, "HP", 10, "dm"));
        Assert.Equal(1, Dying(second, vex));
        Assert.Empty(Offers(second, vex));

        // A recovery check that goes well is no rise.
        var (third, rue) = await OneAsync(0, 10, dying: 2, heroPoints: 1);
        await using var _3 = third.Runtime;
        await third.Runtime.EnqueueAsync(new SetInitiativeCommand(rue.Id, 10));
        await third.Runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 15 }) });
        Assert.Empty(Offers(third, rue));
    }

    [Fact]
    public async Task TheOffer_GoesWhenAnotherChangeComes_AndASecondPressFindsItTaken()
    {
        var (table, brin) = await OneAsync(10, 10, heroPoints: 1);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Single(Offers(table, brin));

        // Something else changes the creature: the rise is no longer its last change.
        await table.Runtime.EnqueueAsync(new AddStatusEffectCommand(brin.Id, "Prone", "", 0, EffectExpiry.EndOfTurn, brin.Id));
        Assert.Empty(Offers(table, brin));
        var late = new TakeOfferCommand(brin.Id, "avoidDeath");
        await table.Runtime.EnqueueAsync(late);
        Assert.False(late.Taken);
        Assert.Equal((0, 1, 1), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "heroPoints")));
        Assert.Contains(await LogAsync(table), l => l.Contains("no longer there", StringComparison.Ordinal));

        var (second, vex) = await OneAsync(10, 10, heroPoints: 1);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(vex.Id, "HP", 10, "dm"));
        await second.Runtime.EnqueueAsync(new TakeOfferCommand(vex.Id, "avoidDeath"));
        var again = new TakeOfferCommand(vex.Id, "avoidDeath");
        await second.Runtime.EnqueueAsync(again);
        Assert.False(again.Taken);
    }

    [Fact]
    public async Task AFailedRecoveryCheck_AtTheStartOfTheTurn_OffersIt_AndTheOfferRidesTheCreaturesOwnUndoPoint()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 1, wounded: 1, heroPoints: 1);
        await using var _ = table.Runtime;

        // DC 11: a 10 fails, and the value rises to 2.
        await table.Runtime.EnqueueAsync(new SetInitiativeCommand(brin.Id, 10));
        await table.Runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 10 }) });
        Assert.Equal((2, "avoidDeath"), (Dying(table, brin), Assert.Single(Offers(table, brin))));

        await table.Runtime.EnqueueAsync(new TakeOfferCommand(brin.Id, "avoidDeath"));

        Assert.Equal((0, 1, 0, 0), (Dying(table, brin), Condition(table, brin, "condition_wounded"), Condition(table, brin, "heroPoints"), Hp(table, brin)));
    }

    [Fact]
    public async Task AKnockOutByAHazard_OffersItToo_AndTheOfferStaysOnlyWhileItIsThatCreaturesLastChange()
    {
        var (table, brin) = await OneAsync(8, 8, heroPoints: 1);
        await using var _ = table.Runtime;
        // The parts (6 and 3), then a Constitution save of 12 against DC 19: a failure.
        foreach (var face in new[] { 6, 3, 12 }) table.Dice.Faces.Enqueue(face);
        await TriggerAsync(table, brin);
        Assert.Equal((0, 1), (Hp(table, brin), Dying(table, brin)));
        Assert.Equal("avoidDeath", Assert.Single(Offers(table, brin)));

        await table.Runtime.EnqueueAsync(new TakeOfferCommand(brin.Id, "avoidDeath"));

        Assert.Equal((0, 0, 0), (Hp(table, brin), Dying(table, brin), Condition(table, brin, "heroPoints")));
    }

    [Fact]
    public void TheAvoidDeathMoment_IsAnOffer_NoSheetButtonNoPartyButton_AndHeroicRecoveryIsAsItWas()
    {
        var moment = SystemMoments.Find(System, "avoidDeath")!;

        Assert.True(moment.OfferOnly);
        Assert.True(moment.ActorOnly);
        Assert.False(SystemMoments.Offered(System, new Dictionary<string, object> { ["HP"] = 0L, ["HP_Max"] = 10L, ["condition_dying"] = 1L }, "avoidDeath"));
        Assert.DoesNotContain("avoidDeath", SystemMoments.PartyMoments(System).Select(m => m.Key));
        Assert.DoesNotContain("avoidDeath", SystemMoments.RefillWords(System));
        Assert.Equal(("actor", "Dying"), (SystemMoments.Find(System, "heroicRecovery")!.ActorOnly ? "actor" : "party", SystemMoments.Find(System, "heroicRecovery")!.While));
    }

    // ---- A hazard's critical hit (critical-hits; step-4-degree-of-success) ----

    private static ContentEntry Dart(long attackBonus = 5, bool withSave = false)
    {
        var properties = new Dictionary<string, object>
        {
            ["attackBonus"] = attackBonus,
            ["damage"] = new List<object> { new Dictionary<string, object> { ["dice"] = "1d8", ["type"] = "piercing" } }
        };
        if (withSave)
        {
            properties["saveAttribute"] = "Constitution";
            properties["saveDc"] = 12L;
            properties["onSave"] = "half";
        }

        return new ContentEntry { Id = "dart-wall", Type = "hazard", Name = "dart-wall", Description = string.Empty, PackId = "test", Properties = properties };
    }

    private async Task<HazardCommand> ShootAsync(Table table, ActorDocument target, ContentEntry entry, Dictionary<string, int>? bonuses = null, IReadOnlyList<int>? rolled = null,
        IReadOnlyDictionary<string, int>? attacked = null, IReadOnlyCollection<string>? critical = null, ActorDocument? second = null)
    {
        var place = new LocationDocument { Id = "room", Name = "Room", Description = "Dim.", Feature = new PlaceFeature { Hazard = new PlacedHazard { Entry = PlacedHazard.Reference("hazard", entry.Id) } } };
        var region = new RegionDocument { Id = "regions/" + Guid.NewGuid(), CampaignId = table.Runtime.CampaignId, Name = "Hold", Locations = { place } };
        using (var session = _dbService.Store.OpenAsyncSession())
        {
            await session.StoreAsync(region);
            await session.SaveChangesAsync();
        }

        var site = new HazardSite(region.Id, place.Id, entry.Name, place.Feature!.Hazard!, entry, System.FindType("hazard")!);
        var command = new HazardCommand(site, HazardAction.Trigger, second == null ? new[] { target.Id } : new[] { target.Id, second.Id }, Gm, null, null, null, bonuses, rolled, null, attacked, critical);
        await table.Runtime.EnqueueAsync(command);
        return command;
    }

    private static Dictionary<string, int> ArmorClass(ActorDocument target, int value) =>
        new() { [HazardAsk.KeyFor(target.Id, HazardAskKind.ArmorClass, string.Empty)] = value };

    [Fact]
    public async Task AHazardsAttack_ThatIsACriticalHit_DoublesTheDamage_AndStartsDyingAt2()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;
        // Damage 6, then the attack: a natural 20 and +5 against armor class 20 is a critical hit (25 is 5 over), so 12.
        foreach (var face in new[] { 6, 20 }) table.Dice.Faces.Enqueue(face);

        var shot = await ShootAsync(table, brin, Dart(), ArmorClass(brin, 20));

        Assert.Equal(new[] { brin.Id }, shot.AttackCritical);
        Assert.Equal((0, 2), (Hp(table, brin), Dying(table, brin)));
        Assert.Contains(shot.Said!.Parts, p => p.Key == "Hazard.CriticalHit");
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(brin.Id));
        Assert.Equal((10, 0), (Hp(table, brin), Dying(table, brin)));
    }

    [Fact]
    public async Task AHazardThatKnocksTwoOut_PutsTheOrderBackWithItsOneUndo()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        foreach (var face in new[] { 6, 20, 20 }) table.Dice.Faces.Enqueue(face);
        var shot = await ShootAsync(table, a, Dart(), new[] { a, b }.SelectMany(t => ArmorClass(t, 20)).ToDictionary(p => p.Key, p => p.Value), second: b);
        Assert.Equal((2, 2), (Dying(table, a), Dying(table, b)));

        var undo = new UndoHazardCommand(shot.Site);
        await table.Runtime.EnqueueAsync(undo);

        Assert.True(undo.Done);
        Assert.Equal(("A,B,C", "C", 10, 10), (Order(table, a, b, c), Acting(table, a, b, c), Hp(table, a), Hp(table, b)));
        Assert.Equal(new[] { 20, 15, 10 }, table.Runtime.Snapshot.Encounter!.Participants.Select(p => p.InitiativeRoll));
    }

    [Fact]
    public async Task AHazardsAttack_ThatIsAnOrdinaryHit_DealsTheRolledDamage_AndStartsDyingAt1()
    {
        var (table, brin) = await OneAsync(6, 6);
        await using var _ = table.Runtime;
        // 10 + 5 = 15 against armor class 15 is a hit, not a critical one.
        foreach (var face in new[] { 6, 10 }) table.Dice.Faces.Enqueue(face);

        var shot = await ShootAsync(table, brin, Dart(), ArmorClass(brin, 15));

        Assert.Empty(shot.AttackCritical);
        Assert.Equal((0, 1), (Hp(table, brin), Dying(table, brin)));
        Assert.Contains(shot.Said!.Parts, p => p.Key == "Hazard.Hit");
    }

    [Theory]
    [InlineData(1, 6, false)] // total 6 meets armor class 6, but a natural 1 is a degree worse: a miss
    [InlineData(20, 30, true)] // total 25 is 5 short of armor class 30, but a natural 20 is a degree better: a hit (not a critical one)
    public async Task TheNaturalDie_ShiftsTheDegreeOfAHazardsAttack_AsItDoesForTheSystemsChecks(int natural, int armor, bool hits)
    {
        var (table, brin) = await OneAsync(20, 20);
        await using var _ = table.Runtime;
        foreach (var face in new[] { 4, natural }) table.Dice.Faces.Enqueue(face);

        var shot = await ShootAsync(table, brin, Dart(), ArmorClass(brin, armor));

        Assert.Equal(hits ? 16 : 20, Hp(table, brin));
        Assert.Empty(shot.AttackCritical);
    }

    [Fact]
    public async Task TheRepeatForACreatureThatWaitedForASaveBonus_StillKnowsTheAttackWasACriticalHit()
    {
        // A printed creature has no numbers on its sheet: its armor class and its save bonus are typed, the save bonus only once the attack has hit.
        var (table, _) = await OneAsync(10, 10);
        await using var _1 = table.Runtime;
        var ogre = new ActorDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = table.Runtime.CampaignId, Name = "Ogre", Kind = ActorKind.Monster,
            Sheet = new Dictionary<string, object> { ["HP"] = 30L, ["HP_Max"] = 30L, [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod }
        };
        ActorSheetSync.ApplySheetToState(ogre, System, _registry);
        await _actors.SaveAsync(ogre);
        table.Runtime.Hydrate(new[] { ogre });
        var entry = Dart(withSave: true);
        // Damage 6, a critical attack (20 + 5 against armor class 20); the save bonus is not known, so nothing is done yet.
        foreach (var face in new[] { 6, 20 }) table.Dice.Faces.Enqueue(face);
        var first = await ShootAsync(table, ogre, entry, ArmorClass(ogre, 20));
        var save = Assert.Single(first.Asks.Where(a => a.Kind == HazardAskKind.Bonus));
        Assert.Equal(new[] { ogre.Id }, first.AttackCritical);
        Assert.Equal(30, Hp(table, ogre));

        // The save bonus is typed: a 2 + 0 against DC 12 fails, and the damage already rolled is doubled still, as the attack was a critical hit.
        table.Dice.Faces.Enqueue(2);
        var bonuses = ArmorClass(ogre, 20);
        bonuses[save.Key] = 0;
        var again = await ShootAsync(table, ogre, entry, bonuses, first.DamageRolled, first.AttackRolled, first.AttackCritical);

        Assert.Equal(18, Hp(table, ogre));
        Assert.Equal(new[] { ogre.Id }, again.AttackCritical);
    }

    // ---- Review fixes ----

    [Fact]
    public async Task AnOfferWhoseHeroPointsWentInTheMeantime_IsTakenBackWhole_AndTheRiseStays()
    {
        var (table, brin) = await OneAsync(10, 10, heroPoints: 1);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(brin.Id, "HP", 10, "dm"));
        Assert.Single(Offers(table, brin));

        // Whatever made the choice give nothing (the points gone by a path the undo point does not see: a live sheet edit does not always show there), the handler
        // now does nothing: it is a rule line whose condition never holds.
        System.Events["avoidDeath"] = new List<object> { new Dictionary<string, object> { ["when"] = "1 == 2", ["intents"] = new List<object>() } };

        var take = new TakeOfferCommand(brin.Id, "avoidDeath");
        await table.Runtime.EnqueueAsync(take);

        Assert.False(take.Taken);
        Assert.Equal((0, 1, true), (Hp(table, brin), Dying(table, brin), Unconscious(table, brin)));
        Assert.Contains(await LogAsync(table), l => l.Contains("no longer there", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AKnockOutThatKills_IsMovedInTheOrderToo_SoTakingTheOfferLeavesItAliveAndMoved_AndTheLogSaysWhatDoesNotComeBack()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync(heroPointsOfA: 1, woundedOfA: 3);
        await using var _ = table.Runtime;

        // Wounded 3 makes the knock-out dying 4: it dies, and has moved before C's turn all the same.
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        Assert.Equal((true, "B,A,C"), (Dead(table, a), Order(table, a, b, c)));

        await table.Runtime.EnqueueAsync(new TakeOfferCommand(a.Id, "avoidDeath"));

        Assert.Equal((false, 0, 0, true, "B,A,C"), (Dead(table, a), Dying(table, a), Hp(table, a), Unconscious(table, a), Order(table, a, b, c)));
        Assert.Contains(await LogAsync(table), l => l.Contains("Restore those by hand", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMonsterKnockedOutNonlethally_IsNotMoved_AndADelayingCharacterThatIsKnockedOutLosesItsDelayAndHasActed()
    {
        var campaignId = Guid.NewGuid().ToString();
        var wolf = Member(campaignId, "Wolf", kind: ActorKind.Monster);
        var a = Member(campaignId, "A");
        var b = Member(campaignId, "B");
        var c = Member(campaignId, "C");
        var table = await TableOfAsync(campaignId, new[] { wolf, a, b, c }, 20, 15, 10, 5);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        Assert.Equal("C", Acting(table, wolf, a, b, c));

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(wolf.Id, "HP", 10, "dm", Nonlethal: true));
        Assert.Equal(("Wolf,A,B,C", false), (Order(table, wolf, a, b, c), Dead(table, wolf)));

        await table.Runtime.EnqueueAsync(new SetTurnStateCommand(a.Id, TurnState.Delayed));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        var moved = table.Runtime.Snapshot.Encounter!.Participants.Single(p => p.ActorId == a.Id);
        Assert.Equal(("Wolf,B,A,C", TurnState.Normal, true), (Order(table, wolf, a, b, c), moved.State, moved.HasActed));

        // Undo brings the delay and the unspent turn back with the place.
        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(a.Id));
        var back = table.Runtime.Snapshot.Encounter!.Participants.Single(p => p.ActorId == a.Id);
        Assert.Equal(("Wolf,A,B,C", TurnState.Delayed), (Order(table, wolf, a, b, c), back.State));
    }

    [Fact]
    public async Task AnUndoWhenSomeoneWasMovedSince_LeavesTheOrderAsItIs_AndSaysSo()
    {
        var (table, a, b, c) = await TrioOnCsTurnAsync();
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(a.Id, "HP", 10, "dm"));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(b.Id, "HP", 10, "dm"));
        Assert.Equal("A,B,C", Order(table, a, b, c));

        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(a.Id));

        Assert.Equal(("A,B,C", 10), (Order(table, a, b, c), Hp(table, a)));
        Assert.Contains(await LogAsync(table), l => l.Contains("initiative order was not put back", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnOfferedMoment_CannotBeFiredAsAPlainMoment_AndAnOfferOfAMomentThatIsNoOffer_IsSaidAndMakesNothing()
    {
        var (table, brin) = await OneAsync(0, 10, dying: 2, heroPoints: 2);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new MomentCommand(brin.Id, "avoidDeath"));
        Assert.Equal((2, 2), (Dying(table, brin), Condition(table, brin, "heroPoints")));
        Assert.Contains(await LogAsync(table), l => l.Contains("cannot be used as a button of its own", StringComparison.Ordinal));

        System.Moments.Single(m => m.Key == "avoidDeath").Scope = "party";
        var (second, vex) = await OneAsync(10, 10, heroPoints: 1);
        await using var _2 = second.Runtime;
        await second.Runtime.EnqueueAsync(new ApplyDamageCommand(vex.Id, "HP", 10, "dm"));
        Assert.Empty(Offers(second, vex));
        Assert.Contains(await LogAsync(second), l => l.Contains("not a choice this system declares", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALogLine_ForAKnockOutBeforeAHiddenMonstersTurn_NamesNoMonster_AndAHiddenMonstersOwnKnockOutIsNotInAPlayersLog()
    {
        var campaignId = Guid.NewGuid().ToString();
        var x = Member(campaignId, "X");
        var wolf = Member(campaignId, "Wolf", kind: ActorKind.Monster);
        wolf.Visibility = ActorVisibility.Hidden;
        var b = Member(campaignId, "B");
        var table = await TableOfAsync(campaignId, new[] { x, wolf, b }, 20, 15, 10);
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new NextTurnCommand());
        Assert.Equal("Wolf", Acting(table, x, wolf, b));

        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(b.Id, "HP", 10, "dm"));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(wolf.Id, "HP", 10, "dm", Nonlethal: true));

        var events = (await _sessions.GetAsync(table.Session.Id))!.Events;
        var seen = SessionEventRedactor.ForViewer(events, new CampaignAccess(campaignId, b.OwnerUserId!, CampaignRole.Player), new[] { x, b }).Select(e => e.Description).ToList();
        Assert.Contains(seen, l => l.Contains("directly before the current turn", StringComparison.Ordinal));
        Assert.DoesNotContain(seen, l => l.Contains("Wolf", StringComparison.Ordinal));
        Assert.Equal(1, seen.Count(l => l.Contains("directly before the current turn", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ARollMadeFromTheSheetWithANonlethalWeapon_IsNotedAsNonlethalInTheRollLog()
    {
        var (table, brin) = await OneAsync(10, 10);
        await using var _ = table.Runtime;
        var request = new SheetRollRequest { Definition = "degreeCheck", Inputs = new Dictionary<string, object?> { ["bonus"] = 5L, ["target"] = 15L } };

        await table.Runtime.EnqueueAsync(new MakeRollCommand(brin.Id, "player-brin", request, Nonlethal: true));

        Assert.True(table.Runtime.Snapshot.RollLog.Last().Nonlethal);
    }

    [Fact]
    public void ADartHazard_NeedsNoMoreThanTheSystemsOwnSettings()
    {
        Assert.Equal(2, System.Dice.CriticalDamage);
        Assert.Equal("attackBonus", System.FindType("hazard")!.Hazard!.Effect!.Attack);
        Assert.Empty(SheetRolls.Problems(System));
    }
}
