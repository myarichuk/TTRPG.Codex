using Bunit;
using Codex.Core.AI;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The homebrew editor's "What it rolls" step: a sword and a spell written by hand there are what the sheet rolls (players' homebrew had no attack button and rolled nothing).</summary>
public class RollStepFormTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private IRenderedComponent<RollStepForm> Draw(string type, Dictionary<string, object> values, List<string> tags, params string[] training) => Render<RollStepForm>(p => p
        .Add(x => x.System, Srd).Add(x => x.Sources, ActionUseGuide.SourcesFor(Srd, type)).Add(x => x.Type, Srd.FindType(type)!).Add(x => x.Values, values).Add(x => x.Tags, tags).Add(x => x.Training, training));

    private sealed class Brew(ContentEntry entry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => type == entry.Type && id == entry.Id ? entry
            : type == "class" && id == "knight" ? new ContentEntry { Id = id, Name = "Knight", Type = type, SystemId = "srd5e", Properties = new Dictionary<string, object> { ["weaponProficiencies"] = new List<object> { "Martial Weapons" } } } : null;
        public IEnumerable<ContentEntry> Candidates(string type) => type == entry.Type ? new[] { entry } : Array.Empty<ContentEntry>();
    }

    private static SheetAction OnASheet(string type, Dictionary<string, object> values, List<string> tags, string field, string pick)
    {
        var entry = new ContentEntry { Id = "brew", Name = "Brew", Type = type, SystemId = "srd5e", Tags = tags, Properties = values };
        var engine = new SheetRuleEngine(Srd, new Brew(entry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["class"] = "knight";
        sheet["level"] = 1L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        sheet[SheetRuleEngine.BasePrefix + "str"] = 16L;
        sheet[field] = new List<object> { pick };
        return Assert.Single(engine.Recompute(sheet).Actions);
    }

    [Fact]
    public void ASwordWrittenHere_AttacksOnTheSheet_WithItsMagicBonusAndItsExtraDice()
    {
        var values = new Dictionary<string, object>();
        var tags = new List<string>();
        var cut = Draw("equipment", values, tags, "martial weapons", "simple weapons");
        Assert.Empty(cut.FindAll(Id("roll-dice"))); // nothing is asked while nothing is rolled

        cut.Find(Id("roll-kind")).Change("melee");
        cut.Find(Id("roll-dice")).Change("1d8+1d6");
        cut.Find(Id("roll-damage-type")).Change("slashing");
        cut.Find(Id("roll-bonus")).Change("1");
        cut.Find(Id("roll-two-handed")).Change("1d10+1d6");
        cut.Find(Id("roll-training")).Change("martial weapons");
        cut.Find(Id("roll-ability-str")).Change(true);

        var attack = OnASheet("equipment", values, tags, "inventory", "brew|equipped:1");
        // Strength 16 is +3, proficiency +2, the sword +1.
        Assert.Equal(6, attack.AttackBonus);
        Assert.Equal("1d8+1d6+4", attack.Damage);
        Assert.Equal("1d10+1d6+4", attack.Alternatives["two-handed"]);
        Assert.Equal("1d8+1d6 slashing (two-handed: 1d10+1d6)", values["damage"]);
        Assert.Empty(cut.FindAll(Id("roll-per-slot")));
    }

    // A spell whose own Defense field names the save is asked for its dice, and whether a passed save takes half.
    [Fact]
    public void ASpellOfASystemWithDefenses_AsksForDice_AndHalfOnASave()
    {
        var degrees = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "four-degrees", "system.yaml"));
        var values = new Dictionary<string, object> { ["defense"] = "Reflex" };
        var cut = Render<RollStepForm>(p => p.Add(x => x.System, degrees).Add(x => x.Sources, ActionUseGuide.SourcesFor(degrees, "spell")).Add(x => x.Type, degrees.FindType("spell")!)
            .Add(x => x.Values, values).Add(x => x.Tags, new List<string>()));

        Assert.Equal(new[] { "none", "dice" }, cut.FindAll(Id("roll-kind") + " option").Select(o => o.GetAttribute("value")));
        cut.Find(Id("roll-kind")).Change("dice");
        cut.Find(Id("roll-dice")).Change("6d6");
        cut.Find(Id("roll-half")).Change(true);

        var use = (Dictionary<string, object>)values["use"];
        Assert.Equal(("6d6", "half"), (use["damage"], use["onSave"]));
        cut.Find(Id("roll-half")).Change(false);
        Assert.False(((Dictionary<string, object>)values["use"]).ContainsKey("onSave"));
    }

    [Fact]
    public void ASpellWrittenHere_AsksForItsSave_AndGrowsWithTheSlot()
    {
        var values = new Dictionary<string, object> { ["level"] = 2L };
        var cut = Draw("spell", values, new List<string>());

        cut.Find(Id("roll-kind")).Change("save");
        cut.Find(Id("roll-save")).Change("con");
        cut.Find(Id("roll-dice")).Change("3d8");
        cut.Find(Id("roll-per-slot")).Change("1d8");

        var spell = OnASheet("spell", values, new List<string>(), "spells", "brew");
        Assert.Equal(("con", "3d8"), (spell.SaveAttribute, spell.Damage));
        Assert.Equal("1d8", ((Dictionary<string, object>)values["use"])["perSlot"]);
        Assert.Empty(cut.FindAll(Id("roll-bonus")));
    }

    [Fact]
    public void WhatCannotBeRolled_IsSaidAtTheField_AndNotKept()
    {
        var values = new Dictionary<string, object>();
        var cut = Draw("equipment", values, new List<string>());
        cut.Find(Id("roll-kind")).Change("melee");
        cut.Find(Id("roll-dice")).Change("1d8");
        cut.Find(Id("roll-dice")).Change("lots");

        Assert.NotEmpty(cut.Find(Id("roll-dice-error")).TextContent);
        Assert.Equal("true", cut.Find(Id("roll-dice")).GetAttribute("aria-invalid"));
        Assert.Equal("1d8", ((Dictionary<string, object>)values["use"])["damage"]);
    }

    [Fact]
    public void TheEntrysOwnDamageLine_IsNotAskedAgain()
    {
        var values = new Dictionary<string, object> { ["damage"] = "2d6+1 Fire" };
        var cut = Draw("equipment", values, new List<string>());
        cut.Find(Id("roll-kind")).Change("ranged");

        Assert.Equal("2d6+1", cut.Find(Id("roll-dice")).GetAttribute("value"));
        Assert.Equal("fire", cut.Find(Id("roll-damage-type")).GetAttribute("value"));
        cut.Find(Id("roll-kind")).Change("none");
        Assert.False(values.ContainsKey("use"));
    }
}
