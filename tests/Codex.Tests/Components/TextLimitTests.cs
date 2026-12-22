using Bunit;
using Codex.Runtime;
using Codex.Web;
using Codex.Web.Components.Shared;
using Microsoft.AspNetCore.SignalR;

namespace Codex.Tests.Components;

/// <summary>
/// A long text box sends its whole value to the server in one message. One over the hub's limit is not refused politely: the
/// connection closes, and what was typed is gone. So the box holds no more than the hub takes, and says so when it cuts.
/// </summary>
public class TextLimitTests : ComponentTestBase
{
    private const string TooLong = "[data-testid='text-too-long']";

    private IRenderedComponent<MarkdownEditor> Editor(string? value, List<string?> changes) => Render<MarkdownEditor>(p => p
        .Add(x => x.Id, "box").Add(x => x.TestId, "box").Add(x => x.Value, value).Add(x => x.ValueChanged, (string? v) => changes.Add(v)));

    [Fact]
    public void ATextOverTheLimitIsCut_AndTheEditorSaysSo()
    {
        var changes = new List<string?>();
        var cut = Editor("", changes);
        Assert.Empty(cut.FindAll(TooLong));
        Assert.Equal(TextLimits.MaxChars.ToString(), cut.Find("textarea").GetAttribute("maxlength"));

        cut.Find("textarea").Input(new string('a', TextLimits.MaxChars + 50));

        Assert.Equal(TextLimits.MaxChars, Assert.Single(changes)!.Length);
        Assert.Contains(TextLimits.MaxChars.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en")), cut.Find(TooLong).TextContent);
        // The box shows what the page holds, not the longer text that would seem to be saved.
        Assert.Equal(TextLimits.MaxChars, ((string)JSInterop.Invocations["codex.setValue"].Last().Arguments[1]!).Length);

        cut.Find("textarea").Input("short again");
        Assert.Empty(cut.FindAll(TooLong));
        Assert.Equal("short again", changes[^1]);
    }

    [Fact]
    public void ALongTextFromBeforeTheLimitCanBeEditedDown_WithoutLosingItsEnd()
    {
        var changes = new List<string?>();
        var stored = new string('a', TextLimits.MaxChars + 1000) + "THE END";
        var cut = Editor(stored, changes);

        cut.Find("textarea").Input(stored[10..]);

        Assert.Equal(stored[10..], Assert.Single(changes));
        Assert.Empty(cut.FindAll(TooLong));
    }

    [Fact]
    public void CuttingNeverSplitsACharacterMadeOfTwo()
    {
        Assert.Equal("ab", TextLimits.Cut("ab😀", 3));
        Assert.Equal("ab😀", TextLimits.Cut("ab😀", 4));
    }

    [Theory]
    [InlineData('ש')] // three bytes at most for one char in UTF-8...
    [InlineData('\u0001')] // ...and six for one JSON has to escape, which is the worst
    public void TheHubTakesTheLongestTextABoxCanHold(char worst)
    {
        var options = new HubOptions();
        CircuitLimits.Apply(options);

        var message = System.Text.Json.JsonSerializer.Serialize(new { value = new string(worst, TextLimits.MaxChars) });
        Assert.True(options.MaximumReceiveMessageSize >= System.Text.Encoding.UTF8.GetByteCount(message) + CircuitLimits.EnvelopeBytes);
    }
}
