using System.Text.RegularExpressions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>The rolls of a creature's action, read off its text.</summary>
public class PrintedRollsTests
{
    private static string[] Read(string name, string text) =>
        PrintedRolls.Read(name, text).Select(r => $"{r.Kind} {r.Bonus?.ToString("+0;-0;+0")}{r.Dice} {r.Detail}".Trim()).ToArray();

    [Theory]
    [InlineData("Rend", "Melee Attack Roll: +16, reach 15 ft. Hit: 18 (2d8 + 9) Slashing damage plus 9 (2d8) Lightning damage.", "Attack +16|Damage 2d8+9 slashing|Damage 2d8 lightning")]
    // The older wording, as Black Flag and most homebrew write it.
    [InlineData("Bite", "*Melee Weapon Attack:* +7 to hit, reach 10 ft., one target. *Hit:* 15 (2d10 + 4) piercing damage.", "Attack +7|Damage 2d10+4 piercing")]
    [InlineData("Acid Breath (Recharge 5–6)", "Each creature must make a DC 15 DEX save, taking 49 (11d8) acid damage on a failed save.", "Damage 11d8 acid|Recharge 1d6 5–6")]
    [InlineData("Swallow (Recharge 6)", "The worm swallows.", "Recharge 1d6 6")]
    // Printed minus signs, and an attack below zero.
    [InlineData("Bite", "Melee Attack Roll: −1, reach 5 ft. Hit: 1 (1d4 − 1) Piercing damage.", "Attack -1|Damage 1d4-1 piercing")]
    [InlineData("Vampiric Touch", "The target regains 10 (3d6) Hit Points.", "Damage 3d6")]
    // As the Hebrew and Russian packs write it: the damage type is still the one the rules know.
    [InlineData("נשיפת חומצה (טעינה מחדש 5-6)", "התקפה בקרב פנים אל פנים: +4, הישג 5 רגל. פגיעה: 5 (1d6 + 2) נזק חותך, ועוד 2 (1d4) נזק קורן.", "Attack +4|Damage 1d6+2 slashing|Damage 1d4 radiant|Recharge 1d6 5-6")]
    [InlineData("Огненное дыхание (перезарядка 5–6)", "*Рукопашная или дальнобойная атака:* +4, досягаемость 5 футов. 5 (1d6 + 2) Рубящего урона плюс 2 (1d4) урона Ядом.", "Attack +4|Damage 1d6+2 slashing|Damage 1d4 poison|Recharge 1d6 5–6")]
    // A grapple's escape DC, a flat damage and a range are not rolls.
    [InlineData("Grab", "The target has the Grappled condition (escape DC 14) and takes 1 Piercing damage. Range 80/320 ft.", "")]
    [InlineData("Multiattack", "", "")]
    public void AnAction_RollsWhatItsTextPrints(string name, string text, string expected) =>
        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries), Read(name, text));

    [Fact]
    public void TheName_LosesWhatIsPrintedAfterIt()
    {
        Assert.Equal("Acid Breath", PrintedRolls.ShortName("Acid Breath (Recharge 5–6)"));
        Assert.Equal("Rend", PrintedRolls.ShortName("Rend"));
    }

    [Fact]
    public void EverySrdCreature_HasAButtonForEveryRollItPrints()
    {
        var folder = Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "packs", "srd-5.2.1", "monsters");
        var missed = new List<string>();
        var attacks = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.yaml"))
        {
            // The description repeats the rows as prose, so it holds every roll of the creature.
            foreach (var line in File.ReadLines(file))
            {
                var rolls = PrintedRolls.Read(line, line);
                var printed = Regex.Count(line, "Attack Roll:");
                attacks += rolls.Count(r => r.Kind == PrintedRollKind.Attack);
                if (printed > 0 && rolls.All(r => r.Kind != PrintedRollKind.Attack)) missed.Add($"{Path.GetFileName(file)}: {line}");
                foreach (Match dice in Regex.Matches(line, @"\d \((\d+d\d+)[^)]*\) \w+ damage"))
                {
                    if (!rolls.Any(r => r.Kind == PrintedRollKind.Damage && r.Dice!.StartsWith(dice.Groups[1].Value, StringComparison.Ordinal))) missed.Add($"{Path.GetFileName(file)}: {line}");
                }
            }
        }

        Assert.Empty(missed);
        Assert.True(attacks > 800, $"{attacks} attacks read");
    }
}
