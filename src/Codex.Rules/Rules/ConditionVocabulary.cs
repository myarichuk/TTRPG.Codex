using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A book condition or spell effect a campaign condition may imply: its name, whether it is valued, its highest value (a number or a formula; null: none), and whether
/// an implication may set its value (<see cref="ValueAllowed"/>: not for exhaustion, whose level the sheet's own vitals rules keep).</summary>
public sealed record ImpliableCondition(string Name, bool Valued, string? Max, bool ValueAllowed = false);

/// <summary>
/// What a campaign condition may say, as one system gives it (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 5.2): exactly what <see cref="CampaignConditions.Check"/> accepts, so
/// the homebrew form offers it and the world builder's guide lists it. <see cref="FeatureGrantVocabulary"/> is not enough: it has no kind-side targets and is
/// null on a system whose sheet has no features. A system with neither <c>sheetRules</c> nor <c>sheetKinds</c> has no targets: its campaign conditions are text, endings and implies.
/// </summary>
public sealed class ConditionVocabulary
{
    private ConditionVocabulary(IReadOnlyList<GrantName> ruleTargets, IReadOnlyList<GrantName> kindTargets, IReadOnlyList<string> modifierTypes,
        IReadOnlyList<GrantName> decreaseMoments, IReadOnlyList<GrantName> endMoments, IReadOnlyList<ImpliableCondition> implied, IReadOnlyList<string> formulaNames)
    {
        RuleTargets = ruleTargets;
        KindTargets = kindTargets;
        ModifierTypes = modifierTypes;
        DecreaseMoments = decreaseMoments;
        EndMoments = endMoments;
        Implied = implied;
        FormulaNames = formulaNames;
    }

    /// <summary>The sheet-rules side's targets, with their labels: the armor class and hit points keys, derived values, Number fields, published ranked keys, and the roll targets
    /// (<c>attack</c>, <c>save</c>, <c>save.&lt;attribute&gt;</c>, <c>check</c>, <c>check.skill.&lt;key&gt;</c>, <c>damage</c>...). Without <c>sheetRules</c> only the targets the system's
    /// rolls read through <c>modifiers('x')</c>, which every roll can.</summary>
    public IReadOnlyList<GrantName> RuleTargets { get; }

    /// <summary>The sheet-kind side's targets, with their labels: <see cref="SheetConditions.KindTargets"/>, its <c>@groups</c> included. Empty without <c>sheetKinds</c>.</summary>
    public IReadOnlyList<GrantName> KindTargets { get; }

    /// <summary>Every target a modifier may name: <see cref="RuleTargets"/>, then the <see cref="KindTargets"/> they do not repeat.</summary>
    public IReadOnlyList<GrantName> Targets => RuleTargets.Concat(KindTargets.Where(k => RuleTargets.All(r => r.Key != k.Key))).ToList();

    /// <summary>The modifier types the system names (<c>modifierTypes</c>); a modifier without a type is untyped.</summary>
    public IReadOnlyList<string> ModifierTypes { get; }

    /// <summary>What a value's <c>decrease.on</c> may say: <c>turnEnd</c> and <c>turnStart</c>, then each rest and moment of the table.</summary>
    public IReadOnlyList<GrantName> DecreaseMoments { get; }

    /// <summary>What <c>ends.moment</c> may say: each rest and moment of the table (not a turn word, and not a moment only a script offers).</summary>
    public IReadOnlyList<GrantName> EndMoments { get; }

    /// <summary>The book conditions and spell effects a campaign condition may imply, each with whether it is valued and its maximum.</summary>
    public IReadOnlyList<ImpliableCondition> Implied { get; }

    /// <summary>What an amount's formula may read, besides <c>mod(attribute)</c> and the sheet's other numbers: the sheet-rules names, the sheet kinds' values and tracks,
    /// and <c>value</c>, the condition's own value (a valued condition's).</summary>
    public IReadOnlyList<string> FormulaNames { get; }

    /// <summary>The vocabulary of <paramref name="system"/>.</summary>
    public static ConditionVocabulary For(SystemDefinition system)
    {
        var rule = system.SheetRules is { } rules ? FeatureGrantVocabulary.ComputeTargets(system, rules) : new List<GrantName>();

        // Every roll builds a sheet model, and modifiers('x') is a formula function everywhere, so a roll's targets are offered on a system with no sheet rules or kinds too.
        foreach (var target in system.Rolls.SelectMany(r => RollTargets.Of(system, r)).OrderBy(t => t, StringComparer.Ordinal))
        {
            if (rule.All(r => r.Key != target)) rule.Add(new GrantName(target, target));
        }

        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in system.SheetKinds)
        {
            foreach (var value in kind.Values) labels.TryAdd(value.Key, string.IsNullOrWhiteSpace(value.Label) ? value.Key : value.Label);
            foreach (var track in kind.Tracks) labels.TryAdd(track.Key, string.IsNullOrWhiteSpace(track.Label) ? track.Key : track.Label);
        }

        var kinds = system.SheetKinds.Count == 0
            ? new List<GrantName>()
            : SheetConditions.KindTargets(system).Select(t => new GrantName(t, labels.GetValueOrDefault(t, t))).ToList();

        var moments = SystemMoments.ChangeMoments(system).Select(key => SystemMoments.Find(system, key)!).ToList();
        var tableMoments = moments.Select(m => new GrantName(m.Key, m.Label)).ToList();
        // Nothing ends a status at initiative: it is a moment a value may step down at, not one a condition ends at.
        var endMoments = moments.Where(m => m.Kind != MomentKind.Initiative).Select(m => new GrantName(m.Key, m.Label)).ToList();
        var turns = new[] { new GrantName("turnEnd", "turnEnd"), new GrantName("turnStart", "turnStart") };

        // The vitals rules own their condition names (dead, stable, concentrating, down): a campaign condition does not imply them. Exhaustion is the one that may be
        // implied, as a plain condition: its level is the sheet's.
        var vitals = CampaignConditions.VitalsNames(system).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exhaustion = system.Vitals?.Exhaustion?.Condition;
        var implied = system.Conditions.Concat(system.Effects)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !vitals.Contains(name) || string.Equals(name, exhaustion, StringComparison.OrdinalIgnoreCase))
            .Select(name =>
            {
                var valued = SheetConditions.EffectOf(system, name) is { Effect.Value: not null } found ? found.Effect.Value : null;
                var levelled = string.Equals(name, exhaustion, StringComparison.OrdinalIgnoreCase);
                return new ImpliableCondition(name, valued != null, valued?.Max, valued != null && !levelled);
            })
            .ToList();

        var formulaNames = (system.SheetRules is { } r ? FeatureGrantVocabulary.ComputeFormulaNames(system, r) : Enumerable.Empty<string>())
            .Concat(system.SheetKinds.SelectMany(k => k.Values.Select(v => v.Key).Concat(k.Tracks.Select(t => t.Key))))
            .Append(SheetConditions.ValueName)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new ConditionVocabulary(rule, kinds, system.ModifierTypes.Types.Keys.ToList(), turns.Concat(tableMoments).ToList(), endMoments, implied, formulaNames);
    }
}
