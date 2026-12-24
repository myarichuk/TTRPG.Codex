using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Shield Block: the raised shield takes its Hardness off a blow, wears out with the creature, breaks and is destroyed.</summary>
public class ShieldBlockTests(FourDegreesShieldContent content) : IClassFixture<FourDegreesShieldContent>
{
    private const string Raised = "Shield raised";

    // The buckler has Hardness 3, 6 hit points and a Broken Threshold of 3; the steel shield 5, 20 and 10.
    private Dictionary<string, object> Fighter(string inventory, params string[] conditions)
    {
        var sheet = content.Character(2, 2, new[] { inventory }, conditions);
        sheet["class"] = "fighter-class";
        sheet["HP"] = 40L;
        sheet["HP_Max"] = 40L;
        return sheet;
    }

    private async Task<(CampaignRuntime Runtime, ActorDocument Brin)> TableAsync(string inventory)
    {
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var store = new InMemoryTableStore();
        var brin = new ActorDocument { Id = "brin", CampaignId = "c", Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "p", Sheet = Fighter(inventory) };
        ActorSheetSync.ApplySheetToState(brin, content.System, components);
        store.Actors[brin.Id] = InMemoryTableStore.Clone(brin);
        var session = new SessionDocument { Id = "s", CampaignId = "c", Status = SessionStatus.Live, Title = "Live" };
        store.Sessions[session.Id] = InMemoryTableStore.Clone(session);
        var runtime = new CampaignRuntime("c", store.ActorRepository(), components, NullLogger.Instance, store.SessionRepository(), session, store.EncounterRepository(), new ChallengeTests.Totals(), content.System) { Resolver = content.Resolver };
        runtime.Hydrate(new[] { brin });
        await runtime.EnqueueAsync(new AddStatusEffectCommand("brin", Raised, "gm", 1, EffectExpiry.StartOfTurn, "brin"));
        return (runtime, brin);
    }

    private static int Hp(CampaignRuntime runtime) => runtime.Snapshot.Actor("brin")!.Pool("HP")!.Value;
    private static string Gear(CampaignRuntime runtime) => SheetRuleEngine.RawList(runtime.GetActorDocument("brin")!.Sheet, "inventory").Single();
    private static ApplyDamageCommand Blow(int amount, string? type = "slashing") => new("brin", "HP", amount, "gm", type) { Block = true };

    [Fact]
    public async Task ABlock_TakesTheHardnessOff_AndTheShieldTakesTheRest_AndOneUndoTakesBothBack()
    {
        var (runtime, _) = await TableAsync("steel-shield|equipped:1");
        await using var _1 = runtime;
        var before = Hp(runtime);
        var blow = Blow(12);
        await runtime.EnqueueAsync(blow);

        Assert.Equal((before - 7, "steel-shield|equipped:1,damage:7"), (Hp(runtime), Gear(runtime)));
        Assert.Contains("13 of 20", blow.Describe(runtime).Description);

        await runtime.EnqueueAsync(new UndoLastChangeCommand("brin"));
        Assert.Equal((before, "steel-shield|equipped:1"), (Hp(runtime), Gear(runtime)));
    }

    [Fact]
    public async Task ABlowTheHardnessStops_HurtsNobody()
    {
        var (runtime, _) = await TableAsync("steel-shield|equipped:1");
        await using var _1 = runtime;
        var before = Hp(runtime);
        await runtime.EnqueueAsync(Blow(4));
        Assert.Equal((before, "steel-shield|equipped:1"), (Hp(runtime), Gear(runtime)));
    }

    [Fact]
    public async Task FireIsNotBlocked_AndABrokenShieldBlocksNothing()
    {
        var (runtime, _) = await TableAsync("steel-shield|equipped:1,damage:10");
        await using var _1 = runtime;
        var before = Hp(runtime);
        await runtime.EnqueueAsync(Blow(4));
        Assert.Equal(before - 4, Hp(runtime));

        var (second, _) = await TableAsync("steel-shield|equipped:1");
        await using var _2 = second;
        await second.EnqueueAsync(Blow(6, "fire"));
        Assert.Equal((before - 6, "steel-shield|equipped:1"), (Hp(second), Gear(second)));
    }

    [Fact]
    public async Task ABigBlow_DestroysTheShield()
    {
        var (runtime, _) = await TableAsync("buckler|equipped:1");
        await using var _1 = runtime;
        var blow = Blow(20);
        await runtime.EnqueueAsync(blow);
        Assert.Equal("buckler|equipped:1,damage:6", Gear(runtime));
        Assert.Contains("destroyed", blow.Describe(runtime).Description);
    }

    [Fact]
    public void ABrokenShield_GivesNoArmorClass_AndCannotBeRaised()
    {
        var whole = content.Evaluate(Fighter("steel-shield|equipped:1", Raised)).ArmorClass!;
        var broken = content.Evaluate(Fighter("steel-shield|equipped:1,damage:10", Raised)).ArmorClass!;
        Assert.Equal(whole.Total - 2, broken.Total);
        Assert.Equal((true, false), (whole.CanBlock, broken.CanBlock));
        Assert.False(broken.ShieldRaisable);
        Assert.True(broken.Shield!.Broken);
    }

    [Fact]
    public void OnlyWhoHasTheFeature_CanBlock()
    {
        bool Can(Dictionary<string, object> sheet) => content.Evaluate(sheet).ArmorClass!.CanBlock;
        Dictionary<string, object> Of(string cls, string? subclass = null)
        {
            var sheet = Fighter("steel-shield|equipped:1", Raised);
            sheet["class"] = cls;
            if (subclass != null) sheet["subclass"] = subclass;
            return sheet;
        }

        Assert.True(Can(Of("fighter-class")));
        Assert.True(Can(Of("druid-class")));
        Assert.True(Can(Of("cleric-class", "warpriest")));
        Assert.False(Can(Of("cleric-class", "cloistered-cleric")));
        var rogue = Of("rogue-class");
        Assert.False(Can(rogue));
        rogue["feats"] = new List<object> { "shield-block" };
        Assert.True(Can(rogue));
        Assert.False(Can(Fighter("steel-shield|equipped:1"))); // not raised
    }

    [Fact]
    public void ADamagedShield_KeepsItsLine_WhenTheSheetChangesIt()
    {
        var rules = content.System.SheetRules!.Inventory!;
        Assert.Equal("steel-shield|damage:7", SheetRuleEngine.FormatItem(rules, "steel-shield", 1, false, "steel-shield|equipped:1,damage:7"));
        var gear = new List<string> { "steel-shield|damage:7" };
        InventoryMoves.Add(gear, rules, "steel-shield", 1);
        Assert.Equal(new[] { "steel-shield|damage:7", "steel-shield" }, gear);
        Assert.True(InventoryMoves.Take(gear, rules, "steel-shield", 1));
        Assert.Equal(new[] { "steel-shield|damage:7" }, gear);
        Assert.Equal("steel-shield", SheetRuleEngine.WithDamage(gear[0], 0)); // repaired
    }
}
