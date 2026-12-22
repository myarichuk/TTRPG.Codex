using Codex.Core.AI;
using Codex.Rules.Systems;
using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>The action builder's text: worded like a stat block, so every roll in it is read back as a button.</summary>
public class ActionDraftTests
{
    private static string Rolls(ActionDraft draft) =>
        string.Join("|", PrintedRolls.Read(draft.Title, draft.Text).Select(r => $"{r.Bonus?.ToString("+0;-0;+0")}{r.Dice} {r.Detail}".Trim()));

    [Fact]
    public void AnAttack_ReadsAndRollsLikeAPrintedOne()
    {
        var draft = new ActionDraft { Name = "Rend", Bonus = 16, Distance = "15", Damage = "2d8+9", ExtraDamage = "2d8", ExtraType = "lightning", Effect = "The target has the Prone condition" };

        Assert.Equal("Melee Attack Roll: +16, reach 15 ft. Hit: 18 (2d8 + 9) Slashing damage plus 9 (2d8) Lightning damage. The target has the Prone condition.", draft.Text);
        Assert.Equal("+16|2d8+9 slashing|2d8 lightning", Rolls(draft));
    }

    [Fact]
    public void ASave_ReadsAndRollsLikeAPrintedOne()
    {
        var draft = new ActionDraft { Kind = ActionKind.Save, Name = "Tidal Roar", Limit = "Recharge 5–6", Dc = 23, SaveWith = "Constitution", Area = "each creature in a 30-foot Cone.", Damage = "8d6", DamageType = "thunder" };

        Assert.Equal("Tidal Roar (Recharge 5–6)", draft.Title);
        Assert.Equal("Constitution Saving Throw: DC 23, each creature in a 30-foot Cone. Failure: 28 (8d6) Thunder damage. Success: Half damage.", draft.Text);
        Assert.Equal("8d6 thunder|1d6 5–6", Rolls(draft));
    }

    [Fact]
    public void WithoutDamage_TheEffectIsWhatHappens()
    {
        Assert.Equal("Melee Attack Roll: -1, reach 5 ft. Hit: The target is grappled.", new ActionDraft { Bonus = -1, Effect = "The target is grappled." }.Text);
        Assert.Equal("Wisdom Saving Throw: DC 12. Failure: The target flees.", new ActionDraft { Kind = ActionKind.Save, Dc = 12, SaveWith = "Wisdom", Effect = "The target flees" }.Text);
        Assert.Equal("The dragon makes two attacks.", new ActionDraft { Kind = ActionKind.Other, Effect = "The dragon makes two attacks.", Damage = "2d6" }.Text);
    }

    [Fact]
    public void ASpell_NamesItself_AndRollsWhatItAsksFor()
    {
        var draft = new ActionDraft { Kind = ActionKind.Spell, SpellRolls = ActionKind.Save, Spell = "Fireball", Name = "Fireball", Dc = 22, Damage = "8d6", DamageType = "fire" };

        Assert.StartsWith("The creature casts *Fireball*. Dexterity Saving Throw: DC 22.", draft.Text);
        Assert.Equal("8d6 fire", Rolls(draft));
        Assert.Equal("The creature casts *Bless*.", new ActionDraft { Kind = ActionKind.Spell, Spell = "Bless" }.Text);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("2d6", true)]
    [InlineData("2d6 - 1", true)]
    [InlineData("7", false)]
    [InlineData("0d6", false)]
    [InlineData("2d6 fire", false)]
    public void ADamageBox_TakesDice(string dice, bool right) => Assert.Equal(right, ActionDraft.IsDice(dice));

    [Fact]
    public void WhatTheModelWrites_FillsTheBuilder_AndBadDiceStayOut()
    {
        var request = new EntryRequest("Vyrathis", "Fifth Edition", "creature action", ActionWriting.Fields(new[] { "Strength", "Dexterity" }), null, null, Array.Empty<string>());
        var written = AiAssistant.ParseEntry("""
            {"name": "Riptide", "description": "x", "properties": {"kind": "save", "ability": "Strength", "saveWith": "Strength", "area": "each creature in a 20-foot Cone",
             "half": false, "damage": "6d8", "damageType": "cold", "extraDamage": "lots", "effect": "The target is pulled 10 feet.", "limit": "Recharge 5–6"}}
            """, request)!;

        var (draft, ability) = ActionWriting.Read(written);

        Assert.Equal("Strength", ability);
        Assert.Equal("Riptide (Recharge 5–6)", draft.Title);
        Assert.Equal("Strength Saving Throw: DC 10, each creature in a 20-foot Cone. Failure: 27 (6d8) Cold damage. The target is pulled 10 feet.", draft.Text);
    }
}
