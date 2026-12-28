using System.Text;
using System.Text.Json;
using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The working parts a system already has for a homebrew ability to be built from: the pools its features own and spend from, its spell
/// slots, one real example of each kind of effect, and the tables its rules read by level. What a writer (the world builder's model) is
/// shown before it writes an ability, so the ability draws on what is there. Everything is read from the Library and system.yaml, with the
/// system author's own notes (<see cref="SheetRules.PoolNotes"/>); nothing here is any game's word.
/// </summary>
public static class SystemParts
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Row(ContentEntry Entry, string Name, IDictionary<string, object> Data);

    private sealed class Pool(string key)
    {
        public string Key { get; } = key;
        public Row? Owner { get; set; }
        public List<string> SpentBy { get; } = new();
        public int Spenders { get; set; }
    }

    /// <summary>The content types whose entries carry features in <paramref name="system"/>: the ones to hand to <see cref="Describe"/>.</summary>
    public static IReadOnlyList<string> CarrierTypes(SystemDefinition system) =>
        FeatureGrantVocabulary.For(system) is { } vocabulary ? system.EntityTypes.Select(t => t.Type).Where(t => vocabulary.CarrierFor(t) != null).ToList() : Array.Empty<string>();

    /// <summary>The entry properties the rules look up a row of by level (a class's spells per day, its feat picks). Their rows have a level
    /// and numbers, and no name.</summary>
    public static IReadOnlySet<string> LevelTables(SystemDefinition system)
    {
        if (system.SheetRules is not { } rules) return new HashSet<string>();
        var lookups = rules.Lists.SelectMany(l => l.Where.Select(w => w.LteLookup).Append(l.MaxCount?.Lookup).Concat(l.MaxCount?.Also ?? Enumerable.Empty<LookupRule>()));
        return rules.SlotPools.Where(p => p.Sources.Count == 0).Select(p => p.Table).Concat(lookups.OfType<LookupRule>().Select(l => l.Table))
            .Where(t => !string.IsNullOrEmpty(t)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A field's description for a model, with the keys of its rows: a person sees them as the headings of a table, a model has to be told.</summary>
    public static string? HintOf(FieldDefinition field) =>
        field.Columns is { Count: > 0 } columns ? $"{field.Description} Keys of a row: {string.Join(", ", columns.Select(c => c.Key))}.".Trim() : field.Description;

    /// <summary>The numbers of the character sheet that something of the system's is paid with, after a roll (Luck, hero points) or by an action (focus points): an ability may
    /// be paid with them too. Hit points and the like are tracks nobody spends, and no pool.</summary>
    /// <param name="sheet">Only those of this sheet's kind; null: of every kind.</param>
    public static IReadOnlyList<TrackDefinition> SpendableTracks(SystemDefinition system, IReadOnlyDictionary<string, object>? sheet = null)
    {
        var spent = system.RollSpends.Select(s => s.Spend?.Track).Concat((system.SheetRules?.Actions ?? new List<ActionSource>()).Select(a => a.SpendsPool?.Key)).ToHashSet();
        var kinds = sheet == null ? system.SheetKinds : SheetLayout.KindOf(system, sheet) is { } kind ? new List<SheetKindDefinition> { kind } : new List<SheetKindDefinition>();
        return kinds.SelectMany(k => k.Tracks).Where(t => t.Each == null && t.Holds == null && spent.Contains(t.Key)).DistinctBy(t => t.Key).ToList();
    }

    /// <summary>What the features of <paramref name="proposed"/> spend from that nothing has: not another feature of <paramref name="entries"/>
    /// or of the proposal, not a resource, a track that is spent or a slot level. The sheet gives such a feature no button.</summary>
    public static IReadOnlyList<(string Feature, string Key)> UnknownPools(SystemDefinition system, ContentEntry proposed, IEnumerable<ContentEntry> entries)
    {
        if (FeatureGrantVocabulary.For(system) is not { } vocabulary) return Array.Empty<(string, string)>();
        var spends = Rows(vocabulary, proposed).SelectMany(r => SpendsOf(r.Data).Select(s => (Feature: r.Name, Key: Text(s, "key")))).Where(s => s.Key.Length > 0).ToList();
        if (spends.Count == 0) return Array.Empty<(string, string)>();
        var owned = entries.Append(proposed).SelectMany(e => Rows(vocabulary, e)).Select(r => Text(Map(r.Data, "uses"), "key")).Where(k => k.Length > 0)
            .Select(SheetRuleEngine.Slug).ToHashSet(StringComparer.Ordinal);
        return spends.Where(s => !owned.Contains(SheetRuleEngine.Slug(s.Key)) && system.Resources.All(r => r.Key != s.Key) && SpendableTracks(system).All(t => t.Key != s.Key)
            && system.SheetRules!.SlotPools.All(p => !p.OwnsLevel(s.Key))).Distinct().ToList();
    }

    /// <summary>The modifiers of <paramref name="proposed"/> that change what no rule of the system reads. They load fine and do nothing.</summary>
    public static IReadOnlyList<(string Feature, string Target)> UnknownTargets(SystemDefinition system, ContentEntry proposed)
    {
        if (FeatureGrantVocabulary.For(system) is not { } vocabulary) return Array.Empty<(string, string)>();
        return Rows(vocabulary, proposed).SelectMany(r => Maps(r.Data, "modifiers").Select(m => (Feature: r.Name, Target: Text(m, "target"))))
            .Where(m => m.Target.Length > 0 && !vocabulary.Targets.Any(t => t.Key.Equals(m.Target, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
    }

    /// <summary>The conditions <paramref name="proposed"/> puts on a target, by a feature or by its own roll map, that the system has none of. They are left out, so nothing is offered.</summary>
    public static IReadOnlyList<string> UnknownConditions(SystemDefinition system, ContentEntry proposed)
    {
        var features = FeatureGrantVocabulary.For(system) is { } vocabulary ? Rows(vocabulary, proposed).Select(r => Map(r.Data, "imposes")) : Array.Empty<IDictionary<string, object>?>();
        var rolled = (system.SheetRules?.Actions ?? new List<ActionSource>()).Select(a => a.Property).Distinct().Select(p => proposed.Properties.GetValueOrDefault(p) as IDictionary<string, object>);
        return features.Concat(rolled).OfType<IDictionary<string, object>>()
            .SelectMany(m => m.TryGetValue("conditions", out var conditions) ? ImposedCondition.Unknown(system, conditions) : Array.Empty<string>()).Distinct().ToList();
    }

    /// <summary>The parts as text, or null when the system reads no features from entries.</summary>
    /// <param name="entries">Every entry of the <see cref="CarrierTypes"/> the campaign offers, homebrew included.</param>
    public static string? Describe(SystemDefinition system, IReadOnlyList<ContentEntry> entries)
    {
        if (FeatureGrantVocabulary.For(system) is not { } vocabulary) return null;
        var rules = system.SheetRules!;
        var rows = entries.SelectMany(e => Rows(vocabulary, e)).ToList();
        var pools = new Dictionary<string, Pool>(StringComparer.Ordinal);
        Pool Of(string key) => pools.TryGetValue(SheetRuleEngine.Slug(key), out var pool) ? pool : pools[SheetRuleEngine.Slug(key)] = new Pool(key);
        foreach (var row in rows)
        {
            if (Text(Map(row.Data, "uses"), "key") is { Length: > 0 } owned) Of(owned).Owner ??= row;
            foreach (var spend in SpendsOf(row.Data).Where(s => Text(s, "key").Length > 0))
            {
                var pool = Of(Text(spend, "key"));
                pool.Spenders++;
                if (pool.SpentBy.Count < 6) pool.SpentBy.Add($"{row.Name} ({(Text(spend, "amount") is { Length: > 0 } amount ? amount : "1")})");
            }
        }

        var notes = rules.PoolNotes.ToDictionary(n => SheetRuleEngine.Slug(n.Key), n => n.Value);
        var sb = new StringBuilder();
        var shared = pools.Where(p => p.Value.Owner != null && (p.Value.Spenders > 0 || notes.ContainsKey(p.Key))).ToList();
        if (shared.Count > 0)
        {
            sb.AppendLine("Pools the game already has. An ability draws on one with \"spends\": {\"key\": .., \"amount\": ..}; it works for a character who has the entry that gives the pool. " +
                          "When the character will not have any of these, make a new pool: give one feature \"uses\" with a \"key\", and the others \"spends\" with the same key.");
            foreach (var (slug, pool) in shared)
            {
                var owner = pool.Owner!;
                var uses = Map(owner.Data, "uses")!;
                var name = Text(uses, "label") is { Length: > 0 } label ? label : owner.Name;
                sb.AppendLine($"- \"{pool.Key}\" ({name}): given by {owner.Entry.Type}/{owner.Entry.Id}, maximum {Text(uses, "max")}, {Refills(uses)}." +
                              (pool.Spenders > 0 ? $" Spent by: {string.Join(", ", pool.SpentBy)}{(pool.Spenders > pool.SpentBy.Count ? $" and {pool.Spenders - pool.SpentBy.Count} more" : "")}." : "") +
                              (notes.TryGetValue(slug, out var note) ? " " + note.Trim() : ""));
            }
        }

        foreach (var pool in rules.SlotPools.Where(p => p.Sources.Count == 0))
        {
            sb.AppendLine($"- {pool.Label}: \"{pool.Key}_1\" is a slot of level 1, \"{pool.Key}_2\" of level 2 and so on; \"spends\" with that key takes a slot of exactly that level." +
                          (pool.RecoversOn.Count > 0 ? $" They come back on: {string.Join(", ", pool.RecoversOn)}." : "") +
                          (notes.TryGetValue(SheetRuleEngine.Slug(pool.Key), out var note) ? " " + note.Trim() : ""));
        }

        foreach (var track in SpendableTracks(system))
        {
            sb.AppendLine($"- \"{track.Key}\" ({track.Label ?? track.Key}): a number every character of the kind that has it holds{(track.Max is { } most && most.All(char.IsDigit) ? $", maximum {most}" : "")}; any ability may \"spends\" it." +
                          (notes.TryGetValue(SheetRuleEngine.Slug(track.Key), out var note) ? " " + note.Trim() : ""));
        }

        static bool Given(IDictionary<string, object> add) => add.ContainsKey("entries") && !add.ContainsKey("free") && !add.ContainsKey("rank") && !add.ContainsKey("choice");
        bool HoldsEntries(IDictionary<string, object> add) => vocabulary.Lists.Any(l => l.EntityType != null && l.Key.Equals(Text(add, "to"), StringComparison.OrdinalIgnoreCase));

        // One real example of each kind of effect, the shortest there is: a model copies a shape better than it follows a description.
        var kinds = new (string What, Func<Row, (string Key, object Value)?> Pick)[]
        {
            ("uses that come back on a rest or a moment", r => Map(r.Data, "uses") is { } u && !u.ContainsKey("heals") ? ("uses", u) : null),
            ("a use that heals whoever uses it (temporary: true for temporary hit points)", r => Map(r.Data, "uses") is { } u && u.ContainsKey("heals") ? ("uses", u) : null),
            ("spending from a pool", r => Map(r.Data, "spends") is { } s ? ("spends", s) : null),
            ("a use that puts a condition on its target, which the game master confirms", r => Map(r.Data, "imposes") is { } i ? ("imposes", i) : null),
            ("a number that changes", r => Maps(r.Data, "modifiers").FirstOrDefault(m => !m.ContainsKey("optIn")) is { } m ? ("modifiers", new[] { m }) : null),
            ("a bonus the player ticks at the roll", r => Maps(r.Data, "modifiers").FirstOrDefault(m => m.ContainsKey("optIn")) is { } m ? ("modifiers", new[] { m }) : null),
            ("one more of something on the sheet, such as a save or a skill", r => Maps(r.Data, "adds").FirstOrDefault(a => Given(a) && !HoldsEntries(a)) is { } a ? ("adds", new[] { a }) : null),
            ("Library entries the character always has, such as spells", r => Maps(r.Data, "adds").FirstOrDefault(a => Given(a) && HoldsEntries(a)) is { } a ? ("adds", new[] { a }) : null),
            ("a spell cast without a slot (free: atWill, or a counter)", r => Maps(r.Data, "adds").FirstOrDefault(a => a.ContainsKey("free") && a.ContainsKey("entries")) is { } a ? ("adds", new[] { a }) : null),
            ("a choice of Library entries that meet conditions", r => Maps(r.Data, "adds").FirstOrDefault(a => a.ContainsKey("choice") && a.ContainsKey("where") && a.ContainsKey("to")
                && Maps(a, "where").All(w => !w.ContainsKey("containsChoice") && !w.ContainsKey("equalsChoice"))) is { } a ? ("adds", new[] { a }) : null)
        };
        var examples = kinds.Select(k => (k.What, Found: rows.Select(r => (Row: r, Part: k.Pick(r))).Where(x => x.Part != null)
                .Select(x => (x.Row, Text: $"\"{x.Part!.Value.Key}\": {JsonSerializer.Serialize(x.Part.Value.Value, Json)}")).OrderBy(x => x.Text.Length).FirstOrDefault()))
            .Where(x => x.Found.Text != null).ToList();
        if (examples.Count > 0)
        {
            sb.AppendLine().AppendLine("Working examples from the Library, one of each kind:");
            foreach (var (what, found) in examples) sb.AppendLine($"- {what}: {found.Text} ({found.Row.Name}, {found.Row.Entry.Type}/{found.Row.Entry.Id})");
        }

        var tables = LevelTables(system);
        var shownTables = system.EntityTypes.SelectMany(t => t.Fields.Where(f => tables.Contains(f.Key)).Select(f => (Type: t, Field: f)))
            .Select(x => (x.Type, x.Field, Example: entries.Where(e => e.Type.Equals(x.Type.Type, StringComparison.OrdinalIgnoreCase)).Select(e => (Entry: e, Rows: Maps(e.Properties, x.Field.Key).ToList())).FirstOrDefault(e => e.Rows.Count > 0)))
            .Where(x => x.Example.Entry != null).ToList();
        if (shownTables.Count > 0)
        {
            sb.AppendLine().AppendLine("Tables the sheet reads by level. Give one row for each level, 1 to the highest; without the table the character gets none of what it holds:");
            foreach (var (type, field, example) in shownTables)
            {
                // Two rows show how the numbers grow; the last is where a table with few rows stops.
                var two = new[] { example.Rows[0], example.Rows[Math.Min(4, example.Rows.Count - 1)] }.Distinct();
                sb.AppendLine($"- \"{field.Key}\" on a {type.Type}, such as {example.Entry.Name}: {string.Join(", ", two.Select(r => JsonSerializer.Serialize(r, Json)))}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string Refills(IDictionary<string, object> uses)
    {
        var said = (uses.TryGetValue("recoversOn", out var on) ? on is string one ? new[] { one } : (on as IEnumerable<object>)?.Select(o => o?.ToString() ?? "") ?? Array.Empty<string>() : Array.Empty<string>())
            .Select(rest => $"all on {rest}")
            .Concat(Maps(uses, "recovers").Select(r => $"{(Text(r, "amount") is { Length: > 0 } amount ? amount : "all")} on {Text(r, "on")}{(Text(r, "when") is { Length: > 0 } when ? $" when {when}" : "")}")).ToList();
        return said.Count == 0 ? "nothing refills it by itself" : "back: " + string.Join(", ", said);
    }

    // Every feature of an entry: the entry itself, its rows, and the options inside a feature.
    private static IEnumerable<Row> Rows(FeatureGrantVocabulary vocabulary, ContentEntry entry)
    {
        if (vocabulary.CarrierFor(entry.Type) is not { } carrier) return Array.Empty<Row>();
        var rows = new List<Row>();
        if (carrier.WholeEntry) rows.Add(new Row(entry, entry.Name, entry.Properties));
        foreach (var property in carrier.RowProperties) rows.AddRange(Maps(entry.Properties, property).Select(r => new Row(entry, Text(r, "name"), r)));
        return rows.SelectMany(r => Maps(r.Data, "options").Select(o => new Row(entry, $"{r.Name}: {Text(o, "name")}", o)).Prepend(r));
    }

    private static IEnumerable<IDictionary<string, object>> SpendsOf(IDictionary<string, object> feature) =>
        Maps(feature, "modifiers").Select(m => Map(Map(m, "optIn"), "spends")).Append(Map(feature, "spends")).OfType<IDictionary<string, object>>();

    private static IDictionary<string, object>? Map(IDictionary<string, object>? map, string key) => map != null && map.TryGetValue(key, out var value) ? value as IDictionary<string, object> : null;

    private static IEnumerable<IDictionary<string, object>> Maps(IDictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var value) && value is IEnumerable<object> list ? list.OfType<IDictionary<string, object>>() : Array.Empty<IDictionary<string, object>>();

    private static string Text(IDictionary<string, object>? map, string key) =>
        map != null && map.TryGetValue(key, out var value) ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
}
