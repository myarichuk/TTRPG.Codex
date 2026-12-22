using System.Text.RegularExpressions;

namespace Codex.Tests.Components;

/// <summary>docs/UI_SPECIFICATION.md: controls are the app's own (CodexButton, CodexCheck, the field-* classes), never Bootstrap's.</summary>
public partial class OwnedControlsTests
{
    [Fact]
    public void NoComponent_UsesABootstrapControlClass()
    {
        var components = Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web", "Components");
        var found = Directory.EnumerateFiles(components, "*.razor", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadLines(file).Select((line, at) => (Where: $"{Path.GetFileName(file)}:{at + 1}", Match: BootstrapControl().Match(line))))
            .Where(l => l.Match.Success)
            .Select(l => $"{l.Where} {l.Match.Value}")
            .ToList();

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    [GeneratedRegex(@"(?<![\w-])(btn(-[a-z-]+)?|form-(control|select|check|label|text|range|switch)[a-z-]*)(?![\w-])")]
    private static partial Regex BootstrapControl();
}
