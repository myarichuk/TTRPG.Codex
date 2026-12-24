using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>CC1 of docs/CAMPAIGN_CONDITIONS_DESIGN.md: the loader's condition checks live in <see cref="ConditionEffectChecks"/>, which can be run on any definition.
/// The shipped systems have no problem, and each check gives the message the loader gives.</summary>
public class ConditionEffectChecksTests
{
    private static SystemDefinition Shipped(string id) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    [Theory]
    [InlineData("srd5e")]
    [InlineData("four-degrees")]
    public void AShippedSystem_HasNoConditionProblems(string id)
    {
        var system = Shipped(id);

        Assert.Empty(ConditionEffectChecks.Problems(system));
        Assert.Empty(ConditionEffectChecks.Modifiers(system));
        Assert.Empty(ConditionEffectChecks.Values(system));
        Assert.Empty(ConditionEffectChecks.Routing(system));
    }

    [Fact]
    public void Modifiers_RefuseAnOptInThatSpendsNoWholeNumber_AsTheLoaderDoes()
    {
        var system = Shipped("srd5e");
        system.ConditionEffects["Zzz"] = new ConditionEffectDefinition
        {
            Modifiers =
            {
                new ModifierDefinition { Target = "attack", Amount = "1", OptIn = new OptInDefinition { Spends = new OptInSpendDefinition { Key = "x", Amount = "ask" } } }
            }
        };

        const string message = "conditionEffects.Zzz.modifiers[0]: an opt-in spends a whole number of uses (1 or more), not \"ask\".";
        Assert.Equal(new[] { message }, ConditionEffectChecks.Modifiers(system));
        Assert.Contains(message, SystemDefinitionLoader.Validate(system));
    }

    [Fact]
    public void Values_RefuseAnEffectDeclaredTwice_AndOneThatIsAlsoACondition_AsTheLoaderDoes()
    {
        var system = Shipped("srd5e");
        var condition = system.Conditions[0];
        system.Effects.Add("Zzz");
        system.Effects.Add("Zzz");
        system.Effects.Add(condition);

        var problems = ConditionEffectChecks.Values(system).ToList();

        Assert.Equal(new[]
        {
            "effect 'Zzz' is declared more than once.",
            $"'{condition}' is both a condition and an effect; a name belongs to one list."
        }, problems);
        var loader = SystemDefinitionLoader.Validate(system).ToList();
        Assert.All(problems, p => Assert.Contains(p, loader));
    }

    [Fact]
    public void Values_RefuseDamageWithAnImpossibleCheck_OrBesideAValue()
    {
        var system = Shipped("four-degrees");
        system.ConditionEffects["Zzz"] = new ConditionEffectDefinition { Damage = new ConditionDamageDefinition(), Value = new ConditionValueDefinition() };

        Assert.Equal(new[]
        {
            "conditionEffects.Zzz.damage.flatCheck must be 2 to 20.",
            "conditionEffects.Zzz.damage: a condition with a value cannot deal damage at the end of a turn; its amount is given when it is added."
        }, ConditionEffectChecks.Values(system));
    }

    [Fact]
    public void Values_RefuseAnImpossibleHelpedCheck_AndAChangeThatIsNoDerivedValue()
    {
        var system = Shipped("four-degrees");
        system.ConditionEffects["Zzz"] = new ConditionEffectDefinition { Damage = new ConditionDamageDefinition { FlatCheck = 15, HelpedCheck = 1, Changes = new() { ["acid"] = "zzz", ["fire"] = "endFire" } } };

        Assert.Equal(new[]
        {
            "conditionEffects.Zzz.damage.helpedCheck must be 2 to 20.",
            "conditionEffects.Zzz.damage.changes.acid names 'zzz', which is no sheetRules.derived value."
        }, ConditionEffectChecks.Values(system));
    }

    [Fact]
    public void Values_RefuseAFlatCheckThatCannotBeRolled()
    {
        var system = Shipped("four-degrees");
        system.ConditionEffects["Zzz"] = new ConditionEffectDefinition { FlatCheck = new ConditionFlatCheckDefinition { By = "anyone", AddValue = true } };

        Assert.Equal(new[]
        {
            "conditionEffects.Zzz.flatCheck.dc must be 1 to 20.",
            "conditionEffects.Zzz.flatCheck.by 'anyone' must be holder or others.",
            "conditionEffects.Zzz.flatCheck.addValue needs the condition to have a value."
        }, ConditionEffectChecks.Values(system));
    }

    [Fact]
    public void Values_RefuseAKeyThatClashesWithAResource_AsTheLoaderDoes()
    {
        var system = Shipped("four-degrees");
        var resource = system.Resources.First();
        system.ConditionEffects["Zzz"] = new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = resource.Key, Max = "3" } };

        var expected = $"conditionEffects.Zzz.value: the key '{resource.Key}' clashes with the resource '{resource.Key}'; a condition's value needs a key of its own.";
        Assert.Equal(new[] { expected }, ConditionEffectChecks.Values(system));
        Assert.Contains(expected, SystemDefinitionLoader.Validate(system));
    }

    [Fact]
    public void Routing_RefusesATargetBothSheetRulesAndAKindClaim_AsTheLoaderDoes()
    {
        var system = SystemDefinitionLoader.Parse("""
            id: tamers
            name: Tamers
            attributes:
              - { key: dex, label: Dexterity, abbreviation: DEX, default: 10, modifier: half-minus-five }
            conditionEffects:
              Shaken:
                value: {}
                modifiers:
                  - { target: armorClass, amount: "-value", type: status }
            sheetRules:
              enforcement: warn
              kinds: [character]
              armorClass:
                key: armorClass
                unarmored: "10 + mod(dex)"
                dexAttribute: dex
            sheetKinds:
              - kind: character
                label: Character
                role: player
              - kind: companion
                label: Companion
                role: player
                partyMember: false
                values:
                  - { key: armorClass, label: AC, formula: "10", modifiers: armorClass }
            """);
        Assert.Empty(ConditionEffectChecks.Routing(system)); // the rules do not apply to the companion

        system.SheetRules!.Kinds.Clear(); // now they apply to every kind

        const string message = "conditionEffects.Shaken.modifiers[0]: the target 'armorClass' is claimed by both sheetRules and a sheet kind, so the condition would count twice. Give the sheet kind's value or the sheet-rules number another name.";
        Assert.Equal(new[] { message }, ConditionEffectChecks.Routing(system));
        Assert.Contains(message, SystemDefinitionLoader.Validate(system));
    }
}
