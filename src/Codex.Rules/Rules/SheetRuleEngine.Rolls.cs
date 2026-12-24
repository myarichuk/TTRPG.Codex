using System.Globalization;
using System.Runtime.CompilerServices;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

public sealed partial class SheetRuleEngine
{
    // ---- Roll sites: what the sheet-rules rolls read (docs/ROLL_BONUSES_DESIGN.md, "Roll targets") ----

    /// <summary>The range of an action's attack (<c>use.attack</c>): melee or ranged; null for anything else.</summary>
    private static string? RangeOf(string? attack) => attack?.Trim().ToLowerInvariant() switch
    {
        RollSiteTargets.Melee => RollSiteTargets.Melee,
        RollSiteTargets.Ranged => RollSiteTargets.Ranged,
        _ => null
    };

    /// <summary>An action of a source that reads the inventory is made with a weapon, and so is one whose entries' rows are the attacks (a creature type's); one that reads lists, with a picked entry (a spell).</summary>
    private static string KindWord(ActionSource source) => source.Inventory != null || source.Rows != null ? RollSiteTargets.Weapon : RollSiteTargets.Spell;

    /// <summary>The attack roll of an action of <paramref name="source"/> that makes an attack of the range <paramref name="attack"/>
    /// (<c>use.attack</c>) with the entry <paramref name="entryId"/>.</summary>
    internal static RollSite AttackSiteOf(ActionSource source, string? attack, string entryId, string? attribute = null)
    {
        var kind = KindWord(source);
        var range = RangeOf(attack);
        var targets = new List<string> { RollSiteTargets.Attack, $"{RollSiteTargets.Attack}.{kind}" };
        if (range != null)
        {
            targets.Add($"{RollSiteTargets.Attack}.{range}");
            targets.Add($"{RollSiteTargets.Attack}.{kind}.{range}");
        }

        if (attribute != null) targets.Add($"{RollSiteTargets.Attack}.{attribute}");
        targets.Add($"{RollSiteTargets.Attack}.{RollSiteTargets.Entry}.{entryId}");
        return new RollSite(kind == RollSiteTargets.Weapon ? RollKind.WeaponAttack : RollKind.SpellAttack, targets);
    }

    /// <summary>The damage roll of an action of <paramref name="source"/>; <paramref name="attack"/> is its attack's range, when it makes an attack.</summary>
    internal static RollSite DamageSiteOf(ActionSource source, string? attack, string entryId, string? attribute = null)
    {
        var range = RangeOf(attack);
        var targets = new List<string> { RollSiteTargets.Damage, $"{RollSiteTargets.Damage}.{KindWord(source)}" };
        if (range != null) targets.Add($"{RollSiteTargets.Damage}.{range}");
        if (attribute != null) targets.Add($"{RollSiteTargets.Damage}.{attribute}");
        targets.Add($"{RollSiteTargets.Damage}.{RollSiteTargets.Entry}.{entryId}");
        return new RollSite(RollKind.Damage, targets);
    }

    /// <summary>The attack roll of <paramref name="action"/>: <c>attack</c>, its kind, its range (from <c>use.attack</c>), both together, and its entry.</summary>
    public RollSite AttackSite(SheetAction action) => AttackSiteOf(action.Source, action.Attack, action.Entry.Id, action.AttackAttribute);

    /// <summary>The damage roll of <paramref name="action"/>: <c>damage</c>, its kind, its range, and its entry.</summary>
    public RollSite DamageSite(SheetAction action) => DamageSiteOf(action.Source, action.Attack, action.Entry.Id, action.DamageAttribute);

    /// <summary>The sheet's own spell attack (the one the skills panel rolls, with no action behind it): <c>attack</c> and <c>attack.spell</c>.</summary>
    public RollSite SpellAttackSite() =>
        new(RollKind.SpellAttack, new[] { RollSiteTargets.Attack, $"{RollSiteTargets.Attack}.{RollSiteTargets.Spell}" });

    /// <summary>An attack printed on a creature's stat block, with no action of the sheet's behind it: <c>attack</c> and <c>attack.weapon</c>.</summary>
    public RollSite PrintedAttackSite() =>
        new(RollKind.WeaponAttack, new[] { RollSiteTargets.Attack, $"{RollSiteTargets.Attack}.{RollSiteTargets.Weapon}" });

    private string AttributeKey(string attribute) =>
        system.Attributes.FirstOrDefault(a => a.Key.Equals(attribute, StringComparison.OrdinalIgnoreCase))?.Key ?? attribute;

    /// <summary>The saving throw of <paramref name="attribute"/>: <c>save</c> and <c>save.{attribute}</c>.</summary>
    public RollSite SaveSite(string attribute) =>
        new(RollKind.Save, new[] { RollSiteTargets.Save, $"{RollSiteTargets.Save}.{AttributeKey(attribute)}" });

    /// <summary>A check of <paramref name="attribute"/> on its own: <c>check</c> and <c>check.{attribute}</c>.</summary>
    public RollSite CheckSite(string attribute) =>
        new(RollKind.Check, new[] { RollSiteTargets.Check, $"{RollSiteTargets.Check}.{AttributeKey(attribute)}" });

    /// <summary>A check of the skill <paramref name="skill"/> (its key): <c>check</c>, <c>check.{its attribute}</c> and <c>check.skill.{key}</c>.</summary>
    public RollSite SkillSite(string skill)
    {
        var found = Rules?.Skills?.List.FirstOrDefault(s => s.Key.Equals(skill, StringComparison.OrdinalIgnoreCase));
        // An open subject (lore:scribing) is a skill of its own, on its family's attribute, targeted by its normalized key.
        var open = found == null ? Rules?.Skills?.OpenOf(skill) : null;
        var targets = new List<string> { RollSiteTargets.Check };
        if ((found?.Attribute ?? open?.Skill.Attribute) is { Length: > 0 } attribute) targets.Add($"{RollSiteTargets.Check}.{AttributeKey(attribute)}");
        targets.Add($"{RollSiteTargets.Check}.{RollSiteTargets.Skill}.{found?.Key ?? (open is { } o ? SkillRules.OpenKey(o.Skill, o.Subject) : skill)}");
        return new RollSite(RollKind.SkillCheck, targets);
    }

    // ---- What features add to a site ----

    /// <summary>The always-on part of what features add to <paramref name="site"/>: modifiers with no <c>optIn</c> whose target the site reads and whose
    /// <c>when</c> holds. Numbers are stacked once over all the site's targets together, as the system's modifier types say. Dice amounts (<c>1d4</c>,
    /// <c>-1d4</c>) are never folded into a number: they are listed, with their source, for the host to append to the roll's expression.</summary>
    private RollSiteBonus SiteBonus(IEnumerable<ActiveFeature> features, RollSite site, IReadOnlyDictionary<string, double> derived, Action<string>? warn)
    {
        var numbers = new List<(ActiveFeature Feature, FeatureModifier Modifier)>();
        var dice = new List<RollDice>();
        var edges = new List<RollEdgeSource>();
        foreach (var feature in features.Where(f => !f.OnKind))
        {
            foreach (var modifier in feature.Modifiers.Where(m => m.OptIn == null && site.Reads(m.Target)))
            {
                if (RollEdges.Parse(modifier.Amount) is { } edge)
                {
                    if (Amount(feature, "1", modifier.When, derived, warn) != null) edges.Add(new RollEdgeSource(feature.Name, edge, modifier.Target));
                }
                else if (!SheetModel.DiceAmount(modifier.Amount)) numbers.Add((feature, modifier));
                else if (Amount(feature, "1", modifier.When, derived, warn) != null) dice.Add(new RollDice(feature.Name, RollSiteTargets.SignedDice(modifier.Amount)));
            }
        }

        if (numbers.Count == 0 && dice.Count == 0 && edges.Count == 0) return RollSiteBonus.None;
        var working = new List<GrantedModifier>();
        var total = WithModifiers(0, ModifierAmounts(numbers, derived, warn), site.Kind.ToString(), working);
        var bonuses = working.Where(g => g.Counted).Select(g => new RollBonus(null, g.Feature.Name, g.Feature.Name, g.Amount, false)).ToList();
        return new RollSiteBonus(total, bonuses, dice) { Edges = edges };
    }

    /// <summary><see cref="SiteBonus(IEnumerable{ActiveFeature}, RollSite, IReadOnlyDictionary{string, double}, Action{string}?)"/> for the evaluation in
    /// progress: its features, the conditions that hold and its derived values, a bonus that cannot be worked out said once as the feature's warning.</summary>
    private RollSiteBonus SiteBonus(SheetEvaluation result, RollSite site)
    {
        result.SiteNumbers ??= DerivedNumbers(result);
        return SiteBonus(result.Features.Concat(result.Conditions.Select(c => c.Feature)).Concat(result.WornPenalties), site, result.SiteNumbers, name => WarnFeature(result, result.SiteWarned, name));
    }

    /// <summary>What the sheet's features and the conditions that hold add to <paramref name="site"/> that always counts: the number, who gave it, and
    /// the dice that wait for the roll. Opt-ins are never in it (<see cref="OptIns"/>).</summary>
    public RollSiteBonus Bonuses(IReadOnlyDictionary<string, object> sheet, RollSite site, ILinkedSheets? linked = null) =>
        Apart(sheet) is { } apart ? apart.Bonuses(sheet, site, linked)
            // The worn items' penalties are the rules' (a kind they do not apply to has no attribute rules to work the wearer's modifier out with, and no worn items).
            : SiteBonus(ActiveFeatures(sheet, linked).Concat(ConditionModifiers(sheet).Select(c => c.Feature)).Concat(Rules == null ? Array.Empty<ActiveFeature>() : WornPenaltyFeatures(sheet, TotalModifierOf(sheet))), site, DerivedNumbers(WorkedOutDerived(sheet)), null);

    /// <summary>Every always-on advantage and disadvantage that holds on <paramref name="sheet"/>, for any roll, so a page can say which rolls are affected before
    /// one is made. Tick boxes are not in it (<see cref="AllOptIns"/>).</summary>
    public IReadOnlyList<RollEdgeSource> AllEdges(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null)
    {
        if (Apart(sheet) is { } apart) return apart.AllEdges(sheet, linked);
        var found = ActiveFeatures(sheet, linked).Where(f => !f.OnKind).Concat(ConditionModifiers(sheet).Select(c => c.Feature))
            .SelectMany(f => f.Modifiers.Where(m => m.OptIn == null && RollEdges.Parse(m.Amount) != null && RollEdges.Reaches(system, m.Target)).Select(m => (Feature: f, Modifier: m)))
            .ToList();
        if (found.Count == 0) return Array.Empty<RollEdgeSource>();
        var derived = DerivedNumbers(WorkedOutDerived(sheet));
        return found.Where(x => Amount(x.Feature, "1", x.Modifier.When, derived, null) != null)
            .Select(x => new RollEdgeSource(x.Feature.Name, RollEdges.Parse(x.Modifier.Amount)!.Value, x.Modifier.Target)).ToList();
    }

    /// <summary>The advantages and disadvantages on this sheet's initiative roll: the ones written on the derived value <see cref="DiceConventions.InitiativeBonus"/> names.</summary>
    public IReadOnlyList<RollEdgeSource> InitiativeEdges(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null) =>
        system.Dice.InitiativeBonus is { } key ? AllEdges(sheet, linked).Where(e => e.Target == key || e.Target == system.Dice.InitiativeExtra).ToList() : Array.Empty<RollEdgeSource>();

    /// <summary>The tick boxes <paramref name="site"/> offers on <paramref name="sheet"/>: each opt-in modifier of the sheet's features whose target the
    /// site reads and whose <c>when</c> holds, with the id <see cref="OptInIds"/> gives it (the index counts every modifier of the source entry, across
    /// its rows and copies, so ids never clash and survive edits to anything else). The same records a named roll offers
    /// (<see cref="SheetRolls.OptIns"/>), a <c>spends</c> already checked against the sheet's pool.</summary>
    /// <param name="evaluated">An evaluation of <paramref name="sheet"/> the caller already holds; the action-dice boxes (<see cref="ActionSource.DamageDice"/>) read it instead of evaluating again.
    /// They are only worked out for a site that reads a <c>damage.entry.*</c> target, so a save or an attack never pays for an evaluation.</param>
    public IReadOnlyList<RollOptIn> OptIns(IReadOnlyDictionary<string, object> sheet, RollSite site, ILinkedSheets? linked = null, SheetEvaluation? evaluated = null) =>
        OptInsReaching(sheet, site.Reads, linked, site.Targets.Any(IsDamageEntryTarget), evaluated);

    private static bool IsDamageEntryTarget(string target) => target.StartsWith($"{RollSiteTargets.Damage}.{RollSiteTargets.Entry}.", StringComparison.Ordinal);

    /// <summary>Every tick box the sheet's features hold for any sheet-rules roll (the dice tray's "bonuses for the next roll"): the same records as
    /// <see cref="OptIns(IReadOnlyDictionary{string, object}, RollSite, ILinkedSheets)"/>, each with its <see cref="RollOptIn.Target"/>, for modifiers whose
    /// target is a name some roll reads.</summary>
    public IReadOnlyList<RollOptIn> AllOptIns(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null, SheetEvaluation? evaluated = null) =>
        OptInsReaching(sheet, target => RollSiteTargets.IsRollTarget(system, target), linked, true, evaluated);

    /// <param name="reaches">Whether a roll target (<c>check</c>, <c>damage.entry.dagger</c>) is one the roll in question reads.</param>
    /// <param name="actionDice">Whether to work out the action-dice boxes: false for a roll that reads no <c>damage.entry.*</c> target.</param>
    /// <remarks>Never inlined: a test finds the tick-box read by this frame on the stack (CheckServiceTests, a read that throws inside it), and a hot
    /// optimized build would otherwise fold it into its caller.</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IReadOnlyList<RollOptIn> OptInsReaching(IReadOnlyDictionary<string, object> sheet, Func<string, bool> reaches, ILinkedSheets? linked, bool actionDice, SheetEvaluation? evaluated)
    {
        if (Apart(sheet) is { } apart) return apart.OptInsReaching(sheet, reaches, linked, actionDice, evaluated);
        var offered = ModifierOptIns(sheet, reaches, linked);
        // An action source's extra dice (damageDice) are not modifiers of any feature: they come from the actions the sheet's evaluation works out. Only a system that declares them pays for it.
        if (actionDice && Rules != null && Rules.Actions.Any(a => a.DamageDice.Count > 0)) offered = offered.Concat(ActionDiceOptIns(sheet, reaches, linked, evaluated)).ToList();
        return offered;
    }

    /// <summary>The tick boxes of <see cref="ActionSource.DamageDice"/> that fit a roll reading <paramref name="reaches"/>: each is on the damage roll of its own entry (<c>damage.entry.{id}</c>), so only that Strike's damage reads it.</summary>
    private List<RollOptIn> ActionDiceOptIns(IReadOnlyDictionary<string, object> sheet, Func<string, bool> reaches, ILinkedSheets? linked, SheetEvaluation? evaluated)
    {
        var offered = new List<RollOptIn>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var offer in (evaluated ?? Evaluate(sheet, linked)).Actions.SelectMany(a => a.DamageDice))
        {
            if (!reaches(offer.Target) || !seen.Add(offer.Id)) continue;
            offered.Add(SheetRolls.Offer(sheet, new OptInModifier(offer.Id, offer.Label, offer.Amount, offer.Source, offer.Definition, null, offer.Target)));
        }

        return offered;
    }

    private List<RollOptIn> ModifierOptIns(IReadOnlyDictionary<string, object> sheet, Func<string, bool> reaches, ILinkedSheets? linked)
    {
        var offered = new List<RollOptIn>();
        var features = ActiveFeatures(sheet, linked).Where(f => !f.OnKind).ToList();
        var conditions = ConditionModifiers(sheet).Where(c => c.Modifier.OptIn != null && reaches(c.Modifier.Target)).ToList();
        if (conditions.Count == 0 && !features.Any(f => f.Modifiers.Any(m => m.OptIn != null && reaches(m.Target)))) return offered;

        var derived = DerivedNumbers(WorkedOutDerived(sheet));
        // The amount a tick box shows, or null when it is off (its when does not hold) or its formula cannot be worked out.
        string? TextOf(ActiveFeature feature, FeatureModifier modifier)
        {
            if (RollEdges.Parse(modifier.Amount) is { } edge) return Amount(feature, "1", modifier.When, derived, null) == null ? null : RollEdges.Word(edge);
            if (SheetModel.DiceAmount(modifier.Amount)) return Amount(feature, "1", modifier.When, derived, null) == null ? null : RollSiteTargets.SignedDice(modifier.Amount);
            return Amount(feature, modifier.Amount, modifier.When, derived, null) is { } amount ? (amount >= 0 ? "+" : string.Empty) + amount.ToString(CultureInfo.InvariantCulture) : null;
        }

        var perSource = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var feature in features)
        {
            foreach (var modifier in feature.Modifiers)
            {
                var index = perSource[feature.Source.Id] = perSource.GetValueOrDefault(feature.Source.Id) + 1;
                if (modifier.OptIn is not { } optIn || !reaches(modifier.Target)) continue;

                if (TextOf(feature, modifier) is not { } text) continue; // off, or an amount that cannot be worked out
                var label = string.IsNullOrWhiteSpace(optIn.Label) ? feature.Name : optIn.Label!;
                offered.Add(SheetRolls.Offer(sheet, new OptInModifier(OptInIds.Feature(feature.Source.Id, index - 1), label, text, feature.Name, optIn, null, modifier.Target)));
            }
        }

        // A condition's tick box: the id SheetModel gives it, and the condition it ends when the definition says ends (what rolling with it ticked removes).
        foreach (var condition in conditions)
        {
            if (TextOf(condition.Feature, condition.Modifier) is not { } text) continue;
            var optIn = condition.Modifier.OptIn!;
            var label = string.IsNullOrWhiteSpace(optIn.Label) ? condition.Feature.Name : optIn.Label!;
            offered.Add(SheetRolls.Offer(sheet, new OptInModifier(OptInIds.Condition(condition.Condition, condition.Index), label, text, condition.Feature.Name, optIn, condition.Condition, condition.Modifier.Target)));
        }

        return offered;
    }

    /// <summary>What features add to a check of each attribute on its own (<see cref="SheetEvaluation.CheckBonuses"/>): the attributes panel rolls the
    /// attribute's modifier and this. Skill checks and saves have theirs in <see cref="SkillScore.Bonus"/>.</summary>
    private void EvaluateChecks(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        if (Rules?.Skills == null || (result.Features.Count == 0 && result.Conditions.Count == 0)) return;
        foreach (var attribute in system.Attributes)
        {
            var site = SiteBonus(result, CheckSite(attribute.Key));
            if (site.Number == 0 && site.Bonuses.Count == 0) continue;
            result.CheckBonuses[attribute.Key] = site.Number;
            result.CheckSources[attribute.Key] = site.Bonuses;
        }
    }
}
