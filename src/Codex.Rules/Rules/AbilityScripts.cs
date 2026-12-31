using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Acornima.Ast;
using Codex.Plugin.Abstractions;
using Jint;
using Jint.Native;
using JsFunction = Jint.Native.Function.Function;

namespace Codex.Rules;

/// <summary>Which ability of a sheet: its entry, its name and which copy of a repeatable pick (<see cref="ActiveFeature.Copy"/>).</summary>
public sealed record AbilityRef(string EntryId, string Name, int Copy = 1)
{
    public static AbilityRef Of(ActiveFeature feature) => new(feature.Source.Id, feature.Name, feature.Copy);

    internal bool Is(ActiveFeature feature) => this == Of(feature);
}

/// <summary>Why a script is refused. <see cref="Kind"/> and <see cref="Detail"/> let a page say it in the reader's language; <see cref="Text"/> is the English of it.</summary>
public sealed record ScriptProblem(ScriptProblemKind Kind, string Detail)
{
    public string Text => Kind switch
    {
        ScriptProblemKind.TooLong => $"it is longer than {AbilityScripts.MaxChars} characters",
        ScriptProblemKind.Import => "it imports another module, which a script cannot do",
        ScriptProblemKind.NoFunctions => $"it exports no function ({Detail})",
        ScriptProblemKind.UnknownFunction => $"it exports {Detail}, which is not one of {string.Join(", ", AbilityScripts.Functions)}",
        _ => $"it does not parse ({Detail})"
    };
}

public enum ScriptProblemKind { Syntax, TooLong, Import, NoFunctions, UnknownFunction }

/// <summary>What a script listens to (the functions it exports, in the order of <see cref="AbilityScripts.Functions"/>), or why it is refused.</summary>
public sealed record ScriptCheck(IReadOnlyList<string> Listens, ScriptProblem? Problem);

/// <summary>
/// The script a homebrew ability may carry (docs/ABILITY_SCRIPTS_DESIGN.md): a JavaScript module in the feature's <c>script</c>. The functions it exports say what
/// it listens to, read from the parsed module without running it. Each is called as <c>(ev, sheet, ctx)</c> after something happened to the creature that has the
/// ability, and returns a list of requests, which are checked and applied here; it changes nothing itself.
/// <para>It runs in the sandbox system scripts run in (<see cref="SystemScripts"/>), on an engine of its own for each call, so nothing is remembered between calls.</para>
/// <para>The system's own rule runs first, then the abilities in the order the sheet has them, each seeing what the one before changed. A script that fails, or asks
/// for what is not there, changes nothing at all. What a script does sets off the system's rules, never another ability's script (<see cref="IAbilityScriptHost"/>).</para>
/// </summary>
public static class AbilityScripts
{
    /// <summary>The feature's key that holds the script.</summary>
    public const string Key = "script";

    public const string OnDamaged = "onDamaged";
    public const string OnHealed = "onHealed";
    public const string OnTurnStart = "onTurnStart";
    public const string OnTurnEnd = "onTurnEnd";
    public const string OnMoment = "onMoment";
    public const string OnUsed = "onUsed";

    /// <summary>The functions a script may export: the closed list of what it can listen to.</summary>
    public static readonly IReadOnlyList<string> Functions = new[] { OnDamaged, OnHealed, OnTurnStart, OnTurnEnd, OnMoment, OnUsed };

    public const int MaxChars = 20_000;
    public const int MaxRequests = 50;
    public const int MaxLogChars = 200;

    /// <summary>What all the scripts that hear one event share. Those left when it is spent are skipped, and the log says so.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    private const string File = "script.js";
    private const int CacheSize = 256;
    private const int MaxNumber = 1_000_000;

    private sealed record Parsed(Prepared<Module>? Module, ScriptCheck Check);

    // By the source itself: the same text means the same module, whichever entry or campaign it is in.
    private static readonly ConcurrentDictionary<string, Parsed> Cache = new(StringComparer.Ordinal);

    // ---- What a script declares ----

    /// <summary>Reads what <paramref name="source"/> listens to. It is parsed, never run.</summary>
    public static ScriptCheck Check(string source) => Parse(source).Check;

    /// <summary>Whether the ability has a script that listens to <paramref name="function"/> and may run on this server.</summary>
    public static bool Listens(SystemDefinition system, ActiveFeature feature, string function) =>
        !system.AbilityScriptsOff && feature.Script is { } source && Check(source).Listens.Contains(function, StringComparer.Ordinal);

    /// <summary>Whether any ability of the sheet listens to <paramref name="function"/>.</summary>
    public static bool Listens(SystemDefinition? system, IEntryResolver? resolver, IReadOnlyDictionary<string, object> sheet, string function, ILinkedSheets? linked = null) =>
        system != null && resolver != null && Listeners(system, resolver, sheet, function, linked).Count > 0;

    /// <summary>The same for a sheet already worked out.</summary>
    public static bool Listens(SystemDefinition? system, SheetEvaluation? evaluation, string function) =>
        system != null && evaluation?.Features.Any(f => Listens(system, f, function)) == true;

    /// <summary>Whether <paramref name="entry"/> brings a script, in any of its features or their options: a GM is told before taking it in.</summary>
    public static bool Holds(ContentEntry entry) => In(entry).Count > 0;

    /// <summary>Every script <paramref name="entry"/> brings, with the name of the feature or option it is on, for a person to read.</summary>
    public static IReadOnlyList<(string Name, string Source)> In(ContentEntry entry)
    {
        var found = new List<(string, string)>();
        Collect(entry.Properties, entry.Name, found);
        return found;
    }

    /// <summary>The abilities of <paramref name="entry"/> that can carry a script, by name: its rows of features and, for a type that is one ability itself (a feat), the entry under an
    /// empty name. Empty when the system reads no abilities from the type.</summary>
    public static IReadOnlyList<(string Name, IDictionary<string, object> Data)> Abilities(SystemDefinition system, ContentEntry entry)
    {
        var abilities = new List<(string, IDictionary<string, object>)>();
        if (FeatureGrantVocabulary.For(system)?.CarrierFor(entry.Type) is not { } carrier) return abilities;
        if (carrier.WholeEntry) abilities.Add((string.Empty, entry.Properties));
        foreach (var property in carrier.RowProperties)
        {
            if (!entry.Properties.TryGetValue(property, out var raw) || raw is not IEnumerable<object> rows) continue;
            abilities.AddRange(rows.OfType<IDictionary<string, object>>().Select(row => (row.TryGetValue("name", out var name) ? name?.ToString()?.Trim() ?? string.Empty : string.Empty, row)));
        }

        return abilities;
    }

    /// <summary>The properties of <paramref name="entry"/>, copied, with <paramref name="script"/> on its ability <paramref name="ability"/> (a name of <see cref="Abilities"/>); null when
    /// not exactly one ability has that name.</summary>
    public static Dictionary<string, object>? With(SystemDefinition system, ContentEntry entry, string ability, string script)
    {
        var copy = new ContentEntry { Id = entry.Id, Type = entry.Type, Name = entry.Name, Properties = (Dictionary<string, object>)Copy(entry.Properties) };
        if (Abilities(system, copy).Where(a => a.Name.Equals(ability, StringComparison.OrdinalIgnoreCase)).ToList() is not [var found]) return null;
        found.Data[Key] = script;
        return copy.Properties;

        static object Copy(object value) => value switch
        {
            IDictionary<string, object> map => map.ToDictionary(p => p.Key, p => p.Value == null ? null! : Copy(p.Value)),
            IEnumerable<object> list => list.Select(i => i == null ? null! : Copy(i)).ToList(),
            _ => value
        };
    }

    /// <summary>Gives the scripts of <paramref name="before"/> to the same abilities in <paramref name="after"/>, the properties somebody who can't write scripts (the world builder)
    /// proposes in their place. An ability is the same when it has the same name, or the same <c>id</c>, in the same list; of several with one name, the one at the same level. A property
    /// <paramref name="after"/> does not name stays as it is, so nothing in it is lost. Returns the scripts no ability was found for. Running it again changes nothing.</summary>
    public static IReadOnlyList<(string Name, string Source)> CarryOver(IReadOnlyDictionary<string, object> before, IDictionary<string, object> after)
    {
        var lost = new List<(string, string)>();
        foreach (var (key, value) in before)
        {
            if (after.TryGetValue(key, out var proposed)) CarryOver(value, proposed, string.Empty, lost);
        }

        return lost;
    }

    private static void CarryOver(object? before, object? after, string name, List<(string, string)> lost)
    {
        switch (before, after)
        {
            case (IDictionary<string, object> old, IDictionary<string, object> now):
                if (Text(old, "name") is { } named) name = named;
                if (Text(old, Key) is { } source && Text(now, Key) == null) now[Key] = source;
                foreach (var (key, value) in old.Where(p => p.Key != Key)) CarryOver(value, now.TryGetValue(key, out var proposed) ? proposed : null, name, lost);
                break;
            case (IEnumerable old and not string, IEnumerable now and not string) when old is not IDictionary<string, object> && now is not IDictionary<string, object>:
                var rows = old.OfType<IDictionary<string, object>>().ToList();
                var free = now.OfType<IDictionary<string, object>>().ToList();
                var pairs = new Dictionary<IDictionary<string, object>, IDictionary<string, object>>(ReferenceEqualityComparer.Instance);
                // The surest pairs first, over the whole list: a row without a script takes its own pair too, so its namesake with one can't be given to it.
                foreach (var same in new Func<IDictionary<string, object>, IDictionary<string, object>, bool>[]
                         {
                             (a, b) => Alike(a, b, "name") && Text(a, "level") == Text(b, "level"), (a, b) => Alike(a, b, "name"), (a, b) => Alike(a, b, "id")
                         })
                {
                    foreach (var row in rows.Where(r => !pairs.ContainsKey(r)))
                    {
                        if (free.FirstOrDefault(r => same(row, r)) is not { } match) continue;
                        pairs[row] = match;
                        free.Remove(match);
                    }
                }

                foreach (var row in rows) CarryOver(row, pairs.GetValueOrDefault(row), name, lost);
                break;
            default:
                Collect(before, name, lost);
                break;
        }

        static string? Text(IDictionary<string, object> map, string key) => map.TryGetValue(key, out var value) && value?.ToString()?.Trim() is { Length: > 0 } text ? text : null;
        static bool Alike(IDictionary<string, object> a, IDictionary<string, object> b, string key) => Text(a, key) is { } text && string.Equals(text, Text(b, key), StringComparison.OrdinalIgnoreCase);
    }

    private static void Collect(object? value, string name, List<(string, string)> found)
    {
        switch (value)
        {
            case IDictionary<string, object> map:
                if (map.TryGetValue("name", out var own) && own?.ToString() is { Length: > 0 } named) name = named;
                if (map.TryGetValue(Key, out var script) && script?.ToString() is { } source && !string.IsNullOrWhiteSpace(source)) found.Add((name, source));
                foreach (var (_, inner) in map.Where(p => p.Key != Key)) Collect(inner, name, found);
                break;
            case IEnumerable list and not string:
                foreach (var item in list) Collect(item, name, found);
                break;
        }
    }

    private static List<AbilityRef> Listeners(SystemDefinition system, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, string function, ILinkedSheets? linked) =>
        system.AbilityScriptsOff ? new List<AbilityRef>()
            : new SheetRuleEngine(system, resolver).ActiveFeatures(sheet, linked).Where(f => Listens(system, f, function)).Select(AbilityRef.Of).Distinct().ToList();

    private static Parsed Parse(string source)
    {
        if (Cache.TryGetValue(source, out var known)) return known;
        var parsed = ParseAnew(source);
        if (Cache.Count >= CacheSize) Cache.Clear();
        Cache[source] = parsed;
        return parsed;
    }

    private static Parsed ParseAnew(string source)
    {
        static Parsed Refused(ScriptProblemKind kind, string detail = "") => new(null, new ScriptCheck(Array.Empty<string>(), new ScriptProblem(kind, detail)));
        if (source.Length > MaxChars) return Refused(ScriptProblemKind.TooLong);
        Prepared<Module> module;
        try
        {
            module = SystemScripts.Prepare(source, File);
        }
        catch (Exception ex)
        {
            return Refused(ScriptProblemKind.Syntax, SystemScripts.ParseProblem(ex));
        }

        var body = module.Program!.Body;
        if (body.Any(s => s is ImportDeclaration or ExportAllDeclaration or ExportNamedDeclaration { Source: not null })) return Refused(ScriptProblemKind.Import);
        var names = new List<string>();
        foreach (var statement in body)
        {
            switch (statement)
            {
                case ExportDefaultDeclaration:
                    names.Add("default");
                    break;
                case ExportNamedDeclaration { Declaration: FunctionDeclaration { Id: { } id } }:
                    names.Add(id.Name);
                    break;
                case ExportNamedDeclaration { Declaration: VariableDeclaration variables }:
                    names.AddRange(variables.Declarations.Select(d => d.Id is Identifier i ? i.Name : "{ }"));
                    break;
                case ExportNamedDeclaration { Declaration: ClassDeclaration { Id: { } name } }:
                    names.Add(name.Name);
                    break;
                case ExportNamedDeclaration named:
                    names.AddRange(named.Specifiers.Select(s => s.Exported switch { Identifier i => i.Name, StringLiteral text => text.Value, _ => "?" }));
                    break;
            }
        }

        if (names.FirstOrDefault(n => !Functions.Contains(n, StringComparer.Ordinal)) is { } unknown) return Refused(ScriptProblemKind.UnknownFunction, unknown);
        if (names.Count == 0) return Refused(ScriptProblemKind.NoFunctions, "export function onUsed(ev, sheet, ctx) { return []; }");
        return new Parsed(module, new ScriptCheck(Functions.Where(names.Contains).ToList(), null));
    }

    // ---- Running ----

    /// <summary>Tells the creature's abilities that something happened to it, and does what they ask through <paramref name="host"/>.</summary>
    /// <param name="only">Only this ability hears it (its own Use button).</param>
    public static void Raise(SystemDefinition? system, IEntryResolver resolver, string function, IReadOnlyDictionary<string, object?> fields, IAbilityScriptHost host, AbilityRef? only = null)
    {
        if (system == null || system.AbilityScriptsOff) return;
        List<AbilityRef> listeners;
        try
        {
            listeners = Listeners(system, resolver, host.Sheet(), function, host.Linked);
        }
        catch (Exception ex) when (ex is FormulaException or InvalidOperationException)
        {
            return; // a sheet the rules cannot read has no abilities to ask
        }

        var clock = Stopwatch.StartNew();
        foreach (var ability in listeners.Where(l => only == null || l == only))
        {
            var left = Budget - clock.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                host.Skipped(ability);
                continue;
            }

            host.Begin();
            try
            {
                if (new Call(system, resolver, ability, function, host, left).Run(fields)) host.Commit();
                else host.Cancel();
            }
            catch (Exception ex) when (ex is not StackOverflowException and not OutOfMemoryException)
            {
                host.Cancel();
                host.Failed(ability, Said(ex));
            }
        }
    }

    // A script throws what it likes, so its words are cut as a log line is: they go in the log and on the creature's card.
    private static string Said(Exception ex) => (SystemScripts.Located(ex) is { } line ? $"line {line}: " : "") + Cut(SystemScripts.Describe(ex).TrimEnd('.'));

    private static string Cut(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > MaxLogChars ? line[..MaxLogChars] + "…" : line;
    }

    /// <summary>What a request asks that is not possible: the script changes nothing, and the log says this.</summary>
    private static Exception Refuse(string message) => new SystemScripts.ResultException(message);

    /// <summary>One ability hearing one event.</summary>
    private sealed class Call(SystemDefinition system, IEntryResolver resolver, AbilityRef ability, string function, IAbilityScriptHost host, TimeSpan left)
    {
        private readonly List<string> _faces = new();

        /// <summary>False when the ability is gone from the sheet, or has nothing to say.</summary>
        public bool Run(IReadOnlyDictionary<string, object?> fields)
        {
            var sheet = host.Sheet();
            var evaluation = new SheetRuleEngine(system, resolver).EvaluateLive(new Dictionary<string, object>(sheet), host.Linked);
            if (evaluation.Features.FirstOrDefault(ability.Is) is not { Script: { } source } feature || Parse(source).Module is not { } module) return false;
            var counter = Counter(feature, evaluation);
            var requests = Ask(module, fields, sheet, evaluation, feature, counter);
            if (_faces.Count > 0) host.Rolled(ability, string.Join(", ", _faces));
            // Everything is read before anything is done, so a mistake in the last request stops the first one too.
            foreach (var request in requests.Select(r => Read(r, evaluation, counter)).ToList()) request();
            return true;
        }

        private static FeatureCounter? Counter(ActiveFeature feature, SheetEvaluation evaluation) =>
            feature.Uses == null ? null : evaluation.Counters.FirstOrDefault(c => c.Key == SheetRuleEngine.UsesKeyOf(feature));

        private List<(string Kind, IDictionary<string, object?> Fields)> Ask(Prepared<Module> module, IReadOnlyDictionary<string, object?> fields, Dictionary<string, object> sheet,
            SheetEvaluation evaluation, ActiveFeature feature, FeatureCounter? counter)
        {
            var model = new SheetModel(system, resolver, sheet, host.Linked);
            var engine = SystemScripts.CreateEngine(left);
            engine.Modules.Add(File, builder => builder.AddModule(module));
            engine.Constraints.Reset();
            if (engine.Modules.Import(File).Get(function) is not JsFunction listener) throw Refuse($"{function} is not a function");

            var ctx = SystemScripts.Context(engine, new SystemScripts.HandlerContext(model.CallNamed, sides =>
            {
                var face = host.Roll(sides);
                _faces.Add($"d{sides}: {face}");
                return face;
            }));
            ctx.FastSetDataProperty("me", SystemScripts.ToJs(engine, new Dictionary<string, object?>
            {
                ["name"] = feature.Name,
                ["uses"] = counter == null ? null : (double)Left(counter, sheet),
                ["usesMax"] = counter == null ? null : (double)counter.Max
            }));
            ctx.FastSetDataProperty("encounter", SystemScripts.ToJs(engine, host.Encounter is { } fight
                ? new Dictionary<string, object?> { ["kind"] = "combat", ["round"] = (double)fight.Round, ["myTurn"] = fight.MyTurn } : null));

            var result = engine.Call(listener, JsValue.Undefined, new[] { SystemScripts.ToJs(engine, fields), SystemScripts.ToJs(engine, Facts(model, sheet, evaluation)), ctx });
            var budget = SystemScripts.MaxResultSize;
            var returned = SystemScripts.FromJs(result, ref budget);
            host.Answered(ability, returned);
            if (returned == null) return new();
            if (returned is not IList list) throw Refuse($"{function} returned something that is not a list of requests");
            if (list.Count > MaxRequests) throw Refuse($"{function} returned more than {MaxRequests} requests");
            return list.Cast<object?>().Select(raw => raw is IDictionary<string, object?> { Count: 1 } one
                ? (one.First().Key, one.First().Value as IDictionary<string, object?> ?? new Dictionary<string, object?> { [""] = one.First().Value })
                : throw Refuse($"{function} returned a request that is not one name and its fields, like {{ heal: {{ amount: 5 }} }}")).ToList();
        }

        /// <summary>The sheet as system scripts read it, with what <c>sheetRules</c> work out among the values: a system without sheet kinds has nothing there otherwise.</summary>
        private Dictionary<string, object?> Facts(SheetModel model, Dictionary<string, object> sheet, SheetEvaluation evaluation)
        {
            var facts = SheetEvents.ScriptView(system, model, sheet);
            var values = (Dictionary<string, object?>)facts["values"]!;
            foreach (var (key, value) in evaluation.WorkedOut()) values.TryAdd(key, value);
            if (evaluation.ArmorClass is { Active: true } armor) values["armorClass"] = (double)armor.Total;
            foreach (var field in system.ActorFields.Where(f => f.Type == FieldType.Number))
            {
                if ((YamlValues.ToNumber(sheet.GetValueOrDefault(field.Key)) ?? YamlValues.ToNumber(field.DefaultValue)) is { } number) values.TryAdd(field.Key, number);
            }

            return facts;
        }

        // ---- Requests ----

        // What the requests read so far leave in each pool, so two that spend the last use are refused together.
        private readonly Dictionary<string, int> _pools = new(StringComparer.Ordinal);

        private int Left(FeatureCounter counter, IReadOnlyDictionary<string, object> sheet) => Math.Clamp(YamlValues.GetInt(sheet, counter.Key) ?? counter.Max, 0, counter.Max);

        private Action Read((string Kind, IDictionary<string, object?> Fields) request, SheetEvaluation evaluation, FeatureCounter? counter)
        {
            var (kind, fields) = request;
            switch (kind)
            {
                case "log":
                    if (fields.Count != 1 || !fields.TryGetValue("", out var said) || said is not string text || string.IsNullOrWhiteSpace(text)) throw Refuse("log takes a text, like { log: \"The ward holds\" }");
                    return () => host.Say(ability, Cut(text));
                case "uses":
                    Only(kind, fields, "by");
                    if (counter == null) throw Refuse("uses: this ability has no counter of uses");
                    return Pool(counter.Key, counter.Max, Number(kind, fields, "by"), null, "uses");
                case "adjust":
                    Only(kind, fields, "track", "by");
                    return Track(kind, Text(kind, fields, "track"), Number(kind, fields, "by"), null, evaluation);
                case "set":
                    Only(kind, fields, "track", "to");
                    return Track(kind, Text(kind, fields, "track"), null, Number(kind, fields, "to"), evaluation);
                case "damage":
                    Only(kind, fields, "amount", "type");
                    var hurt = Amount(kind, fields);
                    var type = !fields.TryGetValue("type", out var named) || named == null ? null : Text(kind, fields, "type").ToLowerInvariant();
                    if (type != null && system.Vitals?.Damage?.Types is { Count: > 0 } types && !types.Contains(type, StringComparer.OrdinalIgnoreCase)) throw Refuse($"damage: the system has no damage type \"{type}\"");
                    return () => { if (hurt > 0) host.Damage(hurt, type); };
                case "heal":
                    Only(kind, fields, "amount");
                    var healed = Amount(kind, fields);
                    return () => { if (healed > 0) host.Heal(healed); };
                case "condition":
                    return Condition(fields);
                default:
                    throw Refuse($"\"{kind}\" is not a request (uses, adjust, set, condition, damage, heal, log)");
            }
        }

        private Action Condition(IDictionary<string, object?> fields)
        {
            Only("condition", fields, "add", "remove", "value", "by");
            if (fields.ContainsKey("add") == fields.ContainsKey("remove")) throw Refuse("condition takes either add or remove, with the condition's name");
            var verb = fields.ContainsKey("add") ? "add" : "remove";
            var named = Text("condition", fields, verb);
            var name = system.Conditions.Concat(system.ConditionEffects.Keys).Concat(system.CampaignConditions.Select(c => c.Name))
                .FirstOrDefault(c => c.Equals(named, StringComparison.OrdinalIgnoreCase)) ?? throw Refuse($"condition: there is no condition \"{named}\"");
            var intent = new Dictionary<string, object?> { [verb] = name };
            foreach (var number in new[] { "value", "by" }.Where(fields.ContainsKey))
            {
                if (verb == "remove" || SheetConditions.EffectOf(system, name) is not { Effect.Value: not null }) throw Refuse($"condition: {number} is for adding a condition that has a value, and {name} has none");
                intent[number] = (double)Number("condition", fields, number);
            }

            return () => host.Apply(new SheetIntent("condition", null, intent), null);
        }

        /// <summary>A track of the sheet's kind, a counter of uses by its key, a level of slots, or a resource besides hit points.</summary>
        private Action Track(string kind, string name, int? by, int? to, SheetEvaluation evaluation)
        {
            var sheet = host.Sheet();
            if (SystemDefinition.PrimaryKeyOf(system).Equals(name, StringComparison.OrdinalIgnoreCase)) throw Refuse($"{kind}: {name} changes with damage and heal, which follow the system's rules");
            if (evaluation.Counters.FirstOrDefault(c => c.Key == name || c.Key == SheetRuleEngine.UsesPrefix + SheetRuleEngine.Slug(name)) is { } counter) return Pool(counter.Key, counter.Max, by, to, name);
            if (new SheetModel(system, resolver, sheet, host.Linked).TrackOf(name) is { } track)
            {
                if (track.IsSlots) throw Refuse($"{kind}: {name} holds words, not a number");
                return () => host.Apply(new SheetIntent(kind, null, new Dictionary<string, object?> { ["track"] = track.Key, [by != null ? "by" : "to"] = (double)(by ?? to)! }), null);
            }

            if (system.SheetRules?.SlotPools.FirstOrDefault(p => p.OwnsLevel(name)) is { } pool && YamlValues.GetInt(sheet, SystemDefinition.PoolMaxKey(system, name)) is { } slots)
            {
                if (pool.TryLevel(name, out var level) && sheet.ContainsKey(pool.SpentKeyFor(level, 1))) throw Refuse($"{kind}: the slots of {name} each hold a prepared spell, so they are spent by casting it");
                return Pool(name, slots, by, to, name);
            }

            if (system.Resources.FirstOrDefault(r => r.Key == name) is { } resource) return Pool(resource.Key, YamlValues.GetInt(sheet, system.MaxKeyOf(resource.Key)), by, to, name);
            throw Refuse($"{kind}: this character has no \"{name}\"");
        }

        /// <summary>A number that is spent: more than is left is refused, as its Use button refuses it, and what comes back stops at the maximum.</summary>
        private Action Pool(string key, int? max, int? by, int? to, string name)
        {
            var now = _pools.TryGetValue(key, out var pending) ? pending : Math.Max(0, YamlValues.GetInt(host.Sheet(), key) ?? max ?? 0);
            if (by is { } change && now + change < 0) throw Refuse($"{name}: {-change} to spend and {now} left");
            int From(int held) => Math.Clamp(to ?? held + by!.Value, 0, max ?? MaxNumber);
            _pools[key] = From(now);
            // From what it holds when its turn comes: a request before it (damage that temporary hit points took) may have moved it.
            return () => host.Apply(new SheetIntent("set", null, new Dictionary<string, object?> { ["track"] = key, ["to"] = (double)From(YamlValues.GetInt(host.Sheet(), key) ?? max ?? 0) }), key);
        }

        private static void Only(string kind, IDictionary<string, object?> fields, params string[] known)
        {
            if (fields.Keys.FirstOrDefault(k => !known.Contains(k, StringComparer.Ordinal)) is { } other)
            {
                throw Refuse(other.Length == 0 ? $"{kind} takes its fields in braces ({string.Join(", ", known)})" : $"{kind} has no \"{other}\" (it takes {string.Join(", ", known)})");
            }
        }

        private static string Text(string kind, IDictionary<string, object?> fields, string key) =>
            fields.TryGetValue(key, out var value) && value is string text && text.Trim().Length > 0 ? text.Trim() : throw Refuse($"{kind} needs \"{key}\", a text");

        private static int Number(string kind, IDictionary<string, object?> fields, string key)
        {
            if (!fields.TryGetValue(key, out var value) || value is not double number) throw Refuse($"{kind} needs \"{key}\", a number");
            if (number != Math.Floor(number) || Math.Abs(number) > MaxNumber) throw Refuse($"{kind}: {key} is {number.ToString(CultureInfo.InvariantCulture)}, not a whole number (Math.floor rounds down)");
            return (int)number;
        }

        private static int Amount(string kind, IDictionary<string, object?> fields) =>
            Number(kind, fields, "amount") is >= 0 and var amount ? amount : throw Refuse($"{kind}: amount is below 0");
    }
}

/// <summary>The fight a creature is in, for <c>ctx.encounter</c>.</summary>
public sealed record AbilityScriptFight(int Round, bool MyTurn);

/// <summary>
/// Where ability scripts run: the live table, or a sheet open on its page. It gives the creature as it is now and does what a script asked for. Nothing it does may
/// raise another ability's script.
/// </summary>
public interface IAbilityScriptHost
{
    /// <summary>The creature's sheet as it is now: a copy, or the one <see cref="Apply"/> writes to.</summary>
    Dictionary<string, object> Sheet();

    ILinkedSheets? Linked { get; }

    /// <summary>The fight it is in; null in peace time.</summary>
    AbilityScriptFight? Encounter { get; }

    int Roll(int sides);

    /// <summary>Before a script: remembers the creature. <see cref="Cancel"/> puts it back and forgets what was said since; <see cref="Commit"/> keeps both.</summary>
    void Begin();

    void Commit();
    void Cancel();

    /// <summary>A change to the sheet that <see cref="SheetIntents"/> makes. <paramref name="pool"/>: the key it writes, when that is a pool rather than a track of the sheet's kind.</summary>
    void Apply(SheetIntent intent, string? pool);

    /// <summary>Damage and healing by the system's normal rules.</summary>
    void Damage(int amount, string? type);

    void Heal(int amount);

    void Rolled(AbilityRef ability, string faces);
    void Say(AbilityRef ability, string text);
    void Failed(AbilityRef ability, string why);

    /// <summary>There was no time left to ask this one.</summary>
    void Skipped(AbilityRef ability);

    /// <summary>What the script returned, as plain data and before it is checked; null when it returned nothing. For a person trying a script out.</summary>
    void Answered(AbilityRef ability, object? returned) { }
}

/// <summary>What an ability's script said or came to on a sheet away from the table, for the page to show.</summary>
public sealed record AbilityScriptNote(AbilityScriptNoteKind Kind, string Ability, string Text);

public enum AbilityScriptNoteKind { Said, Rolled, Failed, Skipped }

/// <summary>Ability scripts on a sheet that is not at a table: what they ask is written to the sheet being edited, by the rules the table uses.</summary>
public sealed class SheetScriptHost(SystemDefinition system, IEntryResolver resolver, Dictionary<string, object> sheet, bool isPlayer, ILinkedSheets? linked = null, Codex.Plugin.Abstractions.Dice.IDiceSource? dice = null) : IAbilityScriptHost
{
    private Dictionary<string, object> _before = new();
    private int _notesBefore;

    public List<AbilityScriptNote> Notes { get; } = new();

    public Dictionary<string, object> Sheet() => sheet;
    public ILinkedSheets? Linked => linked;
    public AbilityScriptFight? Encounter => null;
    public int Roll(int sides) => (dice ?? Codex.Plugin.Abstractions.Dice.RandomDiceSource.Shared).Roll(sides);

    public void Begin()
    {
        _before = new Dictionary<string, object>(sheet);
        _notesBefore = Notes.Count;
    }

    public void Commit() { }

    public void Cancel()
    {
        sheet.Clear();
        foreach (var (key, value) in _before) sheet[key] = value;
        Notes.RemoveRange(_notesBefore, Notes.Count - _notesBefore);
    }

    public void Apply(SheetIntent intent, string? pool) => SheetIntents.Apply(system, resolver, sheet, new[] { intent }, linked: linked, pool: pool);
    public void Damage(int amount, string? type) => Vitals(VitalsHandlers.Damage(system, View(), SystemDefinition.PrimaryKeyOf(system), amount, type, false).Intents);
    public void Heal(int amount) => Vitals(VitalsHandlers.Heal(system, View(), SystemDefinition.PrimaryKeyOf(system), amount).Intents);
    public void Rolled(AbilityRef ability, string faces) => Notes.Add(new(AbilityScriptNoteKind.Rolled, ability.Name, faces));
    public void Say(AbilityRef ability, string text) => Notes.Add(new(AbilityScriptNoteKind.Said, ability.Name, text));
    public void Failed(AbilityRef ability, string why) => Notes.Add(new(AbilityScriptNoteKind.Failed, ability.Name, why));
    public void Skipped(AbilityRef ability) => Notes.Add(new(AbilityScriptNoteKind.Skipped, ability.Name, string.Empty));

    private VitalsView View() => new(
        sheet.Keys.Select(k => (Key: k, Value: YamlValues.GetInt(sheet, k))).Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value!.Value, StringComparer.Ordinal),
        SheetRuleEngine.RawList(sheet, SheetModel.ConditionsKey), isPlayer, sheet);

    // The vitals rules answer in intents for a creature: its pools and tallies are numbers of the sheet here, and a kill is its condition.
    private void Vitals(IReadOnlyList<SheetIntent> intents)
    {
        foreach (var intent in intents)
        {
            var fields = intent.Fields;
            switch (intent.Kind)
            {
                case "set" when fields.GetValueOrDefault("track")?.ToString() is { } track && YamlValues.ToNumber(fields.GetValueOrDefault("to")) is { } to:
                    sheet[track] = (long)to;
                    break;
                case VitalsHandlers.CounterKind when fields.GetValueOrDefault("key")?.ToString() is { } key:
                    if (YamlValues.ToNumber(fields.GetValueOrDefault("to")) is { } value) sheet[key] = (long)value;
                    else if (YamlValues.ToNumber(fields.GetValueOrDefault("by")) is { } by) sheet[key] = (long)((YamlValues.ToNumber(sheet.GetValueOrDefault(key)) ?? 0) + by);
                    else sheet.Remove(key);
                    break;
                case "condition":
                    SheetIntents.Apply(system, resolver, sheet, new[] { intent }, linked: linked);
                    break;
                case VitalsHandlers.KillKind when system.Vitals?.Down is { } down:
                    SheetIntents.Apply(system, resolver, sheet, new[] { new SheetIntent("condition", null, new Dictionary<string, object?> { ["add"] = down.DeadCondition }) }, linked: linked);
                    break;
            }
        }
    }
}
