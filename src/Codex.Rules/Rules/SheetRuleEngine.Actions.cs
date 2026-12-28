using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// One way to pay for an action: spend <see cref="Amount"/> from the resource pool whose sheet key is <see cref="Key"/>, or
/// nothing at all (<see cref="Free"/>, no key). A pool is any spendable sheet counter with an optional maximum beside it
/// (<see cref="MaxKey"/>): one level of a slot pool (<c>slots_3</c>), a feature's counter of uses (<c>uses_{key}</c>), and
/// later a free casting's own counter. <see cref="Damage"/> is the dice the action rolls when paid this way (for a slot, more
/// for a higher level). <see cref="Label"/> names the pool in the system's language (a slot's unit, a feature's name) for the
/// owner to translate; a slot cost is also told apart by <see cref="Slot"/> and <see cref="Level"/>.
/// <para>New ways to pay are new sources of costs (built with <see cref="OfSlot"/>, <see cref="OfCounter"/>,
/// <see cref="FromPool"/>, <see cref="Nothing"/>), never a new kind the Actions panel has to learn.</para>
/// </summary>
/// <param name="Key">The pool's sheet key; null: the cost is free.</param>
/// <param name="Amount">How much using it spends (0 when free).</param>
/// <param name="MaxKey">The sheet key of the pool's maximum, or null when the pool has none.</param>
/// <param name="Label">The pool's name in the system's language, or null.</param>
/// <param name="Damage">The dice when paid this way, with every bonus in; null: none.</param>
public sealed record ActionCost(string? Key, int Amount, string? MaxKey, string? Label, string? Damage)
{
    /// <summary>The slot pool, when this cost is a slot of it; null for any other pool or none.</summary>
    public SlotPoolRule? Slot { get; init; }

    /// <summary>The slot's level when <see cref="Slot"/> is set; 0 otherwise.</summary>
    public int Level { get; init; }

    /// <summary>For a slot a preparing caster prepared the spell in (<see cref="SlotPoolRule.Prepared"/>): the slot's place among those of its level, from 1; 0 for any other cost. The cost's own
    /// key is then that slot's counter, so spending it spends that slot only.</summary>
    public int PreparedIndex { get; init; }

    /// <summary>Whether this is one prepared slot (see <see cref="PreparedIndex"/>).</summary>
    public bool IsPrepared => PreparedIndex > 0;

    /// <summary>The entry's other dice (<see cref="SheetAction.Alternatives"/>) when paid this way; null: the action's own.</summary>
    public IReadOnlyDictionary<string, string>? Alternatives { get; init; }

    /// <summary>The damage it leaves on its target when paid this way (<see cref="SheetAction.Lasting"/>).</summary>
    public LastingDamage? Lasting { get; init; }

    /// <summary>The maximum to assume when the sheet holds none under <see cref="MaxKey"/> (a feature counter's evaluated
    /// maximum); null: 0, so a pool with no maximum on the sheet has nothing left.</summary>
    public int? FallbackMax { get; init; }

    /// <summary>Nothing to spend: an at-will use or a ritual.</summary>
    public bool Free => Key == null;

    /// <summary>A stable name for picking this cost among an action's (the pool's key, or "free").</summary>
    public string Id => Key ?? FreeId;

    public const string FreeId = "free";

    /// <summary>The label of a free cost that is an at-will casting (a granted spell with no limit), told apart so the picker can say "At will".</summary>
    public const string AtWillLabel = "at will";

    /// <summary>One slot of <paramref name="pool"/> at <paramref name="level"/>.</summary>
    public static ActionCost OfSlot(SlotPoolRule pool, int level, string? damage) =>
        new(pool.KeyFor(level), 1, pool.MaxKeyFor(level), pool.UnitName, damage) { Slot = pool, Level = level };

    /// <summary>The <paramref name="index"/>th prepared slot of <paramref name="pool"/> at <paramref name="level"/>: its own counter of one, which a new sheet has not written yet (so it reads as unspent).</summary>
    public static ActionCost OfPreparedSlot(SlotPoolRule pool, int level, int index, string? damage) =>
        new(pool.SpentKeyFor(level, index), 1, pool.SpentMaxKeyFor(level, index), pool.UnitName, damage) { Slot = pool, Level = level, PreparedIndex = index, FallbackMax = 1 };

    /// <summary><paramref name="amount"/> from a feature's counter of uses, read as the Table card's Use and Regain read it.</summary>
    public static ActionCost OfCounter(FeatureCounter counter, int amount, string? damage) =>
        new(counter.Key, amount, counter.MaxKey, counter.Label, damage) { FallbackMax = counter.Max };

    /// <summary><paramref name="amount"/> from any pool by its key.</summary>
    public static ActionCost FromPool(string key, int amount, string? maxKey, string? label, string? damage) => new(key, amount, maxKey, label, damage);

    /// <summary>A cost of nothing.</summary>
    public static ActionCost Nothing(string? label, string? damage) => new(null, 0, null, label, damage);

    /// <summary>What is left in the pool, read through <paramref name="value"/> (a sheet key's value, or null when the sheet has
    /// none): an unset pool is full, and it never reads below 0 or above its maximum. Null for a free cost.</summary>
    public int? Left(Func<string, int?> value)
    {
        if (Key == null) return null;
        if (MaxKey == null) return Math.Max(value(Key) ?? 0, 0);
        var max = value(MaxKey) ?? FallbackMax ?? 0;
        return Math.Clamp(value(Key) ?? max, 0, Math.Max(max, 0));
    }

    /// <summary>Whether the pool has <see cref="Amount"/> left now; a free cost always can.</summary>
    public bool CanPay(Func<string, int?> value) => Left(value) is not { } left || left >= Amount;
}

/// <summary>A technique of an action's entry (<see cref="EntryTechnique"/>): its label and word as the system writes them, the entry that explains it, and its number for this character.</summary>
public sealed record ActionTechnique(string Label, string Word, ContentEntry? Rule, string? NumberLabel, int? Number);

/// <summary>
/// Something the sheet can do with a roll (<see cref="SheetRules.Actions"/>): cast a picked spell, attack with a held weapon.
/// <see cref="Attack"/> is the kind of attack roll it starts with (null: none), <see cref="SaveAttribute"/> the saving throw it
/// asks for, <see cref="Damage"/> its dice with every bonus already in (<c>1d8+3</c>), or a plain number for an entry
/// without dice. An entry of level 1 or more needs one of <see cref="Costs"/>; with none the sheet has no slot for it. Each
/// cost spends from a resource pool (a slot level today) or nothing; see <see cref="ActionCost"/>.
/// </summary>
public sealed record SheetAction(
    ActionSource Source,
    ContentEntry Entry,
    int Level,
    string? Attack,
    int? AttackBonus,
    string? SaveAttribute,
    int? SaveDc,
    string? Damage,
    string? DamageType,
    bool Heals,
    IReadOnlyList<ActionCost> Costs,
    IReadOnlyDictionary<string, string> Alternatives)
{
    /// <summary>Using it goes through one of <see cref="Costs"/>: an entry of a level its source pays with slots (even when the
    /// sheet has no slot for it, so there is nothing to pick), or any action that has costs.</summary>
    public bool Spends => (Level > 0 && Source.Spends.Count > 0) || Costs.Count > 0;

    /// <summary>It is paid for and has several ways to roll (a spell cast with one, two or three actions): using it only spends, and the player then picks which dice.</summary>
    public bool PicksDice => Spends && Attack == null && Alternatives.Count > 0;

    /// <summary>How many of this action a turn allows, from the source's <c>count</c>; null when it names none or fails.</summary>
    public int? Count { get; init; }

    /// <summary>How many separate attacks one use makes at the sheet's level (the beams of a cantrip), from the entry's <c>timesAtLevels</c>; null for one. Each is rolled by itself.</summary>
    public int? Times { get; init; }

    /// <summary>A line of text the action shows beside its numbers, from the row's own note field (<see cref="ActionRows.Note"/>); null when the source has no rows or the row has none.</summary>
    public string? Note { get; init; }

    /// <summary>Set when a feature's group pick, a named entry (a favored weapon) or counting as another category raised the rank the attack and damage were worked out with
    /// (<see cref="RankLookup.ByGroup"/>, <see cref="RankLookup.ByEntry"/>, <see cref="RankLookup.AsCategory"/>): which feature, which group, which rank. Null when the entry's own rank stands.</summary>
    public RankOrigin? RankFrom { get; init; }

    /// <summary>The lowest die face that is a critical hit, from the source's <c>critical</c>; null when it names none or fails.</summary>
    public int? Critical { get; init; }

    /// <summary>The always-on numbers features added to <see cref="AttackBonus"/> and to the damage (<see cref="Damage"/>, each slot's, each
    /// alternative's), each with its source. Dice amounts are not here: they wait for the roll (<see cref="SheetRuleEngine.Bonuses"/>).</summary>
    public IReadOnlyList<ActionBonus> Bonuses { get; init; } = Array.Empty<ActionBonus>();

    /// <summary>The tick boxes of extra damage dice this action's damage roll offers (<see cref="ActionSource.DamageDice"/>): not in <see cref="Damage"/>, which holds the
    /// always-on dice and numbers only. <see cref="SheetRuleEngine.OptIns"/> offers them on the roll site of this entry.</summary>
    public IReadOnlyList<ActionDiceOffer> DamageDice { get; init; } = Array.Empty<ActionDiceOffer>();

    /// <summary>The tick boxes that replace this attack's multiple attack penalty while ticked (<see cref="MultipleAttackVariant.OptIn"/>): one per label, the penalties the most favourable of the variants that apply to this
    /// entry now. Empty when the system has none or none applies. The Actions panel offers them and the roll's attack bonus carries the one ticked.</summary>
    public IReadOnlyList<AttackPenaltyOffer> AttackPenalties { get; init; } = Array.Empty<AttackPenaltyOffer>();

    /// <summary>What the entry does on a critical success for this sheet (<see cref="ActionSource.CriticalEffects"/>): its weapon group's effect, and what the player must make true for it, when
    /// a feature of the sheet gives it. Null when the sheet has none for this entry. Shown on the action and said in a graded critical success; nothing is applied.</summary>
    public CriticalEffect? CriticalEffect { get; init; }

    /// <summary>What the character may do with this entry because they picked it in the source's <c>technique</c> list (a weapon's mastery property); null for none.</summary>
    public ActionTechnique? Technique { get; init; }

    /// <summary>What a saved throw does to the damage, from the entry's <c>use.onSave</c>: <see cref="SaveDamage.Half"/>, <see cref="SaveDamage.None"/>, or null when only the entry's text says.</summary>
    public string? OnSave { get; init; }

    /// <summary>The damage it leaves on its target besides the roll, from the entry's <c>use.lasting</c> (persistent fire), with what the character's level adds; null for none.</summary>
    public LastingDamage? Lasting { get; init; }

    /// <summary>The conditions it puts on its target, from the entry's <c>use.conditions</c>: offered to the GM with the roll, never put on by themselves.</summary>
    public IReadOnlyList<ImposedCondition> Conditions { get; init; } = Array.Empty<ImposedCondition>();

    /// <summary>What lasts of it is held up by the user's concentration (the entry's own <c>concentration</c>).</summary>
    public bool Concentrates { get; init; }

    /// <summary>What it costs of a turn, or how long it takes (<see cref="ActionSource.TimeProperty"/>), in the system's words; null when the source names no time.</summary>
    public string? Takes { get; init; }

    /// <summary>Its whole point is a condition: nothing is rolled to use it, neither an attack nor dice.</summary>
    public bool OnlyConditions => Conditions.Count > 0 && Attack == null && Alternatives.Count == 0 && !HasDice(Damage) && Costs.All(c => !HasDice(c.Damage));

    /// <summary>The label of the other way this attack is made (<see cref="ActionSource.Ways"/>: a hatchet <c>thrown</c>), the system's own word; null for the entry's own attack.</summary>
    public string? Way { get; init; }

    /// <summary>The attribute the attack is made with (the best of the entry's), and the one its damage runs on; null when the system names none.</summary>
    public string? AttackAttribute { get; init; }
    public string? DamageAttribute { get; init; }

    /// <summary>What the weapon's traits do to the damage of a critical hit (<see cref="DiceConventions.TraitDice"/>); null when they do nothing.</summary>
    public CriticalDice? CriticalDice { get; init; }

    /// <summary>The <see cref="ActionBonus.Roll"/> of a bonus to the attack roll.</summary>
    public const string AttackRoll = "attack";

    /// <summary>The <see cref="ActionBonus.Roll"/> of a bonus to the damage.</summary>
    public const string DamageRoll = "damage";

    /// <summary>Whether an expression has dice to roll; a plain number is shown, not rolled.</summary>
    public static bool HasDice(string? expression) => expression != null && expression.Contains('d', StringComparison.OrdinalIgnoreCase);
}

/// <summary>A tick box that swaps the multiple attack penalty (<see cref="SheetAction.AttackPenalties"/>): <see cref="Label"/> is the variant's text (a system word) and <see cref="Penalties"/> what the 1st, 2nd and later
/// attacks add while it is ticked, one per attack of the system's own table.</summary>
public sealed record AttackPenaltyOffer(string Label, IReadOnlyList<int> Penalties);

/// <summary>One tick box of extra damage dice on an action's damage roll: <see cref="Id"/> (<see cref="OptInIds.ActionDice"/>), the text it says (<see cref="Label"/>), the dice
/// as the roll appends them (<see cref="Amount"/>, <c>+2d6</c>), the feature that gives them (<see cref="Source"/>) and the roll target it reaches (<c>damage.entry.{id}</c>).</summary>
public sealed record ActionDiceOffer(string Id, string Label, string Amount, string Source, OptInDefinition Definition, string Target);

public sealed partial class SheetRuleEngine
{
    private static readonly Regex EachDie = new(@"[0-9]*d(?<sides>[0-9]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DieWithOptionalCount = new(@"^(?<count>[0-9]*)[dD](?<sides>[0-9]+)(?<rest>.*)$", RegexOptions.Compiled);
    private static readonly Regex LabeledTerm = new(@"(?<count>[0-9]+)d(?<die>[0-9]+\[[^\]]+\])", RegexOptions.Compiled);
    private static readonly Regex LeadingDice =new(@"^(?<count>[0-9]+)d(?<sides>[0-9]+)(?<rest>.*)$", RegexOptions.Compiled);

    /// <summary>The sources of a sheet kind's own actions (<see cref="SheetKindDefinition.Actions"/>), for a sheet the rules do not apply to: the kind-only engine reads these where the
    /// rules' engine reads <c>sheetRules.actions</c>. None for any other sheet.</summary>
    private IReadOnlyList<ActionSource> KindActionSources(IReadOnlyDictionary<string, object> sheet) =>
        Rules == null && SheetLayout.KindOf(system, sheet) is { Actions.Count: > 0 } kind ? kind.Actions : Array.Empty<ActionSource>();

    private void EvaluateActions(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result) => EvaluateActions(sheet, result, Rules!.Actions);

    /// <summary>The number a roll site adds to an action: with the rules, what features and conditions add (<see cref="SiteBonus(SheetEvaluation, RollSite)"/>); on a kind they do not apply to, what the kind's
    /// model adds for the site's targets that none of its values already counts (<see cref="SheetModel.SiteModifier"/>), so a condition aimed at <c>attack.ranged</c> reaches a ranged row.</summary>
    private RollSiteBonus ActionSite(SheetEvaluation result, RollSite site, SheetModel? kindModel) =>
        kindModel == null ? SiteBonus(result, site) : new RollSiteBonus((int)Math.Floor(kindModel.SiteModifier(site.Targets)), Array.Empty<RollBonus>(), Array.Empty<RollDice>());

    private void EvaluateActions(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, IReadOnlyList<ActionSource> sources, ILinkedSheets? linked = null, SheetModel.LinkCache? links = null)
    {
        if (sources.Count == 0) return;
        var kindModel = Rules == null ? new SheetModel(system, resolver, sheet, linked, links ?? new SheetModel.LinkCache()) : null;

        var values = FormulaContext(sheet);
        foreach (var (key, value) in result.Derived)
        {
            if (IsIdentifier(key) && ToDouble(value) is { } number) values[key] = number;
        }

        var caster = result.Spellcasting.OrderByDescending(s => s.AttackBonus).FirstOrDefault();
        values["castAttack"] = caster?.AttackBonus ?? 0;
        values["castSave"] = caster?.SaveDc ?? 0;
        values["castMod"] = caster == null ? 0 : ModifierOf(sheet, result, caster.Attribute);

        var weaponTraining = Rules?.Proficiencies is { } training ? TrainingOf(sheet, FirstClass(sheet, result, training.ClassField), training.WeaponProperty, training) : null;
        // The group picks of the features the sheet has (asked for by an action's rank.byGroup): a pending choice each until the player picks.
        var groupPicks = sources.Any(a => a.Rank?.ByGroup != null) ? EvaluateGroupPicks(sheet, result) : new List<GroupPick>();

        foreach (var source in sources)
        {
            var failed = false;
            int? Number(string? formula, IReadOnlyDictionary<string, double> names)
            {
                if (string.IsNullOrWhiteSpace(formula)) return null;
                try
                {
                    return (int)EvaluateFormula(sheet, names, formula);
                }
                catch (Exception)
                {
                    if (!failed) result.Warnings.Add(FormulaError(source.Key, source.Label));
                    failed = true;
                    return null;
                }
            }

            foreach (var (entry, way) in ActionEntries(source, result, sheet).SelectMany(e => WaysOf(source, e)))
            {
                var use = YamlValues.Normalize(Property(entry, source.Property)) as Dictionary<string, object> ?? new Dictionary<string, object>();
                if (way != null)
                {
                    use = new Dictionary<string, object>(use);
                    if (way.As != null) use["attack"] = way.As;
                    if (way.Abilities.Count > 0) use["abilities"] = way.Abilities.Cast<object>().ToList();
                }

                var names = new Dictionary<string, double>(values, StringComparer.Ordinal);
                RankOrigin? rankFrom = null;
                var abilities = AttributesNamedIn(use.GetValueOrDefault("abilities"));
                names["abilityMod"] = abilities.Count == 0 ? 0 : abilities.Max(a => ModifierOf(sheet, result, a));
                names["trained"] = Rules?.Proficiencies is not { } proficiencies || (weaponTraining != null && WeaponTrained(entry, weaponTraining, proficiencies)) ? 1 : 0;
                // Bound for every action once any has a rank, so a formula naming it never fails on an action without one (it is 0 there).
                if (sources.Any(a => a.Rank != null))
                {
                    names["rankValue"] = 0;
                    names["rankIndex"] = 0;
                }

                if (source.Rank is { } rankLookup)
                {
                    var rankKey = Property(entry, rankLookup.Property)?.ToString();
                    var held = rankKey != null && result.Ranked.TryGetValue(rankLookup.List, out var rankScores)
                        ? rankScores.FirstOrDefault(s => s.Key.Equals(rankKey, StringComparison.OrdinalIgnoreCase))
                        : null;
                    // A group pick or a named entry may raise it; the number the attack and the damage formulas read is then the raised rank's.
                    var raised = RaisedRank(rankLookup, entry, use.GetValueOrDefault("attack")?.ToString(), rankKey, held?.Rank ?? 0, held?.RankBonus ?? 0, groupPicks, sheet, result);
                    rankFrom = raised.From;
                    names["rankValue"] = raised.Value;
                    names["rankIndex"] = raised.Index;
                }

                var level = source.LevelProperty == null ? 0 : (int)(ToDouble(Property(entry, source.LevelProperty)) ?? 0);
                var attack = use.GetValueOrDefault("attack")?.ToString();
                var saveAttribute = AttributesNamedIn(use.GetValueOrDefault("save")).FirstOrDefault();
                // An entry whose use map names neither is cast against the defense its own text names (a spell's "Will", or "AC" for an attack roll).
                if (attack == null && saveAttribute == null && source.Defense is { } defense && Property(entry, defense.Property)?.ToString() is { } defenseText)
                {
                    var words = DefenseWords.Matches(defenseText).Select(m => m.Value).ToList();
                    if (words.Any(w => defense.Attack.Contains(w, StringComparer.OrdinalIgnoreCase))) attack = SpellAttackKind;
                    saveAttribute = words.Select(w => defense.Saves.FirstOrDefault(s => s.Key.Equals(w, StringComparison.OrdinalIgnoreCase)).Value).FirstOrDefault(a => a != null);
                }

                var dice = use.GetValueOrDefault("damage")?.ToString()?.Replace(" ", "");
                if (dice != null && ReachedAt(use.GetValueOrDefault("atLevels"), source, names) is { } reached) dice = reached.Replace(" ", "");

                if (dice != null && source.Inventory != null) dice = WeaponDice(result, entry, dice);
                // The number of dice the sheet rolls for the entry (a creature's grows with its stage), in place of the count the entry names.
                // A die written without a count (d8) is one, and the die's letter may be either case (1D8).
                if (dice != null && Number(source.DiceCount, names) is { } diceCount && DieWithOptionalCount.Match(dice) is { Success: true } leading)
                {
                    dice = $"{Math.Max(diceCount, 1).ToString(CultureInfo.InvariantCulture)}d{leading.Groups["sides"].Value}{leading.Groups["rest"].Value}";
                }

                var heals = use.GetValueOrDefault("heals") is true;
                // What features add to this action's attack and damage rolls (docs/ROLL_BONUSES_DESIGN.md): the always-on numbers are worked out here,
                // the dice wait for the roll. Healing is not damage: the dice of a cure are not a damage roll, so the damage targets leave them alone.
                // Of several attributes (finesse) the attack is made with the one that comes out best, what weakens one of them counted.
                var (attackAttribute, attackSite) = attack == null ? (null, RollSiteBonus.None) : abilities.Cast<string?>().DefaultIfEmpty(null)
                    .Select(a => (Attribute: a, Site: ActionSite(result, AttackSiteOf(source, attack, entry.Id, a), kindModel)))
                    .MaxBy(a => (a.Attribute == null ? 0 : ModifierOf(sheet, result, a.Attribute)) + a.Site.Number);
                if (attackAttribute != null) names["abilityMod"] = ModifierOf(sheet, result, attackAttribute);
                // The first variant that fits the entry replaces the source's damage bonus; each addition whose feature the sheet has adds to it.
                var damageVariant = source.DamageVariants.FirstOrDefault(v => VariantFits(v, entry, attack));
                var damageSite = !heals && (dice != null || use.ContainsKey("alternatives")) ? ActionSite(result, DamageSiteOf(source, attack, entry.Id, damageVariant?.Attribute), kindModel) : RollSiteBonus.None;
                var damageFormula = damageVariant?.Bonus ?? source.DamageBonus;
                // An item's own bonus (a +1 sword) goes to its attack rolls and its damage.
                var magic = source.Inventory == null ? 0 : (int)(ToDouble(use.GetValueOrDefault("bonus")) ?? 0);
                var additions = source.DamageAdditions.Where(a => a.Choice is { } choice ? ChoiceHolds(new ChoiceGate { Choice = choice, Is = entry.Id }, a.Feature, null, result)
                    : result.Features.Any(f => f.Name == a.Feature)).Sum(a => Number(a.Bonus, names) ?? 0);
                var bonus = (Number(damageFormula, names) ?? 0) + additions + (use.GetValueOrDefault("addAbility") is true ? Number(source.AbilityBonus, names) ?? 0 : 0) + damageSite.Number + magic;
                var perSlot = use.GetValueOrDefault("perSlot")?.ToString();
                var slotStep = Math.Max((int)(ToDouble(use.GetValueOrDefault("slotStep")) ?? 1), 1);
                // A spell that grows only at named slot levels names what it rolls from each on; the highest one reached stands in for the entry's own.
                var ownLevel = level > 0 || source.AutoLevel == null ? level : (int)(ToDouble(Property(entry, source.AutoLevel.Property)) ?? 0);
                object? ReachedSlot(string part, int above) => use.GetValueOrDefault("atSlots") is not Dictionary<string, object> steps ? null
                    : steps.Where(s => ToDouble(s.Key) <= ownLevel + above).OrderByDescending(s => ToDouble(s.Key)).Select(s => (s.Value as Dictionary<string, object>)?.GetValueOrDefault(part)).FirstOrDefault(v => v != null);
                string? DiceAt(int above) => dice == null ? null : WithBonus(AtLeast(MoreDice(ReachedSlot("damage", above)?.ToString()?.Replace(" ", "") ?? dice, perSlot, above / slotStep), null), bonus);
                // Dice that count for no less than a number (Great Weapon Fighting), for the entry's own dice or for those of another way to hold it.
                string AtLeast(string rolled, string? alternative) =>
                    source.LeastDice.Where(r => string.Equals(r.Alternative, alternative, StringComparison.OrdinalIgnoreCase) && VariantFits(new DamageVariant { Attack = r.Attack, Property = r.Property, Has = r.Has }, entry, attack)
                        && result.Features.Any(f => IsNamedFeature(f, r.Feature, null))).Select(r => r.Least).DefaultIfEmpty(0).Max() is > 0 and var least && !heals
                        ? EachDie.Replace(rolled, m => m.Value + "min" + Math.Min(least, int.Parse(m.Groups["sides"].Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture)) : rolled;
                // What an entry that takes no slot gains by itself as the character grows (a cantrip).
                var grown = source.AutoLevel is { } auto && Number(auto.Formula, names) is { } usedAt ? Math.Max(usedAt - (int)(ToDouble(Property(entry, auto.Property)) ?? 0), 0) : 0;
                // Extra dice the roller ticks (a precision die): offered beside the roll, never part of the dice above.
                var diceOffers = heals || dice == null || source.DamageDice.Count == 0
                    ? Array.Empty<ActionDiceOffer>()
                    : DamageDiceOffers(source, entry, attack, dice, result, formula => Number(formula, names));

                // The effect a critical success may add (a weapon group's), for an attack roll only.
                var criticalEffect = attack == null || heals || source.CriticalEffects == null ? null
                    : CriticalEffectOf(source, entry, attack, dice, (int)names.GetValueOrDefault("rankIndex"),
                        system.FieldRoles.Level is { } levelName && names.TryGetValue(levelName, out var sheetLevel) ? sheetLevel : null, sheet, result);

                Dictionary<string, string> AlternativesAt(int above)
                {
                    var gains = use.GetValueOrDefault("alternativesPerSlot") as Dictionary<string, object>;
                    string Of(string key, string other) =>
                        WithBonus(AtLeast(MoreDice(source.Inventory == null ? other : WeaponDice(result, entry, other), gains?.GetValueOrDefault(key)?.ToString(), above / slotStep), key), bonus);
                    return (ReachedSlot("alternatives", above) ?? use.GetValueOrDefault("alternatives")) is Dictionary<string, object> others
                        ? others.Where(o => o.Value != null).ToDictionary(o => o.Key, o => Of(o.Key, o.Value.ToString()!.Replace(" ", "")))
                        : new Dictionary<string, string>();
                }

                LastingDamage? LastingAt(int above)
                {
                    if (heals || LastingDamage.ConditionOf(system) == null || use.GetValueOrDefault("lasting") is not Dictionary<string, object> left || left.GetValueOrDefault("damage")?.ToString()?.Replace(" ", "") is not { Length: > 0 } own) return null;
                    var step = Math.Max((int)(ToDouble(left.GetValueOrDefault("slotStep")) ?? slotStep), 1);
                    var more = left.GetValueOrDefault("perSlot")?.ToString();
                    return new LastingDamage(MoreDice(own, more, above / step),
                        left.GetValueOrDefault("type")?.ToString(),
                        left.GetValueOrDefault("on") is Dictionary<string, object> on ? on.ToDictionary(o => o.Key, o => ToDouble(o.Value) ?? 0) : null);
                }

                var costs = new List<ActionCost>();
                var higherSlotsAllowed = source.HigherSlots is not { } rule
                    || (FirstClass(sheet, result, rule.Field) is { } casterClass && casterClass.Properties.GetValueOrDefault(rule.Property)?.ToString() is { } kind && kind.Equals(rule.Equals, StringComparison.OrdinalIgnoreCase));
                if (level > 0)
                {
                    foreach (var pool in source.Spends.Select(k => result.SlotPools.FirstOrDefault(p => p.Rule.Key == k)).OfType<SlotPool>())
                    {
                        // A preparing caster pays with the slots the spell was prepared in, at those slots' level (the spell heightened if that is higher); a spell prepared nowhere has none.
                        if (pool.Prepared)
                        {
                            foreach (var slot in result.PreparedSlots.Where(s => s.Rule == pool.Rule && s.Level >= level && s.Spell != null && s.Spell.Type == entry.Type && s.Spell.Id == entry.Id))
                            {
                                costs.Add(ActionCost.OfPreparedSlot(pool.Rule, slot.Level, slot.Index, DiceAt(slot.Level - level)) with { Alternatives = AlternativesAt(slot.Level - level), Lasting = LastingAt(slot.Level - level) });
                            }

                            continue;
                        }

                        foreach (var (slotLevel, max) in pool.Max.OrderBy(m => m.Key))
                        {
                            if (slotLevel < level || max <= 0 || (slotLevel > level && !higherSlotsAllowed)) continue;
                            costs.Add(ActionCost.OfSlot(pool.Rule, slotLevel, DiceAt(slotLevel - level)) with { Alternatives = AlternativesAt(slotLevel - level), Lasting = LastingAt(slotLevel - level) });
                        }
                    }
                }

                // A source with a pool of its own (focus points) spends from it, whatever the entry's level.
                if (source.SpendsPool is { Key.Length: > 0 } extra)
                {
                    costs.Add(ActionCost.FromPool(extra.Key, extra.Amount, extra.MaxKey ?? extra.Key + SheetModel.MaxSuffix, extra.Label, DiceAt(grown)) with { Alternatives = AlternativesAt(grown), Lasting = LastingAt(grown) });
                }

                // A free casting (a feature's adds[].free) is one more way to pay, after the slots: the spell at its own level, no upcasting.
                foreach (var cast in result.FreeCastings.Where(f => f.SpellId.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    var own = dice == null ? null : WithBonus(dice, bonus);
                    var cost = cast.Counter is { } counter ? ActionCost.OfCounter(counter, 1, own) : ActionCost.Nothing(ActionCost.AtWillLabel, own);
                    if (costs.All(c => c.Id != cost.Id)) costs.Add(cost);
                }

                var alternatives = AlternativesAt(grown);

                // A trait may name the die of another way to hold the weapon (two hands), or what a critical hit adds: read from the entry, never from its translation.
                var weaponTraits = dice == null || heals || system.Dice.TraitDice.Count == 0 ? null : Texts(YamlValues.Normalize(Property(entry, "traits")));
                CriticalDice? criticalDice = null;
                if (weaponTraits is { Count: > 0 } && DieWithOptionalCount.Match(dice!) is { Success: true } ownDice)
                {
                    foreach (var traitDie in system.Dice.TraitDice.Where(r => r.Alternative != null && !alternatives.ContainsKey(r.Alternative)))
                    {
                        if (CriticalDamage.Read(weaponTraits, entry.Description, traitDie.Trait) is not { } other) continue;
                        alternatives[traitDie.Alternative!] = WithBonus(string.Create(CultureInfo.InvariantCulture, $"{ownDice.Groups["count"].Value}d{other.Sides}{ownDice.Groups["rest"].Value}"), bonus);
                    }

                    var rolled = ownDice.Groups["count"].Value is { Length: > 0 } written ? int.Parse(written, CultureInfo.InvariantCulture) : 1;
                    criticalDice = CriticalDamage.Of(system, weaponTraits, entry.Description, rolled) is var found && found != CriticalDice.None ? found : null;
                }

                // The first attack variant that fits the entry replaces the source's attack bonus (a finesse attack takes the better attribute).
                var attackFormula = source.AttackVariants.FirstOrDefault(v => VariantFits(v, entry, attack))?.Bonus ?? source.AttackBonus;
                result.Actions.Add(new SheetAction(source, entry, level,
                    attack, attack == null ? null : Number(attackFormula, names) is { } toHit ? toHit + attackSite.Number + magic : null,
                    saveAttribute, saveAttribute == null ? null : Number(source.SaveDc, names),
                    DiceAt(grown),
                    use.GetValueOrDefault("damageType")?.ToString(),
                    heals,
                    costs, alternatives)
                {
                    Note = source.Rows != null && Property(entry, source.Rows.Note)?.ToString() is { Length: > 0 } note ? note : null,
                    Count = Number(source.Count, names),
                    Times = attack == null ? null : (int?)ToDouble(ReachedAt(use.GetValueOrDefault("timesAtLevels"), source, names)),
                    Critical = Number(source.Critical, names),
                    RankFrom = rankFrom,
                    DamageDice = diceOffers,
                    AttackPenalties = attack == null ? Array.Empty<AttackPenaltyOffer>() : AttackPenaltyOffers(source, entry, attack, (int)names.GetValueOrDefault("rankIndex"), result),
                    CriticalEffect = criticalEffect,
                    Technique = TechniqueOf(source, entry, result, formula => Number(formula, names)),
                    CriticalDice = criticalDice,
                    OnSave = saveAttribute == null ? null : use.GetValueOrDefault("onSave")?.ToString(),
                    Lasting = LastingAt(grown),
                    Conditions = heals ? Array.Empty<ImposedCondition>() : ImposedCondition.Read(system, use.GetValueOrDefault("conditions")),
                    Concentrates = Property(entry, "concentration")?.ToString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true,
                    Takes = source.TimeProperty == null ? null : TimeOf(Property(entry, source.TimeProperty)?.ToString()),
                    Way = way?.Label,
                    AttackAttribute = attackAttribute,
                    DamageAttribute = damageVariant?.Attribute,
                    Bonuses = attackSite.Bonuses.Select(b => new ActionBonus(SheetAction.AttackRoll, b.Source, (int)b.Amount))
                        .Concat(damageSite.Bonuses.Select(b => new ActionBonus(SheetAction.DamageRoll, b.Source, (int)b.Amount))).ToList()
                });
            }
        }
    }

    // "Reaction, which you take when..." is a reaction, "1 bonus action" a bonus action; "10 minutes" is said as it is.
    private string? TimeOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var bare = text.Trim();
        var named = bare.StartsWith("1 ", StringComparison.Ordinal) ? bare[2..] : bare;
        return Rules?.ActionCosts.Where(c => named.StartsWith(c, StringComparison.OrdinalIgnoreCase) && (named.Length == c.Length || !char.IsLetter(named[c.Length])))
            .MaxBy(c => c.Length) ?? bare.Split(',')[0].Trim();
    }

    /// <summary>The entry's technique, when the sheet's pick allows it. A word no entry explains (a homebrew one) is shown by itself.</summary>
    private ActionTechnique? TechniqueOf(ActionSource source, ContentEntry entry, SheetEvaluation result, Func<string, int?> number)
    {
        if (source.Technique is not { } rules || Property(entry, rules.Property)?.ToString()?.Trim() is not { Length: > 0 } word
            || result.ListPicks.GetValueOrDefault(rules.List)?.Any(p => p.Entry.Type == entry.Type && p.Entry.Id == entry.Id) != true) return null;
        var shown = rules.Numbers.FirstOrDefault(n => n.Value.Equals(word, StringComparison.OrdinalIgnoreCase));
        return new ActionTechnique(rules.Label, word, resolver.Resolve(rules.Text.Type, rules.Text.IdPrefix + word.ToLowerInvariant().Replace(' ', '-')), shown?.Label, shown == null ? null : number(shown.Formula));
    }

    /// <summary>What a map by level (<c>{ 5: 2d10, 11: 3d10 }</c>) holds at the sheet's level: the highest step reached, or null under the first.</summary>
    private string? ReachedAt(object? map, ActionSource source, IReadOnlyDictionary<string, double> names) =>
        map is Dictionary<string, object> steps && (source.ScaleBy ?? system.FieldRoles.Level) is { } scaleBy && names.TryGetValue(scaleBy, out var scale)
            ? steps.Select(s => (At: ToDouble(s.Key), Value: s.Value?.ToString())).Where(s => s.At <= scale && s.Value != null).OrderByDescending(s => s.At).FirstOrDefault().Value
            : null;

    /// <summary>The slots of each pool whose class prepares a spell into each (<see cref="SlotPool.Prepared"/>): the spell the sheet names for the slot (an entry of the source's lists; an id the lists no
    /// longer hold leaves the slot empty) and the spells that may go there, from the sources that spend the pool: an entry of a level of 1 or more, no higher than the slot's.</summary>
    private void EvaluatePreparedSlots(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result)
    {
        foreach (var pool in result.SlotPools.Where(p => p.Prepared))
        {
            var levelOf = new List<(ContentEntry Entry, int Level)>();
            foreach (var source in Rules!.Actions.Where(a => a.LevelProperty != null && a.Spends.Contains(pool.Rule.Key)))
            {
                foreach (var entry in ActionEntries(source, result, sheet))
                {
                    var level = (int)(ToDouble(Property(entry, source.LevelProperty!)) ?? 0);
                    if (level > 0 && levelOf.All(c => c.Entry.Type != entry.Type || c.Entry.Id != entry.Id)) levelOf.Add((entry, level));
                }
            }

            foreach (var (slotLevel, max) in pool.Max.OrderBy(m => m.Key))
            {
                var choices = levelOf.Where(c => c.Level <= slotLevel).Select(c => c.Entry).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                for (var index = 1; index <= max; index++)
                {
                    var id = sheet.GetValueOrDefault(pool.Rule.SpellKeyFor(slotLevel, index))?.ToString();
                    var spell = id == null ? null : choices.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                    result.PreparedSlots.Add(new PreparedSlot(pool.Rule, slotLevel, index, spell, choices));
                }
            }
        }
    }

    /// <summary>The entries a source's actions come from, each once: a spell both prepared and granted is one action.</summary>
    /// <summary>The entry's own attack, then each other way the source offers for it (thrown).</summary>
    private static IEnumerable<(ContentEntry Entry, ActionWay? Way)> WaysOf(ActionSource source, ContentEntry entry)
    {
        yield return (entry, null);
        var attack = (YamlValues.Normalize(Property(entry, source.Property)) as Dictionary<string, object>)?.GetValueOrDefault("attack")?.ToString();
        foreach (var way in source.Ways.Where(w => VariantFits(new DamageVariant { Attack = w.Attack, Property = w.Property, Has = w.Has }, entry, attack))) yield return (entry, way);
    }

    private IEnumerable<ContentEntry> ActionEntries(ActionSource source, SheetEvaluation result, IReadOnlyDictionary<string, object> sheet)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in source.Lists)
        {
            // On a kind the rules do not apply to, a rows source reads the first pick of the list, as the kind's own formulas do (first(type)): the numbers beside it are that pick's.
            var picks = PickedEntries(sheet, result, list);
            foreach (var picked in Rules == null && source.Rows != null ? picks.Take(1) : picks)
            {
                if (source.Where.Any(c => !Holds(c, picked, sheet))) continue;
                if (!seen.Add(picked.Type + "/" + picked.Id)) continue;
                if (source.Rows == null)
                {
                    yield return picked;
                    continue;
                }

                foreach (var row in RowEntries(source, source.Rows, picked)) yield return row;
            }
        }

        if (source.Inventory == null) yield break;
        var equippedOnly = !source.Inventory.Equals("carried", StringComparison.OrdinalIgnoreCase);
        foreach (var item in result.Inventory)
        {
            if (equippedOnly && !item.Equipped) continue;
            if (source.Tag != null && !item.Entry.Tags.Contains(source.Tag, StringComparer.OrdinalIgnoreCase)) continue;
            if (Property(item.Entry, source.Property) == null) continue;
            if (seen.Add(item.Entry.Type + "/" + item.Entry.Id)) yield return item.Entry;
        }

        // What is left with nothing in hand (a fist). A printed creature has only the Strikes its stat block prints.
        if (seen.Count > 0 || IsPrinted(sheet)) yield break;
        foreach (var reference in source.Otherwise)
        {
            if (reference.Split('/', 2) is not [var type, var id] || resolver.Resolve(type, id) is not { } own || Property(own, source.Property) == null) continue;
            if (seen.Add(own.Type + "/" + own.Id)) yield return own;
        }
    }

    /// <summary>The entries picked in a list: the rules' list on a sheet the rules apply to, or a list of the sheet kind (its picks stored as an id, or a map with one) on a sheet they do not. An id the library does not have is left out.</summary>
    private IEnumerable<ContentEntry> PickedEntries(IReadOnlyDictionary<string, object> sheet, SheetEvaluation result, string listKey)
    {
        if (Rules != null)
        {
            foreach (var pick in result.ListPicks.GetValueOrDefault(listKey) ?? Array.Empty<SheetPick>()) yield return pick.Entry;
            yield break;
        }

        var list = SheetLayout.KindOf(system, sheet)?.Lists.FirstOrDefault(l => l.Key == listKey);
        if (list?.Type == null || !sheet.TryGetValue(listKey, out var raw) || raw is string || raw is not System.Collections.IEnumerable picks) yield break;
        foreach (var pick in picks)
        {
            var id = pick is IDictionary<string, object> map ? (map.TryGetValue("id", out var mapped) ? mapped?.ToString() : null) : pick?.ToString();
            if (!string.IsNullOrEmpty(id) && resolver.Resolve(list.Type, ParsePick(id).Id) is { } entry) yield return entry;
        }
    }

    /// <summary>One stand-in entry per row of the entry's collection property (<see cref="ActionRows"/>): named by the row, with the row's own fields and a <c>use</c> map built from the ones the source names, so the
    /// action reads it as it reads any entry. Its id is the entry's with the row's place after it.</summary>
    private static IEnumerable<ContentEntry> RowEntries(ActionSource source, ActionRows rows, ContentEntry entry)
    {
        if (!entry.Properties.TryGetValue(rows.Property, out var raw) || YamlValues.Normalize(raw) is not IEnumerable<object> items) yield break;
        var place = 0;
        foreach (var item in items)
        {
            var at = place++;
            if (item is not Dictionary<string, object> row) continue;
            var use = new Dictionary<string, object>();
            if (row.GetValueOrDefault(rows.Attack)?.ToString() is { Length: > 0 } attack) use["attack"] = attack;
            if (row.GetValueOrDefault(rows.Damage)?.ToString() is { Length: > 0 } damage) use["damage"] = damage;
            if (row.GetValueOrDefault(rows.DamageType)?.ToString() is { Length: > 0 } damageType) use["damageType"] = damageType;
            var standIn = new ContentEntry
            {
                Id = $"{entry.Id}-{at.ToString(CultureInfo.InvariantCulture)}",
                Type = entry.Type,
                Name = row.GetValueOrDefault(rows.Name)?.ToString() ?? entry.Name,
                SystemId = entry.SystemId,
                PackId = entry.PackId
            };
            foreach (var (key, value) in row) standIn.Properties[key] = value;
            standIn.Properties[source.Property] = use;
            yield return standIn;
        }
    }

    private static readonly Regex DefenseWords =new(@"\p{L}+", RegexOptions.Compiled);

    /// <summary>The attack kind of an action whose attack comes from a defense word, not from a <c>use</c> map: it is neither melee nor ranged.</summary>
    private const string SpellAttackKind = "spell";

    /// <summary>Whether a damage variant fits an entry: its attack kind is the entry's, and the entry's property lists its trait; a condition left out always holds.</summary>
    private static bool VariantFits(DamageVariant variant, ContentEntry entry, string? attack)
    {
        if (variant.Attack != null && !variant.Attack.Equals(attack, StringComparison.OrdinalIgnoreCase)) return false;
        return variant.Has == null || Names(Property(entry, variant.Property ?? string.Empty)).Contains(variant.Has);
    }

    /// <summary>The tick boxes of extra dice (<see cref="ActionSource.DamageDice"/>) an entry's damage roll offers: each rule whose feature the sheet has, for an entry it fits (one of its
    /// <c>fits</c>, or one a held <c>widen</c> feature lets through within the die limit). <paramref name="dice"/> is what the Strike really rolls, after the rune dice, so only the size of its die is read.</summary>
    private IReadOnlyList<ActionDiceOffer> DamageDiceOffers(ActionSource source, ContentEntry entry, string? attack, string dice, SheetEvaluation result, Func<string?, int?> number)
    {
        var offers = new List<ActionDiceOffer>();
        for (var i = 0; i < source.DamageDice.Count; i++)
        {
            var rule = source.DamageDice[i];
            if (!result.Features.Any(f => IsNamedFeature(f, rule.Feature, rule.Source))) continue;
            if (rule.WhenChoice is { } gate && !ChoiceHolds(gate, rule.Feature, rule.Source, result)) continue;
            var fits = rule.Fits.Any(v => VariantFits(v, entry, attack))
                || rule.Widen.Any(w => result.Features.Any(f => IsNamedFeature(f, w.Feature, w.Source)) && WithinDieLimit(w, entry, dice));
            if (!fits) continue;
            if (number(rule.Count) is not { } count || count < 1 || number(rule.Die) is not { } die || die < 1) continue;
            var label = string.IsNullOrWhiteSpace(rule.OptIn?.Label) ? rule.Feature : rule.OptIn!.Label!;
            offers.Add(new ActionDiceOffer(OptInIds.ActionDice(source.Key, entry.Id, i), label, $"+{count.ToString(CultureInfo.InvariantCulture)}d{die.ToString(CultureInfo.InvariantCulture)}",
                rule.Feature, rule.OptIn ?? new OptInDefinition(), $"{RollSiteTargets.Damage}.{RollSiteTargets.Entry}.{entry.Id}"));
        }

        return offers;
    }

    /// <summary>Whether a widening reaches an entry: its category must be one <c>maxDie</c> lists (any other category, or none, is not widened), and the entry's die no larger than that category's limit
    /// (a plain number for damage has no die, so it is within).</summary>
    private static bool WithinDieLimit(DamageDiceWidening widening, ContentEntry entry, string dice)
    {
        if (Property(entry, widening.Property)?.ToString() is not { } category) return false;
        foreach (var (name, limit) in widening.MaxDie)
        {
            if (!name.Equals(category, StringComparison.OrdinalIgnoreCase)) continue;
            return LeadingDice.Match(dice) is not { Success: true } lead || int.Parse(lead.Groups["sides"].Value, CultureInfo.InvariantCulture) <= limit;
        }

        return false;
    }

    /// <summary>Whether a class's weapon training covers an item, by one of its tags or by its name.</summary>
    private static bool WeaponTrained(ContentEntry entry, HashSet<string> training, ProficiencyRules rules)
    {
        var name = StemWords(entry.Name, rules.PluralSuffix);
        return entry.Tags.Any(training.Contains) || training.Any(t => StemWords(t, rules.PluralSuffix) == name);
    }

    /// <summary><paramref name="dice"/> with <paramref name="per"/> added <paramref name="times"/> times: 8d6 and two more
    /// 1d6 is 10d6, and 1d4+1 with one more 1d4+1 is 2d4+2; dice of another size are added as their own term.</summary>
    public static string MoreDice(string dice, string? per, int times)
    {
        // Dice that name their kind of damage grow each on its own: 1d12[electricity]+1d4[sonic] and as much again is 2d12[electricity]+2d4[sonic].
        if (times > 0 && per != null && LabeledTerm.Matches(per.Replace(" ", "")) is { Count: > 0 } kinds)
        {
            foreach (Match kind in kinds)
            {
                var grown = int.Parse(kind.Groups["count"].Value, CultureInfo.InvariantCulture) * times;
                var die = $"d{kind.Groups["die"].Value}";
                var there = Regex.Match(dice, $@"(?<![0-9])(?<count>[0-9]+){Regex.Escape(die)}");
                dice = there.Success ? $"{dice[..there.Index]}{int.Parse(there.Groups["count"].Value, CultureInfo.InvariantCulture) + grown}{die}{dice[(there.Index + there.Length)..]}" : $"{dice}+{grown}{die}";
            }

            return dice;
        }

        // A plain number for each step (3d10+12 and 6 more) adds to the number the dice already have.
        if (times > 0 && int.TryParse(per, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return LeadingDice.Match(dice) is { Success: true } held && int.TryParse(held.Groups["rest"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var had)
                ? WithBonus($"{held.Groups["count"].Value}d{held.Groups["sides"].Value}", had + (number * times)) : WithBonus(dice, number * times);
        }

        if (times <= 0 || per == null || LeadingDice.Match(per.Replace(" ", "")) is not { Success: true } step) return dice;
        var flat = 0;
        if (step.Groups["rest"].Value is { Length: > 0 } rest && !int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out flat)) return dice;
        var added = int.Parse(step.Groups["count"].Value, CultureInfo.InvariantCulture) * times;
        var sides = step.Groups["sides"].Value;
        if (LeadingDice.Match(dice) is not { Success: true } first || first.Groups["sides"].Value != sides) return WithBonus($"{dice}+{added}d{sides}", flat * times);
        var more = $"{int.Parse(first.Groups["count"].Value, CultureInfo.InvariantCulture) + added}d{sides}";
        return int.TryParse(first.Groups["rest"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var own) ? WithBonus(more, own + (flat * times)) : WithBonus(more + first.Groups["rest"].Value, flat * times);
    }

    /// <summary>Dice with a flat number added (<c>1d8+3</c>, <c>1d8-1</c>); a plain number stays a plain number.</summary>
    public static string WithBonus(string dice, int bonus)
    {
        if (int.TryParse(dice, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var flat)) return Math.Max(flat + bonus, 0).ToString(CultureInfo.InvariantCulture);
        return bonus == 0 ? dice : bonus > 0 ? $"{dice}+{bonus}" : $"{dice}-{-bonus}";
    }
}
