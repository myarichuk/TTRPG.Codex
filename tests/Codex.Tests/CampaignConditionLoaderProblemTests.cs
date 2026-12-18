using System.Text.RegularExpressions;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>
/// CC10 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (the notes after the build table): the loader's own condition checks reach a campaign condition's form as keys of their
/// own, with their arguments apart, so Russian and Hebrew readers get them in their language. The loader's English text itself is unchanged (ConditionEffectChecksTests).
/// </summary>
public class CampaignConditionLoaderProblemTests
{
    private static SystemDefinition Shipped(string id) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    private static Dictionary<string, object> Map(params (string Key, object Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static ContentEntry Condition(string name, params (string Key, object Value)[] properties) => new()
    {
        Id = "x", Name = name, Type = "condition", PackId = "homebrew:camp-1", SystemId = "x", Description = $"{name}, as the table reads it.",
        Properties = Map(properties)
    };

    private static CampaignConditionProblem Single(string system, params (string Key, object Value)[] properties) =>
        Assert.Single(CampaignConditions.Check(Shipped(system), Condition("Gloom", properties)));

    /// <summary>The problem's key and path, then its arguments (compared by value: an array in a tuple is compared by reference).</summary>
    private static void Said(CampaignConditionProblem problem, string key, string path, params object?[] args)
    {
        Assert.Equal((key, path), (problem.Key, problem.Path));
        Assert.Equal(args, problem.Args.ToArray());
    }

    private static object Item(string condition, params (string Key, object Value)[] more) =>
        Map(new[] { ("condition", (object)condition) }.Concat(more).ToArray());

    // ---- The wording of the loader's checks the form can reach, found through Check on the shipped systems ----

    [Fact]
    public void AValuesStepDown_IsSaidWithItsOwnKeys()
    {
        Said(Single("srd5e", ("value", Map(("decrease", Map(("on", "Elevenses")))))), CampaignConditionProblems.LoaderDecreaseOn, "value.decrease.on", "Elevenses");

        Said(Single("srd5e", ("value", Map(("decrease", Map(("on", "Long Rest"), ("by", 0L)))))), CampaignConditionProblems.LoaderDecreaseBy, "value.decrease.by");

        var max = Single("srd5e", ("value", Map(("max", "(("))));
        Assert.Equal((CampaignConditionProblems.LoaderMaxUnreadable, "value.max"), (max.Key, max.Path));
        Assert.Equal("((", max.Args[0]);
        Assert.False(string.IsNullOrWhiteSpace((string?)max.Args[1]));
    }

    [Fact]
    public void WhatACondition_Brings_IsSaidWithItsOwnKeys()
    {
        Said(Single("srd5e", ("implies", new List<object> { "Charmed", "Charmed" })), CampaignConditionProblems.LoaderImpliesTwice, "implies[1]", "Charmed", "Gloom");

        Said(Single("srd5e", ("value", Map()), ("implies", new List<object> { Item("Prone", ("stays", true)) })), CampaignConditionProblems.LoaderStaysUnderValued, "implies[0]", "Gloom");

        // Four-degrees has valued conditions: Clumsy has no top, Dying stops at 4.
        Said(Single("four-degrees", ("implies", new List<object> { Item("Clumsy", ("stays", true)) })), CampaignConditionProblems.LoaderStaysOnValued, "implies[0]", "Clumsy");

        Said(Single("four-degrees", ("implies", new List<object> { Item("Dying", ("value", "9")) })), CampaignConditionProblems.LoaderAboveMax, "implies[0]", "9", "Dying", "4");

        var unreadable = Single("four-degrees", ("implies", new List<object> { Item("Clumsy", ("value", "((")) }));
        Assert.Equal((CampaignConditionProblems.LoaderValueUnreadable, "implies[0].value"), (unreadable.Key, unreadable.Path));
        Assert.Equal("((", unreadable.Args[0]);
    }

    // ---- The checks a shipped system does not trigger on its own: a copy of one, changed just enough, and the loader's real message through Check ----

    private static string ValueKey => CampaignConditions.KeyOf("x");

    private static readonly (string Key, object Value) Valued = ("value", Map(("max", 3L)));

    private static CampaignConditionProblem[] Said(SystemDefinition system, string key, params (string Key, object Value)[] properties)
    {
        var all = CampaignConditions.Check(system, Condition("Gloom", properties));
        return all.Where(p => p.Key == key).ToArray();
    }

    [Fact]
    public void AValueKeyAnotherPartOfTheSheetUses_IsSaidWithItsOwnKey()
    {
        var system = Shipped("srd5e");
        system.Resources.Add(new ResourceDefinition { Key = ValueKey });

        var problem = Assert.Single(Said(system, CampaignConditionProblems.LoaderKeyClash, Valued));

        Assert.Equal("value", problem.Path);
        Assert.Equal(new object?[] { ValueKey }, problem.Args.ToArray());
    }

    [Fact]
    public void AValueKeyAnotherValuedConditionHas_IsSaidWithItsOwnKey()
    {
        var system = Shipped("srd5e");
        system.ConditionEffects["Dread"] = new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = ValueKey } };

        var problem = Assert.Single(Said(system, CampaignConditionProblems.LoaderKeyShared, Valued));

        Assert.Equal("value", problem.Path);
        Assert.Equal(new object?[] { ValueKey, "Dread" }, problem.Args.ToArray());
    }

    [Fact]
    public void AValueKeyTheExhaustionLevelUses_IsSaidWithItsOwnKey()
    {
        var system = Shipped("srd5e");
        // The level is kept under this key, and no condition of the system carries it, so the check reaches the exhaustion branch (not "also the value of").
        system.Vitals!.Exhaustion!.Key = ValueKey;
        system.Vitals.Exhaustion.Condition = "No such exhaustion";

        var problem = Assert.Single(Said(system, CampaignConditionProblems.LoaderKeyExhaustion, Valued));

        Assert.Equal("value", problem.Path);
        Assert.Equal(new object?[] { ValueKey }, problem.Args.ToArray());
    }

    [Fact]
    public void ATargetBothTheSheetRulesAndASheetKindClaim_IsSaidWithItsOwnKey()
    {
        var system = Shipped("srd5e");
        // A kind of sheet that has a number of the same name as one the sheet rules know: the hybrid the loader refuses.
        system.SheetKinds.Add(new SheetKindDefinition { Kind = "crew", Values = { new ValueDefinition { Key = "armorClass" } } });
        var modifier = Map(("target", "armorClass"), ("amount", "-1"));

        var problem = Assert.Single(Said(system, CampaignConditionProblems.LoaderRouting, ("modifiers", new List<object> { modifier })));

        Assert.Equal("modifiers[0]", problem.Path);
        Assert.Equal(new object?[] { "armorClass" }, problem.Args.ToArray());
    }

    // ---- The loader's real message, read back (the dice case here; the four above are reached through Check by their own fixtures) ----

    [Fact]
    public void ADiceAmountOnAPoolRoll_IsReadBackFromTheLoadersOwnMessage()
    {
        var fitd = Shipped("fitd-srd");
        var target = RollTargets.PoolTargets(fitd).First();
        var message = Assert.Single(OptInChecks.Problems(fitd, "conditionEffects.Gloom.modifiers[0]", target, "1d4", null, inCondition: true));

        var (key, args) = CampaignConditions.LoaderProblem("modifiers[0]", message["conditionEffects.Gloom.modifiers[0]: ".Length..])!.Value;

        Assert.Equal(CampaignConditionProblems.LoaderDicePool, key);
        Assert.Equal(new object?[] { "1d4", target }, args);
    }

    // The same four as the fixtures above, fed as literal text: a fast guard on the regexes alone (the fixtures prove the loader still says it).
    [Theory]
    [InlineData("modifiers[2]", "the target 'speed' is claimed by both sheetRules and a sheet kind, so the condition would count twice. Give the sheet kind's value or the sheet-rules number another name.", CampaignConditionProblems.LoaderRouting, "speed")]
    [InlineData("value", "the key 'condition_homebrew_x' clashes with the resource 'condition_homebrew_x'; a condition's value needs a key of its own.", CampaignConditionProblems.LoaderKeyClash, "condition_homebrew_x")]
    [InlineData("value", "the key 'condition_homebrew_x' is also the value of 'Dread'; each valued condition needs its own key.", CampaignConditionProblems.LoaderKeyShared, "condition_homebrew_x|Dread")]
    [InlineData("value", "the key 'exhaustion' is the exhaustion level's (vitals.exhaustion); a condition's value needs a key of its own.", CampaignConditionProblems.LoaderKeyExhaustion, "exhaustion")]
    public void TheLoadersWording_IsReadBackIntoItsKey(string path, string tail, string expectedKey, string expectedArgs)
    {
        var (key, args) = CampaignConditions.LoaderProblem(path, tail)!.Value;

        Assert.Equal(expectedKey, key);
        Assert.Equal(expectedArgs, string.Join("|", args));
    }

    [Fact]
    public void WordingTheFormDoesNotKnow_StaysTheOneLoaderKey_WholeInEnglish()
    {
        Assert.Null(CampaignConditions.LoaderProblem("value", "something the loader may say one day."));
        Assert.Null(CampaignConditions.LoaderProblem("modifiers[0]", "the key 'a' clashes with b; a condition's value needs a key of its own."));
    }

    // ---- Said in Russian and Hebrew, with nothing left in English ----

    public static IEnumerable<object[]> LoaderKeys() =>
        CampaignConditionProblems.Formats.Keys.Where(k => k.StartsWith("Wizard.Condition.Loader.", StringComparison.Ordinal)).Select(k => new object[] { k });

    [Fact]
    public void TheLoaderKeys_AreAllThere()
    {
        Assert.Equal(13, LoaderKeys().Count());
    }

    [Fact]
    public void EveryLoaderKey_ExistsInAllThreeLanguages_WithEveryArgumentItsEnglishTakes()
    {
        foreach (var key in LoaderKeys().Select(k => (string)k[0]))
        {
            var wanted = Regex.Matches(CampaignConditionProblems.Formats[key], @"(?<!\{)\{(\d)\}").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList();
            object?[] args = { "ZQX0", "ZQX1", "ZQX2" };
            foreach (var culture in new[] { "en", "ru", "he" })
            {
                var said = Localizer.For(culture).Get(key, args);
                Assert.NotEqual(key, said);
                foreach (var index in wanted) Assert.True(said.Contains($"ZQX{index}", StringComparison.Ordinal), $"{key} in {culture} lacks argument {index}: {said}");
                // No argument the English does not take.
                foreach (var index in Enumerable.Range(0, 3).Except(wanted)) Assert.False(said.Contains($"ZQX{index}", StringComparison.Ordinal), $"{key} in {culture} has an extra argument {index}: {said}");
            }
        }
    }

    [Fact]
    public void AnImpliedConditionWithNoName_IsSaidWithItsOwnKey_NotTheLoadersWholeText()
    {
        var problem = Assert.Single(CampaignConditions.Check(Shipped("srd5e"), Condition("Gloom", ("implies", new List<object> { Map(("condition", "")) }))));

        Said(problem, CampaignConditionProblems.ImpliesEmpty, "implies[0]");
    }

    [Theory]
    [MemberData(nameof(LoaderKeys))]
    public void EachLoaderKey_RendersInRussianAndHebrew_WithOnlyTheArgumentsAndRuleWordsLatin(string key)
    {
        object?[] args = { "ZQX0", "ZQX1", "ZQX2" };
        // Words of the rules' own writing, which are the same in every language: a key of the entry's shape.
        var ruleWords = new[] { "stays", "turnEnd", "turnStart" };
        foreach (var culture in new[] { "ru", "he" })
        {
            var said = Localizer.For(culture).Get(key, args);
            Assert.NotEqual(CampaignConditionProblems.English(key, args), said);
            var rest = Regex.Replace(said, "ZQX[0-2]", string.Empty);
            foreach (var word in ruleWords) rest = rest.Replace(word, string.Empty, StringComparison.Ordinal);
            Assert.DoesNotMatch("[A-Za-z]", rest);
        }
    }
}
