using System.Globalization;
using System.Text;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>A feature's typed contribution to a number: <c>{ target, amount, type, when, optIn }</c>. With <see cref="OptIn"/> it is a tick box:
/// it counts only in a roll whose player ticked it, never on the sheet.</summary>
public sealed record FeatureModifier(string Target, string Amount, string? Type, string? When, OptInDefinition? OptIn = null);

/// <summary>Entries a feature puts on a list from <see cref="Level"/> on (always, when null). On a ranked list (skills, saving throws; see
/// <see cref="SkillRules.Ranks"/>) it puts the entries at <see cref="Rank"/> (a rank key or number; none means the first rank), or raises
/// them <see cref="Raise"/> ranks (<c>raise: 1</c>; <see cref="Rank"/> and <see cref="Raise"/> exclude each other), or, with a
/// <see cref="Choice"/>, leaves the entries to the player.</summary>
public sealed record FeatureAdd(string To, IReadOnlyList<string> Entries, int? Level, string? Rank = null, int Raise = 0, FeatureChoice? Choice = null,
    FeatureUses? Free = null, bool AtWill = false)
{
    /// <summary>The spells added can be cast without a slot: <see cref="Free"/> uses of each (their own counter), or <see cref="AtWill"/>.</summary>
    public bool IsFreeCasting => Free != null || AtWill;

    /// <summary>A choice with no list to put anything on and nothing to pick from but its own <c>from</c>: its picks are values (the spell list a Magic
    /// Initiate takes), stored like any choice, canonical words (a class's name as the entries write it), and read by
    /// <see cref="RuleCondition.ContainsChoice"/> and <see cref="RuleCondition.EqualsChoice"/>.</summary>
    public bool IsValueChoice => Choice != null && To.Length == 0 && Choice.FromList == null;

    /// <summary>A choice with no <c>to</c> and a <c>fromList</c>: it picks among the entries the sheet already holds on that list and puts none anywhere. The
    /// picks only carry what the item says of them (<c>free</c>), so the player can still take the spell off the list, and the pick goes stale.</summary>
    public bool IsMarkOnly => Choice != null && To.Length == 0 && Choice.FromList != null;
}

/// <summary>A choice a feature leaves to the player: <c>{ to, choice, choose, from, minRank, maxRank, rank | raise }</c>.
/// <see cref="Id"/> names it within its entry (<see cref="IdGiven"/>: the data said so; else it is the row's slug and level);
/// <see cref="Choose"/> is how many keys; <see cref="From"/> the keys it offers (null: any), narrowed by <see cref="Filter"/> (a key's own
/// field, such as its attribute, against the values listed); <see cref="MinRank"/> and <see cref="MaxRank"/> the ranks (key or number) a
/// key must already hold to be offered. <see cref="Made"/>: another entry has made it (<see cref="FeatureSource.FixedChoices"/>), so nothing is asked. Where its picks are stored: see <see cref="SheetRuleEngine.ChoiceKey"/>.</summary>
public sealed record FeatureChoice(string Id, bool IdGiven, int Choose, IReadOnlyList<string>? From, IReadOnlyDictionary<string, IReadOnlyList<string>>? Filter,
    string? MinRank, string? MaxRank, IReadOnlyList<RuleCondition>? Where = null, string? FromList = null, bool Made = false);

/// <summary>One refill rule of a feature's counter as its data states it: <c>{ on, amount, when }</c>. <see cref="On"/> is a rest's
/// name or a moment (<see cref="FeatureRecovery.Initiative"/>, <see cref="FeatureRecovery.Dawn"/>, <see cref="FeatureRecovery.Manual"/>);
/// <see cref="Amount"/> is <c>all</c>, a number, a formula or dice; <see cref="When"/> is <c>empty</c>, a formula about the
/// character, or null.</summary>
public sealed record FeatureRecover(string On, string Amount, string? When);

/// <summary>What a feature spends from a pool: the pool's <see cref="Key"/> (a feature counter's <c>key</c>, or a pool's own
/// sheet key) and the <see cref="Amount"/> (a number, a formula, or <c>ask</c>: the player chooses each time).</summary>
public sealed record FeatureSpend(string Key, string Amount)
{
    /// <summary>The amount is the player's to choose each time.</summary>
    public bool Ask => string.Equals(Amount, FeatureRecovery.AskAmount, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A feature's counter of uses as its data states it. <see cref="Recovers"/> are the <c>recovers</c> rules;
/// <see cref="RecoversOn"/> is the shorthand for a full refill on each rest named. <see cref="GmRegain"/>: <c>regain: gm</c>.</summary>
public sealed record FeatureUses(string? Key, string Max, IReadOnlyList<string> RecoversOn, IReadOnlyList<FeatureRecover>? Recovers = null, bool GmRegain = false,
    string? Label = null, FeatureHealing? Heals = null)
{
    /// <summary>Every refill rule: <see cref="RecoversOn"/> as full refills, then <see cref="Recovers"/>.</summary>
    public IReadOnlyList<FeatureRecover> AllRecovers =>
        RecoversOn.Select(on => new FeatureRecover(on, FeatureRecovery.AllAmount, null)).Concat(Recovers ?? Array.Empty<FeatureRecover>()).ToList();
}

/// <summary>A feature the sheet has now: a row of a class, subclass or species entry at or below the sheet's level, or a
/// picked entry that is one. <see cref="View"/> is the sheet as that feature's class sees it (its own class level). <see cref="Copy"/>
/// is which copy of a repeatable pick this is (1 for the first): a choice of the second copy of a feat is stored apart.
/// <see cref="OnKind"/> is true for a feature that comes from a sheet kind's own sources (<c>sheetKinds[].features</c>): its modifiers go
/// to the kind's <see cref="SheetModel"/>, never to <c>sheetRules</c>' targets. <see cref="Link"/> is the key of the link a feature reached the sheet through
/// (a crew's upgrade, for each member): <see cref="Source"/> is then an entry of the linked sheet's list.</summary>
public sealed record ActiveFeature(string Name, string? Description, ContentEntry Source, int? Level, IReadOnlyDictionary<string, object> View, string? LevelKey,
    IReadOnlyList<FeatureModifier> Modifiers, IReadOnlyList<FeatureAdd> Adds, FeatureUses? Uses, FeatureSpend? Spends = null, int Copy = 1,
    string? Scope = null, string? ChosenBy = null, bool OnKind = false, string? Link = null)
{
    public bool Grants => Modifiers.Count > 0 || Adds.Count > 0 || Uses != null || Spends != null || Imposes != null;

    /// <summary>What a use puts on its targets (<c>imposes</c>); null for nothing. A feature with neither uses nor a cost is then used at will.</summary>
    public FeatureImposes? Imposes { get; init; }

    /// <summary>What a use costs of a turn (<c>takes</c>, one of <see cref="SheetRules.ActionCosts"/>); null when the feature does not say.</summary>
    public string? Takes { get; init; }

    /// <summary>The feature's own script (<c>script</c>, <see cref="AbilityScripts"/>); null for none.</summary>
    public string? Script { get; init; }

    /// <summary>The id a choice of this feature's own has on the sheet, under the row choices it came through: a feature picked as the row
    /// <c>lineage</c> that has a choice <c>skill</c> stores it as <c>lineage__skill</c>, so ids of different rows never clash.</summary>
    public string ScopedChoiceId(string id) => Scope == null ? id : Scope + "__" + id;
}

/// <summary>One option of a row choice: a row's name as written in the entry's own language (what the sheet stores) and its text.</summary>
public sealed record RowOption(string Name, string? Description);

/// <summary>A row choice as the sheet stands (see <see cref="FeatureSource.Choose"/> and a feature row's <c>options</c>): <see cref="Owner"/> is the
/// feature that offers it (a synthetic one named by the choice, for a pick among an entry's rows), <see cref="Valid"/> the options picked that
/// still exist, <see cref="Stale"/> the stored names that are no option now.</summary>
public sealed record RowChoiceInstance(string Key, RowChoose Choose, string Label, string Source, ActiveFeature Owner, IReadOnlyList<RowOption> Options,
    IReadOnlyList<RowOption> Valid, IReadOnlyList<string> Stale);

/// <summary>What a collection of the sheet's features found besides the features: the row choices, and the rows that offer options without a
/// usable <c>choose</c>.</summary>
public sealed class FeatureCollection
{
    public List<RowChoiceInstance> Choices { get; } = new();
    public List<string> Broken { get; } = new();
}

/// <summary>One feature's contribution that reached a target, for the sheet's working.</summary>
public sealed record GrantedModifier(string Target, ActiveFeature Feature, string Type, int Amount, bool Counted);

/// <summary>What a use of a feature heals its own character (<c>heals: { sides: 10, plus: classLevel }</c>): <see cref="Count"/> dice of <see cref="Sides"/> and
/// <see cref="Plus"/>, each a number or a formula about the character. Without sides it is the plain number. <see cref="Temporary"/>: it gives temporary hit
/// points instead (<c>temporary: true</c>, a Druid's Wild Shape). <see cref="AtZero"/>: it is for the moment the character is at 0 hit points, and only
/// then (<c>atZero: true</c>, an Orc's Relentless Endurance); without it a character at 0 cannot use it.</summary>
public sealed record FeatureHealing(string Count, string? Sides, string Plus, bool Temporary = false, bool AtZero = false);

/// <summary>A feature's counter on this sheet: its keys, its worked-out maximum and the rests that refill it
/// (<see cref="RecoversOn"/>: the rests among <see cref="Recovers"/>, never a moment such as initiative). <see cref="Recovers"/>
/// are all its refill rules with amounts worked out. <see cref="GmRegain"/>: only the GM adds a use back by hand.
/// <see cref="LegacyKeys"/> are the keys earlier versions of the data gave the counter, whose value is carried over once.</summary>
public sealed record FeatureCounter(ActiveFeature Feature, string Key, string MaxKey, int Max, IReadOnlyList<string> RecoversOn,
    IReadOnlyList<RecoverRule>? Recovers = null, bool GmRegain = false, IReadOnlyList<string>? LegacyKeys = null)
{
    /// <summary>What one use heals, worked out (<c>1d10+3</c>, or a plain number); null for a feature that heals nothing by itself.</summary>
    public string? Heals { get; init; }

    /// <summary>What a use puts on its targets; null for nothing.</summary>
    public ImposedOnUse? Imposes { get; init; }

    /// <summary>What a use gives are temporary hit points (<see cref="FeatureHealing.Temporary"/>).</summary>
    public bool HealsTemporary => Feature.Uses?.Heals?.Temporary == true;

    /// <summary>The use is for a character at 0 hit points (<see cref="FeatureHealing.AtZero"/>).</summary>
    public bool HealsAtZero => Feature.Uses?.Heals?.AtZero == true;

    /// <summary>Whether a use heals and this is not the moment for it: at 0 hit points, or above 0 for one that is only for 0.</summary>
    public bool HealsNotNow(bool atZero) => Heals != null && atZero != HealsAtZero;

    /// <summary>The counter's name on the sheet, the Table and the log: the feature's <c>uses.label</c> (a shared pool is named by what it is, not
    /// by the row that carries it), else the feature's name.</summary>
    public string Label => string.IsNullOrWhiteSpace(Feature.Uses?.Label) ? Feature.Name : Feature.Uses!.Label!;

    /// <summary>Whether this viewer may press Regain: everyone who may use the counter, unless <c>regain: gm</c>.</summary>
    public bool CanRegain(bool isDm) => isDm || !GmRegain;
}

/// <summary>A spell a feature lets the character cast without a slot (<c>adds[].free</c>): <see cref="Counter"/> holds its uses, null for a spell cast at will.
/// It is one more way to pay for the spell's action (<see cref="SheetAction.Costs"/>).</summary>
public sealed record FreeCasting(ActiveFeature Feature, string SpellId, FeatureCounter? Counter);

/// <summary>A feature that spends from a pool: the <see cref="Cost"/> of one press, and whether the player chooses
/// the amount (<see cref="Ask"/>: <c>Cost.Amount</c> is then the least, 1).</summary>
public sealed record FeatureSpender(ActiveFeature Feature, ActionCost Cost, bool Ask)
{
    /// <summary>What a use puts on its targets; null for nothing. With a cost of nothing, the feature is used at will for this.</summary>
    public ImposedOnUse? Imposes { get; init; }
}

/// <summary>A refill rule on the sheet, with its amount worked out: <see cref="Amount"/> is <c>all</c>, a number or dice
/// (<c>1d6+1</c>); <see cref="WhenEmpty"/>: only when nothing is left.</summary>
public sealed record RecoverRule(string On, string Amount, bool WhenEmpty);

/// <summary>What a refill did to one pool: the value it ends at, what was regained, and the dice rolled for it (null: none).</summary>
public sealed record RecoverOutcome(int Value, int Regained, IReadOnlyList<(string Dice, int Total)> Rolls);

/// <summary>
/// The refill rules of a feature's counter. A sheet records them in the counter's <c>_Rest</c> key as
/// <c>Short Rest=1|Long Rest|initiative=1d4!empty</c>: items split by <c>|</c>, <c>on</c> then <c>=amount</c> (a bare name
/// means all), and a trailing <c>!empty</c> for "only when none is left". The table reads them without evaluating the sheet,
/// so formulas are worked out when the sheet is evaluated and only numbers and dice are stored.
/// </summary>
public static class FeatureRecovery
{
    public const string AllAmount = "all";
    public const string AskAmount = "ask";
    public const string EmptyWhen = "empty";
    public const string Initiative = "initiative";
    public const string Dawn = "dawn";
    public const string Manual = "manual";

    private static readonly System.Text.RegularExpressions.Regex DiceShape = new(@"^\s*\d*d\d+\s*([+-]\s*\d+)?\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Whether <paramref name="amount"/> is dice (<c>1d6+1</c>, <c>d4</c>) rather than a formula.</summary>
    public static bool IsDice(string amount) => DiceShape.IsMatch(amount);

    /// <summary>The rules as the sheet stores them; empty text for no rules.</summary>
    public static string Encode(IEnumerable<RecoverRule> rules) =>
        string.Join("|", rules.Select(r => r.Amount == AllAmount && !r.WhenEmpty ? r.On : $"{r.On}={r.Amount}{(r.WhenEmpty ? "!" + EmptyWhen : string.Empty)}"));

    /// <summary>The rules a sheet records for the counter <paramref name="key"/> (see <see cref="Encode"/>).</summary>
    public static IReadOnlyList<RecoverRule> Decode(IReadOnlyDictionary<string, object> sheet, string key)
    {
        var rules = new List<RecoverRule>();
        foreach (var item in (YamlValues.GetString(sheet, key + SheetRuleEngine.UsesRestSuffix) ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var text = item;
            var whenEmpty = text.EndsWith("!" + EmptyWhen, StringComparison.OrdinalIgnoreCase);
            if (whenEmpty) text = text[..^(EmptyWhen.Length + 1)];
            var split = text.IndexOf('=');
            var on = (split < 0 ? text : text[..split]).Trim();
            var amount = split < 0 ? AllAmount : text[(split + 1)..].Trim();
            if (on.Length > 0) rules.Add(new RecoverRule(on, amount.Length == 0 ? AllAmount : amount, whenEmpty));
        }

        return rules;
    }

    /// <summary>The rules of the counter that name <paramref name="moment"/> (a rest, or initiative, dawn).</summary>
    public static IReadOnlyList<RecoverRule> For(IReadOnlyDictionary<string, object> sheet, string key, string moment) =>
        Decode(sheet, key).Where(r => string.Equals(r.On, moment, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Applies the rules in order to a pool holding <paramref name="current"/> of <paramref name="max"/>: <c>all</c>
    /// fills it, a number adds that many, dice are rolled by <paramref name="roll"/>; a rule marked empty applies only when
    /// nothing is left at that point. Never above the maximum.</summary>
    public static RecoverOutcome Apply(IEnumerable<RecoverRule> rules, int current, int max, Func<string, int> roll)
    {
        var value = Math.Clamp(current, 0, Math.Max(max, 0));
        var rolls = new List<(string, int)>();
        foreach (var rule in rules)
        {
            if (rule.WhenEmpty && value > 0) continue;
            var gained = rule.Amount.Equals(AllAmount, StringComparison.OrdinalIgnoreCase) ? max - value
                : int.TryParse(rule.Amount, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number
                : IsDice(rule.Amount) ? RollOnce(rule.Amount, roll, rolls)
                : 0;
            value = Math.Clamp(value + Math.Max(gained, 0), 0, Math.Max(max, 0));
        }

        return new RecoverOutcome(value, value - Math.Clamp(current, 0, Math.Max(max, 0)), rolls);
    }

    private static int RollOnce(string dice, Func<string, int> roll, List<(string, int)> rolls)
    {
        var clean = dice.Replace(" ", string.Empty);
        var total = roll(clean);
        rolls.Add((clean, total));
        return total;
    }
}

public sealed partial class SheetRuleEngine
{
    /// <summary>Sheet keys that remember what features put on the sheet, so it can be taken off again:
    /// <c>granted__darkvision</c> (how much was added to the field) and <c>granted__grantedSpells</c> (the entries added).</summary>
    public const string GrantedPrefix = "granted__";

    /// <summary>A feature counter's keys: <c>uses_{id}</c> (left), <c>uses_{id}_Max</c>, and <c>uses_{id}_Rest</c>, its refill
    /// rules (see <see cref="FeatureRecovery"/>), and <c>uses_{id}_Label</c>, its name, which the table reads without evaluating the sheet.</summary>
    public const string UsesPrefix = "uses_";
    public const string UsesMaxSuffix = "_Max";
    public const string UsesRestSuffix = "_Rest";

    /// <summary><c>uses_{id}_Label</c>: the counter's name (its owning feature's), for the table's log, which reads no features.</summary>
    public const string UsesLabelSuffix = "_Label";

    /// <summary>Whether a sheet key is a feature counter's current value.</summary>
    public static bool IsUsesKey(string key) =>
        key.StartsWith(UsesPrefix, StringComparison.Ordinal) && !key.EndsWith(UsesMaxSuffix, StringComparison.Ordinal)
        && !key.EndsWith(UsesRestSuffix, StringComparison.Ordinal) && !key.EndsWith(UsesLabelSuffix, StringComparison.Ordinal);

    /// <summary>The name a counter goes by in the log: the label the sheet recorded, else its key made readable.</summary>
    public static string UsesLabel(IReadOnlyDictionary<string, object> sheet, string key) =>
        YamlValues.GetString(sheet, key + UsesLabelSuffix) is { Length: > 0 } label ? label : key[UsesPrefix.Length..].Replace('_', ' ');

    /// <summary>The rests that refill the feature counter <paramref name="key"/>, as the sheet records them (<paramref name="system"/> says
    /// which of the names are moments rather than rests).</summary>
    public static IReadOnlyList<string> UsesRests(SystemDefinition? system, IReadOnlyDictionary<string, object> sheet, string key) =>
        FeatureRecovery.Decode(sheet, key).Select(r => r.On).Where(on => SystemMoments.IsRest(system, on)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The features the sheet has now, in the order the system lists their sources.</summary>
    public IReadOnlyList<ActiveFeature> ActiveFeatures(IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null) => CollectFeatures(sheet, null, linked);

    /// <summary>The features the sheet has now, and in <paramref name="collected"/> the row choices behind them. Only the rows a choice picked
    /// are features; the sheet's own stored picks decide, so this is the one place that selection is made.</summary>
    internal IReadOnlyList<ActiveFeature> CollectFeatures(IReadOnlyDictionary<string, object> sheet, FeatureCollection? collected, ILinkedSheets? linked = null)
    {
        if (Apart(sheet) is { } apart) return apart.CollectFeatures(sheet, collected, linked);
        var found = new List<ActiveFeature>();
        var copies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // across every list: a feat in two lists is copy 1 and copy 2
        if (Rules is { Features.Count: > 0 } rules) CollectRuleFeatures(rules, sheet, collected, found, copies);
        // What equipped items and their runes add (docs/ITEM_RUNES_DESIGN.md), as features of their own so they stack with every other modifier.
        // Only a system that names a rune type opts in; other systems' items keep the way they already work.
        if (Rules?.Inventory is { RuneType: not null }) found.AddRange(InventoryFeatures(sheet, ClassViews(sheet, new List<ClassLevel>())[0]));
        // A sheet kind's own sources come after sheetRules': the same selection, over the kind's lists.
        found.AddRange(KindFeatures(system, resolver, sheet, collected, copies, linked));
        // An ability whose script is being tried, on a character who does not have it.
        if (resolver is AbilityTrial trial && !found.Any(trial.Is))
            found.Add(Feature(trial.Name, null, trial.Entry, null, ClassViews(sheet, new List<ClassLevel>())[0], null, trial.Row));
        if (Rules is { Grants.Count: > 0 } granting)
        {
            for (var i = 0; i < found.Count; i++) found[i] = WithGrants(found[i], granting.Grants, sheet);
        }

        return found;
    }

    /// <summary>Whether a grant is this feature's, with the pick it asks for made (read from the sheet as stored: the choices are worked out after the features).</summary>
    private static bool Gives(FeatureGrant grant, ActiveFeature feature, IReadOnlyDictionary<string, object> sheet) =>
        IsNamedFeature(feature, grant.Feature, grant.Source)
        && (grant.WhenChoice is not { } gate || RawList(sheet, ChoiceKey(feature.Source.Id, feature.Copy, gate.Choice)).Contains(gate.Is, StringComparer.OrdinalIgnoreCase));

    /// <summary>The feature with what <see cref="SheetRules.Grants"/> gives it. A modifier on a value of the sheet's kind is left out: <see cref="KindGrants"/> hands it to the kind's model.</summary>
    private ActiveFeature WithGrants(ActiveFeature feature, IReadOnlyList<FeatureGrant> grants, IReadOnlyDictionary<string, object> sheet)
    {
        foreach (var grant in grants.Where(g => Gives(g, feature, sheet)))
        {
            feature = feature with
            {
                Modifiers = feature.Modifiers.Concat(grant.Modifiers.Where(m => KindOf(m.Target) != TargetKind.Unknown)
                    .Select(m => new FeatureModifier(m.Target, m.Amount, m.Type, m.When, m.OptIn))).ToList(),
                Adds = feature.Adds.Concat(grant.Adds.Select(a => new FeatureAdd(a.To, a.Entries, a.Level, a.Rank, Choice: a.Choice == null ? null
                    : new FeatureChoice(a.Choice, true, a.Choose, a.From.Count == 0 ? null : a.From, null, null, null, a.Where.Count == 0 ? null : a.Where)))).ToList()
            };
        }

        return feature;
    }

    /// <summary>The granted modifiers (<see cref="SheetRules.Grants"/>) that aim at a value of the sheet's kind (a speed), each with the feature it comes from, for <see cref="SheetModel"/>.
    /// It reads the sheet as stored, never a worked-out value, so the model can call it while it works values out.</summary>
    internal IReadOnlyList<(ActiveFeature Feature, ModifierDefinition Modifier)> KindGrants(IReadOnlyDictionary<string, object> sheet)
    {
        if (Rules is not { Grants.Count: > 0 } rules || !rules.Grants.Any(g => g.Modifiers.Any(m => KindOf(m.Target) == TargetKind.Unknown))) return Array.Empty<(ActiveFeature, ModifierDefinition)>();
        return CollectFeatures(sheet, null)
            .SelectMany(f => rules.Grants.Where(g => Gives(g, f, sheet)).SelectMany(g => g.Modifiers).Where(m => KindOf(m.Target) == TargetKind.Unknown).Select(m => (f, m)))
            .ToList();
    }

    /// <summary>
    /// The features a sheet kind's own sources (<c>sheetKinds[].features</c>) give the sheet: for each <c>list</c> source, one feature (or
    /// the rows of a property) per pick of that kind's list. A pick is an id, or a map with an <c>id</c>, as <see cref="SheetModel"/> reads
    /// picks. Each is an <see cref="ActiveFeature"/> with <see cref="ActiveFeature.OnKind"/> set.
    /// <para>It reads the raw sheet only (pick ids and <c>choice__</c> keys), never a worked-out value, so <see cref="SheetModel"/> can call
    /// it while it works values out without recursing.</para>
    /// </summary>
    /// <param name="collected">Receives the row choices behind the features; null: not wanted.</param>
    /// <param name="copies">How many of each entry have been counted, to number the copies of a repeated pick; null: a fresh count.</param>
    /// <param name="linked">Resolves the sheets the kind's links point to. A <c>link</c> source reads the picks of its list on the linked sheet, one
    /// step only (that sheet's own links are never followed), as one feature per pick named "{entry} ({link label})" from the entry's
    /// <c>property</c> grant map. Null, or a link the sheet does not have: those sources give nothing.</param>
    public static IReadOnlyList<ActiveFeature> KindFeatures(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet,
        FeatureCollection? collected = null, Dictionary<string, int>? copies = null, ILinkedSheets? linked = null)
    {
        if (SheetLayout.KindOf(system, sheet) is not { Features.Count: > 0 } kind) return Array.Empty<ActiveFeature>();

        copies ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var linkCopies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var found = new List<ActiveFeature>();
        foreach (var source in kind.Features)
        {
            if (source.Link != null)
            {
                AddLinkFeatures(found, system, kind, source, resolver, sheet, collected, linked, linkCopies);
                continue;
            }

            if (source.List == null || kind.Lists.FirstOrDefault(l => l.Key == source.List) is not { Type: { } type } list) continue;
            foreach (var id in PickIds(sheet, list.Key))
            {
                if (resolver.Resolve(type, id) is not { } entry) continue;
                var copy = copies[entry.Id] = copies.GetValueOrDefault(entry.Id) + 1;
                AddFeatures(found, source, entry, sheet, sheet, collected, copy, onKind: true);
            }
        }

        return found;
    }

    /// <summary>The ids of the picks stored under <paramref name="key"/> on a sheet kind: each element is an id, or a map with an <c>id</c>.</summary>
    /// <summary>The entries a <c>link</c> source reaches: the picks of its list on the linked sheet, as entries of the list's type, with the link
    /// they came through. The linked sheet is read as stored (its picks and nothing it works out), and only if its own <c>kind</c> is the one the link
    /// declares. Empty when the sheet has no such link, the link is unknown (no resolver), the actor is gone, or the list is not the linked kind's.</summary>
    internal static IReadOnlyList<(SheetLinkDefinition Link, ContentEntry Entry)> LinkedEntries(SystemDefinition system, SheetKindDefinition kind, FeatureSource source,
        IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked)
    {
        var entries = new List<(SheetLinkDefinition, ContentEntry)>();
        if (source.Link == null || source.List == null || kind.Links.FirstOrDefault(l => l.Key == source.Link) is not { } link) return entries;
        if (SheetLinks.Linked(system, kind, sheet, link.Key, linked) is not { } other) return entries;
        var otherKind = system.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, link.Kind, StringComparison.OrdinalIgnoreCase));
        if (otherKind?.Lists.FirstOrDefault(l => l.Key == source.List) is not { Type: { } type }) return entries;
        foreach (var id in PickIds(other, source.List))
        {
            if (resolver.Resolve(type, id) is not { } entry) continue;
            if (source.Entries.Count > 0 && !source.Entries.Contains(entry.Id, StringComparer.OrdinalIgnoreCase)) continue;
            entries.Add((link, entry));
        }

        return entries;
    }

    /// <summary>Adds the features a <c>link</c> source gives: one per pick of the linked sheet, from the entry's <c>property</c>, a single grant map.
    /// What it asks the player to choose is stored on this sheet, under the entry's id as every choice is.</summary>
    private static void AddLinkFeatures(List<ActiveFeature> found, SystemDefinition system, SheetKindDefinition kind, FeatureSource source, IEntryResolver resolver,
        IReadOnlyDictionary<string, object> sheet, FeatureCollection? collected, ILinkedSheets? linked, Dictionary<string, int> copies)
    {
        if (source.Property == null) return;
        foreach (var (link, entry) in LinkedEntries(system, kind, source, resolver, sheet, linked))
        {
            if (!entry.Properties.TryGetValue(source.Property, out var raw) || YamlValues.Normalize(raw) is not IDictionary<string, object> grant) continue;
            var copy = copies[link.Key + ":" + entry.Id] = copies.GetValueOrDefault(link.Key + ":" + entry.Id) + 1;
            var label = string.IsNullOrWhiteSpace(link.Label) ? link.Key : link.Label;
            AddRow(found, $"{entry.Name} ({label})", entry.Description, entry, null, sheet, null, new Dictionary<string, object>(grant), copy, sheet, collected, null, null,
                onKind: true, link: link.Key);
        }
    }

    private static IEnumerable<string> PickIds(IReadOnlyDictionary<string, object> sheet, string key)
    {
        if (!sheet.TryGetValue(key, out var raw) || raw is not System.Collections.IEnumerable picks || raw is string) yield break;
        foreach (var pick in picks)
        {
            var id = pick switch
            {
                string text => text,
                IDictionary<string, object> map when map.TryGetValue("id", out var value) => value?.ToString(),
                _ => null
            };
            if (!string.IsNullOrEmpty(id)) yield return id;
        }
    }

    private void CollectRuleFeatures(SheetRules rules, IReadOnlyDictionary<string, object> sheet, FeatureCollection? collected, List<ActiveFeature> found, Dictionary<string, int> copies)
    {
        var views = ClassViews(sheet, new List<ClassLevel>());
        var perClass = new HashSet<string>(StringComparer.Ordinal);
        if (rules.Multiclass is { } multiclass)
        {
            perClass.Add(multiclass.ClassField);
            if (multiclass.SubclassField != null) perClass.Add(multiclass.SubclassField);
        }

        foreach (var source in rules.Features)
        {
            if (source.List != null)
            {
                var list = rules.Lists.FirstOrDefault(l => l.Key == source.List);
                if (list == null) continue;
                // A list that narrows another (`within`): what is picked in both is one feat, given by the other list.
                // A repeatable feat is not merged: a pick of it in either list is a copy of its own (a granted Domain Initiate in the feats and the player's own in the class feats are two copies).
                var wider = list.Within == null ? null : RawList(sheet, list.Within).Select(p => ParsePick(p).Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in RawList(sheet, list.Key))
                {
                    if (resolver.Resolve(list.TargetEntityType, ParsePick(raw).Id) is not { } entry) continue;
                    if (wider != null && wider.Contains(entry.Id) && !IsRepeatable(list, entry)) continue;

                    // The second Skilled is copy 2: what it asks the player to choose is stored apart from the first's.
                    var copy = copies[entry.Id] = copies.GetValueOrDefault(entry.Id) + 1;
                    AddFeatures(found, source, entry, views[0], sheet, collected, copy);
                }
            }
            else if (source.Field != null)
            {
                foreach (var view in perClass.Contains(source.Field) && !source.FirstOnly ? views : views.Take(1))
                {
                    if (ReferencedEntry(source.Field, view) is not { } entry) continue;
                    var first = found.Count;
                    AddFeatures(found, source, entry, view, sheet, collected);
                    // The background's Skilled is copy 1: the one taken from a list later is copy 2, with choices of its own.
                    if (!perClass.Contains(source.Field)) copies.TryAdd(entry.Id, 1);
                    if (source.FixedChoices is not { } from || ReferencedEntry(from.Field, view)?.Properties.GetValueOrDefault(from.Property) is not IDictionary<string, object> made) continue;
                    for (var i = first; i < found.Count; i++) found[i] = found[i] with { Adds = found[i].Adds.Select(a => Fixed(a, made)).ToList() };
                }
            }
        }
    }

    /// <summary>A choice of a value that is already made (<see cref="FeatureSource.FixedChoices"/>); any other item as it is.</summary>
    private static FeatureAdd Fixed(FeatureAdd add, IDictionary<string, object> made) =>
        add is { IsValueChoice: true, Choice: { } choice } && made.TryGetValue(choice.Id, out var value) && value?.ToString() is { Length: > 0 } word
            ? add with { Choice = choice with { From = new[] { word }, Choose = 1, Made = true } }
            : add;

    private static void AddFeatures(List<ActiveFeature> found, FeatureSource source, ContentEntry entry, IReadOnlyDictionary<string, object> view,
        IReadOnlyDictionary<string, object> sheet, FeatureCollection? collected, int copy = 1, bool onKind = false)
    {
        if (source.Entries.Count > 0 && !source.Entries.Contains(entry.Id, StringComparer.OrdinalIgnoreCase)) return;
        if (source.Property == null)
        {
            AddRow(found, string.IsNullOrWhiteSpace(source.Label) ? entry.Name : source.Label!, entry.Description, entry, null, view, source.ByField, entry.Properties, copy, sheet, collected, null, null, onKind);
            return;
        }

        if (!entry.Properties.TryGetValue(source.Property, out var raw) || raw is not IEnumerable<object> rows) return;
        var reached = source.ByField == null ? null : ToDouble(view.GetValueOrDefault(source.ByField));
        var candidates = new List<(string Name, string? Description, int? Level, IDictionary<string, object> Row)>();
        foreach (var row in rows.OfType<IDictionary<string, object>>())
        {
            var name = Cell(row, "name")?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;
            var level = ToDouble(Cell(row, source.LevelColumn));
            if (source.ByField != null && level.HasValue && !(reached >= level)) continue;
            candidates.Add((name, Cell(row, "description")?.ToString(), level.HasValue ? (int)level.Value : null, row));
        }

        if (source.Choose is not { } choose)
        {
            foreach (var (name, description, level, row) in candidates)
            {
                AddRow(found, name, description, entry, level, view, source.ByField, new Dictionary<string, object>(row), copy, sheet, collected, null, null, onKind);
            }

            return;
        }

        // A pick among the entry's rows: only the rows picked are features. A choice with no id has nowhere to store its pick.
        if (string.IsNullOrWhiteSpace(choose.Id)) return;
        var key = ChoiceKey(entry.Id, copy, choose.Id);
        var options = candidates.Select(c => new RowOption(c.Name, c.Description)).DistinctBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (options.Count == 0) return;
        var (valid, stale) = ReadPicks(sheet, key, choose.Count, options);
        var label = string.IsNullOrWhiteSpace(choose.Label) ? entry.Name : choose.Label!;
        var owner = new ActiveFeature(label, null, entry, null, view, source.ByField, Array.Empty<FeatureModifier>(), Array.Empty<FeatureAdd>(), null, null, copy, OnKind: onKind);
        collected?.Choices.Add(new RowChoiceInstance(key, choose, label, entry.Name, owner, options, valid, stale));
        foreach (var picked in valid)
        {
            var (name, description, level, row) = candidates.First(c => c.Name.Equals(picked.Name, StringComparison.OrdinalIgnoreCase));
            AddRow(found, name, description, entry, level, view, source.ByField, new Dictionary<string, object>(row), copy, sheet, collected, choose.Id, key, onKind);
        }
    }

    /// <summary>The picks stored under <paramref name="key"/> that are options (at most <paramref name="count"/>, each once), and the stored names that are not or are too many.</summary>
    private static (List<RowOption> Valid, List<string> Stale) ReadPicks(IReadOnlyDictionary<string, object> sheet, string key, int count, IReadOnlyList<RowOption> options)
    {
        var valid = new List<RowOption>();
        var stale = new List<string>();
        foreach (var name in RawList(sheet, key))
        {
            var match = options.FirstOrDefault(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match != null && !valid.Contains(match) && valid.Count < count) valid.Add(match);
            else stale.Add(name);
        }

        return (valid, stale);
    }

    /// <summary>Adds one row as a feature and, when it offers <c>options</c>, the options picked as features named "{row}: {option}".
    /// <paramref name="scope"/> is the id of the row choice this row was picked through, <paramref name="chosenBy"/> its sheet key.</summary>
    private static void AddRow(List<ActiveFeature> found, string name, string? description, ContentEntry entry, int? level, IReadOnlyDictionary<string, object> view,
        string? levelKey, IReadOnlyDictionary<string, object> data, int copy, IReadOnlyDictionary<string, object> sheet, FeatureCollection? collected, string? scope, string? chosenBy,
        bool onKind = false, string? link = null)
    {
        var feature = Feature(name, description, entry, level, view, levelKey, data, copy, scope, chosenBy, onKind, link);
        found.Add(feature);
        var optionRows = Maps(data.GetValueOrDefault("options")).ToList();
        if (optionRows.Count == 0 && !data.ContainsKey("options")) return;

        var choose = ParseRowChoose(data.GetValueOrDefault("choose"));
        if (choose == null || string.IsNullOrWhiteSpace(choose.Id) || optionRows.Count == 0)
        {
            collected?.Broken.Add(name);
            return;
        }

        var id = feature.ScopedChoiceId(choose.Id);
        var key = ChoiceKey(entry.Id, copy, id);
        var candidates = optionRows.Select(o => (Name: Cell(o, "name")?.ToString(), Row: o)).Where(o => !string.IsNullOrWhiteSpace(o.Name))
            .DistinctBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var options = candidates.Select(c => new RowOption(c.Name!, Cell(c.Row, "description")?.ToString())).ToList();
        if (options.Count == 0) return;
        var (valid, stale) = ReadPicks(sheet, key, choose.Count, options);
        collected?.Choices.Add(new RowChoiceInstance(key, choose, string.IsNullOrWhiteSpace(choose.Label) ? name : choose.Label!, entry.Name, feature, options, valid, stale));
        foreach (var picked in valid)
        {
            var option = candidates.First(c => c.Name!.Equals(picked.Name, StringComparison.OrdinalIgnoreCase)).Row;
            AddRow(found, $"{name}: {picked.Name}", picked.Description, entry, level, view, levelKey, new Dictionary<string, object>(option), copy, sheet, collected, id, key, onKind, link);
        }
    }

    /// <summary>The <c>choose</c> of a feature row: <c>{ id, label, count, onChange, changesOn }</c> or the id alone; null when there is none.</summary>
    private static RowChoose? ParseRowChoose(object? raw)
    {
        switch (raw)
        {
            case null:
                return null;
            case IDictionary<string, object> map:
                return new RowChoose
                {
                    Id = Text(map, "id") ?? string.Empty,
                    Label = Text(map, "label"),
                    Count = ToDouble(Cell(map, "count")) is { } count ? (int)count : 1,
                    OnChange = Text(map, "onChange") ?? RowChoose.Keep,
                    ChangesOn = Texts(Cell(map, "changesOn")).ToList()
                };
            default:
                return new RowChoose { Id = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty };
        }
    }

    /// <summary>A modifier's <c>optIn</c>: <c>{ label, spends: { key, amount }, ends }</c>, or <c>true</c> for a tick box with the defaults. Null when it is neither.</summary>
    internal static OptInDefinition? ParseOptIn(object? raw)
    {
        switch (raw)
        {
            case true:
                return new OptInDefinition();
            case string text when bool.TryParse(text, out var flag):
                return flag ? new OptInDefinition() : null;
            case IDictionary<string, object> map:
                var spends = Cell(map, "spends") is IDictionary<string, object> spend && Text(spend, "key") is { } key
                    ? new OptInSpendDefinition { Key = key, Amount = Text(spend, "amount") ?? "1" }
                    : null;
                return new OptInDefinition { Label = Text(map, "label"), Spends = spends, Ends = string.Equals(Text(map, "ends"), "true", StringComparison.OrdinalIgnoreCase) };
            default:
                return null;
        }
    }

    /// <summary>A counter of uses as a feature's <c>uses</c> (and a spell's <c>free</c>) writes it: <c>{ max, key, label, recoversOn, recovers, regain }</c>, or a
    /// plain number (a counter of that many with nothing that refills it but the GM). Null when it is neither.</summary>
    private static FeatureUses? ParseUses(object? raw) => raw switch
    {
        IDictionary<string, object> map when Text(map, "max") is { } max => new FeatureUses(Text(map, "key"), max, Texts(Cell(map, "recoversOn")),
            Maps(Cell(map, "recovers"))
                .Select(r => new FeatureRecover(Text(r, "on") ?? string.Empty, Text(r, "amount") ?? FeatureRecovery.AllAmount, Text(r, "when")))
                .Where(r => r.On.Length > 0)
                .ToList(),
            string.Equals(Text(map, "regain"), "gm", StringComparison.OrdinalIgnoreCase), Text(map, "label"),
            Cell(map, "heals") is IDictionary<string, object> heals ? new FeatureHealing(Text(heals, "count") ?? "1", Text(heals, "sides"), Text(heals, "plus") ?? "0",
                Cell(heals, "temporary") is true, Cell(heals, "atZero") is true) : null),
        // "uses: 2" is a counter of two with nothing that refills it but the GM.
        { } plain when ToDouble(plain) is > 0 => new FeatureUses(null, Convert.ToString(plain, CultureInfo.InvariantCulture)!, Array.Empty<string>()),
        _ => null
    };

    private static ActiveFeature Feature(string name, string? description, ContentEntry entry, int? level, IReadOnlyDictionary<string, object> view, string? levelKey, IReadOnlyDictionary<string, object> data, int copy = 1,
        string? scope = null, string? chosenBy = null, bool onKind = false, string? link = null)
    {
        var modifiers = Maps(data.GetValueOrDefault("modifiers"))
            .Select(m => new FeatureModifier(Text(m, "target") ?? string.Empty, Text(m, "amount") ?? "0", Text(m, "type"), Text(m, "when"), ParseOptIn(Cell(m, "optIn"))))
            .Where(m => m.Target.Length > 0)
            .ToList();
        var adds = Maps(data.GetValueOrDefault("adds"))
            .Select(a => new FeatureAdd(Text(a, "to") ?? string.Empty, Texts(Cell(a, "entries")), ToDouble(Cell(a, "level")) is { } at ? (int)at : null,
                Text(a, "rank"), ToDouble(Cell(a, "raise")) is { } raise ? (int)raise : 0, ParseChoice(a, name, level),
                string.Equals(Text(a, "free"), "atWill", StringComparison.OrdinalIgnoreCase) ? null : ParseUses(Cell(a, "free")),
                string.Equals(Text(a, "free"), "atWill", StringComparison.OrdinalIgnoreCase)))
            // No entries is for a ranked list of one key (a rank, a step up, or the rank's own sheet key as the target): the engine reads the key as the list's.
            .Where(a => a.To.Length > 0 || a.Choice != null)
            .ToList();
        var uses = ParseUses(data.GetValueOrDefault("uses"));
        var spends = data.GetValueOrDefault("spends") is IDictionary<string, object> spend && Text(spend, "key") is { } spendKey
            ? new FeatureSpend(spendKey, Text(spend, "amount") ?? "1")
            : null;
        return new ActiveFeature(name, description, entry, level, view, levelKey, modifiers, adds, uses, spends, copy, scope, chosenBy, onKind, link)
        {
            Imposes = data.GetValueOrDefault("imposes") is IDictionary<string, object> imposes && Cell(imposes, "conditions") is { } conditions
                ? new FeatureImposes(Text(imposes, "save"), Text(imposes, "dc"), conditions) : null,
            Takes = FeatureGrantData.TakesOf(data.GetValueOrDefault("takes")) is { Length: > 0 } takes ? takes : null,
            Script = data.GetValueOrDefault(AbilityScripts.Key) is string script && !string.IsNullOrWhiteSpace(script) ? script : null
        };
    }

    /// <summary>The choice an <c>adds</c> item leaves to the player (<c>choice</c> and/or <c>choose</c> in it), or null for a fixed item.
    /// A choice without an id gets <see cref="DefaultChoiceId"/>; one without a count chooses 1; a count below 1 is no choice.</summary>
    /// <summary>A condition as an entry's <c>adds[].where</c> writes it, the keys of a list's own <c>where</c>: <c>{ property, equals | in | gte | lte | equalsField |
    /// containsNameOfField | equalsPropertyOfField | containsPropertyOfField | contains | containsChoice | containsPickOf | equalsChoice | lteField | gteField | lteLookup, message }</c>. Null when the item is no map or has no property.</summary>
    internal static RuleCondition? ParseCondition(IDictionary<string, object> map)
    {
        var property = Text(map, "property");
        if (string.IsNullOrWhiteSpace(property)) return null;
        var lookup = Cell(map, "lteLookup") as IDictionary<string, object>;
        return new RuleCondition
        {
            Property = property,
            Equals = Cell(map, "equals"),
            In = map.ContainsKey("in") ? Texts(Cell(map, "in")).ToList() : null,
            Gte = ToDouble(Cell(map, "gte")),
            Lte = ToDouble(Cell(map, "lte")),
            EqualsField = Text(map, "equalsField"),
            OrEmpty = Cell(map, "orEmpty") is true or "true" or "True",
            ContainsNameOfField = Text(map, "containsNameOfField"),
            EqualsPropertyOfField = ParseFieldProperty(Cell(map, "equalsPropertyOfField")),
            ContainsPropertyOfField = ParseFieldProperty(Cell(map, "containsPropertyOfField")),
            Contains = Text(map, "contains"),
            ContainsChoice = Text(map, "containsChoice"),
            EqualsChoice = Text(map, "equalsChoice"),
            LteField = Text(map, "lteField"),
            GteField = Text(map, "gteField"),
            FieldDividedBy = ToDouble(Cell(map, "fieldDividedBy")) ?? 1,
            ContainsPickOf = Cell(map, "containsPickOf") is IDictionary<string, object> pick ? new EntryPick { Entry = Text(pick, "entry") ?? string.Empty, Choice = Text(pick, "choice") ?? string.Empty } : null,
            Present = Cell(map, "present") is bool present ? present : Cell(map, "present") is "true" or "True" ? true : Cell(map, "present") is "false" or "False" ? false : null,
            Or = Cell(map, "or") is IDictionary<string, object> alternative ? ParseCondition(alternative) : null,
            LteLookup = lookup == null ? null : new LookupRule
            {
                Field = Text(lookup, "field") ?? string.Empty,
                Table = Text(lookup, "table") ?? string.Empty,
                ByField = Text(lookup, "byField") ?? "level",
                RowKey = Text(lookup, "rowKey") ?? "level",
                Column = Text(lookup, "column") ?? string.Empty
            },
            Message = Text(map, "message")
        };
    }

    /// <summary>The <c>{ field, property, or, also, except, stripSuffix }</c> of a condition that reads the entry a sheet field names; null when it is no map.</summary>
    private static FieldProperty? ParseFieldProperty(object? raw) => raw is not IDictionary<string, object> map ? null : new FieldProperty
    {
        Field = Text(map, "field") ?? string.Empty,
        Property = Text(map, "property") ?? string.Empty,
        Or = ParseFieldProperty(Cell(map, "or")),
        Also = ParseFieldProperty(Cell(map, "also")),
        Except = Texts(Cell(map, "except")).ToList(),
        StripSuffix = Text(map, "stripSuffix")
    };

    private static FeatureChoice? ParseChoice(IDictionary<string, object> add, string featureName, int? level)
    {
        if (!add.ContainsKey("choice") && !add.ContainsKey("choose")) return null;
        var choose = ToDouble(Cell(add, "choose")) is { } count ? (int)count : 1;
        if (choose < 1) return null;
        var given = Text(add, "choice");
        IReadOnlyList<string>? from = null;
        Dictionary<string, IReadOnlyList<string>>? filter = null;
        switch (Cell(add, "from"))
        {
            case null:
                break;
            case IDictionary<string, object> map:
                filter = map.ToDictionary(p => p.Key, p => Texts(p.Value), StringComparer.OrdinalIgnoreCase);
                break;
            case var listed:
                var keys = Texts(listed);
                if (!(keys.Count == 1 && keys[0].Equals(AnyKeys, StringComparison.OrdinalIgnoreCase))) from = keys;
                break;
        }

        var conditions = Maps(Cell(add, "where")).Select(ParseCondition).OfType<RuleCondition>().ToList();
        return new FeatureChoice(given ?? DefaultChoiceId(featureName, level), given != null, choose, from, filter, Text(add, "minRank"), Text(add, "maxRank"),
            conditions.Count == 0 ? null : conditions, Text(add, "fromList"));
    }

    /// <summary>The word for <c>from</c> that offers every key.</summary>
    public const string AnyKeys = "any";

    /// <summary>The id a choice gets when its data names none: the row's name as a slug, then its level (<c>expertise-6</c>), so the two
    /// Expertise rows of a rogue differ. Stored picks hang on it, so a data author should write the id down rather than lean on this.</summary>
    public static string DefaultChoiceId(string featureName, int? level)
    {
        var slug = Slug(featureName).Replace('_', '-');
        if (slug.Length == 0) slug = "choice"; // a name with no Latin letters or digits
        return level.HasValue ? $"{slug}-{level.Value}" : slug;
    }

    private static IEnumerable<IDictionary<string, object>> Maps(object? value) => value switch
    {
        IDictionary<string, object> one => new[] { one },
        string => Enumerable.Empty<IDictionary<string, object>>(),
        IEnumerable<object> many => many.OfType<IDictionary<string, object>>(),
        _ => Enumerable.Empty<IDictionary<string, object>>()
    };

    private static string? Text(IDictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) && value != null && Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text ? text.Trim() : null;

    private static IReadOnlyList<string> Texts(object? value) => value switch
    {
        null => Array.Empty<string>(),
        string text => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        IEnumerable<object> many => many.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty).Where(v => v.Length > 0).ToList(),
        _ => new[] { Convert.ToString(value, CultureInfo.InvariantCulture)! }
    };

    // ---- Where a modifier lands ----

    internal enum TargetKind { Unknown, ArmorClass, HitPoints, Derived, Field, Roll, Ranked }

    /// <summary>Where a modifier's target lands. A value the sheet has wins over a roll word of the same name; a roll target (<see cref="RollSiteTargets"/>)
    /// is read by the roll it names, where the bonus is worked out, so it is neither unknown nor a value of the sheet.</summary>
    private TargetKind KindOf(string target) => Rules == null ? TargetKind.Unknown : KindOf(system, target);

    /// <summary><see cref="KindOf(string)"/> for any system: <see cref="TargetKind.Unknown"/> without <c>sheetRules</c>. The loader asks it which of a
    /// condition's targets the sheet-rules side claims (docs/SHEET_CONDITIONS_DESIGN.md, "The hybrid rule").</summary>
    internal static TargetKind KindOf(SystemDefinition system, string target)
    {
        if (system.SheetRules is not { } rules) return TargetKind.Unknown;
        if (rules.ArmorClass is { } armor && armor.Key == target) return TargetKind.ArmorClass;
        if (rules.HitPoints is { } hitPoints && hitPoints.Key == target) return TargetKind.HitPoints;
        if (rules.Derived.Any(d => d.Key == target)) return TargetKind.Derived;
        if (rules.Ranked.Any(l => l.Publish && l.Keys().Any(k => k.Key == target))) return TargetKind.Ranked;
        if (system.ActorFields.Any(f => f.Key == target && f.Type == FieldType.Number)) return TargetKind.Field;
        return RollSiteTargets.IsRollTarget(system, target) ? TargetKind.Roll : TargetKind.Unknown;
    }

    /// <summary>A feature's amount (or its counter's maximum) worked out on the sheet as the feature's class sees it; null when
    /// its <c>when</c> does not hold or a formula cannot be worked out (reported once, as a warning, by <paramref name="warn"/>).</summary>
    private int? Amount(ActiveFeature feature, string formula, string? when, IReadOnlyDictionary<string, double>? derived, Action<string>? warn)
    {
        try
        {
            var values = FormulaContext(feature.View);
            foreach (var (key, value) in derived ?? new Dictionary<string, double>()) values[key] = value;
            if (!string.IsNullOrWhiteSpace(when) && EvaluateFormula(feature.View, values, $"({when}) ? 1 : 0") == 0) return null;
            return (int)EvaluateFormula(feature.View, values, formula);
        }
        catch (Exception)
        {
            warn?.Invoke(feature.Name);
            return null;
        }
    }

    private bool IsBestType(string? type) =>
        ModifierStacking.IsFloor(ModifierStacking.RuleOf(system.ModifierTypes, type ?? Untyped));

    /// <summary>What features add to <paramref name="start"/>: types the system stacks as <c>best</c> set a floor, the rest
    /// stack by their rules and add up.</summary>
    private int WithModifiers(int start, IEnumerable<(ActiveFeature Feature, string? Type, int Amount)> modifiers, string target, List<GrantedModifier>? working)
    {
        // One group per type keeps one member (ModifierStacking). A value rule's kept member competes with the start and replaces
        // it when it wins (a floor for max, a ceiling for min); a bonus rule's kept members are added. Value rules go first.
        var stacked = ModifierStacking.Stack(modifiers.Select(m => (m.Type ?? Untyped, (double)m.Amount, m)), system.ModifierTypes);
        var total = start;
        foreach (var s in stacked.Where(s => ModifierStacking.IsValueRule(ModifierStacking.RuleOf(system.ModifierTypes, s.Type))))
        {
            var amount = (int)s.Amount;
            var wins = s.Counted && (ModifierStacking.IsCeiling(ModifierStacking.RuleOf(system.ModifierTypes, s.Type)) ? amount < total : amount > total);
            if (wins) total = amount;
            working?.Add(new GrantedModifier(target, s.Item.Feature, s.Type, amount, wins));
        }

        foreach (var s in stacked.Where(s => !ModifierStacking.IsValueRule(ModifierStacking.RuleOf(system.ModifierTypes, s.Type))))
        {
            if (s.Counted) total += (int)s.Amount;
            working?.Add(new GrantedModifier(target, s.Item.Feature, s.Type, (int)s.Amount, s.Counted));
        }

        return total;
    }

    // ---- In the evaluation: derived values, counters, and what armor class and hit points pick up ----

    /// <summary>The derived values of <paramref name="sheet"/> as the evaluation will work them out, for formulas that name them.</summary>
    private SheetEvaluation WorkedOutDerived(IReadOnlyDictionary<string, object> sheet)
    {
        var scratch = new SheetEvaluation();
        if (Rules is { Derived.Count: > 0 }) EvaluateDerived(sheet, scratch);
        return scratch;
    }

    private static Dictionary<string, double> DerivedNumbers(SheetEvaluation result) =>
        result.Derived.Where(d => IsIdentifier(d.Key) && YamlValues.ToNumber(d.Value).HasValue).ToDictionary(d => d.Key, d => YamlValues.ToNumber(d.Value)!.Value);

    /// <summary>What a target's modifiers come to; one whose formula fails (<paramref name="warn"/>) or whose condition is off is left out.</summary>
    private List<(ActiveFeature Feature, string? Type, int Amount)> ModifierAmounts(IEnumerable<(ActiveFeature Feature, FeatureModifier Modifier)> modifiers, IReadOnlyDictionary<string, double> derived, Action<string>? warn) =>
        modifiers.Select(x => (x.Feature, x.Modifier.Type, Amount: Amount(x.Feature, x.Modifier.Amount, x.Modifier.When, derived, warn)))
            .Where(x => x.Amount.HasValue)
            .Select(x => (x.Feature, x.Type, x.Amount!.Value))
            .ToList();

    private void EvaluateFeatures(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, ILinkedSheets? linked = null)
    {
        var collected = new FeatureCollection();
        var features = CollectFeatures(sheet, collected, linked);
        EvaluateRowChoices(collected, result);
        // The conditions that hold give modifiers too, with or without features: a sheet that has only conditions is the common case.
        result.Conditions.AddRange(ConditionModifiers(sheet));
        if (features.Count == 0 && result.Conditions.Count == 0) return;
        result.Features.AddRange(features);
        if (features.Count > 0)
        {
            EvaluateKeyedChoices(features, sheet, result);
            EvaluateEntryChoices(features, sheet, result);
            EvaluateFeatureChoices(features, sheet, result);
        }

        var derived = DerivedNumbers(result);
        var beforeFeatures = new Dictionary<string, double>(derived); // untouched by the derived modifiers below
        var warned = new HashSet<string>(StringComparer.Ordinal);
        void Warn(string name)
        {
            if (warned.Add(name)) result.Warnings.Add(new RuleViolation("features", $"{name}: what this feature grants can't be worked out, so it is left out. The GM can check the entry.", "Actor.Rule.FeatureError", new object?[] { name }));
        }

        // A sheet kind's features put their modifiers in the kind's own model (SheetModel.Modifiers), not on sheetRules' targets.
        // The conditions' modifiers join them (docs/SHEET_CONDITIONS_DESIGN.md), so a feature and a condition of one type on one target stack as one.
        foreach (var group in features.Where(f => !f.OnKind).SelectMany(f => f.Modifiers.Where(m => m.OptIn == null).Select(m => (Feature: f, Modifier: m)))
                     .Concat(result.Conditions.Where(c => c.Modifier.OptIn == null).Select(c => (Feature: c.Feature, Modifier: c.Modifier)))
                     .GroupBy(x => x.Modifier.Target, StringComparer.Ordinal))
        {
            var kind = KindOf(group.Key);
            if (kind == TargetKind.Unknown)
            {
                foreach (var name in group.Select(x => x.Feature.Name).Distinct()) Warn(name);
                continue;
            }

            // A roll target is worked out where its roll is made (EvaluateActions, EvaluateSkills, EvaluateChecks): its amounts may be dice.
            if (kind == TargetKind.Roll) continue;

            // An advantage on the initiative value is for the roll (InitiativeEdges), not for the number.
            var counted = group.Where(x => kind != TargetKind.Derived || RollEdges.Parse(x.Modifier.Amount) == null);
            // A field's amounts are worked out from the same derived values ApplyGranted used, so what is listed is what was applied.
            var amounts = ModifierAmounts(counted, kind == TargetKind.Field ? beforeFeatures : derived, Warn);
            if (amounts.Count == 0) continue;

            switch (kind)
            {
                case TargetKind.Derived:
                    if (YamlValues.ToNumber(result.Derived.GetValueOrDefault(group.Key)) is { } value)
                    {
                        var total = WithModifiers((int)value, amounts, group.Key, result.Granted);
                        result.Derived[group.Key] = (long)total;
                        derived[group.Key] = total;
                    }

                    break;
                case TargetKind.Field:
                    // Already on the sheet (ApplyGranted, from the same amounts); listed here for the working only.
                    WithModifiers(0, amounts, group.Key, result.Granted);
                    break;
                default:
                    // Armor class and hit points take these in their own stages.
                    result.Pending[group.Key] = amounts;
                    break;
            }
        }

        var owners = new List<(ActiveFeature Feature, string Key, int Max)>();
        foreach (var feature in features.Where(f => f.Uses != null))
        {
            if (Amount(feature, feature.Uses!.Max, null, derived, Warn) is not { } max || max <= 0) continue;
            owners.Add((feature, UsesKeyOf(feature), max));
        }

        // A spell a feature lets the character cast without a slot (adds[].free): one counter per spell, "free-<spell id>", unless the add names a
        // key (then its spells share that counter). At will has no counter. Each is a counter of a feature made for it, named "<feature>: <spell>".
        // The spells a choice picked (an entry choice's, or a mark-only one's) have a counter per SLOT, "free-{entry}[#copy]-{choice}-{n}", n the pick's
        // position: changing the pick keeps what is left, and cannot refill it.
        var picks = features.Any(f => f.Adds.Any(a => a.IsFreeCasting && a.Choice != null)) ? ResolveEntryChoices(features.Where(f => !f.OnKind), sheet) : new List<EntryChoiceState>();
        var casts = new List<(ActiveFeature Feature, string SpellId, string? CounterKey)>();
        void AddCast(ActiveFeature feature, FeatureAdd add, ContentEntry spell, string defaultKey)
        {
            if (add.Free is not { } free)
            {
                casts.Add((feature, spell.Id, null));
                return;
            }

            var own = feature with { Name = $"{feature.Name}: {spell.Name}", Modifiers = Array.Empty<FeatureModifier>(), Adds = Array.Empty<FeatureAdd>(), Uses = free, Spends = null };
            if (Amount(own, free.Max, null, derived, Warn) is not { } freeMax || freeMax <= 0) return;
            var key = UsesPrefix + Slug(free.Key ?? defaultKey);
            owners.Add((own, key, freeMax));
            casts.Add((feature, spell.Id, key));
        }

        foreach (var feature in features)
        {
            foreach (var add in feature.Adds.Where(a => a.IsFreeCasting && AddApplies(feature, a)))
            {
                if (add.Choice != null)
                {
                    if (picks.FirstOrDefault(p => ReferenceEquals(p.Add, add) && ReferenceEquals(p.Feature, feature)) is not { List: { } pickList } state) continue;
                    for (var n = 0; n < state.Valid.Count; n++)
                    {
                        if (resolver.Resolve(pickList.TargetEntityType, state.Valid[n]) is { } picked)
                        {
                            AddCast(feature, add, picked, $"free-{feature.Source.Id}{(feature.Copy > 1 ? "#" + feature.Copy : string.Empty)}-{feature.ScopedChoiceId(state.Choice.Id)}-{n + 1}");
                        }
                    }

                    continue;
                }

                var type = Rules?.Lists.FirstOrDefault(l => l.Key.Equals(add.To, StringComparison.OrdinalIgnoreCase))?.TargetEntityType;
                if (type == null) continue;
                foreach (var named in add.Entries)
                {
                    if (EntryId(type, named) is { } id && resolver.Resolve(type, id) is { } spell) AddCast(feature, add, spell, "free-" + spell.Id);
                }
            }
        }

        // Features naming one key share one counter. The highest maximum is the counter's, whatever the order; naming it
        // from more than one place is said, since the entry's author probably meant one owner.
        foreach (var group in owners.GroupBy(o => o.Key, StringComparer.Ordinal))
        {
            var winner = group.OrderByDescending(o => o.Max).First();
            if (group.Count() > 1)
            {
                var names = string.Join(", ", group.Select(o => o.Feature.Name).Distinct(StringComparer.OrdinalIgnoreCase));
                result.Warnings.Add(new RuleViolation("features", $"{names}: more than one feature sets the maximum of the same pool. The highest, {winner.Max}, is used.", "Actor.Rule.CounterKeyShared", new object?[] { names, winner.Max }));
            }

            var rules = ResolveRecovers(winner.Feature, derived, Warn);
            var legacy = group.Where(o => o.Feature.Uses!.Key != null).Select(o => UsesPrefix + Slug($"{o.Feature.Source.Id}_{o.Feature.Name}")).Where(k => k != winner.Key).Distinct(StringComparer.Ordinal).ToList();
            result.Counters.Add(new FeatureCounter(winner.Feature, winner.Key, winner.Key + UsesMaxSuffix, winner.Max,
                rules.Select(r => r.On).Where(on => SystemMoments.IsRest(system, on)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                rules, winner.Feature.Uses!.GmRegain, legacy) { Heals = Healing(winner.Feature, derived, Warn) });
        }

        foreach (var (feature, spellId, key) in casts)
        {
            if (key == null) result.FreeCastings.Add(new FreeCasting(feature, spellId, null));
            else if (result.Counters.FirstOrDefault(c => c.Key == key) is { } counter) result.FreeCastings.Add(new FreeCasting(feature, spellId, counter));
        }

        foreach (var feature in features.Where(f => f.Spends != null))
        {
            var spend = feature.Spends!;
            var amount = spend.Ask ? 1 : Amount(feature, spend.Amount, null, derived, Warn);
            if (amount is not > 0) continue;
            var key = UsesPrefix + Slug(spend.Key);
            ActionCost? cost = null;
            if (result.Counters.FirstOrDefault(c => c.Key == key) is { } counter) cost = ActionCost.OfCounter(counter, amount.Value, null);
            else if (sheet.ContainsKey(spend.Key) && (system.Resources.Any(r => r.Key == spend.Key) || Rules?.SlotPools.Any(p => p.Owns(spend.Key)) == true))
            {
                cost = ActionCost.FromPool(spend.Key, amount.Value, SystemDefinition.PoolMaxKey(system, spend.Key), system.Resources.FirstOrDefault(r => r.Key == spend.Key)?.Label ?? spend.Key, null);
            }

            // A track the system spends from (Luck, hero points) reads 0 until it is marked; one that starts full reads its maximum.
            else if (SystemParts.SpendableTracks(system, sheet).FirstOrDefault(t => t.Key == spend.Key) is { } track)
            {
                cost = ActionCost.FromPool(track.Key, amount.Value, track.Start == "max" ? track.Key + SheetModel.MaxSuffix : null, track.Label ?? track.Key, null);
            }

            if (cost == null)
            {
                result.Warnings.Add(new RuleViolation("features", $"{feature.Name}: spends from \"{spend.Key}\", and this sheet has no such pool, so it has no button.", "Actor.Rule.SpendNoPool", new object?[] { feature.Name, spend.Key }));
                continue;
            }

            result.Spenders.Add(new FeatureSpender(feature, cost, spend.Ask));
        }

        foreach (var feature in features.Where(f => f is { Uses: null, Spends: null }
                     && ((f.Imposes is { } imposes && ImposedCondition.Read(system, imposes.Conditions).Count > 0) || AbilityScripts.Listens(system, f, AbilityScripts.OnUsed))))
        {
            result.Spenders.Add(new FeatureSpender(feature, ActionCost.Nothing(ActionCost.AtWillLabel, null), false));
        }
    }

    /// <summary>What the uses of the sheet's features put on their targets, with the number of the save worked out. After the ranked lists: a save may be against a score they publish (a class DC).
    /// Without a formula that works the save has no number, and the GM decides.</summary>
    private void EvaluateImposed(SheetEvaluation result)
    {
        var derived = result.Derived.Where(d => IsIdentifier(d.Key) && ToDouble(d.Value) != null).ToDictionary(d => d.Key, d => ToDouble(d.Value)!.Value);
        ImposedOnUse? Imposed(ActiveFeature feature)
        {
            if (feature.Imposes is not { } imposes || ImposedCondition.Read(system, imposes.Conditions) is not { Count: > 0 } conditions) return null;
            var save = AttributesNamedIn(imposes.Save).FirstOrDefault();
            return new ImposedOnUse(save, save == null || string.IsNullOrWhiteSpace(imposes.Dc) ? null
                : Amount(feature, imposes.Dc, null, derived, name => result.Warnings.Add(FormulaError(feature.Source.Id, name))), conditions);
        }

        for (var i = 0; i < result.Counters.Count; i++) result.Counters[i] = result.Counters[i] with { Imposes = Imposed(result.Counters[i].Feature) };
        for (var i = 0; i < result.Spenders.Count; i++) result.Spenders[i] = result.Spenders[i] with { Imposes = Imposed(result.Spenders[i].Feature) };
    }

    /// <summary>The dice one use of the feature heals, with its formulas worked out; null when it heals nothing or a formula fails.</summary>
    private string? Healing(ActiveFeature feature, IReadOnlyDictionary<string, double> derived, Action<string> warn)
    {
        if (feature.Uses?.Heals is not { } heals || Amount(feature, heals.Plus, null, derived, warn) is not { } plus) return null;
        if (heals.Sides == null) return plus > 0 ? plus.ToString(CultureInfo.InvariantCulture) : null;
        var count = Amount(feature, heals.Count, null, derived, warn) ?? 0;
        var sides = Amount(feature, heals.Sides, null, derived, warn) ?? 0;
        if (count <= 0 || sides <= 0) return null;
        return string.Create(CultureInfo.InvariantCulture, $"{count}d{sides}{(plus == 0 ? "" : plus > 0 ? $"+{plus}" : $"{plus}")}");
    }

    /// <summary>A counter's refill rules with their amounts worked out on the sheet (a formula becomes a number, dice stay dice)
    /// and a formula <c>when</c> decided for the build as it is now; a rule that fails or never holds is left out.</summary>
    private List<RecoverRule> ResolveRecovers(ActiveFeature feature, IReadOnlyDictionary<string, double> derived, Action<string> warn)
    {
        var rules = new List<RecoverRule>();
        foreach (var rule in feature.Uses!.AllRecovers)
        {
            var whenEmpty = string.Equals(rule.When, FeatureRecovery.EmptyWhen, StringComparison.OrdinalIgnoreCase);
            if (!whenEmpty && !string.IsNullOrWhiteSpace(rule.When) && Amount(feature, "1", rule.When, derived, warn) == null) continue;
            string? amount;
            if (rule.Amount.Equals(FeatureRecovery.AllAmount, StringComparison.OrdinalIgnoreCase)) amount = FeatureRecovery.AllAmount;
            else if (FeatureRecovery.IsDice(rule.Amount)) amount = rule.Amount.Replace(" ", string.Empty);
            else amount = Amount(feature, rule.Amount, null, derived, warn) is > 0 and var worked ? worked.ToString(CultureInfo.InvariantCulture) : null;
            if (amount != null) rules.Add(new RecoverRule(rule.On, amount, whenEmpty));
        }

        return rules;
    }

    internal static string UsesKeyOf(ActiveFeature feature) => UsesPrefix + Slug(feature.Uses?.Key ?? $"{feature.Source.Id}_{feature.Name}");

    internal static string Slug(string text)
    {
        var slug = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '_') slug.Append('_');
        }

        return slug.ToString().Trim('_');
    }

    // ---- On the sheet: what features add to fields and lists, and their counters ----

    /// <summary>Takes off what features added to the sheet's Number fields the last time, leaving the player's own numbers:
    /// run before anything that sets those fields afresh (a newly chosen species), with <see cref="ApplyGranted"/> after.</summary>
    public void StripGranted(Dictionary<string, object> sheet)
    {
        foreach (var field in system.ActorFields.Where(f => f.Type == FieldType.Number))
        {
            if (YamlValues.GetInt(sheet, GrantedPrefix + field.Key) is not { } added) continue;
            if (YamlValues.GetInt(sheet, field.Key) is { } current) sheet[field.Key] = (long)(current - added);
            sheet.Remove(GrantedPrefix + field.Key);
        }
    }

    /// <summary>Puts on the sheet what its features grant outside the evaluation's own stages: amounts on Number fields
    /// (remembered, so the next run starts from the player's number), and entries on lists (remembered too, so they leave
    /// when the feature does, while an entry the player picked themself stays).</summary>
    public void ApplyGranted(Dictionary<string, object> sheet)
    {
        if (Rules == null || Apart(sheet) != null) return;
        CleanUpGrantedRanks(sheet);
        for (var pass = 1; ; pass++)
        {
            var features = Rules.Features.Count == 0 ? Array.Empty<ActiveFeature>() : ActiveFeatures(sheet);
            ApplyGrantedFields(sheet, features);
            // An entry put on a list (or taken off it) may have features of its own: a talent an improvement gives, with its speed. Its amounts and its own grants
            // belong to this recompute, not the next, so the fields go back to the player's numbers and everything is granted again until the lists settle.
            // Entries that give each other settle too; the bound is for data that never would.
            if (!ApplyGrantedLists(sheet, features) || pass == MaxGrantPasses) return;
            StripGranted(sheet);
        }
    }

    /// <summary>How deep a chain of entries that grant entries is followed in one <see cref="ApplyGranted"/>.</summary>
    private const int MaxGrantPasses = 8;

    /// <summary>The amounts features and conditions add to the sheet's Number fields, remembered beside each field.</summary>
    private void ApplyGrantedFields(Dictionary<string, object> sheet, IReadOnlyList<ActiveFeature> features)
    {
        // Derived values (proficiency bonus...) come from the sheet as it is before any field is granted: one pass, no loop. A derived
        // value that itself reads a granted field is therefore worked out without the grant here, and with it in the evaluation.
        Dictionary<string, double>? derived = null;
        foreach (var group in features.SelectMany(f => f.Modifiers.Where(m => m.OptIn == null).Select(m => (Feature: f, Modifier: m)))
                     .Concat(ConditionModifiers(sheet).Where(c => c.Modifier.OptIn == null).Select(c => (Feature: c.Feature, Modifier: c.Modifier)))
                     .GroupBy(x => x.Modifier.Target, StringComparer.Ordinal))
        {
            if (KindOf(group.Key) != TargetKind.Field) continue;
            var field = system.ActorFields.First(f => f.Key == group.Key);
            var start = YamlValues.GetInt(sheet, field.Key) ?? (int)(ToDouble(field.DefaultValue) ?? 0);
            derived ??= DerivedNumbers(WorkedOutDerived(sheet));
            // A formula that fails is left out here; the evaluation that follows runs the same working and warns about it.
            var amounts = ModifierAmounts(group, derived, null);
            var total = WithModifiers(start, amounts, group.Key, null);
            if (total == start) continue;
            sheet[field.Key] = (long)total;
            sheet[GrantedPrefix + field.Key] = (long)(total - start);
        }
    }

    /// <summary>The entries features put on lists, remembered beside each list. True when a list that is itself a source of features changed.</summary>
    private bool ApplyGrantedLists(Dictionary<string, object> sheet, IReadOnlyList<ActiveFeature> features)
    {
        var changed = false;
        // The feat the background grants beside its skills goes into its list as a grant, which takes no slot (it leaves with the background).
        var backgroundFeat = BackgroundFeatOf(sheet);
        var targets = features.SelectMany(f => f.Adds.Select(a => a.To))
            .Concat(backgroundFeat != null ? new[] { backgroundFeat.List } : Array.Empty<string>())
            .Concat(sheet.Keys.Where(k => k.StartsWith(GrantedPrefix, StringComparison.Ordinal) && sheet[k] is not (long or int or double)).Select(k => k[GrantedPrefix.Length..]))
            .Distinct(StringComparer.Ordinal)
            .Where(to => to.Length > 0 && RankTargetOf(to) == null) // a ranked list's grants live in the evaluation only (EvaluateRanks), never on the sheet
            .ToList();

        // What the player picked for the choices over a list's entries (adds[].choice on a list of Library entries): granted like fixed entries.
        var picked = features.Any(f => f.Adds.Any(IsEntryChoice)) ? ResolveEntryChoices(features.Where(f => !f.OnKind), sheet) : new List<EntryChoiceState>();
        foreach (var to in targets)
        {
            var list = Rules.Lists.FirstOrDefault(l => l.Key == to);
            var granted = new List<string>();
            foreach (var feature in features)
            {
                foreach (var add in feature.Adds.Where(a => a.To == to))
                {
                    if (!AddApplies(feature, add)) continue;
                    granted.AddRange(add.Entries.Select(e => list == null ? e : EntryId(list.TargetEntityType, e)).OfType<string>());
                }
            }

            granted.AddRange(picked.Where(p => p.Add.To == to).SelectMany(p => p.Valid));
            if (backgroundFeat is { FeatId: { Length: > 0 } featId } && backgroundFeat.List == to) granted.Add(list == null ? featId : EntryId(list.TargetEntityType, featId) ?? featId);

            granted = granted.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var before = RawList(sheet, GrantedPrefix + to);
            var held = RawList(sheet, to);
            var heldBefore = held.ToList();
            string IdOf(string raw) => list == null ? raw : ParsePick(raw).Id;
            // Off: what was added before and is granted no more (one copy of a repeatable entry: the player's own copies stay). On: what is granted and not there yet
            // (a repeatable entry the player already holds is granted one more copy, once: it is in the remembered list from then on).
            bool Repeats(string id) => list != null && resolver.Resolve(list.TargetEntityType, id) is { } entry && IsRepeatable(list, entry);
            foreach (var id in before.Where(id => !granted.Contains(id, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Repeats(id))
                {
                    var last = held.FindLastIndex(raw => IdOf(raw).Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (last >= 0) held.RemoveAt(last);
                }
                else
                {
                    held.RemoveAll(raw => IdOf(raw).Equals(id, StringComparison.OrdinalIgnoreCase));
                }
            }

            var added = before.Where(id => granted.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var id in granted.Where(id => !held.Any(raw => IdOf(raw).Equals(id, StringComparison.OrdinalIgnoreCase)) || (Repeats(id) && !before.Contains(id, StringComparer.OrdinalIgnoreCase))))
            {
                held.Add(id);
                added.Add(id);
            }

            if (held.Count > 0 || sheet.ContainsKey(to)) sheet[to] = held.Cast<object>().ToList();
            if (added.Count > 0) sheet[GrantedPrefix + to] = added.Cast<object>().ToList();
            else sheet.Remove(GrantedPrefix + to);
            changed |= !held.SequenceEqual(heldBefore, StringComparer.Ordinal) && Rules.Features.Any(f => f.List == to);
        }

        return changed;
    }

    /// <summary>Evaluates a live view (<see cref="SheetConditions.LiveView"/>) the way the sheet page does its own: what the conditions that hold now grant the
    /// Number fields (speed -10) is put on first, in place of what the stored sheet had of them, so a table status or a value at the table reaches those
    /// fields too. Works on <paramref name="live"/>, which must be a copy made for evaluating; the stored sheet is never passed here.</summary>
    public SheetEvaluation EvaluateLive(Dictionary<string, object> live, ILinkedSheets? linked = null)
    {
        StripGranted(live);
        // A host that can weigh the gear (it has a library) does not trust the stored derived key, which may be older than the items; one with none keeps the stored key.
        if (resolver is not NullEntryResolver) ApplyCarriedConditions(live);
        ApplyGranted(live);
        return Evaluate(live, linked);
    }

    /// <summary>Whether an <c>adds</c> item has reached its level: the sheet value the feature's levels are compared with is at or above it.</summary>
    private static bool AddApplies(ActiveFeature feature, FeatureAdd add) =>
        !add.Level.HasValue || (feature.LevelKey == null ? null : ToDouble(feature.View.GetValueOrDefault(feature.LevelKey))) >= add.Level;

    // An entry a feature names by id, or by the name a writer knows it by.
    private string? EntryId(string type, string named) =>
        resolver.Resolve(type, named)?.Id
        ?? resolver.Candidates(type).FirstOrDefault(c => c.Id.Equals(named, StringComparison.OrdinalIgnoreCase) || c.Name.Equals(named, StringComparison.OrdinalIgnoreCase))?.Id;

    /// <summary>Writes the features' counters to the sheet, as the slot pools are written: a counter that just appeared or grew
    /// starts with the new uses available, and one whose feature is gone leaves the sheet.</summary>
    public void ApplyCounters(Dictionary<string, object> sheet, SheetEvaluation evaluation)
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var counter in evaluation.Counters)
        {
            keep.Add(counter.Key);
            keep.Add(counter.MaxKey);

            // A counter that gained a key (or took another) keeps what was spent: the value under the old key moves across, once,
            // since the sweep below drops the old keys.
            if (!sheet.ContainsKey(counter.Key) && counter.LegacyKeys?.FirstOrDefault(sheet.ContainsKey) is { } legacy)
            {
                sheet[counter.Key] = sheet[legacy];
                if (sheet.TryGetValue(legacy + UsesMaxSuffix, out var oldMax)) sheet[counter.MaxKey] = oldMax;
            }

            var previousMax = YamlValues.GetInt(sheet, counter.MaxKey);
            var current = YamlValues.GetInt(sheet, counter.Key);
            sheet[counter.MaxKey] = (long)counter.Max;
            if (current == null) current = counter.Max;
            else if (previousMax.HasValue && counter.Max > previousMax.Value) current += counter.Max - previousMax.Value;
            // A lower maximum caps what is left; no change to the build ever refills a counter.
            sheet[counter.Key] = (long)Math.Clamp(current.Value, 0, counter.Max);
            sheet[counter.Key + UsesLabelSuffix] = counter.Label;
            keep.Add(counter.Key + UsesLabelSuffix);
            if (counter.Recovers is { Count: > 0 } recovers)
            {
                sheet[counter.Key + UsesRestSuffix] = FeatureRecovery.Encode(recovers);
                keep.Add(counter.Key + UsesRestSuffix);
            }
        }

        // While a link is unknown the counters its features own cannot be told from stale ones, so every key no own feature claims stays as stored.
        // A known link whose linked sheet no longer holds the entry (or whose actor is gone) is an ordinary absence: its counters are stale.
        if (evaluation.LinksUnknown) return;
        foreach (var stale in sheet.Keys.Where(k => k.StartsWith(UsesPrefix, StringComparison.Ordinal) && !keep.Contains(k)).ToList()) sheet.Remove(stale);
    }
}
