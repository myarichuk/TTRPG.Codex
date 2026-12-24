using System.Collections;
using System.Globalization;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>One modifier that reached a target, and whether it counted (a lower bonus of a type that does not stack does not).</summary>
/// <summary>A track as it stands on one sheet: its definition, its bounds and declared start worked out (null where there are
/// none or they cannot be worked out), and for slots in levels, the levels.</summary>
public sealed record SheetTrack(string Key, string? Label, TrackDefinition Definition, double? Min, double? Max, double? Start, IReadOnlyList<SheetSlotLevel> Levels)
{
    public bool IsSlots => Definition.Display.Equals("slots", StringComparison.OrdinalIgnoreCase) || Definition.Holds != null;
}

/// <summary>One level of a slot track in levels: how many slots, and the condition anything in it brings.</summary>
public sealed record SheetSlotLevel(int Level, int Slots, string? Condition);

/// <summary>A row of a list or keyed list as a layout shows it: the entry's id and label, its group, its place in the sheet's raw
/// list (picks only), and a cell per column asked for. A cell that cannot be worked out is null.</summary>
public sealed record SheetRow(string Id, string Label, string? Group, int? Index, IReadOnlyDictionary<string, object?> Cells);

public sealed record AppliedModifier(string Type, double Amount, string? Source, bool Counted);

/// <summary>What <see cref="SheetModel"/> works out for a sheet.</summary>
public sealed class SheetModelResult
{
    /// <summary>Every value by key (a double, or a string for a choice), keyed-list entries as <c>skills.climb</c>.</summary>
    public Dictionary<string, object> Values { get; } = new(StringComparer.Ordinal);

    public List<RuleViolation> Violations { get; } = new();

    /// <summary>The conditions that hold: the sheet's own, and those its tracks' thresholds and bands bring.</summary>
    public List<string> Conditions { get; } = new();

    /// <summary>The conditions a track's number brings now (its thresholds and bands), each with the track's label: <c>Battered</c> from <c>Vigor</c>.</summary>
    public Dictionary<string, string> TrackConditions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Formulas that could not be worked out: the GM's to fix, never the player's.</summary>
    public List<RuleViolation> Warnings { get; } = new();

    /// <summary>What each step of the kind's guided creation still asks for (<see cref="LayoutSection.Asks"/>), by the step's name: the label and how many are left. Only those with something left.</summary>
    public Dictionary<string, IReadOnlyList<(string Label, int Left)>> StepAsks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For each value with modifiers, every modifier that reached it, for the working breakdown.</summary>
    public Dictionary<string, IReadOnlyList<AppliedModifier>> Modifiers { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// A sheet as the primitives see it (overhaul section 3): the values, lists and keyed lists of its sheet kind, worked out
/// lazily. A value is computed the first time something reads it, so the order the YAML lists them in does not matter, and
/// a value that ends up reading itself is reported as a formula problem, not a stack overflow.
/// <para>
/// Modifiers come from the sheet kind's own list, from picks whose entries carry them (<c>modifiersFrom</c>) and from the
/// conditions on the sheet (<c>conditionEffects</c>). On one target they combine by type: each type's bonuses by its
/// stacking rule (<c>sum</c>, <c>highest</c>, <c>lowest</c>; <see cref="ModifierTypesDefinition"/>), penalties by
/// <see cref="ModifierTypesDefinition.PenaltyTypes"/> for that type, else <see cref="ModifierTypesDefinition.Penalties"/>.
/// </para>
/// </summary>
public sealed class SheetModel
{
    [ThreadStatic] private static SheetModel? _current;

    /// <summary>The model whose formula is running on this thread, for the built-in functions that read the sheet.</summary>
    internal static SheetModel Need() => _current ?? throw new FormulaException("no sheet is being worked out");

    public const string ConditionsKey = "conditions";

    /// <summary>The key the sheet rules write the conditions the sheet's own numbers bring (<see cref="InventoryRules.Encumbered"/>: carried Bulk over the
    /// limit) under, as a list of names. It is a working copy of what the rules derive, never a record the GM keeps: <see cref="SheetConditions.Holding"/>
    /// reads it as conditions that hold with <see cref="HeldCondition.Derived"/> set, and the rules rewrite it on every recompute. An actor field may not use the key.</summary>
    public const string DerivedConditionsKey = "derived_conditions";

    /// <summary>The key the GM's waives of derived conditions are kept under: a map from the condition's name to the reason (empty for none). The rules never write it
    /// (<see cref="SheetConditions.Waived"/>); it lasts until the GM lifts it. An actor field may not use the key.</summary>
    public const string WaivedConditionsKey = "waived_conditions";

    /// <summary>The key the reasons of conditions set by hand are kept under: a map from the condition's name to a short text (<see cref="SheetConditions.ReasonOf"/>).
    /// A table status keeps its reason on the effect itself. An actor field may not use the key.</summary>
    public const string ConditionReasonsKey = "condition_reasons";
    public const string MaxSuffix = "_Max";
    public const string KindKey = "kind";

    private readonly SystemDefinition _system;
    private readonly IEntryResolver _resolver;
    internal IEntryResolver Resolver => _resolver;
    private readonly IReadOnlyDictionary<string, object> _sheet;
    private readonly SheetFormulas _formulas;
    private readonly bool _checkPrerequisites;

    /// <summary>The inputs of the roll being made, as <c>input.</c> reads them; empty on the sheet.</summary>
    private readonly FormulaItem _input;
    private readonly Dictionary<string, ValueDefinition> _valueDefinitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FormulaList> _lists = new(StringComparer.Ordinal);

    /// <summary>For each pick list, where each item is in the sheet's raw list: a raw element that is neither a map nor an id is
    /// skipped, so the two need not line up.</summary>
    private readonly Dictionary<string, List<int>> _rawIndex = new(StringComparer.Ordinal);
    private readonly HashSet<string> _working = new(StringComparer.Ordinal);
    private readonly List<string> _conditions;
    private readonly IReadOnlyList<HeldCondition> _held;
    private List<Modifier>? _modifiers;
    private readonly SheetModelResult _result = new();

    /// <summary>The sheet kind in force: the sheet's <c>kind</c>, or the system's first.</summary>
    public SheetKindDefinition? Kind { get; }

    /// <summary><see cref="Id"/> is the modifier's stable id (see <see cref="OptInIds"/>); <see cref="OptIn"/> makes it a tick box, and
    /// <see cref="Condition"/> names the condition whose effect it is.</summary>
    private sealed record Modifier(string Target, string Amount, string Type, string? Source, string? When, FormulaItem? Item, string Id = "",
        OptInDefinition? OptIn = null, string? Condition = null, double? Value = null);

    /// <summary>What a condition's modifier reads as <c>value</c>: the condition's value (docs/SHEET_CONDITIONS_DESIGN.md). Null for every other modifier.</summary>
    private static IReadOnlyDictionary<string, object>? ValueOf(Modifier modifier) =>
        modifier.Value is { } value ? new Dictionary<string, object> { [SheetConditions.ValueName] = value } : null;

    /// <summary>The opt-ins the player ticked for the roll this model is for (by id); none on the sheet.</summary>
    private readonly IReadOnlySet<string> _ticked;

    private readonly ILinkedSheets? _linked;
    private readonly LinkCache _linkCache;
    private readonly Dictionary<string, LinkedSheet?> _linkModels;

    /// <summary>The system's <c>sheetRules</c> when they apply to this sheet's kind (<see cref="SheetRules.Kinds"/>), else null: on another kind the model reads only the kind's own names.</summary>
    private readonly SheetRules? _rules;

    /// <summary>Whether a link of the sheet is unknown: it names a linked actor, and no <see cref="ILinkedSheets"/> was supplied. The maximum of a
    /// track whose formula reads modifiers or a link is then unknown too (null), and a rule that reads one is not judged, because the link
    /// may have brought what they depend on.</summary>
    public bool LinksUnknown => SheetLinks.AnyUnknown(Kind, _sheet, _linked);

    private static readonly System.Text.RegularExpressions.Regex ReadsLinkedValue = new(@"\b(modifiers|link)\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Whether a formula reads what a link could bring: <c>modifiers(...)</c>, <c>link(...)</c>, or a value of the kind that does (through
    /// its <c>modifiers</c> targets or its own formula), however many steps away.</summary>
    private bool ReadsLink(string? formula, HashSet<string>? seen = null)
    {
        if (formula == null) return false;
        if (ReadsLinkedValue.IsMatch(formula)) return true;
        seen ??= new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<string> names;
        try
        {
            names = _formulas.Names(formula);
        }
        catch (Exception ex) when (ex is not StackOverflowException)
        {
            return false;
        }

        foreach (var name in names)
        {
            if (!_valueDefinitions.TryGetValue(name, out var value) || !seen.Add(name)) continue;
            if (Strings(value.Modifiers).Count > 0 || ReadsLink(value.Formula, seen)) return true;
        }

        return false;
    }

    /// <summary>A track's maximum when it is known: null (not worked out) while a link is unknown and the maximum reads what the link could bring.</summary>
    private double? KnownMax(Track track) =>
        track.Definition.Max == null || (LinksUnknown && ReadsLink(track.Definition.Max)) ? null : Guard(track.Key + MaxSuffix, track.Label, () => TrackMax(track)) as double?;

    /// <param name="linked">Resolves the sheets the kind's links point to; none: a link the sheet has is unknown (<see cref="LinksUnknown"/>) and
    /// brings nothing, and what it could have owned is left as it is (docs/CREW_LINKS_DESIGN.md).</param>
    public SheetModel(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked = null)
        : this(system, resolver, sheet, checkPrerequisites: true, linked: linked)
    {
    }

    /// <summary>The sheet as a roll sees it: <c>input.</c> reads <paramref name="input"/>, so modifiers whose <c>when</c> reads
    /// an input hold or not by the roll's inputs. An opt-in modifier counts only if its id is in <paramref name="optIns"/>, the ids the
    /// player ticked for this roll (docs/ROLL_BONUSES_DESIGN.md).</summary>
    public SheetModel(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, IReadOnlyDictionary<string, object?> input,
        IReadOnlySet<string>? optIns = null, ILinkedSheets? linked = null)
        : this(system, resolver, sheet, checkPrerequisites: true, input, optIns, linked)
    {
    }

    /// <summary>A model that shares the linked sheets another model of the same sheet has worked out (<see cref="LinkCache"/>).</summary>
    internal SheetModel(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, ILinkedSheets? linked, LinkCache links)
        : this(system, resolver, sheet, checkPrerequisites: true, linked: linked, links: links)
    {
    }

    private SheetModel(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, bool checkPrerequisites,
        IReadOnlyDictionary<string, object?>? input = null, IReadOnlySet<string>? optIns = null, ILinkedSheets? linked = null, LinkCache? links = null)
    {
        _linked = linked;
        _linkCache = links ?? new LinkCache();
        _linkModels = _linkCache.Models;
        _ticked = optIns ?? new HashSet<string>(StringComparer.Ordinal);
        _input = input == null ? FormulaItem.Empty : new FormulaItem(name => input.TryGetValue(name, out var value) ? Plain(value) : null);
        _system = system;
        _resolver = resolver;
        _sheet = sheet;
        _formulas = SheetFormulas.For(system);
        _checkPrerequisites = checkPrerequisites;
        var kind = YamlValues.GetString(sheet, KindKey);
        Kind = system.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, kind, StringComparison.OrdinalIgnoreCase)) ?? system.SheetKinds.FirstOrDefault();
        _held = SheetConditions.Holding(system, sheet);
        _conditions = _held.Select(h => h.Name).ToList();
        // A system without sheet kinds has none to leave out: its rules are the sheet's own.
        _rules = SheetRuleEngine.AppliesTo(system, Kind) ? system.SheetRules : null;
        if (Kind == null) return;

        foreach (var value in Kind.Values) _valueDefinitions.TryAdd(value.Key, value);
        foreach (var list in Kind.Lists) _lists[list.Key] = PickList(list);
        foreach (var list in Kind.KeyedLists) _lists[list.Key] = KeyedList(list);

        // A list of the sheet rules (the focus spells a feature grants) is a pick list in a kind's formulas too, so a track's maximum can count it.
        // Its entries missing from the Library are the sheet rules' own violation (SheetRuleEngine), not this model's. The loader refuses a name
        // the kind already uses, so nothing here is shadowed.
        foreach (var rule in _rules?.Lists ?? new List<ListRule>())
        {
            if (_lists.ContainsKey(rule.Key)) continue;
            _lists[rule.Key] = PickList(new PickListDefinition { Key = rule.Key, Label = rule.Label, Type = rule.TargetEntityType }, reportMissing: false);
        }
    }

    /// <summary>Works out every value, keyed-list entry and rule of the sheet kind.</summary>
    public SheetModelResult Evaluate()
    {
        if (Kind == null) return _result;
        using var _ = Enter();

        foreach (var value in Kind.Values)
        {
            if (Value(value.Key) is { } result) _result.Values[value.Key] = result;
        }

        foreach (var list in Kind.KeyedLists.Where(l => l.Derive.ContainsKey("value")))
        {
            foreach (var entry in _lists[list.Key])
            {
                if (Guard($"{list.Key}.{entry.Get("id")}", entry.Get("label")?.ToString(), () => entry.Get("value")) is { } value) _result.Values[$"{list.Key}.{entry.Get("id")}"] = value;
            }
        }

        foreach (var track in Tracks())
        {
            if (KnownMax(track) is { } max) _result.Values[track.Key + MaxSuffix] = max;
            if (track.Definition.Holds is { } holds && !holds.Type.Equals("text", StringComparison.OrdinalIgnoreCase)) CheckSlots(track, holds);
            CheckRange(track);
        }

        _result.Conditions.AddRange(Conditions());

        foreach (var list in Kind.Lists) Check(list.Key, list.Rules);
        foreach (var list in Kind.KeyedLists) Check(list.Key, list.Rules);
        if (_checkPrerequisites)
        {
            foreach (var list in Kind.Lists.Where(l => l.Prerequisites != null)) CheckPrerequisites(list);
        }

        foreach (var step in Kind.Creation.Where(s => s.Asks.Count > 0))
        {
            var left = step.Asks.Select(a => (a.Label, Left: Guard($"creation.{step.Section}.{a.Label}", a.Label, () => Run(a.Left)) is double count ? (int)Math.Ceiling(count) : 0)).Where(a => a.Left > 0).ToList();
            if (left.Count > 0) _result.StepAsks[step.Section] = left;
        }

        return _result;
    }

    // ---- Names ----

    private Scope Enter() => new(this);

    private readonly struct Scope : IDisposable
    {
        private readonly SheetModel? _previous;

        public Scope(SheetModel model)
        {
            _previous = _current;
            _current = model;
            // The outermost: a working-out begins. A linked sheet's, or a formula's inside a formula, is part of the one it is in.
            if (_previous == null) _steps = 0;
        }

        public void Dispose() => _current = _previous;
    }

    /// <summary>How long a chain of formulas may be, each needing the next one's value before it can start (<c>a</c> reads <c>b</c> reads <c>c</c>). A value,
    /// a keyed entry, a track's maximum and <c>modifiers(...)</c> know by name when they come back to themselves; this and <see cref="MaxCalls"/> stop a
    /// chain that only goes on too long, and a function that calls itself. A stack overflow cannot be caught, and would take the server down.</summary>
    internal const int MaxChain = 64;

    /// <summary>How many formulas may be running one inside another (a function calls a function). Far fewer than <see cref="MaxChain"/>: the interpreter
    /// catches and rethrows at each call, so an exception coming out of them needs some 25 KB of stack for each, and a thread has 1.5 MB.</summary>
    internal const int MaxCalls = 16;

    /// <summary>How many steps one working-out may take, from outside the model into it and back (a whole <see cref="Evaluate"/>, one formula of a roll): each
    /// item a list function goes over, and each formula or named function run, is one for every <see cref="StepLength"/> characters of the formula it is in,
    /// because a lambda is run for each item and may be as long as a formula is. An aggregate inside an aggregate multiplies, and the lists are as
    /// long as the player makes them. The tests of the shipped and reference systems take some
    /// 250 at most.</summary>
    internal const int MaxSteps = 250_000;

    private const int StepLength = 100;

    /// <summary>The steps of the working-out on this thread, over every model in it (<see cref="Scope"/> starts it afresh).</summary>
    [ThreadStatic] private static int _steps;

    /// <summary>What each step costs in the formula that is running.</summary>
    [ThreadStatic] private static int _stepCost;

    /// <summary>Counts a step. Once the limit is passed every further one is refused too, so what is left of the sheet fails at once.</summary>
    internal static void Step()
    {
        if (_steps >= MaxSteps) throw new FormulaException($"more than {MaxSteps} steps: its formulas go over their lists too many times");
        _steps += Math.Max(1, _stepCost);
    }

    private int _chain;
    private int _calls;

    /// <summary>Runs a formula whose names are all bound, unless too many are running already.</summary>
    private object? Invoke(string formula, IReadOnlyList<(string Name, object Value)> arguments)
    {
        if (_calls >= MaxCalls) throw new FormulaException($"more than {MaxCalls} formulas call one another: one of them depends on itself, or they go too deep");
        var outer = _stepCost;
        _stepCost = 1 + formula.Length / StepLength;
        _calls++;
        try
        {
            Step();
            return _formulas.Run(formula, arguments);
        }
        finally
        {
            _stepCost = outer;
            _calls--;
        }
    }

    /// <summary>Runs <paramref name="evaluate"/> with <paramref name="key"/> marked as being worked out; coming back to it meanwhile is a formula problem.</summary>
    private double Once(string key, string name, Func<double> evaluate)
    {
        if (!_working.Add(key)) throw new FormulaException($"\"{name}\" depends on itself");
        try
        {
            return evaluate();
        }
        finally
        {
            _working.Remove(key);
        }
    }

    /// <summary>What a name in a formula stands for: a value, a list, an attribute's score or a number on the sheet.</summary>
    private object? Resolve(string name)
    {
        if (_valueDefinitions.ContainsKey(name)) return Value(name);
        if (_lists.TryGetValue(name, out var list)) return list;
        // A track whose maximum is the sheet's own number under that name (5e's HP_Max) reads the sheet.
        if (name.EndsWith(MaxSuffix, StringComparison.Ordinal) && Tracks().FirstOrDefault(t => t.Key + MaxSuffix == name) is { } track && track.Definition.Max != name) return TrackMax(track);
        if (name == "input") return _input;
        if (_system.Attributes.FirstOrDefault(a => a.Key == name) is { } attribute) return ScoreOf(attribute);
        if (_sheet.TryGetValue(name, out var raw)) return Plain(raw);
        // A sheet that has never held an actor field (one copied from an entry only when the entry has the property) reads the field's own default.
        return _system.ActorFields.FirstOrDefault(f => f.Key == name)?.DefaultValue is { } fallback ? (YamlValues.ToNumber(fallback) is { } number ? number : Plain(fallback)) : null;
    }

    /// <summary>Runs one formula on the sheet, its names read from <paramref name="numbers"/> first. For the formulas of
    /// <c>sheetRules</c>, which predate sheet kinds.</summary>
    public object? Formula(string formula, IReadOnlyDictionary<string, double> numbers)
    {
        using var _ = Enter();
        var arguments = _formulas.Names(formula)
            .Select(n => (n, numbers.TryGetValue(n, out var number) ? number : Resolve(n) ?? throw new FormulaException($"no number called \"{n}\"")))
            .ToList();
        return Invoke(formula, arguments);
    }

    /// <summary>Runs one formula on the sheet, <paramref name="names"/> read first (a roll's <c>natural</c>, <c>total</c>,
    /// <c>dice</c>). A name neither binds nor the sheet has, or a formula that fails, throws <see cref="FormulaException"/>.</summary>
    public object? Run(string formula, IReadOnlyDictionary<string, object> names)
    {
        try
        {
            return Run(formula, extra: names);
        }
        catch (Exception ex) when (ex is not FormulaException and not StackOverflowException)
        {
            throw new FormulaException(ex.Message);
        }
    }

    /// <summary>What <c>attackPenalty(n)</c> says: the system's multiple attack penalty for the <paramref name="attackNumber"/>th attack, lowered by a trait
    /// of the roll's <c>weapon</c> input when the rule names one (zero when the system has no such rule).</summary>
    public double AttackPenalty(object? attackNumber)
    {
        var number = (int)Math.Max(1, Math.Floor(SheetFormulas.Number(attackNumber)));
        var rules = _system.SheetRules?.MultipleAttack;
        if (rules == null) return 0;
        var weapon = _input.Get("weapon")?.ToString() is { Length: > 0 } id ? Weapon(id) : null;
        return MultipleAttack.Penalty(rules, number, weapon == null ? null : name => weapon.Get(name));
    }

    /// <summary>The item a roll's <c>weapon</c> input names: a pick on the sheet, or failing that the library's entry of a type the sheet kind lists or the
    /// sheet's inventory holds. Null when there is no such item.</summary>
    public FormulaItem? Weapon(string id)
    {
        if (Item(id) is { } item) return item;
        var types = (Kind?.Lists.Select(l => l.Type).OfType<string>() ?? Enumerable.Empty<string>())
            .Concat(_system.SheetRules?.Inventory?.Types ?? new List<string>()).Distinct();
        foreach (var type in types)
        {
            if (_resolver.Resolve(type, id) is { } entry) return new FormulaItem(name => name == "id" ? entry.Id : name == "name" ? entry.Name : entry.Properties.GetValueOrDefault(name));
        }

        return null;
    }

    /// <summary>The pick on the sheet with this id, in any of its lists (the weapon a roll is made with), or null.</summary>
    public FormulaItem? Item(string id)
    {
        using var _ = Enter();
        return Kind?.Lists.Select(l => _lists[l.Key]).SelectMany(l => l)
            .FirstOrDefault(i => string.Equals(i.Get("id")?.ToString(), id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A track's least and greatest value (null where it has none), or null when the sheet kind has no such track.</summary>
    public (double? Min, double? Max)? TrackBounds(string key) => TrackOf(key) is { } track ? (track.Min, track.Max) : null;

    /// <summary>The sheet kind's track with this key (one an <c>each</c> makes included) as it stands on this sheet, or null.
    /// A bound that cannot be worked out is null (and a warning).</summary>
    public SheetTrack? TrackOf(string key)
    {
        using var _ = Enter();
        if (Tracks().FirstOrDefault(t => t.Key == key) is not { } track) return null;
        var min = track.Definition.Min is { } low ? Guard(track.Key + ":min", track.Label, () => Run(low, extra: track.Bindings)) is { } m ? SheetFormulas.Number(m) : (double?)null : 0d;
        var max = KnownMax(track);
        double? start = track.Definition.Start switch
        {
            null => null,
            "max" => max,
            "min" => min ?? 0,
            { } formula => Guard(track.Key + ":start", track.Label, () => Run(formula, extra: track.Bindings)) is { } s ? SheetFormulas.Number(s) : null
        };
        var levels = new List<SheetSlotLevel>();
        if (track.Definition.Each == null && track.Definition.Levels is IEnumerable list and not string)
        {
            foreach (var level in list.Cast<object?>())
            {
                var map = level as IDictionary<object, object>;
                if (map == null || YamlValues.ToNumber(At(map, "level")) is not { } number) continue;
                levels.Add(new SheetSlotLevel((int)number, (int)(YamlValues.ToNumber(At(map, "slots")) ?? 1), At(map, "condition")?.ToString()));
            }
        }

        return new SheetTrack(track.Key, track.Label, track.Definition, min, max, start, levels);
    }

    /// <summary>The keys of the sheet kind's tracks, those an <c>each</c> makes included, in declaration order.</summary>
    public IReadOnlyList<string> TrackKeys()
    {
        using var _ = Enter();
        return Tracks().Select(t => t.Key).ToList();
    }

    /// <summary>The rows of a list or keyed list, each with the <paramref name="columns"/> asked for (fields, entry properties or
    /// derived values) and its group read from <paramref name="groupBy"/>. Empty when the kind has no such list.</summary>
    public IReadOnlyList<SheetRow> Rows(string listKey, IEnumerable<string> columns, string? groupBy = null)
    {
        using var _ = Enter();
        if (!_lists.TryGetValue(listKey, out var list)) return Array.Empty<SheetRow>();
        var asked = columns.ToList();
        var index = _rawIndex.GetValueOrDefault(listKey);
        var rows = new List<SheetRow>();
        var position = 0;
        foreach (var item in list)
        {
            object? Cell(string name)
            {
                try
                {
                    return item.Get(name);
                }
                catch (Exception)
                {
                    return null;
                }
            }

            var id = Cell("id")?.ToString() ?? "";
            var label = Cell("label")?.ToString() ?? Cell("name")?.ToString() ?? id;
            var cells = asked.ToDictionary(c => c, c => Cell(c) is FormulaItem or FormulaList ? null : Cell(c), StringComparer.Ordinal);
            rows.Add(new SheetRow(id, label, groupBy == null ? null : Cell(groupBy)?.ToString(), index != null && position < index.Count ? index[position] : null, cells));
            position++;
        }

        return rows;
    }

    /// <summary>A path into the sheet (<c>BAB</c>, <c>skills.knowledge.arcana.ranks</c>), or null.</summary>
    public object? Path(string path)
    {
        using var _ = Enter();
        try
        {
            var parts = path.Split('.');
            var at = Resolve(parts[0]);
            foreach (var part in parts.Skip(1)) at = (at as FormulaItem)?.Get(part);
            return at;
        }
        catch (Exception)
        {
            // A derive along the path that cannot be worked out: there is no value there (its own formula reports why).
            return null;
        }
    }

    private object? Value(string key)
    {
        if (_values.TryGetValue(key, out var known)) return known;
        var definition = _valueDefinitions[key];
        object? value = null;
        if (!_working.Add(key)) throw new FormulaException($"\"{key}\" depends on itself");
        try
        {
            value = Guard(key, definition.Label ?? key, () =>
            {
                if (definition.Input) return _sheet.TryGetValue(key, out var raw) ? Plain(raw) : Plain(YamlValues.Normalize(definition.Default));
                var result = definition.Formula == null ? 0d : Run(definition.Formula);
                var targets = Strings(definition.Modifiers);
                if (targets.Count == 0) return result;
                return SheetFormulas.Number(result) + Stack(key, targets, definition.Without);
            });
        }
        finally
        {
            _working.Remove(key);
        }

        _values[key] = value;
        return value;
    }

    /// <summary>Runs <paramref name="evaluate"/>; a formula that fails becomes a warning (once per key) and no value.</summary>
    private object? Guard(string key, string? label, Func<object?> evaluate)
    {
        try
        {
            var value = evaluate();
            if (value is double d && (!double.IsFinite(d) || Math.Abs(d) > 1e15)) throw new FormulaException("not a number a sheet can hold");
            return value;
        }
        catch (Exception ex) when (ex is not StackOverflowException)
        {
            if (_result.Warnings.All(w => w.FieldKey != key))
            {
                var name = label ?? key;
                _result.Warnings.Add(SupplierFailure(ex) switch
                {
                    ScriptException script => new RuleViolation(key, $"{name}: the system's script failed, so it is left out. {script.Message}", "Actor.Rule.ScriptError", new object?[] { name, script.Message }),
                    CompiledException compiled => new RuleViolation(key, $"{name}: the system's compiled code failed, so it is left out. {compiled.Message}", "Actor.Rule.CompiledError", new object?[] { name, compiled.Message }),
                    _ => new RuleViolation(key,
                        $"{name}: the system's formula for this can't be worked out, so it is left out. The GM can check the system's rules.",
                        "Actor.Rule.FormulaError", new object?[] { name })
                });
            }

            return null;
        }
    }

    /// <summary>The script or compiled failure behind <paramref name="ex"/>, through the wrapping a formula's call puts round
    /// it: a <see cref="ScriptException"/> or a <see cref="CompiledException"/>.</summary>
    internal static FormulaException? SupplierFailure(Exception? ex)
    {
        for (var at = ex; at != null; at = at.InnerException)
        {
            if (at is ScriptException or CompiledException) return (FormulaException)at;
        }

        return null;
    }

    /// <summary>Runs a formula, with <paramref name="item"/> bound to <paramref name="parameter"/> when it is a lambda.</summary>
    private object? Run(string formula, FormulaItem? item = null, string? parameter = null, IReadOnlyDictionary<string, object>? extra = null)
    {
        // Entered before the names are bound: working out what they stand for is part of the same working-out.
        using var _ = Enter();
        var arguments = new List<(string, object)>();
        if (_chain >= MaxChain) throw new FormulaException($"a chain of more than {MaxChain} formulas: one of them depends on itself, or it is too long");
        _chain++;
        try
        {
            BindNames(formula, item, parameter, extra, arguments);
        }
        finally
        {
            _chain--;
        }

        return Invoke(formula, arguments);
    }

    private void BindNames(string formula, FormulaItem? item, string? parameter, IReadOnlyDictionary<string, object>? extra, List<(string, object)> arguments)
    {
        foreach (var name in _formulas.Names(formula))
        {
            if (name == parameter && item != null)
            {
                arguments.Add((name, item));
                continue;
            }

            if (extra != null && extra.TryGetValue(name, out var bound))
            {
                arguments.Add((name, bound));
                continue;
            }

            var value = Resolve(name) ?? throw new FormulaException($"nothing called \"{name}\"");
            arguments.Add((name, value));
        }
    }

    /// <summary>Runs a lambda (<c>"s => s.points"</c>) on <paramref name="item"/>, or a plain formula.</summary>
    private object? RunOn(string formula, FormulaItem item)
    {
        var (parameter, body) = SheetFormulas.SplitLambda(formula);
        return Run(body, item, parameter);
    }

    // ---- Lists ----

    private FormulaList PickList(PickListDefinition list, bool reportMissing = true)
    {
        var items = new List<FormulaItem>();
        var rawIndex = _rawIndex[list.Key] = new List<int>();
        if (_sheet.TryGetValue(list.Key, out var raw) && raw is IEnumerable picks and not string)
        {
            var position = -1;
            foreach (var pick in picks)
            {
                position++;
                var fields = pick switch
                {
                    IDictionary<string, object> map => map,
                    string text => new Dictionary<string, object> { ["id"] = text },
                    _ => null
                };
                if (fields == null) continue;
                var id = fields.TryGetValue("id", out var rawId) ? rawId?.ToString() : null;
                var entry = list.Type != null && id != null ? _resolver.Resolve(list.Type, id) : null;
                if (reportMissing && list.Type != null && id != null && entry == null)
                {
                    _result.Violations.Add(new RuleViolation(list.Key, $"{list.Label}: \"{id}\" is not in the Library.", "Actor.Rule.NotInLibrary", new object?[] { list.Label, id }));
                }

                rawIndex.Add(position);
                items.Add(new FormulaItem(name =>
                {
                    if (fields.TryGetValue(name, out var value)) return Plain(value);
                    if (name == "name" && entry != null) return entry.Name;
                    if (entry != null && entry.Properties.TryGetValue(name, out var property)) return Plain(property);
                    return list.ItemFields.FirstOrDefault(f => f.Key == name) is { } field ? FieldDefault(field) : null;
                }));
            }
        }

        return new FormulaList(items);
    }

    private FormulaList KeyedList(KeyedListDefinition list)
    {
        var stored = _sheet.TryGetValue(list.Key, out var raw) && raw is IDictionary<string, object> map ? map : new Dictionary<string, object>();
        var items = new List<FormulaItem>();
        var byKey = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var key in list.Keys)
        {
            if (key.Parameter == null)
            {
                var item = KeyedItem(list, key, key.Key, null, At(stored, key.Key));
                items.Add(item);
                byKey[key.Key] = item;
                continue;
            }

            // One entry per subject the sheet has: "knowledge.arcana".
            var subjects = new Dictionary<string, FormulaItem>(StringComparer.Ordinal);
            foreach (var (id, fields) in stored.Where(s => s.Key.StartsWith(key.Key + ".", StringComparison.Ordinal)))
            {
                var subject = id[(key.Key.Length + 1)..];
                var item = KeyedItem(list, key, id, subject, fields);
                items.Add(item);
                subjects[subject] = item;
            }

            byKey[key.Key] = new FormulaList(subjects.Values.ToList(), name => subjects.GetValueOrDefault(name));
        }

        return new FormulaList(items, name => byKey.GetValueOrDefault(name));
    }

    private FormulaItem KeyedItem(KeyedListDefinition list, KeyedEntryDefinition key, string id, string? subject, object? stored)
    {
        var fields = stored as IDictionary<string, object> ?? new Dictionary<string, object>();
        var derived = new Dictionary<string, object?>(StringComparer.Ordinal);
        var working = new HashSet<string>(StringComparer.Ordinal);
        FormulaItem? self = null;
        self = new FormulaItem(name =>
        {
            switch (name)
            {
                case "id": return id;
                case "key": return key.Key;
                case "label": return subject == null ? key.Label : $"{key.Label} ({subject})";
                case "attribute": return key.Attribute;
                case "group": return key.Group ?? key.Groups?.FirstOrDefault();
                case "groups": return Groups(key);
                case "trainedOnly": return key.TrainedOnly;
            }

            if (key.Parameter != null && name == key.Parameter) return subject;
            if (fields.TryGetValue(name, out var value)) return Plain(value);
            if (list.Derive.TryGetValue(name, out var formula))
            {
                if (derived.TryGetValue(name, out var known)) return known;
                if (!working.Add(name)) throw new FormulaException($"\"{id}.{name}\" depends on itself");
                try
                {
                    var result = RunOn(formula, self!);
                    if (name == "value") result = SheetFormulas.Number(result) + Stack($"{list.Key}.{id}", Targets(list, key, id), null);
                    derived[name] = result;
                    return result;
                }
                finally
                {
                    working.Remove(name);
                }
            }

            return list.ItemFields.FirstOrDefault(f => f.Key == name) is { } field ? FieldDefault(field) : null;
        });
        return self;
    }

    private static List<object> Groups(KeyedEntryDefinition key) =>
        (key.Groups ?? new List<string>()).Concat(key.Group != null ? new[] { key.Group } : Array.Empty<string>()).Distinct().Cast<object>().ToList();

    /// <summary>What reaches a keyed entry: modifiers on <c>skills.knowledge.arcana</c>, on <c>skills.knowledge</c>, and on each of
    /// its groups (<c>'@armorPenalty'</c>).</summary>
    internal static List<string> Targets(KeyedListDefinition list, KeyedEntryDefinition key, string id)
    {
        var targets = new List<string> { $"{list.Key}.{id}" };
        if (id != key.Key) targets.Add($"{list.Key}.{key.Key}");
        targets.AddRange(Groups(key).Select(g => "@" + g));
        return targets;
    }

    // YAML hands an untyped default over as text ("0"), so a field's type says how to read it.
    private static object? FieldDefault(ItemFieldDefinition field) =>
        field.Type.Equals("Number", StringComparison.OrdinalIgnoreCase) ? YamlValues.ToNumber(field.Default) ?? 0d
        : field.Type.Equals("Boolean", StringComparison.OrdinalIgnoreCase) ? Plain(field.Default) is true
        : Plain(field.Default);

    /// <summary>A sheet or YAML value as formulas see it: numbers as doubles, "true"/"false" as booleans, the rest as it is.</summary>
    internal static object? Plain(object? value) => value switch
    {
        null => null,
        double or string or bool or FormulaItem => value is string s && bool.TryParse(s, out var flag) ? flag : value,
        IDictionary<string, object> => value,
        IConvertible c and not string => c.ToDouble(CultureInfo.InvariantCulture),
        _ => value
    };

    private static List<string> Strings(object? value) => value switch
    {
        null => new List<string>(),
        string s => new List<string> { s },
        IEnumerable items => items.Cast<object?>().Select(i => i?.ToString()).Where(i => !string.IsNullOrEmpty(i)).Select(i => i!).ToList(),
        _ => new List<string> { value.ToString()! }
    };

    // ---- Modifiers ----

    private IReadOnlyList<ActiveFeature>? _kindFeatures;

    /// <summary>The features the kind's own sources give this sheet, collected once per model.</summary>
    private IReadOnlyList<ActiveFeature> KindFeatures() =>
        _kindFeatures ??= Kind is { Features.Count: > 0 } ? SheetRuleEngine.KindFeatures(_system, _resolver, _sheet, linked: _linked) : Array.Empty<ActiveFeature>();

    private List<Modifier>? _baseModifiers;

    /// <summary>Every modifier that counts: the kind's, those of picks and features, and those of the conditions that hold. While the conditions
    /// themselves are being worked out (a track threshold that reads <c>modifiers(...)</c>: Hardened's trauma size), the conditions' own effects are
    /// not yet known, so such a formula reads the rest and the list is not kept.</summary>
    private List<Modifier> Modifiers()
    {
        if (_modifiers != null) return _modifiers;
        var modifiers = new List<Modifier>(BaseModifiers());
        if (_workingConditions) return modifiers;

        foreach (var condition in Conditions())
        {
            if (_system.ConditionEffects.FirstOrDefault(e => string.Equals(e.Key, condition, StringComparison.OrdinalIgnoreCase)) is not { Value: { } effect } found) continue;
            var at = 0;
            foreach (var m in effect.Modifiers)
            {
                modifiers.Add(new Modifier(m.Target, m.Amount, m.Type ?? "untyped", m.Source ?? condition, m.When, null, OptInIds.Condition(found.Key, at++), m.OptIn, found.Key, _held.FirstOrDefault(h => string.Equals(h.Name, found.Key, StringComparison.OrdinalIgnoreCase))?.Value ?? SheetConditions.ValueOf(found.Key, effect, _sheet)));
            }
        }

        return _modifiers = modifiers;
    }

    /// <summary>The modifiers that do not depend on which conditions hold: the kind's own, those of the picks' <c>modifiersFrom</c>, and the features'
    /// (the kind's own sources, and what a link brings).</summary>
    private List<Modifier> BaseModifiers()
    {
        if (_baseModifiers != null) return _baseModifiers;
        var modifiers = new List<Modifier>();
        var kindOwn = 0;
        foreach (var m in Kind?.Modifiers ?? new List<ModifierDefinition>())
        {
            modifiers.Add(new Modifier(m.Target, m.Amount, m.Type ?? "untyped", m.Source, m.When, null, OptInIds.Kind(Kind!.Kind, kindOwn++), m.OptIn));
        }

        foreach (var list in Kind?.Lists.Where(l => l.ModifiersFrom != null) ?? Enumerable.Empty<PickListDefinition>())
        {
            foreach (var item in _lists[list.Key])
            {
                if (list.ModifiersFrom!.When is { } when && Guard(list.Key, list.Label, () => RunOn(when, item)) is not true) continue;
                if (item.Get(list.ModifiersFrom.Property) is not IEnumerable granted || granted is string) continue;
                var picked = 0;
                foreach (var raw in granted)
                {
                    if (raw is not IDictionary<string, object> m) continue;
                    var source = item.Get("name")?.ToString() ?? item.Get("id")?.ToString();
                    modifiers.Add(new Modifier(At(m, "target")?.ToString() ?? "", At(m, "amount")?.ToString() ?? "0",
                        At(m, "type")?.ToString() ?? "untyped", At(m, "source")?.ToString() ?? source,
                        At(m, "when")?.ToString(), item, OptInIds.Feature(item.Get("id")?.ToString() ?? source ?? "", picked++),
                        SheetRuleEngine.ParseOptIn(At(m, "optIn"))));
                }
            }
        }

        // The kind's own feature sources (sheetKinds[].features): each active feature's modifiers, credited to the feature. Collected once per
        // model from the raw sheet (SheetRuleEngine.KindFeatures), so this cannot recurse into a value.
        // The index of an opt-in's id counts every modifier of the same source entry, across its rows, so two rows never share an id.
        // A feature that came through a link has the link's own id (OptInIds.Link), so a crew's entry and the member's own entry of one id never collide.
        var perSource = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var feature in KindFeatures())
        {
            var scope = feature.Link == null ? feature.Source.Id : feature.Link + ":" + feature.Source.Id;
            foreach (var m in feature.Modifiers)
            {
                var index = perSource[scope] = perSource.GetValueOrDefault(scope) + 1;
                var id = feature.Link == null ? OptInIds.Feature(feature.Source.Id, index - 1) : OptInIds.Link(feature.Link, feature.Source.Id, index - 1);
                modifiers.Add(new Modifier(m.Target, m.Amount, m.Type ?? "untyped", feature.Name, m.When, null, id, m.OptIn));
            }
        }

        // What the worn items take from a value of the kind (sheetRules.armorClass.penalties: the speed). Its check penalties are the rules' own and reach
        // the skills there; this reads the raw sheet only, so it cannot recurse into a value either.
        if (_system.SheetRules?.ArmorClass?.Penalties != null && SheetRuleEngine.AppliesTo(_system, Kind))
        {
            var worn = 0;
            foreach (var penalty in new SheetRuleEngine(_system, _resolver).WornKindPenalties(_sheet))
            {
                modifiers.Add(new Modifier(penalty.Target, penalty.Amount.ToString(CultureInfo.InvariantCulture), "untyped", penalty.Item.Name, null, null, OptInIds.Feature(penalty.Item.Id, worn++)));
            }
        }

        // What sheetRules.grants gives a value of the kind (a feat's speed); what it gives the rules' own numbers is counted there.
        if (_system.SheetRules is { Grants.Count: > 0 } && SheetRuleEngine.AppliesTo(_system, Kind))
        {
            var given = 0;
            foreach (var (feature, m) in new SheetRuleEngine(_system, _resolver).KindGrants(_sheet))
            {
                modifiers.Add(new Modifier(m.Target, m.Amount, m.Type ?? "untyped", feature.Name, m.When, null, OptInIds.Feature(feature.Source.Id, given++), m.OptIn));
            }
        }

        return _baseModifiers = modifiers;
    }

    private static object? At<TKey>(IDictionary<TKey, object> map, TKey key) where TKey : notnull =>
        map.TryGetValue(key, out var value) ? value : null;

    private static bool SheetFormulasTruthy(object? value) => value is true;

    /// <summary>The stacked total of the modifiers on <paramref name="targets"/>, leaving out the types in
    /// <paramref name="without"/>; every one that reached is recorded under <paramref name="key"/>.</summary>
    private double Stack(string key, IReadOnlyCollection<string> targets, List<object>? without)
    {
        var reached = Reached(targets, Left(without));

        var applied = new List<AppliedModifier>();
        var total = 0d;
        foreach (var (modifier, type, amount, counts) in ModifierStacking.Stack(reached.Select(r => (r.Modifier.Type, r.Amount, r.Modifier)), _system.ModifierTypes))
        {
            if (counts) total += amount;
            applied.Add(new AppliedModifier(type, amount, modifier.Source, counts));
        }

        _result.Modifiers[key] = applied;
        return total;
    }

    /// <summary>The types a value leaves out (<c>without</c>: a type's name, or <c>{ type, positiveOnly }</c>), as <see cref="Reached"/> reads them.
    /// One reading for the value's total (<see cref="Stack"/>) and for the list of what counted (<see cref="Bonuses"/>), so the two cannot disagree.</summary>
    private static List<(string Type, bool PositiveOnly)> Left(List<object>? without)
    {
        var left = new List<(string Type, bool PositiveOnly)>();
        foreach (var w in without ?? new List<object>())
        {
            if (w is IDictionary<object, object> map) left.Add((At(map, "type")?.ToString() ?? "", At(map, "positiveOnly") is true or "true"));
            else if (w is IDictionary<string, object> named) left.Add((At(named, "type")?.ToString() ?? "", At(named, "positiveOnly") is true or "true"));
            else left.Add((w.ToString() ?? "", false));
        }

        return left;
    }

    /// <summary>The modifiers that count for <paramref name="targets"/>: the target is read, the <c>when</c> holds, an opt-in was ticked,
    /// the amount is not nothing, and the type is not left out.</summary>
    private List<(Modifier Modifier, double Amount)> Reached(IReadOnlyCollection<string> targets, List<(string Type, bool PositiveOnly)> left)
    {
        var reached = new List<(Modifier Modifier, double Amount)>();
        foreach (var modifier in Modifiers().Where(m => targets.Contains(m.Target, StringComparer.Ordinal)))
        {
            if (modifier.OptIn != null && !_ticked.Contains(modifier.Id)) continue;
            if (modifier.When is { } when && !Holds(when, modifier.Item, ValueOf(modifier))) continue;
            var amount = SheetFormulas.Number(modifier.Item != null ? RunOn(modifier.Amount, modifier.Item) : Run(modifier.Amount, extra: ValueOf(modifier)));
            if (amount == 0) continue;
            if (left.Any(l => l.Type == modifier.Type && (!l.PositiveOnly || amount > 0))) continue;
            reached.Add((modifier, amount));
        }

        return reached;
    }

    /// <summary>What counted for a roll that reads <paramref name="targets"/>: every modifier that reached, each with its source, and
    /// whether the player ticked it (an opt-in) or it is always on. Stacking rules apply as they do to the pool.</summary>
    internal IReadOnlyList<RollBonus> Bonuses(IReadOnlyCollection<string> targets, List<object>? without = null)
    {
        using var _ = Enter();
        var bonuses = new List<RollBonus>();
        var reached = Reached(targets, Left(without));
        foreach (var (modifier, _, amount, counts) in ModifierStacking.Stack(reached.Select(r => (r.Modifier.Type, r.Amount, r.Modifier)), _system.ModifierTypes))
        {
            if (!counts) continue;
            var source = modifier.Source ?? string.Empty;
            bonuses.Add(new RollBonus(modifier.OptIn != null ? modifier.Id : null, source, modifier.OptIn?.Label is { Length: > 0 } label ? label : source, amount, modifier.OptIn != null));
        }

        return bonuses;
    }

    /// <summary>The opt-ins a roll that reads <paramref name="targets"/> offers: each opt-in modifier whose target is read and whose
    /// <c>when</c> holds for the roll's inputs, ticked or not.</summary>
    internal IReadOnlyList<OptInModifier> OptIns(IReadOnlyCollection<string> targets)
    {
        using var _ = Enter();
        var offered = new List<OptInModifier>();
        foreach (var modifier in Modifiers().Where(m => m.OptIn != null && targets.Contains(m.Target, StringComparer.Ordinal)))
        {
            if (modifier.When is { } when && !Holds(when, modifier.Item, ValueOf(modifier))) continue;
            var text = modifier.Amount;
            try
            {
                if (!DiceAmount(modifier.Amount))
                {
                    var amount = SheetFormulas.Number(modifier.Item != null ? RunOn(modifier.Amount, modifier.Item) : Run(modifier.Amount, extra: ValueOf(modifier)));
                    text = (amount >= 0 ? "+" : "") + amount.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex) when (ex is not StackOverflowException)
            {
                continue; // an amount that cannot be worked out is not offered
            }

            var source = modifier.Source ?? string.Empty;
            offered.Add(new OptInModifier(modifier.Id, modifier.OptIn!.Label is { Length: > 0 } label ? label : source, text, source, modifier.OptIn, modifier.Condition, modifier.Target));
        }

        return offered;
    }

    /// <summary>Whether an amount is dice (<c>1d4</c>, <c>-2d6</c>) rather than a number or a formula.</summary>
    internal static bool DiceAmount(string? amount) => amount != null && OptInChecks.DiceAmount().IsMatch(amount);

    /// <summary>A modifier's or rule's condition. One that reads what only a roll has (<c>input.defensive</c>) does not hold on
    /// the sheet; one that fails otherwise is a formula problem, and does not hold either.</summary>
    private bool Holds(string when, FormulaItem? item, IReadOnlyDictionary<string, object>? extra = null)
    {
        try
        {
            return SheetFormulasTruthy(item != null ? RunOn(when, item) : Run(when, extra: extra));
        }
        catch (Exception) when (when.Contains("input.", StringComparison.Ordinal))
        {
            return false;
        }
    }

    // ---- Tracks ----

    /// <summary>A track as the sheet has it: a declared one, or one of those an <c>each</c> makes, with what its formulas read
    /// besides the sheet (<c>item</c>, <c>level</c>).</summary>
    private sealed record Track(string Key, string? Label, TrackDefinition Definition, IReadOnlyDictionary<string, object> Bindings);

    private List<Track>? _tracks;
    private bool _expandingTracks;
    private List<string>? _allConditions;
    private bool _workingConditions;

    private List<Track> Tracks()
    {
        if (_tracks != null) return _tracks;
        if (_expandingTracks) throw new FormulaException("a track's \"each\" depends on the tracks it makes");
        _expandingTracks = true;
        var tracks = new List<Track>();
        try
        {
            if (Kind == null) tracks.AddRange(ResourceTracks());
            foreach (var definition in Kind?.Tracks ?? new List<TrackDefinition>())
            {
                if (definition.Each == null)
                {
                    tracks.Add(new Track(definition.Key, definition.Label, definition, new Dictionary<string, object>()));
                    continue;
                }

                if (Guard(definition.Key, definition.Label, () => Run(definition.Each)) is not FormulaList items) continue;
                foreach (var item in items)
                {
                    foreach (var level in Levels(definition.Levels).DefaultIfEmpty(-1))
                    {
                        var bindings = new Dictionary<string, object> { ["item"] = item };
                        if (level >= 0) bindings["level"] = (double)level;
                        tracks.Add(new Track(Template(definition.Key, item, level, key: true), definition.Label is { } label ? Template(label, item, level) : null, definition, bindings));
                    }
                }
            }
        }
        finally
        {
            _expandingTracks = false;
        }

        return _tracks = tracks;
    }

    /// <summary>
    /// A system without sheet kinds (srd5e) still has tracks the model knows, so intents can act on them (overhaul step 6): its
    /// resources (hit points up to <c>HP_Max</c>, temporary hit points) and the slot pools the sheet has (<c>slots_3</c> up to
    /// <c>slots_3_Max</c>), each from 0. What reaching 0 does stays the table's vitals rules.
    /// </summary>
    private IEnumerable<Track> ResourceTracks()
    {
        var none = new Dictionary<string, object>();
        foreach (var resource in _system.Resources)
        {
            yield return new Track(resource.Key, resource.Label, new TrackDefinition { Key = resource.Key, Label = resource.Label, Max = resource.MaxKey, Min = "0" }, none);
        }

        foreach (var pool in _rules?.SlotPools ?? new List<SlotPoolRule>())
        {
            foreach (var key in _sheet.Keys.Where(k => pool.Owns(k) && !k.EndsWith(MaxSuffix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                yield return new Track(key, null, new TrackDefinition { Key = key, Max = key + MaxSuffix, Min = "0" }, none);
            }
        }
    }

    /// <summary><c>"0..9"</c>, or a list of numbers or of <c>{ level }</c> maps.</summary>
    private static IEnumerable<int> Levels(object? levels)
    {
        switch (levels)
        {
            case string range when range.Split("..") is [var from, var to] && int.TryParse(from, out var a) && int.TryParse(to, out var b):
                return Enumerable.Range(a, Math.Max(0, b - a + 1));
            case IEnumerable list and not string:
                return list.Cast<object?>().Select(l => l is IDictionary<object, object> m ? At(m, "level") : l is IDictionary<string, object> n ? At(n, "level") : l)
                    .Select(YamlValues.ToNumber).Where(n => n.HasValue).Select(n => (int)n!.Value).ToList();
            default:
                return Enumerable.Empty<int>();
        }
    }

    /// <summary><c>"slots_{item.id}_{level}"</c> filled in: <c>slots_cleric_1</c>.</summary>
    private static string Template(string template, FormulaItem item, int level, bool key = false) =>
        System.Text.RegularExpressions.Regex.Replace(template, @"\{(item\.(\w+)|level)\}", m =>
            m.Groups[2].Success ? (item.Get(m.Groups[2].Value)?.ToString() is { } text ? key ? text.ToLowerInvariant() : text : "")
            : level.ToString(CultureInfo.InvariantCulture));

    // "track:" because the maximum may be read from a value of the same name (hp_Max), which is no loop.
    private double TrackMax(Track track) =>
        Once("track:" + track.Key, track.Key + MaxSuffix, () => SheetFormulas.Number(Run(track.Definition.Max!, extra: track.Bindings)));

    /// <summary>The conditions that hold: the sheet's own, and those the tracks' thresholds and bands bring.</summary>
    private List<string> Conditions()
    {
        if (_allConditions != null) return _allConditions;
        // A threshold reads values, a value may take modifiers, and a condition brings modifiers: going round is a formula problem.
        if (_workingConditions) throw new FormulaException("a track's threshold depends on the conditions it brings");
        _workingConditions = true;
        var conditions = new List<string>(_conditions);
        try
        {
            foreach (var track in Tracks())
            {
                if (YamlValues.ToNumber(_sheet.GetValueOrDefault(track.Key)) is not { } current) continue;
                foreach (var threshold in track.Definition.Thresholds)
                {
                    if (threshold.Condition != null && Matches(track, threshold, current)) Bring(threshold.Condition, track);
                }

                if (track.Definition.Bands.FirstOrDefault(b => Matches(track, b, current)) is { Condition: { } band }) Bring(band, track);
            }

            // Slots in levels (harm): each level with something in it brings its condition.
            foreach (var track in Tracks().Where(t => t.Definition.Each == null && t.Definition.Levels is IEnumerable and not string))
            {
                if (_sheet.GetValueOrDefault(track.Key) is not IDictionary<string, object> filled) continue;
                foreach (var level in ((IEnumerable)track.Definition.Levels!).Cast<object?>())
                {
                    var map = level as IDictionary<object, object>;
                    if (map == null || YamlValues.ToNumber(At(map, "level")) is not { } number || At(map, "condition")?.ToString() is not { } condition) continue;
                    var key = number.ToString(CultureInfo.InvariantCulture);
                    if (filled.TryGetValue(key, out var texts) && texts is IEnumerable list and not string && list.Cast<object?>().Any(t => !string.IsNullOrWhiteSpace(t?.ToString())))
                    {
                        conditions.Add(condition);
                    }
                }
            }
        }
        finally
        {
            _workingConditions = false;
        }

        return _allConditions = conditions.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        void Bring(string condition, Track track)
        {
            conditions.Add(condition);
            _result.TrackConditions.TryAdd(condition, track.Label ?? track.Key);
        }
    }

    /// <summary>Whether <paramref name="current"/> meets every comparison of <paramref name="threshold"/>; one that cannot be
    /// worked out does not hold (and is a warning).</summary>
    private bool Matches(Track track, TrackThresholdDefinition threshold, double current)
    {
        bool Compare(string? formula, Func<double, bool> test) =>
            formula == null || (Guard($"{track.Key}:{formula}", track.Label, () => Run(formula, extra: track.Bindings)) is { } bound && test(SheetFormulas.Number(bound)));

        return Compare(threshold.AtOrBelow, x => current <= x) && Compare(threshold.Below, x => current < x)
            && Compare(threshold.AtOrAbove, x => current >= x) && Compare(threshold.Above, x => current > x)
            && Compare(threshold.Equals, x => current == x);
    }

    /// <summary>A slot track's contents: each must be an entry of the type its slots hold that passes their <c>where</c>
    /// (<see cref="TrackHoldsDefinition"/>), and there must be no more than the track's maximum. The same entry may fill
    /// several slots (a prepared spell, twice).</summary>
    private void CheckSlots(Track track, TrackHoldsDefinition holds)
    {
        var held = SheetRuleEngine.RawList(_sheet, track.Key);
        if (held.Count == 0) return;
        var label = track.Label ?? track.Key;
        foreach (var id in held.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var entry = _resolver.Resolve(holds.Type, id);
            var fits = entry != null && (holds.Where == null || Guard(track.Key + ":holds", label, () =>
            {
                var (parameter, body) = SheetFormulas.SplitLambda(holds.Where);
                return Run(body, EntryItem(entry), parameter, track.Bindings);
            }) is true);
            if (fits) continue;
            var name = entry?.Name ?? id;
            var message = $"{label}: {name} is {Fill(holds.Message ?? "not something these slots can hold.", track)}";
            _result.Violations.Add(new RuleViolation(track.Key, message, "Actor.Rule.SlotHolds", new object?[] { label, name }));
        }

        if (track.Definition.Max != null && Guard(track.Key + MaxSuffix, label, () => TrackMax(track)) is double max && held.Count > max)
        {
            _result.Violations.Add(new RuleViolation(track.Key, $"{label}: {held.Count} in {max:0} slots.", "Actor.Rule.TrackFull", new object?[] { label, held.Count, max }));
        }
    }

    /// <summary>A numeric track's current value must be within its minimum (0 unless it says; it may be negative, 3.5's -10) and
    /// its maximum. A track the sheet has no number for, or whose maximum cannot be worked out, is not judged.</summary>
    private void CheckRange(Track track)
    {
        if (YamlValues.ToNumber(_sheet.GetValueOrDefault(track.Key)) is not { } current) return;
        var label = track.Label ?? track.Key;
        var min = track.Definition.Min is { } low ? Guard(track.Key + ":min", label, () => Run(low, extra: track.Bindings)) is { } m ? SheetFormulas.Number(m) : (double?)null : 0d;
        var max = KnownMax(track); // not judged against a maximum a link could have raised
        if ((min is { } floor && current < floor) || (max is { } ceiling && current > ceiling))
        {
            var range = max is { } top ? $"{min ?? 0:0} to {top:0}" : $"at least {min ?? 0:0}";
            _result.Violations.Add(new RuleViolation(track.Key, $"{label}: {current:0} is outside {range}.", "Actor.Rule.TrackRange", new object?[] { label, current, min, max }));
        }
    }

    private static FormulaItem EntryItem(ContentEntry entry) => new(name =>
        name switch
        {
            "id" => entry.Id,
            "name" => entry.Name,
            _ => entry.Properties.TryGetValue(name, out var value) ? Plain(value) : null
        });

    /// <summary>A track's message with <c>{item.name}</c> and <c>{level}</c> filled in.</summary>
    private static string Fill(string message, Track track) =>
        System.Text.RegularExpressions.Regex.Replace(message, @"\{(item\.(\w+)|level)\}", m =>
            m.Groups[2].Success ? (track.Bindings.GetValueOrDefault("item") as FormulaItem)?.Get(m.Groups[2].Value)?.ToString() ?? m.Value
            : track.Bindings.GetValueOrDefault("level") is double level ? level.ToString(CultureInfo.InvariantCulture) : m.Value);

    // ---- Rules and prerequisites ----

    private void Check(string field, IEnumerable<SheetCheckDefinition> rules)
    {
        foreach (var rule in rules)
        {
            // A rule over what a link could have brought (an action cap raised by the crew) is not judged while the link is unknown.
            if (LinksUnknown && ReadsLink(rule.Check)) continue;
            var (parameter, _) = SheetFormulas.SplitLambda(rule.Check);
            if (parameter == null)
            {
                if (Guard(field + ":" + rule.Key, rule.Key, () => Run(rule.Check)) is false) Violation(field, rule, null);
                continue;
            }

            foreach (var item in _lists[field])
            {
                if (Guard(field + ":" + rule.Key, rule.Key, () => RunOn(rule.Check, item)) is false) Violation(field, rule, item);
            }
        }
    }

    private void Violation(string field, SheetCheckDefinition rule, FormulaItem? item)
    {
        var message = System.Text.RegularExpressions.Regex.Replace(rule.Message ?? rule.Key, @"\{(\w+)\}", m =>
        {
            var name = m.Groups[1].Value;
            object? value;
            try
            {
                value = item?.Get(name) ?? (_valueDefinitions.ContainsKey(name) ? Value(name) : null);
            }
            catch (Exception)
            {
                value = null;
            }
            return value switch
            {
                double d => d.ToString("0.##", CultureInfo.InvariantCulture),
                null => m.Value,
                _ => value.ToString()!
            };
        });
        _result.Violations.Add(new RuleViolation(field, message, rule.Key, new object?[] { message }));
    }

    /// <summary>Each pick's entry prerequisites (<c>{ value: BAB, atLeast: 5 }</c>, <c>{ list: feats, contains: id }</c>), judged on
    /// the sheet without that pick: a prestige class's own levels do not count towards entering it.</summary>
    private void CheckPrerequisites(PickListDefinition list)
    {
        var picks = _sheet.TryGetValue(list.Key, out var raw) && raw is IEnumerable all and not string ? all.Cast<object>().ToList() : new List<object>();
        var items = _lists[list.Key];
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].Get(list.Prerequisites!) is not IEnumerable prerequisites || prerequisites is string) continue;
            var position = _rawIndex[list.Key][index];
            var without = new Dictionary<string, object>(_sheet) { [list.Key] = picks.Where((_, i) => i != position).ToList() };
            var before = new SheetModel(_system, _resolver, without, checkPrerequisites: false, linked: _linked, links: _linkCache);
            var name = items[index].Get("name")?.ToString() ?? items[index].Get("id")?.ToString();
            foreach (var prerequisite in prerequisites.OfType<IDictionary<string, object>>())
            {
                bool met;
                if (At(prerequisite, "value")?.ToString() is { } path)
                {
                    var atLeast = SheetFormulas.Number(At(prerequisite, "atLeast") ?? 0);
                    met = before.Path(path) is { } value and not FormulaItem && SheetFormulas.Number(value) >= atLeast;
                }
                else if (At(prerequisite, "list")?.ToString() is { } other)
                {
                    met = before.Path(other) is FormulaList chosen && chosen.Any(i => string.Equals(i.Get("id")?.ToString(), At(prerequisite, "contains")?.ToString(), StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    continue;
                }

                if (met) continue;
                var message = $"{name}: {At(prerequisite, "message")?.ToString() ?? "a prerequisite is not met."}";
                _result.Violations.Add(new RuleViolation(list.Key, message, "Actor.Rule.Prerequisite", new object?[] { name, message }));
            }
        }
    }

    // ---- What the built-in functions read ----

    private double ScoreOf(AttributeDefinition attribute) => YamlValues.ToNumber(_sheet.GetValueOrDefault(attribute.Key)) ?? attribute.Default;

    internal double Score(object? key)
    {
        // An attribute's score, or a value of the sheet kind named by key (Blades' insight is a count of actions, not an attribute).
        var name = key?.ToString();
        if (_system.Attributes.FirstOrDefault(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase)) is { } attribute) return ScoreOf(attribute);
        if (name != null && _valueDefinitions.ContainsKey(name)) return SheetFormulas.Number(Value(name));
        throw new FormulaException($"no attribute or value called \"{name}\"");
    }

    /// <summary><c>mod(dex)</c> (a score) or <c>mod('dex')</c>, <c>mod(s.attribute)</c> (an attribute's key).</summary>
    internal double AttributeModifier(object? scoreOrKey)
    {
        var score = scoreOrKey is string ? Score(scoreOrKey) : SheetFormulas.Number(scoreOrKey);
        // A system whose attributes are modifiers (modifier: value) has no score to turn into one; every attribute of a system shares the rule. Nor has a creature that prints modifiers.
        if (_system.Attributes.Any(a => a.IsModifier) || SheetRuleEngine.PrintsModifiers(_sheet)) return Math.Floor(score);
        return AttributeDefinition.HalfMinusFive((int)Math.Floor(score));
    }

    internal double Progression(object? name, object? level)
    {
        var key = name?.ToString() ?? "";
        if (!_system.Progressions.TryGetValue(key, out var formula)) throw new FormulaException($"no progression called \"{key}\"");
        var levelValue = SheetFormulas.Number(level);
        return SheetFormulas.Number(Invoke(formula, _formulas.Names(formula).Select(n => (n, n == "level" ? (object)levelValue : Resolve(n) ?? throw new FormulaException($"nothing called \"{n}\""))).ToList()));
    }

    /// <summary>A named function called from outside a formula (a script handler's <c>ctx.call</c>), with this sheet as the one
    /// being worked out.</summary>
    internal double CallNamed(string name, IReadOnlyList<object?> arguments)
    {
        if (!_system.Functions.ContainsKey(name)) throw new FormulaException($"no function called \"{name}\"");
        using var _ = Enter();
        var function = _system.Functions[name];
        var expected = function.Type != null ? CompiledSuppliers.Arity(_system, function.Type) ?? arguments.Count
            : function.Script != null ? arguments.Count : _formulas.Function(name)?.Parameters.Length ?? 0;
        if (arguments.Count != expected) throw new FormulaException($"{name} takes {expected} arguments, not {arguments.Count}");
        return CallFunction(name, arguments.ToArray());
    }

    internal double CallFunction(string name, params object?[] arguments)
    {
        // A script the server left out (scripts turned off) gives 0, and is never run.
        if (_system.Functions.TryGetValue(name, out var left) && left.Script != null && _system.ScriptsLeftOut.Contains(left.Script, StringComparer.Ordinal)) return 0;
        if (_system.Functions.TryGetValue(name, out var definition) && (definition.Type ?? definition.Script) is { } supplied)
        {
            Step();
            var plain = arguments.Select(a => Plain(a) switch
            {
                FormulaList => throw new FormulaException($"{name} is a {(definition.Type != null ? "compiled" : "script")} function, which takes numbers, text and flags, not a list"),
                FormulaText text => text.ToString(),
                FormulaItem item => item.Value ?? (object?)item.Flag,
                var value => value
            }).ToList();
            return definition.Type != null
                ? CompiledSuppliers.Function(_system, name, supplied, plain).Value
                : SystemScripts.For(_system).Function(name, supplied, plain).Value;
        }

        if (_formulas.Function(name) is not { } function) throw new FormulaException($"no function called \"{name}\"");
        // Every parameter is bound, even one the body's identifiers do not list: a parameter may share its name with a built-in
        // (bonusSpells(score, level) and score(key)), and then the parser takes it for the function.
        var bound = function.Parameters.Select((p, i) => (p, Plain(arguments[i]) ?? throw new FormulaException($"no value for \"{p}\""))).ToList();
        foreach (var n in _formulas.Names(function.Body).Where(n => !function.Parameters.Contains(n)))
        {
            bound.Add((n, Resolve(n) ?? throw new FormulaException($"nothing called \"{n}\"")));
        }

        return SheetFormulas.Number(Invoke(function.Body, bound));
    }

    internal double ModifierTotal(string target)
    {
        // Collected before the target is marked: working out which conditions hold may itself read modifiers(target) (a track's threshold), without
        // the conditions' own effects (Modifiers), and that is no loop.
        Modifiers();
        var key = "modifiers:" + target;
        return Once(key, $"modifiers('{target}')", () => Stack(key, new[] { target }, null));
    }

    /// <summary>What the kind's modifiers add to a roll that reads <paramref name="targets"/> (an action's roll site), for a kind the sheet rules do not apply to, where the kind's model owns the conditions. The
    /// targets one of the kind's values already counts (<c>modifiers: attack</c>) are left out, so nothing counts twice. They stack together as one pool, apart from the values' own. 0 when they cannot be worked out.</summary>
    internal double SiteModifier(IReadOnlyCollection<string> targets)
    {
        using var _ = Enter();
        var counted = (Kind?.Values ?? new List<ValueDefinition>()).SelectMany(v => Strings(v.Modifiers)).ToHashSet(StringComparer.Ordinal);
        var rest = targets.Where(t => !counted.Contains(t)).ToList();
        if (rest.Count == 0) return 0;
        try
        {
            return Stack("site", rest, null);
        }
        catch (FormulaException)
        {
            return 0;
        }
    }

    /// <summary><c>link('crew', 'tier')</c>: the worked-out value (or keyed entry, track maximum, attribute) of the linked sheet. 0 when the sheet has no such
    /// link set, the link is unknown (no <see cref="ILinkedSheets"/>), the linked actor is gone or of another kind, or it has no such value. The linked
    /// sheet is worked out by a model with no resolver of its own, so its links are not followed: one step only.</summary>
    /// <exception cref="FormulaException">The kind declares no link with that key.</exception>
    internal double LinkValue(object? linkKey, object? value)
    {
        var key = linkKey?.ToString() ?? string.Empty;
        if (Kind == null || Kind.Links.All(l => l.Key != key)) throw new FormulaException($"no link called \"{key}\"");
        if (LinkModel(key) is not { } linked) return 0;
        var name = value?.ToString() ?? string.Empty;
        // What only the rules work out and the sheet does not store (saves.fort, skills.stealth, perception) first; the rule engine runs for those names alone.
        // Every other name (level, armorClass, a value of the kind) reads the plain linked model, with no pass over the linked sheet.
        if (SheetRuleEngine.WorksOut(_system, name) && SheetRuleEngine.AppliesTo(_system, linked.Model.Kind))
        {
            var plain = name.StartsWith(SheetEvaluation.PlainRoot + ".", StringComparison.Ordinal);
            var worked = plain ? linked.WorkedOutPlain() : linked.WorkedOut();
            if (plain) name = name[(SheetEvaluation.PlainRoot.Length + 1)..];
            if (linked.Failed && _result.Warnings.All(w => w.FieldKey != "link:" + key))
            {
                // The linked sheet's rules threw: what only they give reads 0, and the sheet says so.
                var label = Kind.Links.First(l => l.Key == key).Label ?? key;
                _result.Warnings.Add(new RuleViolation("link:" + key,
                    $"{label}: the system's formula for this can't be worked out, so it is left out. The GM can check the system's rules.",
                    "Actor.Rule.FormulaError", new object?[] { label }));
            }

            if (worked != null && worked.TryGetValue(name, out var number)) return number;
        }

        return linked.Model.Path(name) is { } found ? SheetFormulas.Number(found) : 0;
    }

    /// <summary>The sheet a link points to: its model, and, when the system's <c>sheetRules</c> apply to its kind, what the rule engine works out of it
    /// (<see cref="SheetEvaluation.WorkedOut"/>), worked out once, the first time a name needs it.</summary>
    internal sealed class LinkedSheet(SheetModel owner, IReadOnlyDictionary<string, object> sheet, SheetModel model)
    {
        private IReadOnlyDictionary<string, double>? _worked;
        private bool _tried;

        public SheetModel Model { get; } = model;

        /// <summary>Whether the rule engine threw on the linked sheet (<see cref="WorkedOut"/> then gave none).</summary>
        public bool Failed { get; private set; }

        /// <summary>The rule engine's numbers for the linked sheet, its own links not followed (no <see cref="ILinkedSheets"/> is passed), or null when the
        /// rules do not apply to its kind or it cannot be worked out. The pass runs in the middle of the outer formula, so the model the formula functions
        /// read (<see cref="Need"/>) is put back when it returns, an exception included.</summary>
        public IReadOnlyDictionary<string, double>? WorkedOut()
        {
            if (_tried) return _worked;
            _tried = true;
            if (!SheetRuleEngine.AppliesTo(owner._system, Model.Kind)) return null;
            var outer = _current;
            try
            {
                // Values only: the pickers' options (every candidate of every list tested against the sheet) are left out.
                return _worked = new SheetRuleEngine(owner._system, owner._resolver) { Options = false }.Evaluate(sheet).WorkedOut();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // A sheet the rules cannot work out has no such numbers (they read 0, and the outer sheet warns); the kind's own names are still read.
                Failed = true;
                return null;
            }
            finally
            {
                _current = outer;
            }
        }

        private IReadOnlyDictionary<string, double>? _plain;
        private bool _triedPlain;

        /// <summary>The numbers of <see cref="WorkedOut"/> with no condition holding and no shield counted (a raised shield is a condition), under the same names, plus the armor class under its key
        /// (<c>link('x', 'plain.saves.con')</c>); null as <see cref="WorkedOut"/> is.</summary>
        public IReadOnlyDictionary<string, double>? WorkedOutPlain()
        {
            if (_triedPlain) return _plain;
            _triedPlain = true;
            if (!SheetRuleEngine.AppliesTo(owner._system, Model.Kind)) return null;
            var outer = _current;
            try
            {
                // The sheet with no condition holding, worked out as it stands. The armor class is the rules' total less the shields that count in it. On a
                // system that raises shields (ArmorClassRules.ShieldRaisedEffect) no shield counts with no condition held, so nothing is taken off (and the
                // "when raised" line is outside Parts, so it is never taken off); on one that does not, the sheet adds a shield's bonus whenever it is equipped,
                // and that is taken off. A sheet that keeps its own armor class keeps that.
                var bare = new Dictionary<string, object>(sheet) { [ConditionsKey] = new List<object>() };
                foreach (var (_, key, _) in SheetConditions.Valued(owner._system)) bare[key] = 0L;
                // The conditions the sheet's own load brings are conditions too: with none holding, the master's Encumbered does not reach what a link reads.
                bare.Remove(DerivedConditionsKey);
                var evaluation = new SheetRuleEngine(owner._system, owner._resolver) { Options = false }.Evaluate(bare);
                var values = new Dictionary<string, double>(evaluation.WorkedOut(), StringComparer.Ordinal);
                if (owner._system.SheetRules?.ArmorClass is { } armor)
                {
                    if (evaluation.ArmorClass is { Active: true } summary)
                    {
                        var shields = summary.Parts.Where(p => p.Kind == "bonus" && p.Entry != null && SheetRuleEngine.IsShield(p.Entry, armor)).Sum(p => p.Value);
                        values[armor.Key] = summary.Total - shields;
                    }
                    else if (YamlValues.ToNumber(sheet.GetValueOrDefault(armor.Key)) is { } stored)
                    {
                        values[armor.Key] = stored;
                    }
                }

                return _plain = values;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                Failed = true;
                return null;
            }
            finally
            {
                _current = outer;
            }
        }
    }

    /// <summary>The linked sheets a pass has worked out, by link key. One <c>Recompute</c> builds several models of the same sheet (<see cref="SheetRuleEngine"/>'s
    /// model, its track maxima, the prerequisite checks), and they share one, so a linked sheet's rules run once for all of them. Only for models of a sheet whose
    /// links do not change between them.</summary>
    internal sealed class LinkCache
    {
        internal Dictionary<string, LinkedSheet?> Models { get; } = new(StringComparer.Ordinal);
    }

    private LinkedSheet? LinkModel(string linkKey)
    {
        if (_linkModels.TryGetValue(linkKey, out var known)) return known;
        var sheet = SheetLinks.Linked(_system, Kind, _sheet, linkKey, _linked);
        return _linkModels[linkKey] = sheet == null ? null : new LinkedSheet(this, sheet, new SheetModel(_system, _resolver, sheet));
    }

    internal bool Has(string? condition) => Conditions().Any(c => string.Equals(c, condition, StringComparison.OrdinalIgnoreCase));
}
