using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Scripts of homebrew abilities at the live table (<c>TableScripts</c>), on the shipped systems: damage, healing, turns, rests, moments and Use reach them, and one Undo takes
/// back what they did with what set them off.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class AbilityScriptsTableTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _registry = new();
    private PluginLoader _loader = null!;
    private ContentRegistry _content = null!;

    public AbilityScriptsTableTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("AbilityScripts_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    public async Task InitializeAsync() => (_loader, _content) = await AbilityScriptsTests.Shipped.Value;
    public Task DisposeAsync() => Task.CompletedTask;
    public void Dispose() => _dbService.Dispose();

    private sealed record Table(CampaignRuntime Runtime, ActorDocument Hero, SessionDocument Session)
    {
        public int Pool(string key) => Runtime.GetEntity(Hero.Id)!.Value.Get<ResourcePoolComponent>().Get(key);
        public bool Has(string status) => CodexWorld.HasStatus(Runtime.GetEntity(Hero.Id)!.Value, status);
        public Task DoAsync(IRuntimeCommand command) => Runtime.EnqueueAsync(command);
    }

    private async Task<Table> TableAsync(string systemId, string script, int? uses = null, Action<Dictionary<string, object>>? change = null, Func<SystemDefinition, SystemDefinition>? rules = null, params ContentEntry[] more)
    {
        var system = _loader.GetDefinition(systemId)!;
        if (rules != null) system = rules(system);
        var abilities = more.Prepend(AbilityScriptsTests.Ability(systemId, "ward", script, uses)).ToArray();
        var campaignId = Guid.NewGuid().ToString();
        var hero = new ActorDocument
        {
            Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = "Vex", Kind = ActorKind.PlayerCharacter, OwnerUserId = "vex",
            Sheet = new() { ["kind"] = "character", ["level"] = 5L, ["HP"] = 20L, ["HP_Max"] = 30L, [AbilityScriptsTests.Where(systemId).List] = abilities.Select(a => (object)a.Id).ToList() }
        };
        change?.Invoke(hero.Sheet);
        ActorSheetSync.ApplySheetToState(hero, system, _registry);
        await _actors.SaveAsync(hero);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, new RavenEncounterRepository(_dbService), system: system)
        {
            Resolver = new AbilityScriptsTests.Library(_content, systemId, abilities)
        };
        runtime.Hydrate(new[] { hero });
        return new Table(runtime, hero, session);
    }

    private async Task<string> LogAsync(Table table) => string.Join("\n", (await _sessions.GetAsync(table.Session.Id))!.Events.Select(e => e.Description));

    private const string Ward = "export function onDamaged(ev, sheet, ctx) { return ctx.me.uses < 1 ? [] : [{ uses: { by: -1 } }, { heal: { amount: 2 } }, { log: `held ${ev.dealt} in ${ctx.encounter?.kind}` }]; }";

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task DamageReachesTheAbility_TheLogNamesIt_AndOneUndoTakesAllOfItBack(string systemId)
    {
        var table = await TableAsync(systemId, Ward, 1);
        await using var _ = table.Runtime;

        await table.DoAsync(new ApplyDamageCommand(table.Hero.Id, "HP", 6, "dm"));

        Assert.Equal((16, 0), (table.Pool("HP"), table.Pool("uses_ward")));
        Assert.Contains("Vex, Ward: held 6 in undefined", await LogAsync(table));
        Assert.Contains("held 6", string.Join("\n", table.Runtime.Snapshot.Actor(table.Hero.Id)!.ScriptLines.Select(l => l.Render(Codex.Localization.Localizer.For("en")))));

        await table.DoAsync(new UndoLastChangeCommand(table.Hero.Id));
        Assert.Equal((20, 1), (table.Pool("HP"), table.Pool("uses_ward")));
        Assert.Empty(table.Runtime.Snapshot.Actor(table.Hero.Id)!.ScriptLines);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task Use_SpendsAndRunsTheScript_AsOneChange_AndARefusedSpendRunsNothing(string systemId)
    {
        var table = await TableAsync(systemId, "export function onUsed(ev, sheet, ctx) { return [{ heal: { amount: 5 } }, { log: `${ctx.me.uses} left` }]; }", 1);
        await using var _ = table.Runtime;
        AdjustResourceCommand Use() => new(table.Hero.Id, "uses_ward", -1, "Ward") { UseOf = new AbilityRef("ward", "Ward") };

        await table.DoAsync(Use());
        Assert.Equal((25, 0), (table.Pool("HP"), table.Pool("uses_ward")));
        Assert.Contains("Vex, Ward: 0 left", await LogAsync(table));

        await table.DoAsync(Use());
        Assert.Equal(25, table.Pool("HP"));

        await table.DoAsync(new UndoLastChangeCommand(table.Hero.Id));
        Assert.Equal((20, 1), (table.Pool("HP"), table.Pool("uses_ward")));
    }

    [Fact]
    public async Task UseThatCostsNothing_RunsTheScript_AndUndoTakesItBack()
    {
        var table = await TableAsync("srd5e", "export const onUsed = () => [{ damage: { amount: 3 } }, { condition: { add: 'prone' } }];");
        await using var _ = table.Runtime;

        await table.DoAsync(new UseAbilityCommand(table.Hero.Id, new AbilityRef("ward", "Ward")));
        Assert.Equal((17, true), (table.Pool("HP"), table.Has("Prone")));
        Assert.Contains("Vex used Ward.", await LogAsync(table));

        await table.DoAsync(new UndoLastChangeCommand(table.Hero.Id));
        Assert.Equal((20, false), (table.Pool("HP"), table.Has("Prone")));
    }

    [Fact]
    public async Task ACampaignConditionFromAScript_EndsWhereItsEntrySays()
    {
        var chill = new CampaignConditionDefinition { EntryId = "chill", Name = "Otherworldly chill", Ends = new ConditionEnding { Moment = "Long Rest" } };
        var table = await TableAsync("srd5e", "export const onUsed = () => [{ condition: { add: 'Otherworldly chill' } }];",
            rules: system => system.WithCampaignConditions(new[] { (chill, new ConditionEffectDefinition()) }));
        await using var _ = table.Runtime;

        await table.DoAsync(new UseAbilityCommand(table.Hero.Id, new AbilityRef("ward", "Ward")));
        Assert.True(table.Has(chill.Name));

        await table.DoAsync(new RestCommand(table.Hero.Id, "Long Rest", Array.Empty<string>()));
        Assert.False(table.Has(chill.Name));
    }

    [Fact]
    public async Task AScriptThatFails_LeavesTheDamage_AndNothingOfItsOwn()
    {
        var table = await TableAsync("srd5e", "export const onDamaged = () => [{ damage: { amount: 4 } }, { condition: { add: 'prone' } }, { adjust: { track: 'slots_1', by: -1 } }];");
        await using var _ = table.Runtime;

        await table.DoAsync(new ApplyDamageCommand(table.Hero.Id, "HP", 6, "dm"));

        Assert.Equal((14, false), (table.Pool("HP"), table.Has("Prone")));
        Assert.Contains("the script of Ward could not run and changed nothing", await LogAsync(table));
    }

    [Fact]
    public async Task WhatAScriptDoes_SetsOffNoOtherScript_NorItself()
    {
        var other = AbilityScriptsTests.Ability("srd5e", "echo", "export const onHealed = () => [{ damage: { amount: 1 } }];");
        var table = await TableAsync("srd5e", "export const onDamaged = () => [{ damage: { amount: 2 } }, { heal: { amount: 1 } }];", more: other);
        await using var _ = table.Runtime;

        await table.DoAsync(new ApplyDamageCommand(table.Hero.Id, "HP", 5, "dm"));
        Assert.Equal(14, table.Pool("HP"));

        await table.DoAsync(new ApplyHealingCommand(table.Hero.Id, "HP", 5, "dm"));
        Assert.Equal(18, table.Pool("HP"));
    }

    [Fact]
    public async Task TurnsAndInitiative_ReachTheAbility_WhichKnowsTheFight_AndIsSaved()
    {
        var table = await TableAsync("srd5e", """
            export const onMoment = (ev, sheet, ctx) => [{ log: `moment ${ev.name}` }];
            export const onTurnStart = (ev, sheet, ctx) => [{ log: `start ${ctx.encounter.round} ${ctx.encounter.myTurn}` }, { heal: { amount: 1 } }];
            export const onTurnEnd = (ev, sheet, ctx) => [{ log: `end ${ctx.encounter.round} ${ctx.encounter.myTurn}` }];
            """);
        await using var _ = table.Runtime;

        await table.DoAsync(new SetInitiativeCommand(table.Hero.Id, 12));
        await table.DoAsync(new SetInitiativeCommand(table.Hero.Id, 14));
        await table.DoAsync(new NextTurnCommand());

        var log = await LogAsync(table);
        Assert.Equal(1, log.Split("moment initiative").Length - 1);
        Assert.Contains("end 1 true", log);
        Assert.Contains("start 2 true", log);
        Assert.Equal(21, table.Pool("HP"));
        var stored = (await _actors.GetVisibleAsync(table.Hero.Id, new CampaignAccess(table.Hero.CampaignId, "dm", CampaignRole.DM)))!;
        Assert.Equal(21L, Convert.ToInt64(stored.Sheet["HP"]));
    }

    [Theory]
    [InlineData("srd5e", "Long Rest")]
    [InlineData("bfrd", "Short Rest")]
    [InlineData("srd5e", "dawn")]
    [InlineData("four-degrees", "dailyPrep")]
    [InlineData("four-degrees", "catchBreath")]
    public async Task RestsAndMoments_ReachTheAbility_ByTheirName(string systemId, string name)
    {
        var table = await TableAsync(systemId, "export const onMoment = (ev) => [{ log: `heard ${ev.name}` }];");
        await using var _ = table.Runtime;

        await table.DoAsync(name.EndsWith("Rest", StringComparison.Ordinal) ? new RestCommand(table.Hero.Id, name, Array.Empty<string>()) : new MomentCommand(table.Hero.Id, name));

        Assert.Contains($"heard {name}", await LogAsync(table));
    }

    [Fact]
    public async Task ASlotSpentByAScript_IsNamedInTheLog()
    {
        var table = await TableAsync("srd5e", "export const onUsed = () => [{ adjust: { track: 'slots_1', by: -1 } }, { set: { track: 'TempHP', to: 6 } }];", null, s =>
        {
            s["slots_1"] = 2L;
            s["slots_1_Max"] = 4L;
        });
        await using var _ = table.Runtime;

        await table.DoAsync(new UseAbilityCommand(table.Hero.Id, new AbilityRef("ward", "Ward")));

        Assert.Equal((1, 6), (table.Pool("slots_1"), table.Pool("TempHP")));
        Assert.DoesNotContain("slots_1", await LogAsync(table));
    }
}
