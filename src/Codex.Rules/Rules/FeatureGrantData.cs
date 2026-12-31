using System.Globalization;

namespace Codex.Rules;

/// <summary>One modifier of a feature: <c>{ target, amount, type, when }</c>. Keys the editor does not know stay in <see cref="Extra"/>.</summary>
public sealed class GrantModifier
{
    public string Target { get; set; } = string.Empty;
    public string Amount { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string When { get; set; } = string.Empty;

    /// <summary>Set when the modifier is a tick box the player chooses at the roll; null for an always-on one.</summary>
    public GrantOptIn? OptIn { get; set; }
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>A modifier's <c>optIn: { label, spends: { key, amount }, ends }</c>. <see cref="SpendKey"/> empty means it spends nothing.</summary>
public sealed class GrantOptIn
{
    public string Label { get; set; } = string.Empty;
    public string SpendKey { get; set; } = string.Empty;
    public string SpendAmount { get; set; } = string.Empty;
    public bool Ends { get; set; }
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>One thing a feature adds to a list: <c>{ to, entries, level }</c>. The ranked-list keys (<c>rank</c>, <c>raise</c>, and a choice's
/// <c>choice</c>, <c>choose</c>, <c>from</c>, <c>minRank</c>, <c>maxRank</c>) stay in <see cref="Extra"/>, and round-trip untouched.</summary>
public sealed class GrantAdd
{
    public string To { get; set; } = string.Empty;
    public List<string> Entries { get; set; } = new();
    public int? Level { get; set; }
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>A feature's counter: <c>{ max, recoversOn, key }</c>.</summary>
/// <summary>A feature's counter: <c>{ max, key, recoversOn, recovers, regain }</c>. <see cref="Key"/> names the pool, so two
/// features can share it (one owns it, others <c>spends</c> from it). <see cref="Recovers"/> are the refill rules beyond
/// <see cref="RecoversOn"/> (which means a full refill on each rest named); <see cref="Regain"/> is <c>gm</c> when only the GM
/// may add a use back by hand, empty for the owner and the GM.</summary>
public sealed class GrantUses
{
    public string Max { get; set; } = "1";
    public string Key { get; set; } = string.Empty;
    public string Regain { get; set; } = string.Empty;
    public List<string> RecoversOn { get; set; } = new();
    public List<GrantRecover> Recovers { get; set; } = new();
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>One refill rule of a counter: <c>{ on, amount, when }</c>. <c>on</c> is a rest's name or a moment
/// (<c>initiative</c>, <c>dawn</c>, <c>manual</c>); <c>amount</c> is <c>all</c> (empty here), a number, a formula or dice;
/// <c>when</c> is <c>empty</c> or a formula about the character.</summary>
public sealed class GrantRecover
{
    public string On { get; set; } = string.Empty;
    public string Amount { get; set; } = string.Empty;
    public string When { get; set; } = string.Empty;
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>What a feature spends from a pool another feature owns: <c>{ key, amount }</c>. <c>amount: ask</c> lets the player
/// choose how much each time.</summary>
public sealed class GrantSpend
{
    public string Key { get; set; } = string.Empty;
    public string Amount { get; set; } = "1";
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>What a use puts on its targets: <c>imposes: { save, dc, conditions }</c>. <see cref="Conditions"/> are the rows as the data holds them (<see cref="ImposedCondition"/>).</summary>
public sealed class GrantImposes
{
    public string Save { get; set; } = string.Empty;
    public string Dc { get; set; } = string.Empty;
    public List<object> Conditions { get; set; } = new();
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>How the player chooses among a feature's <c>options</c>: <c>choose: { id, count, onChange, changesOn }</c>. <see cref="Id"/> is
/// required and names the choice within the entry; <see cref="Count"/> is empty for the default of 1; <see cref="OnChange"/> is empty for
/// <c>keep</c>.</summary>
public sealed class GrantChoose
{
    public string Id { get; set; } = string.Empty;
    public string Count { get; set; } = string.Empty;
    public string OnChange { get; set; } = string.Empty;
    public List<string> ChangesOn { get; set; } = new();
    public Dictionary<string, object> Extra { get; } = new();
}

/// <summary>One of a feature's <c>options</c>: a name, its text, and the grants it carries when chosen (<see cref="Grants"/>, edited as any
/// feature's). Keys the editor does not know, such as options nested in an option, stay in <see cref="Extra"/>.</summary>
public sealed class GrantOption
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public FeatureGrantData Grants { get; set; } = new();
    public Dictionary<string, object> Extra { get; } = new();

    /// <summary>The option as the feature dictionary the nested editor reads: its name, text, unknown keys and grants.</summary>
    public Dictionary<string, object> ToFeature()
    {
        var map = new Dictionary<string, object>(Extra) { ["name"] = Name };
        if (Description.Trim().Length > 0) map["description"] = Description;
        Grants.Apply(map);
        return map;
    }
}

/// <summary>
/// The <c>modifiers</c>, <c>adds</c>, <c>uses</c> (with its <c>key</c>, <c>recovers</c> and <c>regain</c>) and <c>spends</c> of one feature (a row, or a whole entry) as the feature editor edits them.
/// <see cref="Read"/> takes them out of the feature's dictionary the way the sheet rules read them (a lone map counts as a
/// list of one; <c>uses: 2</c> as a counter of two), <see cref="Apply"/> puts them back: numbers as numbers, formulas as
/// text, and a structure with nothing in it is left out. A modifier or add being filled in stays, so the editor can show it.
/// </summary>
public sealed class FeatureGrantData
{
    public List<GrantModifier> Modifiers { get; } = new();
    public List<GrantAdd> Adds { get; } = new();
    public GrantUses? Uses { get; set; }

    /// <summary>What the feature spends from a pool, or null: <c>spends: { key, amount }</c>.</summary>
    public GrantSpend? Spends { get; set; }

    /// <summary>What a use puts on its targets, or null.</summary>
    public GrantImposes? Imposes { get; set; }

    /// <summary>What a use costs of a turn (<see cref="Codex.Plugin.Abstractions.SheetRules.ActionCosts"/>); empty when it does not say.</summary>
    public string Takes { get; set; } = string.Empty;

    /// <summary>The words of a <c>takes</c> as it is written: one, or a list a writer made of it. Empty for none.</summary>
    internal static string TakesOf(object? raw) =>
        (raw is IEnumerable<object> many ? string.Join(", ", many) : Convert.ToString(raw, CultureInfo.InvariantCulture))?.Trim() ?? string.Empty;

    /// <summary>The feature's own script (<see cref="AbilityScripts"/>), as it was typed; empty for none.</summary>
    public string Script { get; set; } = string.Empty;

    /// <summary>"Choose one of the following": the rows to choose between, and how (<see cref="Choose"/>). Each option may carry its own grants.</summary>
    public List<GrantOption> Options { get; } = new();

    /// <summary>How the options are chosen between; written only while there are options.</summary>
    public GrantChoose? Choose { get; set; }

    /// <summary>The property keys of an entry (or a feature row) that carry grants. They are data the engine reads, not fields an entity type
    /// declares: the editor would show them as text boxes.</summary>
    public static readonly IReadOnlyList<string> GrantKeys = new[] { "modifiers", "adds", "uses", "spends", "imposes", "takes", "options", "choose", AbilityScripts.Key };

    /// <summary>The grants held in <paramref name="feature"/>; empty when it holds none.</summary>
    public static FeatureGrantData Read(IReadOnlyDictionary<string, object>? feature)
    {
        var data = new FeatureGrantData();
        if (feature == null) return data;

        foreach (var map in Maps(feature.GetValueOrDefault("modifiers")))
        {
            var modifier = new GrantModifier
            {
                Target = Text(map, "target"), Amount = Text(map, "amount"), Type = Text(map, "type"), When = Text(map, "when")
            };
            CopyExtra(map, modifier.Extra, "target", "amount", "type", "when", "optIn");
            modifier.OptIn = ReadOptIn(Get(map, "optIn"));
            data.Modifiers.Add(modifier);
        }

        foreach (var map in Maps(feature.GetValueOrDefault("adds")))
        {
            var add = new GrantAdd { To = Text(map, "to"), Entries = Texts(Get(map, "entries")), Level = Whole(Get(map, "level")) };
            CopyExtra(map, add.Extra, "to", "entries", "level");
            data.Adds.Add(add);
        }

        switch (feature.GetValueOrDefault("uses"))
        {
            case IDictionary<string, object> map:
                var uses = new GrantUses
                {
                    Max = Text(map, "max"), Key = Text(map, "key"), Regain = Text(map, "regain"), RecoversOn = Texts(Get(map, "recoversOn"))
                };
                foreach (var rule in Maps(Get(map, "recovers")))
                {
                    var recover = new GrantRecover { On = Text(rule, "on"), Amount = Text(rule, "amount"), When = Text(rule, "when") };
                    CopyExtra(rule, recover.Extra, "on", "amount", "when");
                    uses.Recovers.Add(recover);
                }

                CopyExtra(map, uses.Extra, "max", "key", "regain", "recoversOn", "recovers");
                data.Uses = uses;
                break;
            case null or string { Length: 0 }:
                break;
            case var plain when Convert.ToString(plain, CultureInfo.InvariantCulture) is { Length: > 0 } text:
                data.Uses = new GrantUses { Max = text };
                break;
        }

        if (feature.GetValueOrDefault("spends") is IDictionary<string, object> spendMap)
        {
            var spend = new GrantSpend { Key = Text(spendMap, "key"), Amount = Text(spendMap, "amount") };
            CopyExtra(spendMap, spend.Extra, "key", "amount");
            data.Spends = spend;
        }

        if (feature.GetValueOrDefault("imposes") is IDictionary<string, object> imposesMap)
        {
            data.Imposes = new GrantImposes
            {
                Save = Text(imposesMap, "save"), Dc = Text(imposesMap, "dc"),
                Conditions = Get(imposesMap, "conditions") switch { string one => new() { one }, IDictionary<string, object> one => new() { one }, IEnumerable<object> many => many.ToList(), _ => new() }
            };
            CopyExtra(imposesMap, data.Imposes.Extra, "save", "dc", "conditions");
        }

        data.Takes = TakesOf(feature.GetValueOrDefault("takes"));

        data.Script = feature.GetValueOrDefault(AbilityScripts.Key) as string ?? string.Empty;

        foreach (var map in Maps(feature.GetValueOrDefault("options")))
        {
            var option = new GrantOption { Name = Text(map, "name"), Description = Text(map, "description"), Grants = Read(new Dictionary<string, object>(map)) };
            CopyExtra(map, option.Extra, new[] { "name", "description" }.Concat(GrantKeys).ToArray());
            data.Options.Add(option);
        }

        switch (feature.GetValueOrDefault("choose"))
        {
            case IDictionary<string, object> chooseMap:
                var choose = new GrantChoose
                {
                    Id = Text(chooseMap, "id"), Count = Text(chooseMap, "count"), OnChange = Text(chooseMap, "onChange"), ChangesOn = Texts(Get(chooseMap, "changesOn"))
                };
                CopyExtra(chooseMap, choose.Extra, "id", "count", "onChange", "changesOn");
                data.Choose = choose;
                break;
            case null or string { Length: 0 }:
                break;
            case var id when Convert.ToString(id, CultureInfo.InvariantCulture) is { Length: > 0 } text:
                data.Choose = new GrantChoose { Id = text.Trim() };
                break;
        }

        return data;
    }

    /// <summary>Writes the grants into <paramref name="feature"/>, replacing its <c>modifiers</c>, <c>adds</c> and <c>uses</c>
    /// and removing a key that has nothing left. Every other key of the feature is untouched.</summary>
    public void Apply(IDictionary<string, object> feature)
    {
        Set(feature, "modifiers", Modifiers.Count == 0 ? null : Modifiers.Select(ModifierMap).Cast<object>().ToList());
        Set(feature, "adds", Adds.Count == 0 ? null : Adds.Select(AddMap).Cast<object>().ToList());
        Set(feature, "uses", Uses == null ? null : UsesMap(Uses));
        Set(feature, "spends", Spends == null ? null : SpendsMap(Spends));
        Set(feature, "imposes", Imposes == null ? null : ImposesMap(Imposes));
        Set(feature, "takes", Takes.Length == 0 ? null : Takes);
        Set(feature, AbilityScripts.Key, string.IsNullOrWhiteSpace(Script) ? null : Script);
        Set(feature, "options", Options.Count == 0 ? null : Options.Select(o => (object)o.ToFeature()).ToList());
        Set(feature, "choose", Options.Count == 0 || Choose == null ? null : ChooseMap(Choose));
    }

    private static Dictionary<string, object> ImposesMap(GrantImposes i)
    {
        var map = new Dictionary<string, object>(i.Extra);
        if (i.Save.Length > 0) map["save"] = i.Save;
        if (i.Dc.Trim().Length > 0) map["dc"] = Value(i.Dc);
        map["conditions"] = i.Conditions;
        return map;
    }

    private static Dictionary<string, object> ChooseMap(GrantChoose c)
    {
        var map = new Dictionary<string, object>(c.Extra) { ["id"] = c.Id.Trim() };
        if (c.Count.Trim().Length > 0) map["count"] = Value(c.Count);
        if (c.OnChange.Trim().Length > 0) map["onChange"] = c.OnChange.Trim();
        if (c.ChangesOn.Count > 0) map["changesOn"] = c.ChangesOn.Cast<object>().ToList();
        return map;
    }

    /// <summary>Whether the feature spends from a pool the sheet can find (a key is set).</summary>
    public bool HasSpend => Spends is { Key.Length: > 0 };

    /// <summary>How many modifiers, adds and counters the feature has that the sheet will apply (a target or a list chosen,
    /// entries given, a maximum set).</summary>
    public (int Modifiers, int Adds, int Counters) Counts() =>
        (Modifiers.Count(m => m.Target.Length > 0), Adds.Count(a => (a.To.Length > 0 && (a.Entries.Count > 0 || a.Extra.ContainsKey("choice") || a.Extra.ContainsKey("choose") || a.Extra.ContainsKey("rank") || a.Extra.ContainsKey("raise")))
            || (a.To.Length == 0 && a.Extra.ContainsKey("choice"))), Uses is { Max.Length: > 0 } ? 1 : 0);

    /// <summary>A number typed into an amount, a maximum or a level stays a number; anything else is a formula, and stays text.</summary>
    public static object Value(string text)
    {
        var trimmed = text.Trim();
        if (long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)) return whole;
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) return number;
        return trimmed;
    }

    /// <summary>Entries typed as <c>"a, b"</c>, split on commas and trimmed.</summary>
    public static List<string> SplitEntries(string? raw) =>
        (raw ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>A level typed in, or null when the box is empty or is no whole number from 1 up.</summary>
    public static int? ParseLevel(string? raw) =>
        int.TryParse(raw?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level >= 1 ? level : null;

    private static GrantOptIn? ReadOptIn(object? raw)
    {
        switch (raw)
        {
            case true:
                return new GrantOptIn();
            case IDictionary<string, object> map:
                var optIn = new GrantOptIn { Label = Text(map, "label"), Ends = Text(map, "ends").Equals("true", StringComparison.OrdinalIgnoreCase) };
                if (Get(map, "spends") is IDictionary<string, object> spend)
                {
                    optIn.SpendKey = Text(spend, "key");
                    optIn.SpendAmount = Text(spend, "amount");
                }

                CopyExtra(map, optIn.Extra, "label", "spends", "ends");
                return optIn;
            default:
                return null;
        }
    }

    private static Dictionary<string, object> OptInMap(GrantOptIn o)
    {
        var map = new Dictionary<string, object>(o.Extra);
        if (o.Label.Trim().Length > 0) map["label"] = o.Label.Trim();
        if (o.SpendKey.Trim().Length > 0)
        {
            map["spends"] = new Dictionary<string, object> { ["key"] = o.SpendKey.Trim(), ["amount"] = o.SpendAmount.Trim().Length > 0 ? Value(o.SpendAmount) : 1L };
        }

        if (o.Ends) map["ends"] = true;
        return map;
    }

    private static Dictionary<string, object> ModifierMap(GrantModifier m)
    {
        var map = new Dictionary<string, object>(m.Extra) { ["target"] = m.Target };
        if (m.OptIn is { } optIn) map["optIn"] = OptInMap(optIn);
        if (m.Amount.Trim().Length > 0) map["amount"] = Value(m.Amount);
        if (m.Type.Trim().Length > 0) map["type"] = m.Type.Trim();
        if (m.When.Trim().Length > 0) map["when"] = m.When.Trim();
        return map;
    }

    private static Dictionary<string, object> AddMap(GrantAdd a)
    {
        var map = new Dictionary<string, object>(a.Extra) { ["to"] = a.To };
        if (a.Entries.Count > 0) map["entries"] = a.Entries.Cast<object>().ToList();
        if (a.Level is { } level) map["level"] = (long)level;
        return map;
    }

    private static Dictionary<string, object> UsesMap(GrantUses u)
    {
        var map = new Dictionary<string, object>(u.Extra) { ["max"] = Value(u.Max) };
        if (u.Key.Trim().Length > 0) map["key"] = u.Key.Trim();
        if (u.Regain.Trim().Length > 0) map["regain"] = u.Regain.Trim();
        if (u.RecoversOn.Count > 0) map["recoversOn"] = u.RecoversOn.Cast<object>().ToList();
        var recovers = u.Recovers.Where(r => r.On.Trim().Length > 0).Select(r =>
        {
            var rule = new Dictionary<string, object>(r.Extra) { ["on"] = r.On.Trim() };
            if (r.Amount.Trim().Length > 0 && !r.Amount.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) rule["amount"] = Value(r.Amount);
            if (r.When.Trim().Length > 0) rule["when"] = r.When.Trim();
            return (object)rule;
        }).ToList();
        if (recovers.Count > 0) map["recovers"] = recovers;
        return map;
    }

    private static Dictionary<string, object> SpendsMap(GrantSpend s)
    {
        var map = new Dictionary<string, object>(s.Extra) { ["key"] = s.Key.Trim() };
        if (s.Amount.Trim().Length > 0) map["amount"] = s.Amount.Trim().Equals("ask", StringComparison.OrdinalIgnoreCase) ? "ask" : Value(s.Amount);
        return map;
    }

    private static void Set(IDictionary<string, object> feature, string key, object? value)
    {
        if (value == null) feature.Remove(key);
        else feature[key] = value;
    }

    private static void CopyExtra(IDictionary<string, object> from, Dictionary<string, object> to, params string[] known)
    {
        foreach (var (key, value) in from)
        {
            if (!known.Contains(key, StringComparer.Ordinal)) to[key] = value;
        }
    }

    private static IEnumerable<IDictionary<string, object>> Maps(object? value) => value switch
    {
        IDictionary<string, object> one => new[] { one },
        string => Enumerable.Empty<IDictionary<string, object>>(),
        IEnumerable<object> many => many.OfType<IDictionary<string, object>>(),
        _ => Enumerable.Empty<IDictionary<string, object>>()
    };

    private static object? Get(IDictionary<string, object> map, string key) => map.TryGetValue(key, out var value) ? value : null;

    private static string Text(IDictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty : string.Empty;

    private static List<string> Texts(object? value) => value switch
    {
        null => new List<string>(),
        string text => SplitEntries(text),
        IEnumerable<object> many => many.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty).Where(v => v.Length > 0).ToList(),
        _ => new List<string> { Convert.ToString(value, CultureInfo.InvariantCulture)! }
    };

    private static int? Whole(object? value) =>
        value == null ? null : double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (int)n : null;
}
