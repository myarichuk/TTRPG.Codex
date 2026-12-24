using Bunit;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>Pressing the browser's Back at "Discard unsaved changes?" asks again: the dialog must stay, not close under the second question and leave a dimmed page with nothing on it.</summary>
public class ConfirmDialogTests : ComponentTestBase
{
    [Fact]
    public async Task AskedAgainWhileOpen_AnswersTheFirstNo_AndStaysOpenForTheSecond()
    {
        var dialog = Render<ConfirmDialog>();
        Task<bool> first = null!, second = null!;
        await dialog.InvokeAsync(() => { first = dialog.Instance.ShowAsync("Leave?", "One"); });
        await dialog.InvokeAsync(() => { second = dialog.Instance.ShowAsync("Leave?", "Two"); });

        Assert.False(await first);
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "codex.closeModal");
        Assert.Contains("Two", dialog.Find(".dialog-body").TextContent);

        await dialog.Find("[data-testid=confirm-accept]").ClickAsync();
        Assert.True(await second);
    }
}
