using System.Globalization;
using System.Text;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Components.Shared;

/// <summary>A sheet-rules roll as the host will make it: the expression with the bonuses' dice and numbers appended, the label saying which came from
/// dice or a tick (<c>Stealth check (+1d6 Lucky charm)</c>), and the ticked opt-ins that counted (<see cref="Applied"/>: they are paid for and unticked).</summary>
public sealed record BuiltRoll(string Expression, string Label, IReadOnlyList<RollOptIn> Applied)
{
    /// <summary>What the label says in brackets, for readers in other languages (<see cref="RollLogEntry.Why"/>).</summary>
    public IReadOnlyList<EventMessage> Why { get; init; } = Array.Empty<EventMessage>();
}

/// <summary>
/// The sheet's "bonuses for the next roll" (docs/ROLL_BONUSES_DESIGN.md): which opt-ins the player ticked, and how a roll that reads a
/// <see cref="RollSite"/> takes them. A ticked one applies to the next roll it fits and is then unticked; one that does not fit stays ticked.
/// One of these lives beside each sheet's dice tray and each table card, so the hosts build rolls the same way.
/// </summary>
public sealed class RollBonusTray
{
    private readonly HashSet<string> _ticked = new(StringComparer.Ordinal);

    /// <summary>The ids ticked now.</summary>
    public IReadOnlyCollection<string> Ticked => _ticked;

    public bool IsTicked(string id) => _ticked.Contains(id);

    public void Set(string id, bool on)
    {
        if (on) _ticked.Add(id);
        else _ticked.Remove(id);
    }

    /// <summary>Leaves ticked only what is still on offer and can be paid (a feature that went away, a pool that ran dry, a <c>when</c> that stopped holding).</summary>
    public void Keep(IEnumerable<RollOptIn> offered) => _ticked.IntersectWith(offered.Where(o => o.CanPay).Select(o => o.Id));

    /// <summary>The kind of roll an action's dice are: damage, but not for healing, which the engine's damage targets do not reach either.
    /// Null means the roll reads no site.</summary>
    public static RollKind? DamageKind(SheetAction action) => action.Heals ? null : RollKind.Damage;

    /// <summary>Whether a tick box fits a roll a table card makes: the card rolls attacks and damage only.</summary>
    public static bool FitsCard(RollOptIn optIn) =>
        optIn.Target is { } target && (target == RollSiteTargets.Attack || target == RollSiteTargets.Damage
            || target.StartsWith(RollSiteTargets.Attack + ".", StringComparison.Ordinal) || target.StartsWith(RollSiteTargets.Damage + ".", StringComparison.Ordinal));

    /// <summary>Takes a roll's base expression and label and adds what the sheet's features give the roll at <paramref name="site"/>: the always-on dice,
    /// and the ticked opt-ins that fit (dice or numbers, as each says). <paramref name="addNumber"/> adds the always-on numbers too, for a roll whose
    /// own bonus does not hold them already (the sheet's spell attack). <paramref name="mode"/> is what the roller chose for a roll of the check die, which the
    /// sheet's advantages and disadvantages then join; null for a roll that is not one (damage), which they never touch. Nothing changes without an engine, a sheet or a site.</summary>
    public BuiltRoll Build(SheetRuleEngine? engine, IReadOnlyDictionary<string, object>? sheet, RollSite? site, string expression, string label, bool addNumber = false, ILinkedSheets? linked = null, RollBonusNames? names = null, RollMode? mode = null)
    {
        names ??= RollBonusNames.English;
        RollEdge? chosen = mode switch { RollMode.Advantage => RollEdge.Advantage, RollMode.Disadvantage => RollEdge.Disadvantage, _ => null };
        if (engine == null || sheet == null || site == null) return new BuiltRoll(RollEdges.Apply(expression, chosen), label, Array.Empty<RollOptIn>());

        var always = engine.Bonuses(sheet, site, linked);
        var text = new StringBuilder(expression);
        var parts = new List<string>();
        var said = new List<EventMessage>(); // the same parts, as messages
        if (addNumber && always.Number != 0)
        {
            text.Append(Signed(always.Number));
            parts.AddRange(always.Bonuses.Select(b => $"{Signed(b.Amount)} {names.Source(b.Source)}"));
            said.AddRange(always.Bonuses.Select(b => EventMessage.Of("Roll.Why.Part", Signed(b.Amount), EventTerm.Source(b.Source))));
        }

        foreach (var dice in always.Dice)
        {
            text.Append(dice.Dice);
            var shown = DiceExpressionParser.Say(dice.Dice, null);
            parts.Add($"{shown} {names.Source(dice.Source)}");
            said.Add(EventMessage.Of("Roll.Why.Part", shown, EventTerm.Source(dice.Source)));
        }

        var applied = _ticked.Count == 0
            ? new List<RollOptIn>()
            : engine.OptIns(sheet, site, linked).Where(o => _ticked.Contains(o.Id) && o.CanPay).ToList();
        var edges = mode is null or RollMode.Plain ? new List<(string Source, RollEdge Edge)>() : always.Edges.Select(e => (names.Source(e.Source), e.Edge)).ToList();
        List<(EventMessage Source, RollEdge Edge)> saidEdges = mode is null or RollMode.Plain ? new() : always.Edges.Select(e => (EventMessage.Of("Roll.Why.Source", EventTerm.Source(e.Source)), e.Edge)).ToList();
        foreach (var optIn in applied)
        {
            if (RollEdges.Parse(optIn.Amount) is { } edge)
            {
                if (mode is null or RollMode.Plain) continue;
                edges.Add((names.Label(optIn.Label, optIn.Source), edge));
                saidEdges.Add((EventMessage.Of("Roll.Why.Source", EventTerm.Bonus(optIn.Label, optIn.Source)), edge));
                continue;
            }

            text.Append(optIn.Amount);
            var ticked = DiceExpressionParser.Say(optIn.Amount, null);
            parts.Add($"{ticked} {names.Label(optIn.Label, optIn.Source)}");
            said.Add(EventMessage.Of("Roll.Why.Part", ticked, EventTerm.Bonus(optIn.Label, optIn.Source)));
        }

        var why = new List<string>();
        if (parts.Count > 0) why.Add(string.Join(", ", parts));
        if (edges.Count > 0)
        {
            // The roller's own choice is named only beside others, where it says why they cancel or agree.
            if (chosen is { } own)
            {
                edges.Add((names.Chosen, own));
                saidEdges.Add((EventMessage.Of("Roll.Why.Chosen"), own));
            }

            why.Add(RollEdges.Why(edges, names.Edge));
        }

        var net = edges.Count > 0 ? RollEdges.Net(edges.Select(e => e.Edge)) : chosen;
        return new BuiltRoll(RollEdges.Apply(text.ToString(), net), why.Count == 0 ? label : $"{label} ({string.Join("; ", why)})", applied)
        {
            Why = (said.Count == 0 ? Enumerable.Empty<EventMessage>() : new[] { EventMessage.Of("Roll.Why.Parts").With(said) })
                .Concat(saidEdges.GroupBy(e => e.Edge).OrderBy(g => g.Key).Select(g => EventMessage.Of("Roll.Why." + g.Key).With(g.Select(e => e.Source).DistinctBy(m => m.Kinds.FirstOrDefault() ?? m.Key)))).ToList()
        };
    }

    /// <summary>Pays what the applied opt-ins spend, one after the other, through the host's own spend (the sheet's, or the live table's command).
    /// Returns false at the first refusal: the roll is not made and nothing more is spent. After a roll that was made, call <see cref="Used"/>.</summary>
    public static async Task<bool> PayAsync(IEnumerable<RollOptIn> applied, Func<(string Key, int Delta, string Label), Task<bool>> spend, RollBonusNames? names = null)
    {
        names ??= RollBonusNames.English;
        foreach (var optIn in applied)
        {
            if (optIn.Spends is not { } cost) continue;
            if (!await spend((cost.Key, -(int)Math.Round(cost.Amount), names.Label(optIn.Label, optIn.Source)))) return false;
        }

        return true;
    }

    /// <summary>Unticks the opt-ins a roll took.</summary>
    public void Used(IEnumerable<RollOptIn> applied)
    {
        foreach (var optIn in applied) _ticked.Remove(optIn.Id);
    }

    private static string Signed(int number) => (number >= 0 ? "+" : string.Empty) + number.ToString(CultureInfo.InvariantCulture);

    private static string Signed(double number) => (number >= 0 ? "+" : string.Empty) + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The roll site a request asks for, on <paramref name="engine"/>: its action's attack or damage, the sheet's own spell attack, a save, a
    /// check or a skill check. Null for a roll that reads none (a plain dice roll).</summary>
    public static RollSite? SiteOf(SheetRuleEngine? engine, RollKind? kind, string? key, SheetAction? action)
    {
        if (engine == null || kind == null) return null;
        return kind switch
        {
            RollKind.WeaponAttack or RollKind.SpellAttack when action != null => engine.AttackSite(action),
            RollKind.SpellAttack => engine.SpellAttackSite(),
            RollKind.WeaponAttack => engine.PrintedAttackSite(),
            RollKind.Damage when action != null => engine.DamageSite(action),
            RollKind.Save when key != null => engine.SaveSite(key),
            RollKind.Check when key != null => engine.CheckSite(key),
            RollKind.SkillCheck when key != null => engine.SkillSite(key),
            _ => null
        };
    }

    /// <summary>The resource key (and its one argument, when it takes one) that says which rolls a tick box on <paramref name="target"/> fits:
    /// <c>attack.weapon.ranged</c> is <c>Actor.Bonus.On.AttackWeaponRanged</c>; <c>check.skill.stealth</c> is <c>Actor.Bonus.On.CheckSkill</c> with
    /// <c>stealth</c>.</summary>
    public static (string Key, string? Argument) AppliesTo(string target)
    {
        const string prefix = "Actor.Bonus.On.";
        var parts = target.Split('.');
        if (parts.Length >= 3 && parts[1] == RollSiteTargets.Entry && parts[0] is RollSiteTargets.Attack or RollSiteTargets.Damage)
        {
            return (prefix + Pascal(parts[0]) + "Entry", string.Join('.', parts[2..]));
        }

        if (parts.Length >= 3 && parts[0] == RollSiteTargets.Check && parts[1] == RollSiteTargets.Skill) return (prefix + "CheckSkill", string.Join('.', parts[2..]));
        if (parts.Length == 2 && parts[0] is RollSiteTargets.Save or RollSiteTargets.Check && parts[1] is not (RollSiteTargets.Weapon or RollSiteTargets.Spell)) return (prefix + Pascal(parts[0]) + "Of", parts[1]);
        return (prefix + string.Concat(parts.Select(Pascal)), null);
    }

    /// <summary><see cref="AppliesTo"/> in words: "on ranged weapon attack rolls", "on Dexterity saving throws", "on initiative".</summary>
    /// <param name="entryName">Names a Library entry (the id of <c>attack.entry.{id}</c>); the id itself when it cannot.</param>
    public static string AppliesText(Localizer l, SystemDefinition? definition, string target, Func<string, string?>? entryName = null)
    {
        if (target.Length > 0 && (target == definition?.Dice.InitiativeBonus || target == definition?.Dice.InitiativeExtra)) return l["Actor.Bonus.On.Initiative"];
        var (key, argument) = AppliesTo(target);
        if (argument == null) return l[key];
        var name = key switch
        {
            "Actor.Bonus.On.SaveOf" => definition?.Attributes.FirstOrDefault(a => a.Key.Equals(argument, StringComparison.OrdinalIgnoreCase))?.SaveLabel,
            "Actor.Bonus.On.CheckOf" => definition?.Attributes.FirstOrDefault(a => a.Key.Equals(argument, StringComparison.OrdinalIgnoreCase))?.Label,
            "Actor.Bonus.On.CheckSkill" => definition?.SheetRules?.Skills?.List.FirstOrDefault(s => s.Key.Equals(argument, StringComparison.OrdinalIgnoreCase))?.Label,
            _ => entryName?.Invoke(argument)
        };
        return l[key, string.IsNullOrWhiteSpace(name) ? argument : name];
    }

    private static string Pascal(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}
