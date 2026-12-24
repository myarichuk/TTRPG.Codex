using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The "critical hit" tick beside a damage roll: what sets it, what it does to the dice, and that one damage roll uses it up.</summary>
public class CriticalNextTests
{
    private static SystemDefinition Load(string id) => SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", id, "system.yaml"));
    private static readonly SystemDefinition Degrees = Load("four-degrees");
    private static readonly SystemDefinition Srd = Load("srd5e");

    private static ActionRoll Attack => new("Attack", 5, null, RollKind.WeaponAttack);
    private static ActionRoll Damage => new("Damage", null, "1d8+3", RollKind.Damage);

    [Fact]
    public void OneDamageRollUsesTheTickUp()
    {
        var next = new CriticalNext { On = true };
        Assert.Null(next.Take(Degrees, Attack, "1d20+5")); // no damage: the tick stays
        Assert.Equal("2*(1d8+3)", next.Take(Degrees, Damage, "1d8+3"));
        Assert.False(next.On);
        Assert.Null(next.Take(Degrees, Damage, "1d8+3"));
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(19, false)]
    public void AnAttackWithNoNumberToMeet_IsCriticalByItsDie(int natural, bool critical)
    {
        var next = new CriticalNext { On = !critical };
        next.After(Srd, Attack, new RollLogEntry { Kept = new List<int> { natural }, CheckDieIndex = 0 });
        Assert.Equal(critical, next.On);
    }

    [Fact]
    public void ADamageRoll_DoesNotSetTheTick()
    {
        var next = new CriticalNext();
        next.After(Srd, Damage, new RollLogEntry { Kept = new List<int> { 20 }, CheckDieIndex = 0 });
        Assert.False(next.On);
    }
}
