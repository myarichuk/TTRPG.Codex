using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>A rest taken on the sheet, away from the table, does what the table's rest does.</summary>
public class SheetRestTests
{
    private static readonly Codex.Plugin.Abstractions.SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static Dictionary<string, object> Tired() => new()
    {
        ["level"] = 5L, ["HP"] = 0L, ["HP_Max"] = 38L, ["TempHP"] = 4L, ["HitDice"] = 1L, ["HitDice_Max"] = 5L, ["Exhaustion"] = 2L, ["DeathSaveFailures"] = 2L,
        ["slots_1"] = 0L, ["slots_1_Max"] = 4L, ["conditions"] = new List<object> { "Unconscious", "Poisoned" }
    };

    private static Dictionary<string, object> After(string rest, params string[] slots)
    {
        var sheet = Tired();
        SheetRest.Take(Srd, _resolver, sheet, rest, slots, isPlayer: true);
        return sheet;
    }

    private static readonly IEntryResolver _resolver = NSubstitute.Substitute.For<IEntryResolver>();

    [Fact]
    public void ALongRest_BringsBackHitPointsAndHitDice_AndWakesWhoWasDown()
    {
        var sheet = After("Long Rest", "slots_1");
        Assert.Equal((38L, 0L, 5L, 4L), (Convert.ToInt64(sheet["HP"]), Convert.ToInt64(sheet["TempHP"]), Convert.ToInt64(sheet["HitDice"]), Convert.ToInt64(sheet["slots_1"])));
        Assert.Equal(1L, Convert.ToInt64(sheet["Exhaustion"]));
        Assert.Equal(new object[] { "Poisoned" }, (IEnumerable<object>)sheet["conditions"]);
        Assert.DoesNotContain("DeathSaveFailures", sheet.Keys);
    }

    // Black Flag declares sheet kinds, and hit points and slots are no track of any kind: the rest left them as they were and said they were back.
    [Fact]
    public void ALongRest_BringsThemBack_WhereTheSystemHasSheetKinds()
    {
        var bfrd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "bfrd", "system.yaml"));
        Assert.NotEmpty(bfrd.SheetKinds);
        var sheet = new Dictionary<string, object> { ["kind"] = "character", ["level"] = 5L, ["HP"] = 3L, ["HP_Max"] = 38L, ["slots_1"] = 0L, ["slots_1_Max"] = 4L };

        SheetRest.Take(bfrd, _resolver, sheet, "Long Rest", new[] { "slots_1" }, isPlayer: true);

        Assert.Equal((38L, 4L), (Convert.ToInt64(sheet["HP"]), Convert.ToInt64(sheet["slots_1"])));
    }

    [Fact]
    public void AShortRest_LeavesThem()
    {
        var sheet = After("Short Rest");
        Assert.Equal((0L, 4L, 1L, 0L, 2L), (Convert.ToInt64(sheet["HP"]), Convert.ToInt64(sheet["TempHP"]), Convert.ToInt64(sheet["HitDice"]), Convert.ToInt64(sheet["slots_1"]), Convert.ToInt64(sheet["Exhaustion"])));
    }
}
