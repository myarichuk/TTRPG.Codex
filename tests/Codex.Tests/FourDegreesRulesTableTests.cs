using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>The recovery check of the real four-degrees system at a live table: the start of a dying creature's turn writes its dying and wounded
/// values into the pool, says the check, a death at the death value gives the dead status, and undo puts the numbers back.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class FourDegreesRulesTableTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private static readonly SystemDefinition System =
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", SystemDefinitionLoader.FileName));

    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _registry;

    public FourDegreesRulesTableTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("FourDegreesRules_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    public void Dispose() => _dbService.Dispose();

    private async Task<(CampaignRuntime Runtime, SessionDocument Session, ActorDocument Hero)> TableAsync(int dying, int wounded = 0, int doomed = 0)
    {
        var campaignId = Guid.NewGuid().ToString();
        var hero = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Vex", Kind = ActorKind.PlayerCharacter };
        hero.Sheet["HP"] = 0L;
        hero.Sheet["HP_Max"] = 20L;
        ActorSheetSync.ApplySheetToState(hero, System, _registry);
        await _actors.SaveAsync(hero);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, system: System);
        runtime.Hydrate(new[] { hero });
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();
        pool.Set("HP", 0);
        pool.Set("condition_dying", dying);
        pool.Set("condition_wounded", wounded);
        pool.Set("condition_doomed", doomed);
        return (runtime, session, hero);
    }

    private async Task<List<string>> LogAsync(SessionDocument session) =>
        (await _sessions.GetAsync(session.Id))!.Events.Select(e => e.Description).ToList();

    private static Task Turn(CampaignRuntime runtime, ActorDocument hero, int face) =>
        runtime.EnqueueAsync(new RaiseEventCommand(hero.Id, "turnStart", new Dictionary<string, object?>(), new SequenceDiceSource(new[] { face })));

    [Fact]
    public async Task AFailedRecoveryCheck_RaisesDying_IsLogged_AndUndoRestoresIt()
    {
        var (runtime, session, hero) = await TableAsync(dying: 1);
        await using var _ = runtime;
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();

        await Turn(runtime, hero, 4);

        Assert.Equal(2, pool.Get("condition_dying"));
        var log = await LogAsync(session);
        Assert.Contains(log, d => d.Contains("rolled d20: 4"));
        Assert.Contains(log, d => d.Contains("Recovery check"));
        Assert.Contains("Vex: Dying is now 2.", string.Join(" ", log));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Equal(1, pool.Get("condition_dying"));
    }

    [Fact]
    public async Task AdvancingInitiativeOntoADyingCharacter_RollsItsCheck_AndAnotherCreaturesTurnLogsNothing()
    {
        // The real path: the combat console's next turn. Its dice are the table's own, so the outcome is any of the four; every one moves dying 2.
        var campaignId = Guid.NewGuid().ToString();
        var other = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Lurk", Kind = ActorKind.PlayerCharacter };
        other.Sheet["HP"] = 12L;
        other.Sheet["HP_Max"] = 20L;
        ActorSheetSync.ApplySheetToState(other, System, _registry);
        await _actors.SaveAsync(other);
        var (runtime, session, hero) = await TableAsync(dying: 2, wounded: 1);
        await using var _ = runtime;
        runtime.Hydrate(new[] { hero, other });
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();
        pool.Set("HP", 0);
        pool.Set("condition_dying", 2);
        pool.Set("condition_wounded", 1);
        await runtime.EnqueueAsync(new SetInitiativeCommand(other.Id, 20));
        await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 10));

        await runtime.EnqueueAsync(new NextTurnCommand()); // onto the dying character

        var log = await LogAsync(session);
        Assert.Single(log, d => d.Contains("rolled d20"));
        Assert.Contains(log, d => d.Contains("Recovery check DC 12"));
        var dead = CodexWorld.HasStatus(runtime.GetEntity(hero.Id)!.Value, "Dead");
        Assert.True(dead || pool.Get("condition_dying") != 2);

        await runtime.EnqueueAsync(new NextTurnCommand()); // onto the healthy one: nothing is rolled or said
        Assert.Single(await LogAsync(session), d => d.Contains("rolled d20"));
        Assert.DoesNotContain(await LogAsync(session), d => d.Contains("Lurk: the turnStart"));
    }

    [Fact]
    public async Task ASuccessfulRecoveryCheck_EndsDying_AndRaisesWounded()
    {
        var (runtime, session, hero) = await TableAsync(dying: 1, wounded: 1);
        await using var _ = runtime;
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();

        await Turn(runtime, hero, 15);

        Assert.Equal(0, pool.Get("condition_dying"));
        Assert.Equal(2, pool.Get("condition_wounded"));
        var log = await LogAsync(session);
        Assert.Contains("Vex: Dying has ended.", string.Join(" ", log));
        Assert.Contains("Vex: Wounded is now 2.", string.Join(" ", log));
    }

    [Fact]
    public async Task ACheckThatReachesTheDeathValue_KillsTheCreature_WithTheDeadStatus()
    {
        var (runtime, session, hero) = await TableAsync(dying: 3);
        await using var _ = runtime;
        var entity = runtime.GetEntity(hero.Id)!.Value;

        await Turn(runtime, hero, 5);

        Assert.True(CodexWorld.HasStatus(entity, "Dead"));
        Assert.Equal(0, entity.Get<ResourcePoolComponent>().Get("condition_dying"));
        Assert.Contains("Vex dies.", string.Join(" ", await LogAsync(session)));
    }

    [Fact]
    public async Task ACreatureThatIsNotDying_HasNoCheckAndNothingInTheLog()
    {
        var (runtime, session, hero) = await TableAsync(dying: 0);
        await using var _ = runtime;

        await Turn(runtime, hero, 5);

        Assert.DoesNotContain(await LogAsync(session), d => d.Contains("rolled"));
    }

    // ---- Persistent damage: the end-of-turn flat check (conditions persistent-damage) ----

    private async Task<(CampaignRuntime Runtime, SessionDocument Session, ActorDocument Body)> BurningAsync(ActorKind kind, bool burning = true, (string Key, object Value)? sheet = null)
    {
        var campaignId = Guid.NewGuid().ToString();
        var body = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Ember", Kind = kind };
        body.Sheet["HP"] = 12L;
        body.Sheet["HP_Max"] = 20L;
        if (sheet is { } more) body.Sheet[more.Key] = more.Value;
        ActorSheetSync.ApplySheetToState(body, System, _registry);
        await _actors.SaveAsync(body);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, system: System);
        runtime.Hydrate(new[] { body });
        if (burning)
            await runtime.EnqueueAsync(new AddStatusEffectCommand(body.Id, "Persistent Damage", body.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, body.Id));
        return (runtime, session, body);
    }

    private sealed class RegistryResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(System.Id, type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(System.Id, type);
    }

    private static bool Burning(CampaignRuntime runtime, ActorDocument body) => runtime.Snapshot.Actor(body.Id)!.Effects.Any(e => e.EffectId == "Persistent Damage");

    [Theory]
    [InlineData(ActorKind.PlayerCharacter, 15, false)]
    [InlineData(ActorKind.Monster, 15, false)]
    [InlineData(ActorKind.PlayerCharacter, 14, true)]
    [InlineData(ActorKind.Monster, 14, true)]
    public async Task PersistentDamageWithNoAmount_OnlyHasItsFlatCheck(ActorKind kind, int face, bool stays)
    {
        var (runtime, session, body) = await BurningAsync(kind);
        await using var _ = runtime;

        await EndTurnAsync(runtime, body, face);

        Assert.Equal(stays, Burning(runtime, body));
        Assert.Equal(12, runtime.Snapshot.Actor(body.Id)!.Pool("HP"));
        Assert.Contains(await LogAsync(session), d => d.Contains($"Flat check DC 15: rolled {face}, and Persistent Damage {(stays ? "goes on" : "ends")}."));
    }

    [Fact]
    public async Task NoPersistentDamage_MeansNoRollAndNoLine_AtTheEndOfATurn()
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using var _ = runtime;

        await EndTurnAsync(runtime, body, 15);

        Assert.DoesNotContain(await LogAsync(session), d => d.Contains("check") || d.Contains("Persistent Damage"));
    }

    private static async Task EndTurnAsync(CampaignRuntime runtime, ActorDocument body, params int[] faces)
    {
        if (runtime.Snapshot.Encounter == null) await runtime.EnqueueAsync(new SetInitiativeCommand(body.Id, 15));
        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(faces) });
    }

    private static Task BurnAsync(CampaignRuntime runtime, ActorDocument body, string dice, string? type) =>
        runtime.EnqueueAsync(new AddStatusEffectCommand(body.Id, "Persistent Damage", "", 0, EffectExpiry.EndOfTurn, body.Id, Damage: new EffectDamage(dice, type)));

    private static IEnumerable<string> Held(CampaignRuntime runtime, ActorDocument body) =>
        runtime.Snapshot.Actor(body.Id)!.Effects.Where(e => e.EffectId == "Persistent Damage").Select(e => $"{e.Damage?.Dice} {e.Damage?.Type}");

    private static int Hp(CampaignRuntime runtime, ActorDocument body) => runtime.Snapshot.Actor(body.Id)!.Pool("HP") ?? 0;

    [Fact]
    public async Task TwoTypes_EachDealTheirOwn_AndEachHasItsOwnCheck()
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.PlayerCharacter, burning: false);
        await using var _ = runtime;
        await BurnAsync(runtime, body, "1d6", "Fire");
        await BurnAsync(runtime, body, "2", "bleed");

        await EndTurnAsync(runtime, body, 4, 15, 14); // the fire's damage, then the fire's check and the bleeding's

        Assert.Equal(6, Hp(runtime, body));
        Assert.Equal(new[] { "2 bleed" }, Held(runtime, body));
        var line = Assert.Single(await LogAsync(session), d => d.Contains("Flat check"));
        Assert.Contains("Persistent Damage, 1d6: rolled 4. Ember took 4 fire damage.", line);
        Assert.Contains("Ember took 2 bleed damage. Flat check DC 15: rolled 15, and Persistent Damage (fire) ends. Flat check DC 15: rolled 14, and Persistent Damage (bleed) goes on.", line);

        await runtime.EnqueueAsync(new UndoLastChangeCommand(body.Id));
        Assert.Equal(12, Hp(runtime, body));
        Assert.Equal(new[] { "1d6 fire", "2 bleed" }, Held(runtime, body));
    }

    [Theory]
    [InlineData("1d6", "2d6", "2d6 fire")]
    [InlineData("2d6", "1d6", "2d6 fire")]
    [InlineData("1d4", "2", "1d4 fire")]
    [InlineData("1d4", "3", "3 fire")]
    public async Task OfTwoWithOneType_TheHigherStays(string first, string second, string left)
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using var _ = runtime;

        await BurnAsync(runtime, body, first, "fire");
        await BurnAsync(runtime, body, second, "fire");

        Assert.Equal(new[] { left }, Held(runtime, body));
        Assert.Equal(left.StartsWith(first + " ", StringComparison.Ordinal), (await LogAsync(session)).Any(d => d.Contains("so it stays")));
    }

    [Theory]
    [InlineData("weaknesses", 5, null, 3)]
    [InlineData("resistances", 3, null, 11)]
    [InlineData("resistances", 10, null, 12)]
    [InlineData("resistances", 3, "except silver", 8)]
    [InlineData("immunities", null, null, 12)]
    public async Task WeaknessResistanceAndImmunity_CountForIt(string field, int? value, string? exception, int hp)
    {
        var row = new Dictionary<string, object> { ["type"] = "fire" };
        if (value is { } number) row["value"] = (long)number;
        if (exception != null) row["exception"] = exception;
        var (runtime, _, body) = await BurningAsync(ActorKind.Monster, burning: false, (field, new List<object> { new Dictionary<string, object> { ["type"] = "cold", ["value"] = 1L }, row }));
        await using var _ = runtime;
        await BurnAsync(runtime, body, "4", "fire");

        await EndTurnAsync(runtime, body, 14);

        Assert.Equal(hp, Hp(runtime, body));
    }

    [Fact]
    public async Task ACreatureItKills_MakesNoCheck_AndTheDeadTakeNoMore()
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using var _ = runtime;
        await BurnAsync(runtime, body, "20", "fire");

        await EndTurnAsync(runtime, body);
        await EndTurnAsync(runtime, body);

        Assert.True(CodexWorld.HasStatus(runtime.GetEntity(body.Id)!.Value, "Dead"));
        Assert.DoesNotContain(await LogAsync(session), d => d.Contains("Flat check"));
        Assert.Single(await LogAsync(session), d => d.Contains("took 20 fire damage"));
    }

    [Fact]
    public async Task ADyingCharacterWithTwoTypes_IsOneStepCloserToDeath_NotTwo()
    {
        var (runtime, _, hero) = await TableAsync(dying: 1, wounded: 0);
        await using var _ = runtime;
        await BurnAsync(runtime, hero, "1", "fire");
        await BurnAsync(runtime, hero, "1", "bleed");
        await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 10));

        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 2, 2, 12 }) }); // two checks, then its own recovery check: 12 is a success

        // 1, up once to 2 for the damage, down once for the recovery check at the start of its next turn.
        Assert.Equal(1, runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>().Get("condition_dying"));
    }

    [Fact]
    public async Task RemovingOne_LeavesTheOther()
    {
        var (runtime, _, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using var _ = runtime;
        await BurnAsync(runtime, body, "1d6", "fire");
        await BurnAsync(runtime, body, "1d6", "bleed");

        await runtime.EnqueueAsync(new RemoveStatusEffectCommand(body.Id, "Persistent Damage", new EffectDamage("1d6", "fire")));

        Assert.Equal(new[] { "1d6 bleed" }, Held(runtime, body));
    }

    [Theory]
    [InlineData(false, 15, true)]
    [InlineData(false, 14, false)]
    [InlineData(true, 10, true)]
    [InlineData(true, 9, false)]
    public async Task Help_IsOneMoreCheckAtOnce_LowerWhenItFits_AndEndsOnlyThatOne(bool fitting, int face, bool ends)
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.PlayerCharacter, burning: false);
        await using var _ = runtime;
        await BurnAsync(runtime, body, "1d6", "fire");
        await BurnAsync(runtime, body, "2", "bleed");
        Assert.Equal(new EndChecks(15, 10), runtime.Snapshot.Actor(body.Id)!.Effects[0].Checks);

        await runtime.EnqueueAsync(new HelpToEndCommand(body.Id, "Persistent Damage", new EffectDamage("1d6", "fire"), fitting, "gm", true) { Dice = new SequenceDiceSource(new[] { face }) });

        Assert.Equal(ends ? new[] { "2 bleed" } : new[] { "1d6 fire", "2 bleed" }, Held(runtime, body));
        Assert.Equal(12, Hp(runtime, body));
        Assert.Contains(await LogAsync(session), d => d.Contains($"Ember gets help{(fitting ? " that fits well" : "")}. Flat check DC {(fitting ? 10 : 15)}: rolled {face}, and Persistent Damage (fire) {(ends ? "ends" : "goes on")}."));

        // A check that failed changed nothing, so there is nothing of it to take back.
        if (!ends) return;
        await runtime.EnqueueAsync(new UndoLastChangeCommand(body.Id));
        Assert.Equal(new[] { "1d6 fire", "2 bleed" }, Held(runtime, body));
    }

    [Fact]
    public async Task AHeritageThatEndsFireEasier_CountsAtTheTurnsEnd_AndWithHelp_ForFireOnly()
    {
        var content = new ContentRegistry();
        new ShippedPacks(content).Commit();
        var (runtime, _, body) = await BurningAsync(ActorKind.PlayerCharacter, burning: false, sheet: ("heritage", "fire-resistant-goblin"));
        await using var _ = runtime;
        runtime.Resolver = new RegistryResolver(content);
        await BurnAsync(runtime, body, "1", "fire");
        await BurnAsync(runtime, body, "1", "acid");

        Assert.Equal(new[] { new EndChecks(10, 5), new EndChecks(15, 10) }, runtime.Snapshot.Actor(body.Id)!.Effects.Select(e => e.Checks!));

        await EndTurnAsync(runtime, body, 10, 14);
        Assert.Equal(new[] { "1 acid" }, Held(runtime, body));
    }

    [Fact]
    public async Task HelpFromSomebodyElsesPlayer_IsRefused()
    {
        var (runtime, _, body) = await BurningAsync(ActorKind.PlayerCharacter);
        await using var _ = runtime;

        await Assert.ThrowsAsync<Codex.Localization.LocalizedException>(() => runtime.EnqueueAsync(new HelpToEndCommand(body.Id, "Persistent Damage", null, true, "another-player", false)));
    }

    [Fact]
    public async Task ThePlayersLine_HasNoNumbersOfTheDamage()
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using var _ = runtime;
        await BurnAsync(runtime, body, "3", "fire");

        await EndTurnAsync(runtime, body, 14);

        var stored = await _sessions.GetAsync(session.Id);
        var line = Assert.Single(stored!.Events, e => e.Type == "Damage");
        Assert.Equal("Ember took damage. Flat check DC 15: rolled 14, and Persistent Damage (fire) goes on.", line.PlayerDescription);
        Assert.Equal(new[] { body.Id }, line.ActorIds);
    }

    [Fact]
    public async Task OnePutOnTheSheetBeforeTheTable_HasItsCheck_AndLeavesTheSheetWhenItEnds()
    {
        var (runtime, session, body) = await BurningAsync(ActorKind.PlayerCharacter, burning: false, (SheetModel.ConditionsKey, new List<object> { "Persistent Damage" }));
        await using var _ = runtime;

        await EndTurnAsync(runtime, body, 14, 18);
        Assert.True(runtime.GetActorDocument(body.Id)!.Sheet.ContainsKey(SheetModel.ConditionsKey));
        await EndTurnAsync(runtime, body, 18);
        Assert.Contains(await LogAsync(session), d => d.Contains("rolled 18, and Persistent Damage ends."));

        Assert.False(runtime.GetActorDocument(body.Id)!.Sheet.ContainsKey(SheetModel.ConditionsKey));
    }

    [Fact]
    public async Task WhatItDeals_SurvivesTheTableEnding()
    {
        var (runtime, _, body) = await BurningAsync(ActorKind.Monster, burning: false);
        await using (runtime) await BurnAsync(runtime, body, "2D6", "fire");

        var stored = await _actors.GetVisibleAsync(body.Id, new CampaignAccess(body.CampaignId, "dm", CampaignRole.DM));
        await using var again = new CampaignRuntime(body.CampaignId, _actors, _registry, NullLogger.Instance, _sessions, null, system: System);
        again.Hydrate(new[] { stored! });

        Assert.Equal(new[] { "2d6 fire" }, Held(again, body));
    }

    [Theory]
    [InlineData("1d6", true)]
    [InlineData("2d4+1", true)]
    [InlineData("5", true)]
    [InlineData("0", false)]
    [InlineData("-3", false)]
    [InlineData("1d4-9", false)]
    [InlineData("fire", false)]
    [InlineData("", false)]
    public void DiceThatCannotBeRead_AreNoDamage(string dice, bool read) => Assert.Equal(read, EffectDamage.Clean(new EffectDamage(dice)) != null);

    [Fact]
    public async Task NextTurn_RollsThePersistentDamageCheck_AndStillLowersAValuedCondition()
    {
        // The check ends the condition, and the built-in lowering of frightened runs after it.
        var (runtime, session, body) = await BurningAsync(ActorKind.Monster);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(body.Id, 15));
        await runtime.EnqueueAsync(new AdjustConditionCommand(body.Id, "Frightened", 2));

        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 16 }) });

        Assert.Equal(1, runtime.Snapshot.Actor(body.Id)!.Pool("condition_frightened"));
        Assert.False(Burning(runtime, body));
        var log = await LogAsync(session);
        Assert.Single(log, d => d.Contains("Flat check DC 15: rolled 16, and Persistent Damage ends."));
    }

    [Fact]
    public async Task OneUndo_TakesBackTheCheckAndTheLoweringTogether()
    {
        var (runtime, _, body) = await BurningAsync(ActorKind.Monster);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(body.Id, 15));
        await runtime.EnqueueAsync(new AdjustConditionCommand(body.Id, "Frightened", 2));
        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 16 }) });
        Assert.False(Burning(runtime, body));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(body.Id));

        Assert.True(Burning(runtime, body));
        Assert.Equal(2, runtime.Snapshot.Actor(body.Id)!.Pool("condition_frightened"));
    }

    [Fact]
    public async Task ACheckThatChangesNothing_LeavesAnEarlierUndoAlone()
    {
        var (runtime, _, body) = await BurningAsync(ActorKind.Monster);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(body.Id, 15));
        await runtime.EnqueueAsync(new ApplyDamageCommand(body.Id, "HP", 3, "fire"));
        Assert.Equal(9, runtime.Snapshot.Actor(body.Id)!.Pool("HP"));

        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 14 }) }); // a failed check: only a line in the log
        Assert.True(Burning(runtime, body));
        await runtime.EnqueueAsync(new UndoLastChangeCommand(body.Id));

        Assert.Equal(12, runtime.Snapshot.Actor(body.Id)!.Pool("HP"));
    }

    [Fact]
    public async Task OneUndo_TakesBackADyingCreaturesRecoveryAtTheStartOfItsTurn()
    {
        var (runtime, _, hero) = await TableAsync(dying: 1, wounded: 0);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 10));

        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 15 }) }); // its turn ends, and comes round to itself
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();
        Assert.Equal(0, pool.Get("condition_dying"));
        Assert.Equal(1, pool.Get("condition_wounded"));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));

        Assert.Equal(1, pool.Get("condition_dying"));
        Assert.Equal(0, pool.Get("condition_wounded"));
    }

    [Fact]
    public async Task ALoneCreature_TurnEndAndTurnStart_AreOneUndo()
    {
        // Persistent damage and frightened at the end of its turn, dying at the start of the next (which is its own again).
        var (runtime, _, hero) = await TableAsync(dying: 1, wounded: 0);
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 10));
        await runtime.EnqueueAsync(new AddStatusEffectCommand(hero.Id, "Persistent Damage", hero.Id, ActiveEffect.Indefinite, EffectExpiry.EndOfTurn, hero.Id));
        await runtime.EnqueueAsync(new AdjustConditionCommand(hero.Id, "Frightened", 2));
        var pool = runtime.GetEntity(hero.Id)!.Value.Get<ResourcePoolComponent>();

        await runtime.EnqueueAsync(new NextTurnCommand { Dice = new SequenceDiceSource(new[] { 16, 15 }) });
        Assert.False(Burning(runtime, hero));
        Assert.Equal(1, pool.Get("condition_frightened"));
        Assert.Equal(0, pool.Get("condition_dying"));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));

        Assert.True(Burning(runtime, hero));
        Assert.Equal(2, pool.Get("condition_frightened"));
        Assert.Equal(1, pool.Get("condition_dying"));
        Assert.Equal(0, pool.Get("condition_wounded"));
    }
}
