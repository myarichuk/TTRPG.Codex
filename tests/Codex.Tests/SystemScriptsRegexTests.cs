using System.Diagnostics;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Tests;

/// <summary>
/// A regular expression that backtracks for ever is one statement, so the time limit on a call, looked at between statements, does not stop it: only the
/// expression's own limit does. It was set where Jint did not read it, and one test held a thread for 5 or 10 seconds.
/// </summary>
public sealed class SystemScriptsRegexTests
{
    private const string Text = "'a'.repeat(50) + '!'";

    private static SystemDefinition System(string script)
    {
        var system = new SystemDefinition
        {
            Id = "s",
            Name = "S",
            Functions = { ["f"] = new FunctionDefinition { Script = "rules.js#f" } }
        };
        system.AddScript("rules.js", script);
        return system;
    }

    [Theory]
    [InlineData("return /^(a+)+$/.test(" + Text + ") ? 1 : 0;")]
    [InlineData("return new RegExp('^(a+)+$').test(" + Text + ") ? 1 : 0;")]
    [InlineData("return new RegExp('^(a+)+$', 'u').test(" + Text + ") ? 1 : 0;")]
    [InlineData("return (" + Text + ").match('^(a+)+$') ? 1 : 0;")]
    [InlineData("return (" + Text + ").split(/^(a+)+$/).length;")]
    [InlineData("return eval(\"new RegExp('^(a+)+$')\").test(" + Text + ") ? 1 : 0;")]
    [InlineData("for (let i = 0; i < 100; i++) { try { new RegExp('^(a+)+$').test(" + Text + "); } catch (e) { } } return 1;")]
    public void AnExpressionThatBacktracksForEver_IsStopped(string body)
    {
        var system = System($"export function f(x) {{ {body} }}\n");
        var clock = Stopwatch.StartNew();

        var failed = Assert.Throws<ScriptException>(() => SystemScripts.For(system).Function("f", "rules.js#f", new object?[] { 1d }));

        // The limit is 100 ms; the margin is for a busy machine. It was 5 s or more.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"It took {clock.Elapsed}.");
        Assert.Contains("regular expression", failed.Message);
    }

    [Theory]
    [InlineData("/^(a+)+$/")]
    [InlineData("new RegExp('^(a+)+$')")]
    public void OneAtAModulesTopLevel_IsStoppedToo(string expression)
    {
        var system = System($"const slow = {expression}.test({Text});\nexport function f(x) {{ return 1; }}\n");
        var clock = Stopwatch.StartNew();

        Assert.Contains(SystemScripts.Problems(system), p => p.Contains("regular expression"));

        // Problems imports the module twice: for the export, then for its parameters.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"It took {clock.Elapsed}.");
    }

    [Fact]
    public void AnOrdinaryExpression_StillWorks()
    {
        var system = System("export function f(x) { return /^a(b+)$/.exec('abbb')[1].length + (new RegExp('b', 'g')[Symbol.replace]('abab', '').length); }\n");

        Assert.Equal(5, SystemScripts.For(system).Function("f", "rules.js#f", new object?[] { 1d }).Value);
    }
}
