using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Tests;

public class InventoryMovesTests
{
    [Fact]
    public void Equip_PutsOnAndAway_AndTakesOffWhatItReplaces()
    {
        var rules = new Codex.Plugin.Abstractions.InventoryRules();
        var raw = new List<string> { "chain-mail|equipped:1", "leather", "torch|qty:3" };

        Assert.True(Codex.Rules.InventoryMoves.Equip(raw, rules, "leather", true, id => id is "chain-mail" or "leather"));
        Assert.True(Codex.Rules.InventoryMoves.Equip(raw, rules, "torch", true));
        Assert.Equal(new[] { false, true, true }, raw.Select(line => Codex.Rules.SheetRuleEngine.ParsePick(line).Choices.GetValueOrDefault("equipped") > 0));
        Assert.Equal(3, Codex.Rules.InventoryMoves.Count(raw, rules, "torch"));
        Assert.False(Codex.Rules.InventoryMoves.Equip(raw, rules, "torch", true)); // already
        Assert.False(Codex.Rules.InventoryMoves.Equip(raw, rules, "sword", true)); // not carried
    }

    [Fact]
    public void Coins_AreCounted_AndNeverGoBelowNothing()
    {
        var sheet = new Dictionary<string, object> { ["gp"] = 5L };

        Assert.False(Codex.Rules.InventoryMoves.ChangeCoins(sheet, "gp", -6));
        Assert.True(Codex.Rules.InventoryMoves.ChangeCoins(sheet, "gp", -2));
        Assert.True(Codex.Rules.InventoryMoves.ChangeCoins(sheet, "sp", 4));
        Assert.Equal((3, 4, 0), (Codex.Rules.InventoryMoves.Coins(sheet, "gp"), Codex.Rules.InventoryMoves.Coins(sheet, "sp"), Codex.Rules.InventoryMoves.Coins(sheet, "cp")));
    }

    private static readonly InventoryRules Rules = new();

    [Fact]
    public void Take_LooseOnesFirst_KeepsTheEquippedOneInHand()
    {
        var raw = new List<string> { "dagger|equipped:1", "dagger|qty:2", "rope" };

        Assert.True(InventoryMoves.Take(raw, Rules, "dagger", 2));

        Assert.Equal(new[] { "dagger|equipped:1", "rope" }, raw);
    }

    [Fact]
    public void Take_PartOfALine_LeavesTheRestWithItsState()
    {
        var raw = new List<string> { "arrow|qty:20,equipped:1" };

        Assert.True(InventoryMoves.Take(raw, Rules, "ARROW", 5));

        Assert.Equal(new[] { SheetRuleEngine.FormatItem(Rules, "arrow", 15, true) }, raw);
    }

    [Fact]
    public void Take_MoreThanCarried_ChangesNothing()
    {
        var raw = new List<string> { "potion|qty:2" };

        Assert.False(InventoryMoves.Take(raw, Rules, "potion", 3));
        Assert.False(InventoryMoves.Take(raw, Rules, "potion", 0));
        Assert.False(InventoryMoves.Take(raw, Rules, "sword", 1));

        Assert.Equal(new[] { "potion|qty:2" }, raw);
    }

    [Fact]
    public void Add_JoinsALooseLine_NeverAWornOne()
    {
        var raw = new List<string> { "dagger|equipped:1" };

        InventoryMoves.Add(raw, Rules, "dagger", 1);
        InventoryMoves.Add(raw, Rules, "dagger", 2);

        Assert.Equal(new[] { "dagger|equipped:1", SheetRuleEngine.FormatItem(Rules, "dagger", 3, false) }, raw);
        Assert.Equal(4, InventoryMoves.Count(raw, Rules, "dagger"));
    }

    [Fact]
    public void Count_UsesTheSystemsOwnQuantityKey()
    {
        var rules = new InventoryRules { QuantityChoice = "n" };

        Assert.Equal(5, InventoryMoves.Count(new[] { "gem|n:3", "gem|n:2", "coin|n:9" }, rules, "gem"));
    }
}
