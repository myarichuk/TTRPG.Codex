using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Codex.Launcher;

namespace Codex.Tests;

/// <summary>A server that never answers must not outlive the failure the launcher shows: it would keep the port and
/// the database lock, and the next Start would fight it. The server here is a shell script standing in for the
/// bundled <c>runtime/dotnet</c> that ignores the request to stop, so this is Linux/macOS only.</summary>
public sealed class LauncherStartTimeoutTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "codex-timeout-" + Guid.NewGuid().ToString("N"));
    private string Pids => Path.Combine(home, "pids");

    public LauncherStartTimeoutTests()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(Path.Combine(home, "runtime"));
        File.WriteAllText(Path.Combine(home, "Codex.Web.dll"), "");
        var host = Path.Combine(home, "runtime", "dotnet");
        File.WriteAllText(host, $"#!/bin/sh\necho $$ >> '{Pids}'\nexec sleep 120\n");
        File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose()
    {
        foreach (var pid in Started().Where(Alive))
        {
            using var left = Process.GetProcessById(pid);
            left.Kill();
        }

        if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
    }

    private ServerController Controller() => new(home, home) { StartTimeout = TimeSpan.FromSeconds(1), StopTimeout = TimeSpan.FromSeconds(2) };

    private static LauncherSettings Settings()
    {
        // A port nobody answers on.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new LauncherSettings { Port = port };
    }

    private int[] Started() => File.Exists(Pids) ? File.ReadAllLines(Pids).Select(int.Parse).ToArray() : Array.Empty<int>();

    private static bool Alive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            await Task.Delay(100);
        }

        return true;
    }

    [Fact]
    public async Task A_start_that_times_out_ends_the_server_before_another_can_be_started()
    {
        if (OperatingSystem.IsWindows()) return;

        using var controller = Controller();
        controller.Start(Settings());
        Assert.True(await Eventually(() => controller.State == ServerState.Failed));

        Assert.True(await Eventually(() => !Started().Any(Alive)), "the server that timed out is still running");
        Assert.False(string.IsNullOrEmpty(controller.Problem));
    }

    [Fact]
    public async Task Start_after_a_timeout_never_leaves_two_servers_running()
    {
        if (OperatingSystem.IsWindows()) return;

        using var controller = Controller();
        controller.Start(Settings());
        Assert.True(await Eventually(() => controller.State == ServerState.Failed));

        controller.Start(Settings());
        Assert.True(await Eventually(() => Started().Length == 2));

        Assert.False(Alive(Started()[0]), "the first server is still running beside the second");
    }

    [Fact]
    public async Task Quitting_while_a_timed_out_server_is_being_ended_waits_for_it()
    {
        if (OperatingSystem.IsWindows()) return;

        var controller = Controller();
        controller.Start(Settings());
        // The timeout has struck, and the script has not gone yet.
        Assert.True(await Eventually(() => controller.State is ServerState.Stopping or ServerState.Failed));

        controller.Dispose();

        Assert.DoesNotContain(Started(), Alive);
    }
}
