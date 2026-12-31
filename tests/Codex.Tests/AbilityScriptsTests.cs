using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Scripts of homebrew abilities (<see cref="AbilityScripts"/>): what a script declares, what it is told, what it may ask and what is refused, on the three systems whose
/// abilities carry rules. The live table's side is in <see cref="AbilityScriptsTableTests"/>.</summary>
public class AbilityScriptsTests
{
    private const string Hero = "export function onUsed(ev, sheet, ctx) {";

    internal static readonly Lazy<Task<(PluginLoader Loader, ContentRegistry Content)>> Shipped = new(async () =>
    {
        var content = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(content));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return (loader, content);
    });

    /// <summary>The shipped entries and the homebrew ones over them.</summary>
    internal sealed class Library(ContentRegistry content, string systemId, params ContentEntry[] homebrew) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) =>
            homebrew.FirstOrDefault(e => e.Type == type && e.Id == id) ?? content.GetEntries(systemId, type).FirstOrDefault(e => e.Id == id);

        public IEnumerable<ContentEntry> Candidates(string type) => homebrew.Where(e => e.Type == type).Concat(content.GetEntries(systemId, type));
    }

    /// <summary>A system's type for an ability that is one whole entry, and the sheet's list that holds it.</summary>
    internal static (string Type, string List) Where(string systemId) => systemId switch
    {
        "srd5e" => ("feat", "feats"),
        "bfrd" => ("talent", "grantedTalents"),
        _ => ("feat", "feats")
    };

    internal static ContentEntry Ability(string systemId, string id, string script, int? uses = null)
    {
        var entry = new ContentEntry { Type = Where(systemId).Type, Id = id, Name = char.ToUpperInvariant(id[0]) + id[1..], SystemId = systemId, PackId = "homebrew", Properties = { ["script"] = script } };
        if (uses is { } max) entry.Properties["uses"] = new Dictionary<string, object> { ["key"] = id, ["max"] = (long)max };
        return entry;
    }

    private static Dictionary<string, object> Sheet(string systemId, params string[] abilities) => new()
    {
        ["kind"] = "character", ["level"] = 5L, ["HP"] = 20L, ["HP_Max"] = 30L, ["dex"] = 14L, [Where(systemId).List] = abilities.Cast<object>().ToList()
    };

    private static async Task<(Dictionary<string, object> Sheet, SheetScriptHost Host)> RunAsync(string systemId, string function, ContentEntry[] abilities,
        Dictionary<string, object?>? fields = null, Action<Dictionary<string, object>>? change = null, int[]? dice = null, AbilityRef? only = null)
    {
        var (loader, content) = await Shipped.Value;
        var system = loader.GetDefinition(systemId)!;
        var library = new Library(content, systemId, abilities);
        var sheet = Sheet(systemId, abilities.Select(a => a.Id).ToArray());
        change?.Invoke(sheet);
        var host = new SheetScriptHost(system, library, sheet, true, dice: new SequenceDiceSource(dice ?? new[] { 1 }));
        AbilityScripts.Raise(system, library, function, fields ?? new(), host, only);
        return (sheet, host);
    }

    private static Task<(Dictionary<string, object> Sheet, SheetScriptHost Host)> UseAsync(string systemId, string body, int? uses = null, int[]? dice = null, Action<Dictionary<string, object>>? change = null) =>
        RunAsync(systemId, AbilityScripts.OnUsed, new[] { Ability(systemId, "ward", $"{Hero} {body} }}", uses) }, change: change, dice: dice);

    // ---- What a script declares ----

    [Theory, MemberData(nameof(Systems))]
    public async Task TheEditorsTypes_CoverEveryFunction_AndNameWhatTheSystemHas(string systemId)
    {
        var system = (await Shipped.Value).Loader.GetDefinition(systemId)!;
        var types = AbilityScriptTypings.For(system);

        Assert.All(AbilityScripts.Functions, f => Assert.Contains($"type {AbilityScriptTypings.TypeOf(f)} = (", types));
        Assert.Contains("\"Prone\"", types);
        Assert.Contains("\"fire\"", types);
        Assert.Contains("\"dawn\"", types);
        Assert.Contains("readonly \"HP_Max\": number;", types);
        Assert.DoesNotContain("System.", types); // nothing printed by its .NET name
    }

    [Fact]
    public void EarlierVersions_KeepWhatASaveChangedOrTookOut_NewestFirst_AndNotWhatIsStillThere()
    {
        static ContentEntry Class(params (string Name, string Script)[] rows) => new()
        {
            Type = "class", Name = "Emberguard", Properties = { ["features"] = rows.Select(r => (object)new Dictionary<string, object> { ["name"] = r.Name, ["script"] = r.Script }).ToList() }
        };
        var at = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

        Assert.Empty(ScriptCopy.Keep([], Class(("Ward", "a")), Class(("Ward, renamed", "a")), at));
        var kept = ScriptCopy.Keep([], Class(("Ward", "a"), ("Step", "s")), Class(("Ward", "b")), at);
        Assert.Equal([("Ward", "a"), ("Step", "s")], kept.Select(c => (c.Name, c.Script)));
        Assert.Equal([("Ward", "b"), ("Step", "s")], ScriptCopy.Keep(kept, Class(("Ward", "b")), Class(("Ward", "a")), at.AddDays(1)).Select(c => (c.Name, c.Script)));

        var many = Enumerable.Range(0, 9).Aggregate(new List<ScriptCopy>(), (all, i) => ScriptCopy.Keep(all, Class(("Ward", $"{i}")), Class(("Ward", $"{i + 1}")), at.AddHours(i)));
        Assert.Equal(["8", "7", "6", "5", "4"], many.Select(c => c.Script));
    }

    private static Dictionary<string, object> Row(string name, string? script = null, long? level = null, string? id = null, object? options = null)
    {
        var row = new Dictionary<string, object> { ["name"] = name };
        if (script != null) row["script"] = script;
        if (level != null) row["level"] = level;
        if (id != null) row["id"] = id;
        if (options != null) row["choose"] = new Dictionary<string, object> { ["options"] = options };
        return row;
    }

    private static Dictionary<string, object> Features(params object[] rows) => new() { ["features"] = rows.ToList() };

    [Fact]
    public void ScriptsStayWithTheirAbility_WhenTheListIsRewritten()
    {
        var before = Features(Row("Ward"), Row("Ward", "high", 7), Row("Stance", "stance", id: "stance"), Row("Paths", options: new List<object> { Row("Fire", "fire"), Row("Ice", "ice") }));
        var after = Features(Row("Paths", options: new List<object> { Row("ICE "), Row("Fire") }), Row("Battle stance", id: "stance"), Row("Ward", level: 7), Row("Ward"));

        Assert.Empty(AbilityScripts.CarryOver(before, after));
        Assert.Empty(AbilityScripts.CarryOver(before, after)); // again: nothing more to do

        var scripts = AbilityScripts.In(new ContentEntry { Name = "Class", Properties = after });
        Assert.Equal(new[] { ("ICE ", "ice"), ("Fire", "fire"), ("Battle stance", "stance"), ("Ward", "high") }, scripts);
        Assert.False(((Dictionary<string, object>)((List<object>)after["features"])[3]).ContainsKey("script"));
    }

    [Fact]
    public void AScriptWhoseAbilityIsRenamedOrGone_IsReported_AndAPropertyNotNamedIsNot()
    {
        var before = Features(Row("Ward", "ward"), Row("Paths", options: new List<object> { Row("Fire", "fire") }));
        before["traits"] = new List<object> { Row("Untouched", "kept") };

        Assert.Equal(new[] { ("Ward", "ward"), ("Fire", "fire") }, AbilityScripts.CarryOver(before, Features(Row("Shield"), Row("Paths"))));
    }

    [Theory, InlineData("en"), InlineData("he"), InlineData("ru")]
    public void TheGuidesExamples_CanBeSavedAsTheyAre(string language)
    {
        var page = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "site", "src", "content", language, "guide", "scripts.md")).ReplaceLineEndings("\n");
        var examples = System.Text.RegularExpressions.Regex.Matches(page, "```js\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(3, examples.Count);
        Assert.All(examples, source => Assert.Null(AbilityScripts.Check(source).Problem));
    }

    [Fact]
    public void AScript_ListensToTheFunctionsItExports_InAFixedOrder()
    {
        var check = AbilityScripts.Check("""
            const half = n => Math.floor(n / 2);
            export function onUsed() { return []; }
            export const onDamaged = (ev) => [{ heal: { amount: half(ev.dealt) } }];
            """);
        Assert.Null(check.Problem);
        Assert.Equal(new[] { "onDamaged", "onUsed" }, check.Listens);
    }

    [Theory]
    [InlineData("export function onDamage() {}", ScriptProblemKind.UnknownFunction)]
    [InlineData("export default function () {}", ScriptProblemKind.UnknownFunction)]
    [InlineData("function onUsed() {}", ScriptProblemKind.NoFunctions)]
    [InlineData("export function onUsed( {}", ScriptProblemKind.Syntax)]
    [InlineData("import { x } from './other.js'; export function onUsed() {}", ScriptProblemKind.Import)]
    [InlineData("export * from './other.js';", ScriptProblemKind.Import)]
    public void AScriptThatCannotRun_IsRefused(string source, ScriptProblemKind kind)
    {
        var check = AbilityScripts.Check(source);
        Assert.Equal(kind, check.Problem?.Kind);
        Assert.Empty(check.Listens);
    }

    [Fact]
    public void AScriptTooLong_IsRefused() =>
        Assert.Equal(ScriptProblemKind.TooLong, AbilityScripts.Check("export function onUsed() {} //" + new string('x', AbilityScripts.MaxChars)).Problem?.Kind);

    [Fact]
    public void Holds_FindsAScriptInAnyFeature()
    {
        var entry = new ContentEntry { Type = "class", Id = "w", Name = "W", SystemId = "srd5e", PackId = "x" };
        entry.Properties["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "A", ["options"] = new List<object> { new Dictionary<string, object> { ["name"] = "B", ["script"] = " " } } } };
        Assert.False(AbilityScripts.Holds(entry));
        entry.Properties["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "A", ["options"] = new List<object> { new Dictionary<string, object> { ["name"] = "B", ["script"] = "export function onUsed() {}" } } } };
        Assert.True(AbilityScripts.Holds(entry));
    }

    // ---- What it is told, and what it may ask, in each system ----

    public static TheoryData<string> Systems => new() { "srd5e", "bfrd", "four-degrees" };

    [Theory, MemberData(nameof(Systems))]
    public async Task AnAbility_ReadsItsUses_TheLevelAndTheEvent_AndRollsHealsAndLogs(string systemId)
    {
        var ward = Ability(systemId, "ward", """
            export function onDamaged(ev, sheet, ctx) {
              if (ctx.me.uses < 1 || ctx.encounter) return [];
              const roll = ctx.d(6);
              return [{ uses: { by: -1 } }, { heal: { amount: roll } }, { log: `${ctx.me.name} ${ctx.me.uses}/${ctx.me.usesMax}, level ${sheet.values.level}, took ${ev.dealt}, AC ${sheet.values.armorClass > 0}` }];
            }
            """, uses: 2);

        var (sheet, host) = await RunAsync(systemId, AbilityScripts.OnDamaged, new[] { ward }, new() { ["dealt"] = 7d }, dice: new[] { 4 });

        Assert.Equal(new[] { (AbilityScriptNoteKind.Rolled, "d6: 4"), (AbilityScriptNoteKind.Said, "Ward 2/2, level 5, took 7, AC true") }, host.Notes.Select(n => (n.Kind, n.Text)));
        Assert.Equal((24L, 1L), (Convert.ToInt64(sheet["HP"]), Convert.ToInt64(sheet["uses_ward"])));
    }

    [Theory, MemberData(nameof(Systems))]
    public async Task DamageAndConditions_GoThroughTheSystemsRules(string systemId)
    {
        var (sheet, host) = await UseAsync(systemId, "return [{ damage: { amount: 5, type: 'fire' } }, { condition: { add: 'prone' } }];");

        Assert.Empty(host.Notes);
        Assert.Equal(15L, Convert.ToInt64(sheet["HP"]));
        Assert.Contains("Prone", SheetRuleEngine.RawList(sheet, SheetModel.ConditionsKey));
    }

    [Theory]
    [InlineData("srd5e", "slots_1", "slots_1_Max")]
    [InlineData("bfrd", "luck", null)]
    [InlineData("four-degrees", "heroPoints", null)]
    public async Task Adjust_MovesASystemsOwnResource(string systemId, string track, string? maxKey)
    {
        var (sheet, host) = await UseAsync(systemId, $"return [{{ adjust: {{ track: '{track}', by: -1 }} }}];", change: s =>
        {
            s[track] = 2L;
            if (maxKey != null) s[maxKey] = 4L;
        });

        Assert.Empty(host.Notes);
        Assert.Equal(1L, Convert.ToInt64(sheet[track]));
    }

    [Theory, MemberData(nameof(Systems))]
    public async Task AScript_SeesTheConditionsItsCharacterHolds(string systemId)
    {
        var (_, host) = await UseAsync(systemId, "return [{ log: String(sheet.conditions.includes('Prone')) }];", change: s => s["conditions"] = new List<object> { "Prone" });

        Assert.Equal("true", Assert.Single(host.Notes).Text);
    }

    [Fact]
    public async Task ALongError_IsCut_SoItCannotFillTheLogOrTheCard()
    {
        var (_, host) = await UseAsync("srd5e", "throw new Error('z'.repeat(50000));");

        Assert.InRange(Assert.Single(host.Notes).Text.Length, 200, 220);
    }

    // ---- What is refused, and changes nothing ----

    [Theory]
    [InlineData("return [{ heal: { amount: 5 } }, { uses: { by: -3 } }];", "3 to spend and 2 left")]
    [InlineData("return [{ uses: { by: -1 } }, { uses: { by: -2 } }];", "2 to spend and 1 left")]
    [InlineData("return [{ heal: { amount: 2.5 } }];", "not a whole number")]
    [InlineData("return [{ heal: { amount: -2 } }];", "below 0")]
    [InlineData("return [{ heal: { amount: 2, to: 'ally' } }];", "heal has no \"to\"")]
    [InlineData("return [{ set: { track: 'HP', to: 30 } }];", "damage and heal")]
    [InlineData("return [{ set: { track: 'gold', to: 30 } }];", "no \"gold\"")]
    [InlineData("return [{ condition: { add: 'sleepy' } }];", "no condition \"sleepy\"")]
    [InlineData("return [{ damage: { amount: 1, type: 'sonic' } }];", "no damage type")]
    [InlineData("return [{ teleport: 5 }];", "\"teleport\" is not a request")]
    [InlineData("return { heal: { amount: 1 } };", "not a list")]
    [InlineData("return Array(51).fill({ log: 'x' });", "more than 50")]
    [InlineData("return nobody.home;", "line 1")]
    [InlineData("while (true) {}", "")]
    [InlineData("throw { a: 1 };", "it threw an object without a message")]
    public async Task ABadScript_ChangesNothing_AndSaysWhy(string body, string why)
    {
        var (sheet, host) = await UseAsync("srd5e", body, uses: 2);

        var note = Assert.Single(host.Notes);
        Assert.Equal((AbilityScriptNoteKind.Failed, "Ward"), (note.Kind, note.Ability));
        Assert.Contains(why, note.Text, StringComparison.Ordinal);
        Assert.Equal(20L, sheet["HP"]);
        Assert.False(sheet.ContainsKey("uses_ward"));
    }

    [Fact]
    public async Task AScript_CannotReachTheServer_NorRememberACall()
    {
        var (_, host) = await UseAsync("srd5e", "return [{ log: [typeof System, typeof require, typeof fetch, typeof process, typeof importNamespace].join() }];");
        Assert.Equal("undefined,undefined,undefined,undefined,undefined", Assert.Single(host.Notes).Text);

        var counting = Ability("srd5e", "ward", "let n = 0; export function onUsed() { n++; return [{ log: `${n}` }]; }");
        for (var i = 0; i < 3; i++) Assert.Equal("1", Assert.Single((await RunAsync("srd5e", AbilityScripts.OnUsed, new[] { counting })).Host.Notes).Text);
    }

    [Fact]
    public async Task Abilities_RunInTheSheetsOrder_EachSeeingTheOneBefore_AndAFailureStopsNoOther()
    {
        var abilities = new[]
        {
            Ability("srd5e", "first", "export function onTurnStart() { return [{ heal: { amount: 3 } }]; }"),
            Ability("srd5e", "broken", "export function onTurnStart() { throw new Error('oops'); }"),
            Ability("srd5e", "last", "export function onTurnStart(ev, sheet) { return [{ log: `${sheet.resources.HP}` }]; }")
        };

        var (sheet, host) = await RunAsync("srd5e", AbilityScripts.OnTurnStart, abilities);

        Assert.Equal(23L, Convert.ToInt64(sheet["HP"]));
        Assert.Equal(new[] { ("Broken", AbilityScriptNoteKind.Failed), ("Last", AbilityScriptNoteKind.Said) }, host.Notes.Select(n => (n.Ability, n.Kind)));
        Assert.Contains("oops", host.Notes[0].Text, StringComparison.Ordinal);
        Assert.Equal("23", host.Notes[1].Text);
    }

    [Fact]
    public async Task ScriptsThatUseUpTheTime_LeaveTheRestSkipped()
    {
        const string Slow = "export function onTurnEnd() { while (true) {} }";
        var abilities = Enumerable.Range(1, 12).Select(i => Ability("srd5e", "slow" + i, Slow)).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var (_, host) = await RunAsync("srd5e", AbilityScripts.OnTurnEnd, abilities);

        Assert.Equal(12, host.Notes.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
        Assert.All(host.Notes, n => Assert.True(n.Kind is AbilityScriptNoteKind.Failed or AbilityScriptNoteKind.Skipped));
    }

    [Fact]
    public async Task OnlyTheAbilityUsed_HearsItsUse_AndItGetsAUseButtonWithoutACost()
    {
        var abilities = new[] { "one", "two" }.Select(id => Ability("srd5e", id, "export function onUsed(ev, sheet, ctx) { return [{ log: ctx.me.name }]; }")).ToArray();

        var (sheet, host) = await RunAsync("srd5e", AbilityScripts.OnUsed, abilities, only: new AbilityRef("two", "Two"));

        Assert.Equal("Two", Assert.Single(host.Notes).Text);
        var (loader, content) = await Shipped.Value;
        var evaluation = new SheetRuleEngine(loader.GetDefinition("srd5e")!, new Library(content, "srd5e", abilities)).Evaluate(sheet);
        Assert.Equal(new[] { "One", "Two" }, evaluation.Spenders.Select(s => s.Feature.Name).Where(n => n is "One" or "Two"));
    }
}
