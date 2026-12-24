using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Tests;

/// <summary>The roll map of an entry written by hand: read from its damage line, and kept in step with it.</summary>
public class EntryRollsTests
{
    [Theory]
    [InlineData("1d8 Slashing (two-handed: 1d10)", "1d8", "Slashing", "1d10")]
    [InlineData("1d8+1 slashing", "1d8+1", "slashing", null)]
    [InlineData("1d8 Slashing plus 1d6 Fire", "1d8+1d6", "Slashing", null)]
    [InlineData("1d8+1 slashing + 2d6 fire", "1d8+1+2d6", "slashing", null)]
    [InlineData("1d8+1d6", "1d8+1d6", null, null)]
    [InlineData("d4 Piercing", "d4", "Piercing", null)]
    public void ADamageLine_GivesAllItsDice(string line, string dice, string? type, string? twoHanded)
    {
        var read = EntryRolls.Read(line)!;
        Assert.Equal((dice, type), (read.Dice, read.Type));
        Assert.Equal(twoHanded, read.Alternatives.GetValueOrDefault("two-handed"));
        Assert.True(EntryRolls.CanRoll(read.Dice));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("special")]
    public void ALineWithNoDice_GivesNothing(string? line) => Assert.Null(EntryRolls.Read(line));

    [Fact]
    public void TheLineItWrites_ReadsBackTheSame()
    {
        var line = EntryRolls.Write("2d6", "Fire", new[] { KeyValuePair.Create("two-handed", "2d8") });
        Assert.Equal("2d6 Fire (two-handed: 2d8)", line);
        var read = EntryRolls.Read(line)!;
        Assert.Equal(("2d6", "Fire", "2d8"), (read.Dice, read.Type, read.Alternatives["two-handed"]));
    }

    [Theory]
    [InlineData("1d8", true)]
    [InlineData("12", true)]
    [InlineData("2d6+1d4+2", true)]
    [InlineData("1d8 fish", false)]
    [InlineData("-3", false)]
    [InlineData(" ", false)]
    public void OnlyWhatTheDiceCanRoll_IsTaken(string dice, bool rolls) => Assert.Equal(rolls, EntryRolls.CanRoll(dice));

    [Fact]
    public void AChangedDamageLine_ChangesWhatTheCopyRolls()
    {
        // A copy of the longsword whose line someone rewrote rolled the longsword's dice.
        var values = new Dictionary<string, object>
        {
            ["damage"] = "2d6+1 Fire",
            ["use"] = new Dictionary<object, object> { ["attack"] = "melee", ["damage"] = "1d8", ["damageType"] = "Slashing", ["alternatives"] = new Dictionary<object, object> { ["two-handed"] = "1d10" } }
        };
        EntryRolls.Follow(values, "use", before: "1d8 Slashing (two-handed: 1d10)");

        var use = Assert.IsType<Dictionary<string, object>>(values["use"]);
        Assert.Equal(("melee", "2d6+1", "Fire"), (use["attack"], use["damage"], use["damageType"]));
        Assert.False(use.ContainsKey("alternatives"));
    }

    [Fact]
    public void AnUnchangedLine_OrAnEntryThatRollsNothing_IsLeftAlone()
    {
        var values = new Dictionary<string, object> { ["damage"] = "2d6 Fire", ["use"] = new Dictionary<string, object> { ["damage"] = "1d8" } };
        EntryRolls.Follow(values, "use", before: "2d6 Fire");
        Assert.Equal("1d8", ((Dictionary<string, object>)values["use"])["damage"]);

        var plain = new Dictionary<string, object> { ["damage"] = "2d6 Fire" };
        EntryRolls.Follow(plain, "use", before: null);
        Assert.False(plain.ContainsKey("use"));
    }

    [Theory]
    [InlineData("5: 2d10, 11: 3d10", 2)]
    [InlineData("", 0)]
    [InlineData("5 2d10", null)]
    [InlineData("five: 2d10", null)]
    [InlineData("5: lots", null)]
    public void HigherLevels_AreReadAsPairs(string text, int? count) => Assert.Equal(count, EntryRolls.ReadLevels(text)?.Count);
}
