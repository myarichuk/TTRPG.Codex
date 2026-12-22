using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>
/// A system.yaml is anyone's, and a stack overflow cannot be caught: it ends the server, not the sheet. So a formula that comes
/// back to itself by any road (a function, a modifier's amount, a track's maximum, a progression) must end as the GM's formula
/// problem, as a value that reads itself does (<see cref="SheetModelTests"/>).
/// </summary>
public class FormulaRecursionTests
{
    private static SheetModel Model(string body) => new(SystemDefinitionLoader.Parse($"""
        id: recursion-test
        name: Recursion test
        {body}
        """), new NullEntryResolver(), new Dictionary<string, object> { ["kind"] = "pc" });

    private static readonly Dictionary<string, object> NoNames = new();

    /// <summary>The value asked for is left out with the one warning a formula that fails gives, and the rest of the sheet still comes out.</summary>
    private static void OnlyThisFails(SheetModelResult result, string key)
    {
        Assert.False(result.Values.ContainsKey(key));
        Assert.Equal(3d, result.Values["fine"]);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(key, warning.FieldKey);
        Assert.Equal("Actor.Rule.FormulaError", warning.Key);
    }

    private const string FunctionCallsItself = """
        functions:
          f: { formula: "(x) => f(x)" }
        sheetKinds:
          - kind: pc
            label: PC
            values:
              - { key: a, formula: "f(1)" }
              - { key: fine, formula: "3" }
        """;

    [Fact]
    public void AFunctionThatCallsItself_IsAWarning_NotAStackOverflow()
    {
        OnlyThisFails(Model(FunctionCallsItself).Evaluate(), "a");
        Assert.Contains("depends on itself", Assert.Throws<FormulaException>(() => Model(FunctionCallsItself).Run("f(1)", NoNames)).Message);
    }

    [Fact]
    public void FunctionsThatCallEachOther_AreAWarning_NotAStackOverflow() => OnlyThisFails(Model("""
        functions:
          f: { formula: "(x) => g(x) + 1" }
          g: { formula: "(x) => f(x) + 1" }
        sheetKinds:
          - kind: pc
            label: PC
            values:
              - { key: a, formula: "f(1)" }
              - { key: fine, formula: "3" }
        """).Evaluate(), "a");

    [Fact]
    public void AProgressionThatReadsItself_IsAWarning_NotAStackOverflow() => OnlyThisFails(Model("""
        progressions:
          fast: "progression('fast', level)"
        sheetKinds:
          - kind: pc
            label: PC
            values:
              - { key: a, formula: "progression('fast', 1)" }
              - { key: fine, formula: "3" }
        """).Evaluate(), "a");

    private const string ModifierReadsItsTarget = """
        sheetKinds:
          - kind: pc
            label: PC
            modifiers:
              - { target: x, amount: "modifiers('x')", source: s }
            values:
              - { key: a, formula: "1", modifiers: x }
              - { key: fine, formula: "3" }
        """;

    [Fact]
    public void AModifierThatReadsItsOwnTarget_IsAWarning_NotAStackOverflow()
    {
        OnlyThisFails(Model(ModifierReadsItsTarget).Evaluate(), "a");
        Assert.Contains("depends on itself", Assert.Throws<FormulaException>(() => Model(ModifierReadsItsTarget).Run("modifiers('x')", NoNames)).Message);
    }

    private const string TrackReadsItsMaximum = """
        sheetKinds:
          - kind: pc
            label: PC
            tracks:
              - { key: hp, label: HP, max: "hp_Max + 1" }
            values:
              - { key: fine, formula: "3" }
        """;

    [Fact]
    public void ATrackWhoseMaximumReadsItself_IsAWarning_NotAStackOverflow()
    {
        OnlyThisFails(Model(TrackReadsItsMaximum).Evaluate(), "hp_Max");
        Assert.Contains("depends on itself", Assert.Throws<FormulaException>(() => Model(TrackReadsItsMaximum).Run("hp_Max", NoNames)).Message);
    }

    /// <summary>No loop, but as deep as one: each value reads the next, and the stack is as finite for it.</summary>
    [Fact]
    public void AVeryLongChainOfValues_IsAWarning_NotAStackOverflow()
    {
        var values = string.Join("\n", Enumerable.Range(0, 20_000).Select(i => $$"""      - { key: v{{i}}, formula: "v{{i + 1}}" }"""));
        var model = Model($$"""
            sheetKinds:
              - kind: pc
                label: PC
                values:
            {{values}}
                  - { key: v20000, formula: "3" }
            """.Replace("\r", string.Empty));

        Assert.Throws<FormulaException>(() => model.Run("v0", NoNames));
        Assert.Equal(3d, model.Run("v20000", NoNames));
    }

    /// <summary>No loop here either, and the dearest road there is: each modifier's amount reads the next one's target from inside a lambda, and the failure
    /// comes back out through every one of them. It must fit a thread's stack (1.5 MB, less in use already) with room to spare.</summary>
    [Fact]
    public void AVeryLongChainOfModifiers_FitsTheStack()
    {
        var modifiers = string.Join("\n", Enumerable.Range(0, 200).Select(i => $$"""      - { target: x{{i}}, amount: "sum(where(l, q => true), z => modifiers('x{{i + 1}}'))", source: s }"""));
        var system = SystemDefinitionLoader.Parse($$"""
            id: recursion-test
            name: Recursion test
            sheetKinds:
              - kind: pc
                label: PC
                lists:
                  - { key: l, label: L }
                modifiers:
            {{modifiers}}
                values:
                  - { key: a, formula: "modifiers('x0')" }
                  - { key: fine, formula: "3" }
            """);
        SheetModelResult? result = null;
        var thread = new Thread(() => result = new SheetModel(system, new NullEntryResolver(),
            new Dictionary<string, object> { ["kind"] = "pc", ["l"] = new List<object> { "one" } }).Evaluate(), maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();

        OnlyThisFails(result!, "a");
    }

    /// <summary>Calls inside calls are what functions are for: the same function twice in one formula, one as another's argument, and
    /// one that calls another, all still work, and as often as they are asked for (the guard lets go again).</summary>
    [Fact]
    public void FunctionsThatCallOthers_StillWork()
    {
        var model = Model("""
            functions:
              f: { formula: "(x) => g(x) + g(x + 1)" }
              g: { formula: "(x) => x * 2" }
            sheetKinds:
              - kind: pc
                label: PC
                values:
                  - { key: a, formula: "f(f(1))" }
            """);

        var result = model.Evaluate();
        Assert.Equal(26d, result.Values["a"]); // f(x) = 4x + 2
        Assert.Empty(result.Warnings);
        for (var i = 0; i < 200; i++) Assert.Equal(6d, model.Run("f(1)", NoNames));
    }

    /// <summary>A failure lets the guard go too: the same model answers what it can after any number of loops.</summary>
    [Fact]
    public void ALoop_LeavesTheModelUsable()
    {
        var model = Model(FunctionCallsItself);
        for (var i = 0; i < 100; i++) Assert.Throws<FormulaException>(() => model.Run("f(1)", NoNames));
        Assert.Equal(3d, model.Run("fine", NoNames));
    }
}
