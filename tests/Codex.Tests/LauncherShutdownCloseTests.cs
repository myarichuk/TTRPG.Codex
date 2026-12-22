using Avalonia.Controls;
using Codex.Launcher;

namespace Codex.Tests;

public class LauncherShutdownCloseTests
{
    // Closing the window only hides it, but refusing the close of a logout or shutdown blocks it, and the launcher
    // is then killed with the server and Tailscale Funnel still up.
    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, false)]
    [InlineData(WindowCloseReason.Undefined, false)]
    [InlineData(WindowCloseReason.OSShutdown, true)]
    [InlineData(WindowCloseReason.ApplicationShutdown, true)]
    public void Only_a_shutdown_really_closes_the_window(WindowCloseReason reason, bool quits)
    {
        Assert.Equal(quits, MainWindow.IsShutdown(reason));
    }
}
