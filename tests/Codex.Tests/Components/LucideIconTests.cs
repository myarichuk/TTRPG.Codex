using System.Text.RegularExpressions;
using Bunit;
using Codex.Web.Components.Layout;

namespace Codex.Tests.Components;

/// <summary>An icon name with no drawing shows a plain circle and says nothing, so every name the app uses is looked up here.</summary>
public partial class LucideIconTests : ComponentTestBase
{
    [Fact]
    public void EveryIconNameTheAppUses_HasADrawing()
    {
        var web = Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web");
        var names = new[] { "*.razor", "*.cs" }.SelectMany(kind => Directory.EnumerateFiles(web, kind, SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(file => Names(File.ReadAllText(file)).Select(name => (File: Path.GetFileName(file), Name: name)))
            .Distinct()
            .ToList();

        Assert.True(names.Count > 100, $"only {names.Count} icon names were found, so the search no longer sees them");
        var missing = names.Where(n => !LucideIcon.Has(n.Name)).Select(n => $"{n.File}: {n.Name}").ToList();
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void AnIcon_IsOnePath_AndAnUnknownNameACircle()
    {
        string Drawing(string? name) => Render<LucideIcon>(p => p.Add(x => x.IconName, name)).Find("svg > path:only-child").GetAttribute("d")!;
        var circle = Drawing("circle");
        Assert.NotEqual(circle, Drawing("map-pin"));
        Assert.Equal(Drawing("map-pin"), Drawing("Map-Pin"));
        Assert.Equal(circle, Drawing("no-such-icon"));
        Assert.Equal(circle, Drawing(null));
    }

    private static IEnumerable<string> Names(string source) =>
        Literal().Matches(source).Select(m => m.Groups[1].Value)
            // The outcomes of a choice: IconName="@(open ? "x" : "y")".
            .Concat(Expression().Matches(source).SelectMany(m => Outcome().Matches(m.Value)).Select(m => m.Groups[1].Value))
            // Lists of (key, icon, label) and (key, label, icon): the campaign's sections, the book's snippets and tabs.
            .Concat(Listed().Matches(source).Select(m => m.Groups[1].Value))
            .Concat(ListedLast().Matches(source).Select(m => m.Groups[1].Value));

    [GeneratedRegex("""\b(?:IconName|Icon|icon)(?:=|: )"([a-z][a-z0-9-]*)"(?!:)""")]
    private static partial Regex Literal();

    [GeneratedRegex("""\bIcon(?:Name)?="@\([^\r\n]*?\)"(?=[ />])""")]
    private static partial Regex Expression();

    [GeneratedRegex("""[?:] "([a-z][a-z0-9-]*)"(?=[ )])""")]
    private static partial Regex Outcome();

    [GeneratedRegex("""\("[a-z]+", "([a-z][a-z0-9-]*)", L\[""")]
    private static partial Regex Listed();

    [GeneratedRegex("""\("[a-z]+", "[A-Z][A-Za-z ]*", "([a-z][a-z0-9-]*)"\)""")]
    private static partial Regex ListedLast();
}
