using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>What a save leaves of the damage, and a damage roll's way into the log and from there to a creature.</summary>
public class DealDamageTests
{
    private static SystemDefinition System(string id) => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));

    [Theory]
    [InlineData("four-degrees", "half", "criticalSuccess", true, 0)]
    [InlineData("four-degrees", "half", "success", true, 8)]
    [InlineData("four-degrees", "half", "failure", false, 17)]
    [InlineData("four-degrees", "half", "criticalFailure", false, 34)]
    [InlineData("four-degrees", null, "success", true, 17)] // the spell's own text says; nothing is guessed
    [InlineData("srd5e", "half", "success", true, 8)]
    [InlineData("srd5e", "half", "failure", false, 17)]
    [InlineData("srd5e", "none", "success", true, 0)]
    [InlineData("srd5e", "none", "failure", false, 17)]
    [InlineData("bfrd", "half", "success", true, 8)]
    public void ASave_LeavesItsPartOfTheDamage(string system, string? onSave, string outcome, bool passed, int left) =>
        Assert.Equal(left, SaveDamage.Of(17, SaveDamage.Factor(System(system), onSave, outcome, passed)));

    [Fact]
    public async Task ADamageRoll_KeepsWhatItDoes_AndASaveOfAMonsterIsRolledWithoutAskingForItsNumber()
    {
        await using var t = ChallengeTests.Open();
        t.Dice.Next.Enqueue(9);
        await t.Runtime.EnqueueAsync(new RollDiceCommand("2d6", t.Grog.Id, ChallengeTests.Gm, false, "Burn") { Harm = new RollHarm { DamageType = "Fire", Save = "dex", SaveDc = 13, OnSave = "half" } });
        Assert.Equal(("dex", 13, "half"), t.Runtime.Snapshot.RollLog[^1].Harm is { } harm ? (harm.Save, harm.SaveDc, harm.OnSave) : default);

        var typed = new RollDiceCommand("4d6[fire]+2d6[spirit]+3", t.Grog.Id, ChallengeTests.Gm, false, "Light") { Harm = new RollHarm() };
        typed.Harm.TypesOf(new Codex.Plugin.Abstractions.Dice.DiceRollResult("", Array.Empty<int>(), Array.Empty<int>(), 3, 24) { Kinds = new[] { ("Fire", 14), ("spirit", 7), ("sparkly", 0) } }, System("four-degrees"));

        // "energy" is the caster's pick and no type: the rest of the damage has none until the GM says it.
        var stars = new RollHarm();
        stars.TypesOf(new Codex.Plugin.Abstractions.Dice.DiceRollResult("", Array.Empty<int>(), Array.Empty<int>(), 0, 80) { Kinds = new[] { ("bludgeoning", 30), ("energy", 50) } }, System("four-degrees"));
        Assert.Null(stars.DamageType);
        Assert.Equal(new DamagePart("bludgeoning", 30), Assert.Single(stars.Also));
        Assert.Equal("fire", typed.Harm.DamageType); // the first type named, and what names none
        Assert.Equal(new DamagePart("spirit", 7), Assert.Single(typed.Harm.Also));

        t.Dice.Next.Enqueue(15);
        var save = new MakeCheckCommand(new CheckRequest { ActorId = t.Snik.Id, Check = "dex", Kind = CheckKind.Save, Dc = 13 }, ChallengeTests.Gm) { Fallback = true };
        await t.Runtime.EnqueueAsync(save);

        Assert.True(save.Result!.Outcome!.Passed);
        Assert.Equal("1d20+2", t.Dice.Expressions[^1]); // no save printed: its Dexterity
    }
}
