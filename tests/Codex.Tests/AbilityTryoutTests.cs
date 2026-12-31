using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>What the abilities of a proposed entry really do on a sample character (<see cref="AbilityTryout"/>), on the three systems whose abilities carry rules.</summary>
public class AbilityTryoutTests
{
    private static Dictionary<string, object> Map(params (string Key, object Value)[] fields) => fields.ToDictionary(f => f.Key, f => f.Value);
    private static List<object> List(params object[] items) => items.ToList();

    private static async Task<IReadOnlyList<AbilityTryoutRow>> TryAsync(string systemId, ContentEntry entry, params ContentEntry[] others)
    {
        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var system = loader.GetDefinition(systemId)!;
        entry.SystemId = systemId;
        return await AbilityTryout.RunAsync(system, system, new AbilityScriptsTests.Library(content, systemId, others), ScriptTrialTests.Registry, entry, "Vex");
    }

    private static string Say(IEnumerable<EventMessage> lines) => string.Join("\n", lines.Select(l => l.Render(Localizer.For("en"))));

    private static async Task<AbilityTryoutRow> FeatAsync(string systemId, string text, params (string Key, object Value)[] fields) =>
        Assert.Single(await TryAsync(systemId, new ContentEntry { Id = "ward", Type = AbilityScriptsTests.Where(systemId).Type, Name = "Ward", Description = text, Properties = Map(fields) }));

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task AFeatWithUses_IsUsedAndRefilled(string systemId)
    {
        var (loader, _) = await AbilityScriptsTests.Shipped.Value;
        var words = FeatureGrantVocabulary.For(loader.GetDefinition(systemId))!;
        var rest = words.Rests.Append(words.Moments[0]).First();
        var row = await FeatAsync(systemId, $"Twice between one {rest} and the next.", ("uses", Map(("max", 2L), ("recoversOn", List(rest)))));

        Assert.Equal($"Has a button with 2 uses. Used once: 1 left.\n{SystemMoments.Find(words.System, rest)!.Label} brings it from 0 back to 2 of 2.", Say(row.Does));
        Assert.Equal(TryoutMark.Works, row.Mark);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task AFeatThatIsOnlyWords_SaysSo(string systemId)
    {
        var row = await FeatAsync(systemId, "You take half of all fire damage.");
        Assert.Empty(row.Does);
        Assert.Equal(TryoutMark.TextOnly, row.Mark);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task AScript_IsHeardAtWhatItListensTo(string systemId)
    {
        var row = await FeatAsync(systemId, "Fire heals you.", ("script", "export function onDamaged(ev, sheet, ctx) { return ev.damageType === 'fire' ? [{ log: 'warm' }] : []; } export const onTurnStart = () => [];"));

        Assert.Contains("On damage, its script did this: Vex, Ward: warm", Say(row.Does));
        Assert.Contains("did nothing at the start of the turn", Say(row.Problems));
        Assert.Equal(TryoutMark.Partly, row.Mark);
    }

    [Fact]
    public async Task ABrokenScript_IsAProblem()
    {
        var row = await FeatAsync("srd5e", "", ("script", "export const onUsed = () => { throw new Error('no'); };"));
        Assert.Contains("could not run", Say(row.Problems));
    }

    [Fact]
    public async Task AFeatPaidWithAClassesPool_IsPlayedByThatClass()
    {
        var row = await FeatAsync("srd5e", "Spend your ki.", ("spends", Map(("key", "focus-points"), ("amount", 1L))), ("takes", "Bonus Action"));
        Assert.Contains("Costs 1 from", Say(row.Does));
        Assert.Contains("Bonus Action", Say(row.Does));
        Assert.Empty(row.Problems);

        var lost = await FeatAsync("srd5e", "Spend your grit.", ("spends", Map(("key", "grit"), ("amount", 1L))));
        Assert.Contains("Asks for 1 from \"grit\", which nothing in the campaign has", Say(lost.Problems));
    }

    [Fact]
    public async Task WhatTheTextPromisesAndTheDataLacks_IsNamed()
    {
        var row = await FeatAsync("srd5e", "As a bonus action you gain resistance to necrotic damage and heal 2d6. The target is Frightened until your next Short Rest. You may force a door.",
            ("uses", Map(("max", 1L), ("recoversOn", List("Long Rest")))));
        Assert.Equal(new[] { "Bonus Action", "Necrotic", "2d6", "Frightened", "Short Rest" }.Order(StringComparer.OrdinalIgnoreCase), row.Unbacked.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(TryoutMark.Partly, row.Mark);
    }

    [Fact]
    public async Task AResistanceAndABonus_ReachTheSheet_AndAnUnknownTargetDoesNot()
    {
        var row = await FeatAsync("srd5e", "Resistance to necrotic damage.",
            ("adds", List(Map(("to", "resistances"), ("entries", List("necrotic"))))), ("modifiers", List(Map(("target", "armorClass"), ("amount", 1L)), Map(("target", "HP_Max"), ("amount", "level")), Map(("target", "sneakiness"), ("amount", 1L)))));
        Assert.Contains("ecrotic (", Say(row.Does));
        Assert.Contains("+1 on the sheet", Say(row.Does));
        Assert.Contains("+5 on the sheet", Say(row.Does));
        Assert.Contains("\"sneakiness\"", Say(row.Problems));
        Assert.Empty(row.Unbacked);
    }

    [Fact]
    public async Task AClass_ShowsEachRowAtItsLevel_WithItsOptions_AndASubclassPaysFromIt()
    {
        var binder = new ContentEntry
        {
            Id = "binder", Type = "class", Name = "Binder", Properties = Map(("hitDie", 8L), ("features", List(
                Map(("name", "Souls"), ("level", 2L), ("description", "Souls to spend."), ("uses", Map(("key", "souls"), ("max", "classLevel"), ("recoversOn", List("Long Rest"))))),
                Map(("name", "Pact"), ("level", 3L), ("description", "Pick a pact."), ("choose", Map(("id", "pact"))), ("options", List(
                    Map(("name", "Iron"), ("description", "+1 AC."), ("modifiers", List(Map(("target", "armorClass"), ("amount", 1L))))),
                    Map(("name", "Ash"), ("description", "Words."))))),
                Map(("name", "Capstone"), ("level", 20L), ("description", "Words."))))),
        };
        var rows = await TryAsync("srd5e", binder);
        Assert.Equal(new[] { "Souls 2 Works", "Pact 3 Works", "Pact: Iron 3 Works", "Pact: Ash 3 TextOnly", "Capstone 20 TextOnly" }, rows.Select(r => $"{r.Name} {r.Level} {r.Mark}"));
        Assert.Contains("5 uses", Say(rows[0].Does));

        var gloom = new ContentEntry
        {
            Id = "gloom", Type = "subclass", Name = "Gloom", Properties = Map(("class", "binder"), ("features", List(
                Map(("name", "Shade"), ("level", 3L), ("description", "Spend a soul."), ("spends", Map(("key", "souls"), ("amount", 1L)))))))
        };
        var shade = Assert.Single(await TryAsync("srd5e", gloom, binder));
        Assert.Contains("Costs 1 from Souls", Say(shade.Does));
        Assert.Equal(TryoutMark.Works, shade.Mark);
    }

    [Theory, MemberData(nameof(AbilityScriptsTests.Systems), MemberType = typeof(AbilityScriptsTests))]
    public async Task WhatTheAppShips_HoldsUp(string systemId)
    {
        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var system = loader.GetDefinition(systemId)!;
        var played = 0;
        foreach (var entry in SystemParts.CarrierTypes(system).SelectMany(type => content.GetEntries(systemId, type).Take(2)))
        {
            var rows = await AbilityTryout.RunAsync(system, system, new AbilityScriptsTests.Library(content, systemId), ScriptTrialTests.Registry, entry, "Vex");
            Assert.NotEmpty(rows);
            Assert.All(rows, r => Assert.True(r.Problems.Count == 0, $"{entry.Type} {entry.Name}, {r.Name}: {Say(r.Problems)}"));
            played += rows.Count(r => r.Does.Count > 0);
        }

        Assert.True(played > 5);
    }
}
