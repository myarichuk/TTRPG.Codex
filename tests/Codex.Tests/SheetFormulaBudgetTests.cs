using System.Diagnostics;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>
/// A formula has no loops, but <c>sum</c> inside <c>sum</c> goes over the list once for each item of it, and the list is as long as the player makes it:
/// thirty picks and eight sums were 30^8 items on the thread that drew the sheet, with nothing to stop them. A working-out now has a number of steps it
/// may take, and one that goes past it is the GM's formula problem, as any other formula that fails.
/// </summary>
public class SheetFormulaBudgetTests
{
    private sealed class Entries(params ContentEntry[] entries) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => entries.FirstOrDefault(e => e.Type == type && e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => entries.Where(e => e.Type == type);
    }

    private static SystemDefinition System(string rest) => SystemDefinitionLoader.Parse($$"""
        id: budget-test
        name: Budget test
        entityTypes:
          - { type: item, label: Item }
        functions:
          one: { formula: "(x) => 1" }
        {{rest}}
        """);

    private static SystemDefinition Hero(string values, string more = "") => System($$"""
        sheetKinds:
          - kind: hero
            label: Hero
            values:
              - { key: fine, formula: "1 + 2" }
        {{values}}
              - { key: after, formula: "count(gear, g => true)" }
            lists:
              - { key: gear, label: Gear, type: item }
        {{more}}
        """);

    /// <summary><c>sum(gear, a0 => sum(gear, a1 => ... innermost))</c></summary>
    private static string Nested(int depth, string innermost) =>
        depth == 0 ? innermost : $"sum(gear, a{depth} => {Nested(depth - 1, innermost)})";

    private static Dictionary<string, object> Gear(int count) =>
        new() { ["gear"] = Enumerable.Range(0, count).Select(i => (object)("g" + i)).ToList() };

    private static readonly Entries Items = new(Enumerable.Range(0, 60).Select(i => new ContentEntry { Id = "g" + i, Name = "G" + i, Type = "item" }).ToArray());

    /// <summary>A lambda as long as a formula may be, so an item costs as much as it can: the length counts too.</summary>
    [Fact]
    public void AStepAsLongAsAFormulaMayBe_IsStillStoppedInTime()
    {
        var system = Hero($"      - {{ key: bomb, formula: \"{Nested(4, string.Join(" + ", Enumerable.Repeat("(a1.x == a2.y ? 1 : 0)", 70)))}\" }}");

        Quick(() => Assert.Contains(new SheetModel(system, Items, Gear(60)).Evaluate().Warnings, w => w.FieldKey == "bomb"));
    }

    private static void Quick(Action act)
    {
        var clock = Stopwatch.StartNew();
        act();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"It took {clock.Elapsed}.");
    }

    // Thirty items: 30^5 is 24 million, some ten seconds when nothing stops it.
    [Theory]
    [InlineData("1")]
    [InlineData("one(1)")]
    [InlineData("contains(gear, 'nothing') ? 1 : 0")]
    public void SumsInsideSums_AreStopped_WithAWarning_AndTheRestOfTheSheetIsNotLost(string innermost)
    {
        var system = Hero($"      - {{ key: bomb, formula: \"{Nested(5, innermost)}\" }}");

        Quick(() =>
        {
            var result = new SheetModel(system, Items, Gear(30)).Evaluate();

            Assert.Equal(3d, result.Values["fine"]);
            Assert.False(result.Values.ContainsKey("bomb"));
            Assert.Contains(result.Warnings, w => w.FieldKey == "bomb" && w.Key == "Actor.Rule.FormulaError");
        });
    }

    /// <summary>Every value has the bomb: the sheet has one budget, not each value its own.</summary>
    [Fact]
    public void ASheetFullOfThem_IsStoppedOnce()
    {
        var system = Hero(string.Join("\n", Enumerable.Range(0, 200).Select(i => $"      - {{ key: bomb{i}, formula: \"{i} + {Nested(6, "1")}\" }}")));

        Quick(() => Assert.True(new SheetModel(system, Items, Gear(30)).Evaluate().Warnings.Count >= 200));
    }

    /// <summary>Reading a roll's modifiers is one working-out too, however many the picks carry.</summary>
    [Fact]
    public void AModifierOnEveryPick_IsStoppedForTheRollAsAWhole()
    {
        var modifiers = Enumerable.Range(0, 100).Select(i => $"      - {{ target: attack, amount: \"{i} + {Nested(6, "1")}\" }}");
        var system = Hero("", "    modifiers:\n" + string.Join("\n", modifiers) + "\nrolls:\n  - key: attack\n    dice: 1d20\n    add: [\"modifiers('attack')\"]");

        Quick(() =>
        {
            var failed = Assert.ThrowsAny<Exception>(() => SheetRolls.Bonuses(system, Items, Gear(30), "attack", new Dictionary<string, object?>()));
            Assert.Contains("steps", failed.Message);
        });
    }

    /// <summary>What an ordinary sheet does is far below the limit, and one model may go on answering for as long as a page is open.</summary>
    [Fact]
    public void AModelThatIsKept_StartsAfresh_EachTimeItIsAsked()
    {
        var model = new SheetModel(Hero(""), Items, Gear(60));
        var none = new Dictionary<string, object>();

        for (var i = 0; i < 20; i++) Assert.Equal(216_000d, model.Run(Nested(3, "1"), none)); // 60^3, twenty times: over four million in all
        Assert.Equal(3d, model.Evaluate().Values["fine"]);
    }

    /// <summary>A formula that went too far must not leave the next sheet on the same thread without steps.</summary>
    [Fact]
    public void AfterOneThatWentTooFar_TheNextSheetHasItsOwnSteps()
    {
        var bomb = new SheetModel(Hero($"      - {{ key: bomb, formula: \"{Nested(5, "1")}\" }}"), Items, Gear(30)).Evaluate();
        var next = new SheetModel(Hero(""), Items, Gear(30)).Evaluate();

        Assert.NotEmpty(bomb.Warnings);
        Assert.Empty(next.Warnings);
        Assert.Equal(30d, next.Values["after"]);
    }

    // ---- Rolls that lead to rolls ----

    private sealed class CountingDice : IDiceSource
    {
        public int Rolled { get; private set; }

        public int Roll(int sides)
        {
            Rolled++;
            return 1;
        }
    }

    private static SystemDefinition Rolls(int breadth, string next) => System($$"""
        sheetKinds:
          - kind: hero
            label: Hero
        rolls:
          - key: attack
            dice: 1d20
            then:
        {{string.Join("\n", Enumerable.Range(0, breadth).Select(_ => $"      - {{ roll: {next} }}"))}}
          - key: damage
            dice: 1d6
        """);

    private static SheetRollResult Roll(SystemDefinition system, IDiceSource dice) =>
        SheetRolls.Roll(system, Items, new Dictionary<string, object>(), new SheetRollRequest { Definition = "attack" }, dice);

    /// <summary>Ten follow-ups that each lead to ten more, eight deep, are a hundred million rolls, none of them too deep.</summary>
    [Fact]
    public void ARollThatLeadsToTooManyRolls_IsRefused()
    {
        var dice = new CountingDice();
        var tree = "rolls:\n" + string.Concat(Enumerable.Range(0, 6).Select(level =>
            $"  - key: {(level == 0 ? "attack" : "r" + level)}\n    dice: 1d20\n"
            + (level == 5 ? "" : "    then:\n" + string.Concat(Enumerable.Repeat($"      - {{ roll: r{level + 1} }}\n", 10)))));

        var refused = Assert.Throws<RollException>(() => Roll(System(tree), dice));

        Assert.Contains("more than 200 rolls", refused.Message);
        Assert.True(dice.Rolled <= 200, $"{dice.Rolled} dice were rolled.");
    }

    [Fact]
    public void ARollWithManyFollowUps_WithinTheLimit_IsMade()
    {
        var result = Roll(Rolls(breadth: 50, next: "damage"), new CountingDice());

        Assert.Equal(50, result.FollowUps.Count);
    }
}
