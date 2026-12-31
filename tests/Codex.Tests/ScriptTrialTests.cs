using System.Text.Json;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>Trying an ability's script on a copy of a character (<see cref="ScriptTrial"/>): the table's own rules run, and the character stays as it was.</summary>
public class ScriptTrialTests
{
    internal static readonly ComponentRegistry Registry = Components();

    private static ComponentRegistry Components()
    {
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<AttributesComponent>();
        registry.Register<ActiveEffectsComponent>();
        return registry;
    }

    /// <param name="has">The abilities the character has already.</param>
    private static async Task<(string Log, ScriptTrialResult Result)> TryAsync(string systemId, string script, ScriptTrialEvent happens, ContentEntry? entry = null, string ability = "",
        ContentEntry[]? has = null, ActorDocument? actor = null)
    {
        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var system = loader.GetDefinition(systemId)!;
        actor ??= ScriptTrial.Sample(system, "Vex");
        if (has != null) actor.Sheet[AbilityScriptsTests.Where(systemId).List] = has.Select(a => (object)a.Id).ToList();
        var trial = new AbilityTrial(new AbilityScriptsTests.Library(content, systemId, has ?? []), system, entry ?? AbilityScriptsTests.Ability(systemId, "ward", "", 2), ability, script);
        var before = JsonSerializer.Serialize(actor);
        var result = await ScriptTrial.RunAsync(system, trial, Registry, actor, happens);
        Assert.Equal(before, JsonSerializer.Serialize(actor));
        return (string.Join("\n", result.Lines.Select(l => l.Render(Localizer.For("en")))), result);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task OnACharacterWithoutTheAbility_TheScriptRunsWithItsUses_AndNothingIsKept(string systemId)
    {
        var (log, result) = await TryAsync(systemId,
            "export function onDamaged(ev, sheet, ctx) { return [{ uses: { by: -1 } }, { heal: { amount: 2 } }, { log: `${ev.damageType} ${ctx.me.uses}/${ctx.me.usesMax} ${ctx.encounter?.kind} HP ${sheet.resources.HP}` }]; }",
            new ScriptTrialEvent(AbilityScripts.OnDamaged, 6, "fire"));

        Assert.Contains("Vex took 6 fire damage", log);
        Assert.Contains("Vex, Ward: fire 2/2 combat HP 14", log);
        Assert.True(result.Heard);
        Assert.StartsWith("""[{"uses":{"by":-1}},{"heal":{"amount":2}},""", result.Returned);
        Assert.DoesNotContain(result.Lines, ScriptTrialResult.IsProblem);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task EveryEvent_ReachesTheScript(string systemId)
    {
        foreach (var function in AbilityScripts.Functions)
        {
            var (log, result) = await TryAsync(systemId, $"export const {function} = ev => [{{ log: `heard ${{ev.name ?? ''}}` }}];", new ScriptTrialEvent(function, 3, Moment: "dawn"));
            Assert.True(result.Heard, function);
            Assert.Contains("Ward: heard", log);
        }

        var system = (await AbilityScriptsTests.Shipped.Value).Loader.GetDefinition(systemId)!;
        foreach (var moment in SystemMoments.Of(system).Where(m => !m.OfferOnly))
        {
            var (log, _) = await TryAsync(systemId, "export const onMoment = ev => [{ log: `heard ${ev.name}` }];", new ScriptTrialEvent(AbilityScripts.OnMoment, Moment: moment.Key));
            Assert.Contains($"heard {moment.Key}", log);
        }
    }

    [Fact]
    public async Task TheEditedScript_TakesThePlaceOfTheOneTheCharacterHas_AndSpentUsesAreFull()
    {
        var saved = AbilityScriptsTests.Ability("srd5e", "ward", "export const onUsed = () => [{ log: 'old' }];", 2);
        var (loader, _) = await AbilityScriptsTests.Shipped.Value;
        var vex = ScriptTrial.Sample(loader.GetDefinition("srd5e")!, "Vex");
        vex.Sheet["uses_ward"] = 0L;
        vex.Sheet["uses_ward_Max"] = 2L;
        vex.Sheet["conditions"] = new List<object> { "poisoned" };

        var (log, _) = await TryAsync("srd5e", "export const onUsed = (ev, s, ctx) => [{ condition: { add: 'prone' } }, { log: `new ${ctx.me.uses}` }];", new ScriptTrialEvent(AbilityScripts.OnUsed),
            saved, has: [saved], actor: vex);

        Assert.Contains("Ward: new 1", log);
        Assert.DoesNotContain("old", log);
    }

    [Fact]
    public async Task ARowOfAClass_IsTriedByItsName()
    {
        var emberguard = new ContentEntry
        {
            Type = "class", Id = "emberguard", Name = "Emberguard",
            Properties = { ["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "Ward", ["level"] = 1L }, new Dictionary<string, object> { ["name"] = "Step", ["level"] = 3L } } }
        };
        var (log, _) = await TryAsync("srd5e", "export const onUsed = () => [{ log: 'stepped' }];", new ScriptTrialEvent(AbilityScripts.OnUsed), emberguard, "Step");
        Assert.Contains("Vex, Step: stepped", log);
    }

    [Theory]
    [InlineData("export function onUsed() { [{ heal: { amount: 5 } }]; }", true, null, null)]
    [InlineData("export function onUsed() { return []; }", true, "[]", null)]
    [InlineData("export function onUsed() { return [{ heel: { amount: 5 } }]; }", true, """[{"heel":{"amount":5}}]""", "\"heel\" is not a request")]
    [InlineData("export function onUsed(ev, sheet) {\n  return sheet.nothing.here;\n}", false, null, "line 2")]
    [InlineData("export function onUsed() { while (true) {} }", false, null, "could not run")]
    public async Task WhatItReturned_IsTold_AndSoIsAMistake(string script, bool heard, string? returned, string? problem)
    {
        var (_, result) = await TryAsync("srd5e", script, new ScriptTrialEvent(AbilityScripts.OnUsed));
        Assert.Equal((heard, returned), (result.Heard, result.Returned));
        var said = result.Lines.Where(ScriptTrialResult.IsProblem).Select(l => l.Render(Localizer.For("en"))).ToList();
        if (problem == null) Assert.Empty(said);
        else Assert.Contains(problem, Assert.Single(said));
    }

    [Fact]
    public async Task OutsideAFight_ThereIsNoEncounter()
    {
        var (log, _) = await TryAsync("srd5e", "export const onHealed = (ev, s, ctx) => [{ log: `fight ${ctx.encounter}` }];", new ScriptTrialEvent(AbilityScripts.OnHealed, 4, InFight: false));
        Assert.Contains("fight null", log);
    }
}
