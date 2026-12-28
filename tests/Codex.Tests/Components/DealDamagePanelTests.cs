using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>Dealing a damage roll from the log: who it hits, their saves, and each one's part.</summary>
public class DealDamagePanelTests : ComponentTestBase
{
    private static readonly SystemDefinition Degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));

    private static readonly ActorDocument[] Actors =
    {
        new() { Id = "ezren", Name = "Ezren", Kind = ActorKind.PlayerCharacter },
        new() { Id = "snik", Name = "Snik", Kind = ActorKind.Monster },
        new() { Id = "snak", Name = "Snak", Kind = ActorKind.Monster }
    };

    private readonly List<IRuntimeCommand> _sent = new();

    private IRenderedComponent<DealDamage> Panel(RollHarm harm, Func<IRuntimeCommand, bool>? takes = null) => Render<DealDamage>(p => p
        .Add(x => x.Entry, new RollLogEntry { ActorId = "ezren", Total = 21, Harm = harm }).Add(x => x.Definition, Degrees).Add(x => x.Targets, Actors).Add(x => x.CurrentUserId, "gm")
        .Add(x => x.Send, command => { _sent.Add(command); return Task.FromResult(takes?.Invoke(command) ?? true); }));

    [Fact]
    public void EachTargetTakesThePartItsResultGives_SetByHand()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "fire", Save = "dex", SaveDc = 20, OnSave = "half" });
        cut.Find(Id("deal-open")).Click();
        Assert.True(cut.Find(Id("deal-apply")).HasAttribute("disabled"));
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.FindAll(Id("deal-target"))[2].Click();
        cut.FindAll(Id("deal-part"))[0].Change("0.5");
        cut.FindAll(Id("deal-part"))[1].Change("2");
        cut.Find(Id("deal-apply")).Click();

        Assert.Equal(new[] { ("snik", 10, "fire", "ezren"), ("snak", 42, "fire", "ezren") }, _sent.Cast<ApplyDamageCommand>().Select(c => (c.ActorId, c.Amount, c.DamageType!, c.SourceId)));
        Assert.Contains("Snak", cut.Find(Id("deal-done")).TextContent);
        Assert.Empty(cut.FindAll(Id("deal-apply")));
    }

    /// <summary>At a table where players roll their own saves, the GM rolls for the creatures alone and picks each character's part from what its player says.</summary>
    [Fact]
    public void TheCreaturesSavesAlone_AreRolledHere_WhenPlayersRollTheirOwn()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "fire", Save = "dex", SaveDc = 20, OnSave = "half" });
        cut.Find(Id("deal-open")).Click();
        Assert.Empty(cut.FindAll(Id("deal-saves-creatures"))); // nobody is picked yet
        cut.FindAll(Id("deal-target"))[1].Click();
        Assert.Empty(cut.FindAll(Id("deal-saves-creatures"))); // creatures only: the one button rolls them all
        cut.FindAll(Id("deal-target"))[0].Click();
        Assert.NotEmpty(cut.FindAll(Id("deal-players-roll")));

        cut.Find(Id("deal-saves-creatures")).Click();

        Assert.Equal(new[] { "snik" }, _sent.Cast<MakeCheckCommand>().Select(c => c.Request.ActorId));
    }

    [Fact]
    public void DamageOfTwoTypes_IsHalvedWhole_AndSaysHowMuchIsOfTheSecond()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "electricity", Also = { new Codex.Rules.DamagePart("sonic", 5) } });
        cut.Find(Id("deal-open")).Click();
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.FindAll(Id("deal-part"))[0].Change("0.5");
        cut.Find(Id("deal-apply")).Click();
        var hit = Assert.IsType<ApplyDamageCommand>(Assert.Single(_sent));
        Assert.Equal((10, "electricity"), (hit.Amount, hit.DamageType));
        Assert.Equal(new Codex.Rules.DamagePart("sonic", 2), Assert.Single(hit.Also!));
    }

    [Fact]
    public void TheGmPicksTheTypeOfAVersatileWeapon_AndItStartsAsTheRollsOwn()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "piercing" });
        cut.Find(Id("deal-open")).Click();
        Assert.Equal("piercing", cut.Find(Id("deal-type")).GetAttribute("value"));
        cut.Find(Id("deal-type")).Change("slashing");
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.Find(Id("deal-apply")).Click();
        Assert.Equal("slashing", Assert.IsType<ApplyDamageCommand>(Assert.Single(_sent)).DamageType);

        // The next blow of the same roll starts from its own type again.
        cut.Find(Id("deal-open")).Click();
        Assert.Equal("piercing", cut.Find(Id("deal-type")).GetAttribute("value"));
    }

    [Fact]
    public void WhatHangsOnTheWeapon_IsATick_ThatStartsAsItUsuallyIs()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        static object Row(string type, long value, string? except = null) => except == null ? new Dictionary<string, object> { ["type"] = type, ["value"] = value } : new Dictionary<string, object> { ["type"] = type, ["value"] = value, ["exception"] = except };
        var devil = new ActorDocument { Id = "devil", Name = "Devil", Kind = ActorKind.Monster, Sheet = { ["weaknesses"] = new List<object> { Row("holy", 5), Row("cold", 5) }, ["resistances"] = new List<object> { Row("physical", 5, "except silver"), Row("fire", 10) } } };
        var cut = Render<DealDamage>(p => p.Add(x => x.Entry, new RollLogEntry { Total = 21, Harm = new RollHarm { DamageType = "slashing" } }).Add(x => x.Definition, Degrees).Add(x => x.Targets, new[] { devil })
            .Add(x => x.CurrentUserId, "gm").Add(x => x.Send, command => { _sent.Add(command); return Task.FromResult(true); }));
        cut.Find(Id("deal-open")).Click();
        cut.Find(Id("deal-target")).Click();
        // Fire and cold are not dealt, so nobody asks about them.
        var ticks = cut.FindAll(Id("damage-trait"));
        Assert.Equal(new[] { false, true }, ticks.Select(t => t.HasAttribute("checked")));
        Assert.Contains("except silver", ticks[1].ParentElement!.TextContent);
        ticks[0].Change(true);
        cut.Find(Id("deal-apply")).Click();
        Assert.Equal(new[] { "Weakness:0", "Resistance:0" }, Assert.IsType<ApplyDamageCommand>(Assert.Single(_sent)).Counted);
    }

    [Fact]
    public void AHit_OffersNoSaves_AndSaysItWasCritical()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "slashing", Critical = true });
        cut.Find(Id("deal-open")).Click();
        Assert.Empty(cut.FindAll(Id("deal-saves")));
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.Find(Id("deal-apply")).Click();
        Assert.True(Assert.IsType<ApplyDamageCommand>(Assert.Single(_sent)) is { Amount: 21, IsCritical: true });
    }

    [Fact]
    public void PersistentDamage_GoesOnWithTheDamage_TwiceForACriticalHit_AndNotOnWhoSaved()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var burning = new Codex.Rules.LastingDamage("1d6", "fire");
        var hit = Panel(new RollHarm { DamageType = "fire", Critical = true, Lasting = burning });
        hit.Find(Id("deal-open")).Click();
        hit.FindAll(Id("deal-target"))[1].Click();
        hit.Find(Id("deal-apply")).Click();
        Assert.IsType<ApplyDamageCommand>(_sent[0]);
        Assert.True(Assert.IsType<AddStatusEffectCommand>(_sent[1]) is { ActorId: "snik", EffectId: "Persistent Damage", Damage: { Dice: "2d6", Type: "fire" }, SourceId: "ezren" });
        Assert.Contains("2d6", hit.Find(Id("deal-done")).TextContent);

        _sent.Clear();
        var save = Panel(new RollHarm { DamageType = "fire", Save = "dex", SaveDc = 20, OnSave = "half", Lasting = burning });
        save.Find(Id("deal-open")).Click();
        save.FindAll(Id("deal-target"))[1].Click();
        save.FindAll(Id("deal-target"))[2].Click();
        save.FindAll(Id("deal-part"))[0].Change("0.5"); // saved: nothing stays on it
        save.Find(Id("deal-apply")).Click();
        Assert.Equal(new[] { ("snak", "1d6") }, _sent.OfType<AddStatusEffectCommand>().Select(c => (c.ActorId, c.Damage!.Dice)));
    }

    [Fact]
    public void ARefusalHalfway_LeavesOnlyWhoWasNotHit()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm(), command => command is ApplyDamageCommand { ActorId: "snik" });
        cut.Find(Id("deal-open")).Click();
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.FindAll(Id("deal-target"))[2].Click();
        cut.Find(Id("deal-apply")).Click();
        Assert.Contains("Snak", Assert.Single(cut.FindAll(Id("deal-row"))).TextContent);
    }

    [Fact]
    public void ASpellWhoseTextSaysWhatEachResultDoes_SaysSo()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { Save = "wis", SaveDc = 20 });
        cut.Find(Id("deal-open")).Click();
        Assert.Single(cut.FindAll(Id("deal-by-text")));
    }

    [Fact]
    public void ABlowOnARaisedShield_OffersToBlockIt_ButASaveDoesNot()
    {
        var shield = new Codex.Rules.ShieldState(new Codex.Rules.InventoryItem(0, "steel-shield", new ContentEntry { Id = "steel-shield", Name = "Steel Shield", Type = "armor" }, 1, true), 5, 20, 20, 10);
        IRenderedComponent<DealDamage> Open(RollHarm harm)
        {
            var cut = Panel(harm);
            cut.Render(p => p.Add(x => x.ShieldOf, id => id == "ezren" ? shield : null));
            cut.Find(Id("deal-open")).Click();
            foreach (var at in new[] { 0, 1 }) cut.FindAll(Id("deal-target"))[at].Click();
            return cut;
        }

        Assert.Empty(Open(new RollHarm { DamageType = "slashing", Save = "dex", SaveDc = 20 }).FindAll(Id("deal-block")));
        Assert.Empty(Open(new RollHarm { DamageType = "fire" }).FindAll(Id("deal-block")));

        var blow = Open(new RollHarm { DamageType = "slashing" });
        Assert.Contains("Steel Shield", blow.FindAll(Id("deal-row"))[0].TextContent);
        blow.Find(Id("deal-block")).Change(true);
        blow.Find(Id("deal-apply")).Click();
        Assert.Equal(new[] { true, false }, _sent.Cast<ApplyDamageCommand>().Select(c => c.Block));
    }

    /// <summary>A spell with no dice: the GM confirms who gets its conditions, an effect lasts its rounds with the caster's concentration and a save to end it, and a value is raised to.</summary>
    [Fact]
    public void AUseWithoutDice_GivesOnlyTheConditionsTheGmLeavesOn()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm
        {
            NoDamage = true, Save = "wis", SaveDc = 20, Concentration = true,
            Conditions =
            {
                new ImposedCondition("Paralyzed", Rounds: 10, RepeatSave: true),
                new ImposedCondition("Prone", On: new() { ["failure"] = 0 }), // offered, not ticked
                new ImposedCondition("Slowed", Value: 2, Rounds: 1)
            }
        });
        cut.Find(Id("deal-open")).Click();
        Assert.Empty(cut.FindAll(Id("deal-part")));
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.FindAll(Id("deal-target"))[2].Click();
        Assert.Contains("take it off by hand", cut.FindAll(Id("deal-by-hand"))[0].TextContent);
        cut.FindAll(Id("deal-condition"))[3].Change(false); // Snak is not paralyzed
        cut.FindAll(Id("deal-condition"))[4].Change(true); // but falls
        cut.FindAll(Id("deal-condition"))[5].Change("0");
        cut.Find(Id("deal-apply")).Click();

        var held = Assert.IsType<AddStatusEffectCommand>(_sent[0]);
        Assert.Equal(("snik", "Paralyzed", "ezren", 10, "ezren"), (held.ActorId, held.EffectId, held.SourceId, held.Rounds, held.HeldBy));
        Assert.Equal(("wis", 20), (held.Escape!.Check, held.Escape.Dc));
        Assert.True(Assert.IsType<AdjustConditionCommand>(_sent[1]) is { ActorId: "snik", Condition: "Slowed", Delta: 2, AtLeast: true });
        Assert.True(Assert.IsType<AddStatusEffectCommand>(_sent[2]) is { ActorId: "snak", EffectId: "Prone", Escape: null });
        Assert.Equal(3, _sent.Count);
        Assert.Contains("Paralyzed", cut.Find(Id("deal-done")).TextContent);
    }

    /// <summary>A save made after all takes the conditions off with half the damage.</summary>
    [Fact]
    public void ATargetThatSaved_GetsNoCondition()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Panel(new RollHarm { DamageType = "fire", Save = "dex", SaveDc = 20, OnSave = "half", Conditions = { new ImposedCondition("Prone") } });
        cut.Find(Id("deal-open")).Click();
        cut.FindAll(Id("deal-target"))[1].Click();
        cut.FindAll(Id("deal-part"))[0].Change("0.5");
        cut.Find(Id("deal-apply")).Click();
        Assert.IsType<ApplyDamageCommand>(Assert.Single(_sent));
    }
}
