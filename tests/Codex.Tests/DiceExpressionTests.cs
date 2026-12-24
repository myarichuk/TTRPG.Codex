using Codex.Plugin.Abstractions.Dice;

namespace Codex.Tests;

/// <summary>
/// The dice expression grammar (3.6) is pure - no randomness needed to test the parser itself,
/// and <see cref="StandardDiceRoller"/> is exercised here with a seeded <see cref="Random"/> so
/// the keep-highest/lowest split is deterministic rather than "run it a few times and hope."
/// </summary>
public class DiceExpressionTests
{
    [Theory]
    [InlineData("2d6+3", 2, 6, null, 0, 3)]
    [InlineData("d20", 1, 20, null, 0, 0)]
    [InlineData("4d6kh3", 4, 6, 'h', 3, 0)]
    [InlineData("4d6kl1", 4, 6, 'l', 1, 0)]
    [InlineData("1d8-2", 1, 8, null, 0, -2)]
    public void Parse_ExtractsExpectedShape(string expression, int count, int sides, char? keepMode, int keepCount, int modifier)
    {
        var parsed = DiceExpressionParser.Parse(expression);

        Assert.Equal(count, parsed.Count);
        Assert.Equal(sides, parsed.Sides);
        Assert.Equal(keepMode, parsed.KeepMode);
        Assert.Equal(keepCount, parsed.KeepCount);
        Assert.Equal(modifier, parsed.Modifier);
    }

    [Fact]
    public void ADieMayCountForNoLessThanANumber()
    {
        var plain = new StandardDiceRoller(new Random(3)).Roll("40d6+2");
        var least = new StandardDiceRoller(new Random(3)).Roll("40d6min3+2");
        Assert.Contains(plain.Kept, d => d < 3);
        Assert.Equal(plain.Kept.Select(d => Math.Max(d, 3)), least.Kept);
        Assert.Equal(least.Kept.Sum() + 2, least.Total);
        Assert.Throws<FormatException>(() => DiceExpressionParser.Parse("1d6min7"));
    }

    [Fact]
    public void ATermMayNameItsKind_AndTheRollSaysHowMuchIsOfEach()
    {
        var rolled = new StandardDiceRoller(new Random(3)).Roll("2*(1d12[electricity]+1d4[sonic]+3)+2[sonic]");
        var (electricity, sonic) = (rolled.Kept[0] * 2, rolled.Kept[2] * 2 + 2);
        Assert.Equal(new[] { ("electricity", electricity), ("sonic", sonic) }, rolled.Kinds);
        Assert.Equal(electricity + sonic + 6, rolled.Total);
        Assert.Empty(StandardDiceRoller.Instance.Roll("2d6+3").Kinds);
        Assert.Throws<FormatException>(() => DiceExpressionParser.Parse("1d4[fire"));

        Assert.Equal("1d12 ELECTRICITY + 1d4 SONIC", DiceExpressionParser.Say("1d12[electricity]+1d4[sonic]", w => w.ToUpperInvariant()));
        Assert.Equal("+1d4", DiceExpressionParser.Say("+1d4[fire]", null));
        Assert.Equal("2d6+3", DiceExpressionParser.Say("2d6+3", w => w));
    }

    [Theory]
    [InlineData("adv", 2, 20, 'h', 1)]
    [InlineData("dis", 2, 20, 'l', 1)]
    [InlineData("adv+5", 2, 20, 'h', 1)]
    public void Parse_AdvantageDisadvantageShorthand_ExpandsToD20Pair(string expression, int count, int sides, char keepMode, int keepCount)
    {
        var parsed = DiceExpressionParser.Parse(expression);

        Assert.Equal(count, parsed.Count);
        Assert.Equal(sides, parsed.Sides);
        Assert.Equal(keepMode, parsed.KeepMode);
        Assert.Equal(keepCount, parsed.KeepCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not dice")]
    [InlineData("0d6")]
    [InlineData("d1")]
    [InlineData("101d6")]
    [InlineData("1d20+99999999999")]
    [InlineData("99999999999d6")]
    [InlineData("1d99999999999")]
    [InlineData("4d6kh99999999999")]
    [InlineData("1d20+10001")]
    public void Parse_RejectsInvalidOrOutOfRangeExpressions(string expression)
    {
        Assert.Throws<FormatException>(() => DiceExpressionParser.Parse(expression));
    }

    [Fact]
    public void Roll_WithoutKeepModifier_SumsEveryDie()
    {
        // Random.Next(1, 7) with this seed is deterministic across runs on the same runtime.
        var roller = new StandardDiceRoller(new Random(42));
        var result = roller.Roll("3d6+1");

        Assert.Equal(3, result.Kept.Count);
        Assert.Empty(result.Dropped);
        Assert.Equal(result.Kept.Sum() + 1, result.Total);
    }

    [Fact]
    public void Roll_KeepHighest_DropsTheLowestRolls()
    {
        var roller = new StandardDiceRoller(new Random(1));
        var result = roller.Roll("4d6kh3");

        Assert.Equal(3, result.Kept.Count);
        Assert.Single(result.Dropped);
        Assert.True(result.Dropped[0] <= result.Kept.Min(),
            "the dropped die must not be higher than any kept die when keeping the highest 3 of 4");
        Assert.Equal(result.Kept.Sum(), result.Total);
    }

    [Fact]
    public void Roll_Advantage_KeepsTheHigherOfTwoD20s()
    {
        var roller = new StandardDiceRoller(new Random(7));
        var result = roller.Roll("adv+2");

        Assert.Single(result.Kept);
        Assert.Single(result.Dropped);
        Assert.True(result.Kept[0] >= result.Dropped[0]);
        Assert.Equal(result.Kept[0] + 2, result.Total);
    }

    // ---- Several terms (R8) ----

    [Theory]
    [InlineData("1d8+1d6", 2, 0)]
    [InlineData("2d6+3+2", 1, 5)]
    [InlineData("1d20+5-2", 1, 3)]
    [InlineData("1d20 + 5 - 1d4", 2, 5)]
    [InlineData("adv+1d4+2", 2, 2)]
    public void Parse_TakesSeveralTerms(string expression, int diceTerms, int modifier)
    {
        var parsed = DiceExpressionParser.Parse(expression);

        Assert.Equal(diceTerms, parsed.Dice.Count);
        Assert.Equal(modifier, parsed.Modifier);
    }

    [Theory]
    [InlineData("2d6 3")]
    [InlineData("5")]
    [InlineData("1d20++2")]
    [InlineData("60d6+50d6")]
    [InlineData("1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6+1d6")]
    public void Parse_RejectsMalformedOrTooLargeMultiTermExpressions(string expression)
    {
        Assert.Throws<FormatException>(() => DiceExpressionParser.Parse(expression));
    }

    [Fact]
    public void Roll_SubtractsAPenaltyDie_AndTheKeptDiceStillAddUpToTheTotal()
    {
        var result = new StandardDiceRoller(new Random(3)).Roll("1d20+5-1d4");

        Assert.Equal(2, result.Kept.Count);
        Assert.InRange(result.Kept[1], -4, -1);
        Assert.Equal(result.Kept.Sum() + 5, result.Total);
    }

    [Theory]
    [InlineData("1d20+5", 0)]
    [InlineData("1d6+1d20", 1)]
    [InlineData("adv+2", 0)]
    [InlineData("1d200", null)]
    [InlineData("2d20", null)]
    [InlineData("1d20+1d20", null)]
    public void Roll_MarksTheCheckDie_OnlyForASingleKeptD20(string expression, int? checkIndex)
    {
        Assert.Equal(checkIndex, new StandardDiceRoller(new Random(5)).Roll(expression).CheckDieIndex);
    }
}

/// <summary>The grammar extensions of overhaul step 4 (exploding dice, counting successes) and the dice source.</summary>
public class DiceGrammarExtensionTests
{
    [Fact]
    public void ExplodingDice_AddADieForEachHighestFace_AndTheAddedDiceExplodeToo()
    {
        var result = new StandardDiceRoller(new SequenceDiceSource(new[] { 6, 2, 6, 3 })).Roll("2d6!");

        // 6 and 2 rolled; the 6 brings another (6), which brings another (3).
        Assert.Equal(new[] { 6, 2, 6, 3 }, result.Kept);
        Assert.Equal(17, result.Total);
    }

    [Fact]
    public void ExplodingDice_StopAtTheLimit()
    {
        var result = new StandardDiceRoller(new SequenceDiceSource(Enumerable.Repeat(2, 200))).Roll("1d2!");

        Assert.Equal(1 + StandardDiceRoller.MaxExplosions, result.Kept.Count);
    }

    [Fact]
    public void CountingSuccesses_TotalsTheDiceAtOrOverTheTarget()
    {
        var result = new StandardDiceRoller(new SequenceDiceSource(new[] { 8, 3, 10, 7, 9 })).Roll("5d10>=8+1");

        Assert.Equal(3, result.Successes);
        Assert.Equal(4, result.Total);
        Assert.Contains("(3 successes)", result.ToString());
    }

    [Theory]
    [InlineData("5d10>=8+1d6")]
    [InlineData("5d10>=11")]
    [InlineData("5d10>=0")]
    public void CountingSuccesses_InEveryTermOrNone_AndOnAFaceTheDieHas(string expression)
    {
        Assert.Throws<FormatException>(() => DiceExpressionParser.Parse(expression));
    }

    [Fact]
    public void AnExplodingD20_IsNoCheckDie()
    {
        Assert.Null(DiceExpressionParser.Parse("1d20!").CheckDie);
        Assert.NotNull(DiceExpressionParser.Parse("1d20").CheckDie);
    }

    [Fact]
    public void ASequenceSource_HandsOutItsFacesInOrder_AndRefusesWhatItCannot()
    {
        var source = new SequenceDiceSource(new[] { 3, 7 });

        Assert.Equal(3, source.Roll(6));
        Assert.Throws<InvalidOperationException>(() => source.Roll(6)); // a d6 cannot show 7
        Assert.Equal(1, source.Used);
        Assert.Throws<InvalidOperationException>(() => source.Roll(6)); // nothing left
    }

    [Fact]
    public void AMultipliedGroup_IsRolledOnce_AndCountedThatManyTimes()
    {
        // The dice of a doubled critical hit are rolled once and doubled; the dice after the group are not.
        var result = new StandardDiceRoller(new SequenceDiceSource(new[] { 5, 7 })).Roll("2*(1d8+4)+1d10");

        Assert.Equal(2 * (5 + 4) + 7, result.Total);
        Assert.Equal(new[] { 5, 5, 7 }, result.Kept);
    }

    [Theory]
    [InlineData("2*(1d8")]
    [InlineData("2*()")]
    [InlineData("*(1d8)")]
    [InlineData("2*(2*(1d8))")]
    public void AMultipliedGroup_ThatIsNotWhole_IsRefused(string expression) => Assert.Throws<FormatException>(() => DiceExpressionParser.Parse(expression));
}
