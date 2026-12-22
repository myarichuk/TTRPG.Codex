using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>Creatures whose stat block prints modifiers ("+5") in a system whose characters have scores (<c>attributesAreModifiers</c>): the number
/// on the sheet is the modifier everywhere, and never read as a score.</summary>
public class PrintedModifiersTests
{
    private static string Yaml(string flag = "attributesAreModifiers: true", string modifier = "half-minus-five") => $$"""
        id: mods
        name: Mods
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 10, modifier: {{modifier}} }
          - { key: dex, label: Dexterity, abbreviation: DEX, default: 10, modifier: {{modifier}} }
        resources:
          - { key: HP, label: HP, maxKey: HP_Max, isPrimary: true }
        entityTypes:
          - type: monster
            label: Creature
            actorBlueprint: true
            {{flag}}
            attributeProperties: { strength: str, dexterity: dex }
        sheetRules:
          attributes: { methods: [point-buy], default: point-buy, max: 20, pointBuy: { budget: 27, min: 8, max: 15 } }
          derived:
            - { key: initiative, label: Initiative, formula: "mod(dex)" }
        """;

    private sealed class NoEntries : IEntryResolver
    {
        public static readonly NoEntries Instance = new();
        public ContentEntry? Resolve(string type, string id) => null;
        public IEnumerable<ContentEntry> Candidates(string type) => [];
    }

    private static readonly SystemDefinition System = SystemDefinitionLoader.Parse(Yaml());

    private static ActorDocument Seed(SystemDefinition system, long strength, long dexterity, ActorDocument? onto = null)
    {
        var entry = new ContentEntry { Id = "ogre", Name = "Ogre", Type = "monster", SystemId = "mods", Properties = { ["hitPoints"] = 60L, ["strength"] = strength, ["dexterity"] = dexterity } };
        var registry = new ComponentRegistry();
        registry.Register<ResourcePoolComponent>();
        registry.Register<AttributesComponent>();
        var actor = onto ?? new ActorDocument();
        ActorSheetSync.SeedFromBlueprint(actor, YamlContentPackLoader.ToActorBlueprint(entry, system.FindType("monster")!), system, registry);
        return actor;
    }

    private static SheetEvaluation Evaluate(SystemDefinition system, Dictionary<string, object> sheet) => new SheetRuleEngine(system, NoEntries.Instance).Recompute(sheet);

    [Fact]
    public void ThePrintedNumber_IsTheModifier_OnTheSheetAndInFormulas()
    {
        var sheet = Seed(System, 5, -1).Sheet;

        var evaluation = Evaluate(System, sheet);

        Assert.Equal(5, evaluation.AttributeModifiers["str"]);
        Assert.Equal(-1, evaluation.AttributeModifiers["dex"]);
        Assert.Equal(-1, Convert.ToInt32(evaluation.Derived["initiative"]));
        Assert.Equal(5, YamlValues.GetInt(sheet, "str"));
        Assert.Empty(evaluation.Violations);
    }

    [Fact]
    public void ACreatureThatPrintsScores_IsReadAsBefore()
    {
        var system = SystemDefinitionLoader.Parse(Yaml(flag: "playerFacing: false"));

        Assert.Equal(4, Evaluate(system, Seed(system, 18, 8).Sheet).AttributeModifiers["str"]);
    }

    [Fact]
    public void AnotherMethod_OrACreatureWithScores_MakesTheNumbersScoresAgain()
    {
        var actor = Seed(System, 5, -1);
        var typedIn = new Dictionary<string, object>(actor.Sheet) { [SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod, [SheetRuleEngine.BasePrefix + "str"] = 18L };
        Assert.Equal(4, Evaluate(System, typedIn).AttributeModifiers["str"]);

        Seed(SystemDefinitionLoader.Parse(Yaml(flag: "playerFacing: false")), 18, 8, actor);
        Assert.False(SheetRuleEngine.PrintsModifiers(actor.Sheet));
    }

    [Fact]
    public void TheFlag_NeedsScores_AndACreatureType()
    {
        Assert.Contains("half-minus-five", Assert.ThrowsAny<Exception>(() => SystemDefinitionLoader.Parse(Yaml(modifier: "none"))).Message);
        Assert.Contains("needs actorBlueprint", Assert.ThrowsAny<Exception>(() => SystemDefinitionLoader.Parse(Yaml().Replace("actorBlueprint: true", "playerFacing: false"))).Message);
    }
}
