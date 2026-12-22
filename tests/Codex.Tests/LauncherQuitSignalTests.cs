using System.Diagnostics;
using System.Runtime.InteropServices;
using Codex.Launcher;

namespace Codex.Tests;

public class LauncherQuitSignalTests
{
    // A PosixSignalRegistration unregisters itself when it is collected, so whoever holds the launcher's handlers
    // must keep them: otherwise a logout hours later kills the launcher and leaves Tailscale Funnel open.
    [Fact]
    public async Task The_quit_handler_still_fires_after_a_garbage_collection()
    {
        if (OperatingSystem.IsWindows()) return; // needs `kill`

        var quit = new TaskCompletionSource();
        // SIGWINCH, because a process with no handler for it just ignores it: a failure cannot take the test host down.
        using var signals = new QuitSignals(() => quit.TrySetResult(), PosixSignal.SIGWINCH);

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        using (var kill = Process.Start("kill", new[] { "-WINCH", Environment.ProcessId.ToString() })) await kill.WaitForExitAsync();

        await quit.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
