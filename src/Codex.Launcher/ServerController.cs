using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using static Codex.Launcher.Strings;

namespace Codex.Launcher;

/// <summary>An account as the server lists it for the launcher.</summary>
internal sealed record LauncherAccount(string Id, string Name, bool Admin, bool Off);

internal enum ServerState { Stopped, Starting, Running, Stopping, Failed }

/// <summary>Starts and stops the TTRPG.Codex web server as a child process on the bundled .NET runtime.
/// The server's stdin stays open: closing it is the stop request (see <c>Codex:StopOnStdinClose</c>), which
/// also stops the server if the launcher is killed.</summary>
internal sealed class ServerController : IDisposable
{
    private const int LogLinesKept = 300;

    /// <summary>How big the log grows before it rolls over to <c>server.log.1</c>, while the server runs as on each start:
    /// a server left up for weeks keeps at most twice this on disk.</summary>
    internal long MaxLogBytes { get; init; } = 10 * 1024 * 1024;
    internal TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(90);
    internal TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(20);

    private readonly string serverDir;
    private readonly string dataHome;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly ConcurrentQueue<string> recentLines = new();
    private readonly object gate = new();
    private Process? process;
    private StreamWriter? logWriter;
    private bool stopRequested;
    private Process? timedOutChild; // its exit ends in Failed, not Stopped
    private string? startupProblem;

    /// <summary>The server prints this prefix, then why it is stopping, when it cannot start (see Program.cs).</summary>
    internal const string StartupProblemPrefix = "CODEX_STARTUP_ERROR: ";

    /// <summary>The server prints this prefix, then the version, when a newer release of the app is out (<c>UpdateService</c> in the server).</summary>
    internal const string UpdatePrefix = "CODEX_UPDATE: ";

    /// <summary>The newer release the server heard of, or null.</summary>
    public string? NewVersion { get; private set; }

    /// <summary>Requests to the server on its stdin and the start of each answer on its stdout (<c>LauncherCommands</c> in the server).</summary>
    internal const string AnswerPrefix = "CODEX_ANSWER: ";
    internal const string ListAccountsCommand = "list-accounts";
    internal const string ResetPasswordCommand = "reset-password";
    internal const string LiveTablesCommand = "live-tables";
    internal const string BackUpCommand = "back-up";
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan BackUpTimeout = TimeSpan.FromMinutes(30); // every campaign with its pictures
    private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> asked = new();
    private int lastRequest;

    public ServerController(string serverDir, string dataHome)
    {
        this.serverDir = serverDir;
        this.dataHome = dataHome;
    }

    public ServerState State { get; private set; } = ServerState.Stopped;
    public string? Problem { get; private set; }
    public string LogPath => LauncherPaths.LogFile(dataHome);

    /// <summary>Raised on a thread-pool thread whenever <see cref="State"/> changes.</summary>
    public event Action? Changed;

    public IReadOnlyCollection<string> RecentLines => recentLines.ToArray();

    public bool IsBusy => State is ServerState.Starting or ServerState.Stopping;

    /// <summary>Why the server cannot be started here, or <c>null</c> when it can.</summary>
    public string? CheckInstall()
    {
        if (!File.Exists(Path.Combine(serverDir, "Codex.Web.dll")))
        {
            return L["Launcher.Server.NotFound", serverDir];
        }

        if (LauncherPaths.DotnetHost(serverDir) == "dotnet" && !File.Exists(Path.Combine(serverDir, "runtime", "dotnet")) && !File.Exists(Path.Combine(serverDir, "runtime", "dotnet.exe")))
        {
            // Not fatal in a build tree (the PATH has dotnet), but a release always has its own runtime.
            return Directory.Exists(Path.Combine(serverDir, "runtime")) ? L["Launcher.Server.RuntimeIncomplete"] : null;
        }

        return null;
    }

    /// <param name="internetUrl">The https address Tailscale Funnel will serve this table at, when it is being opened to
    /// the internet. It becomes the invite address and puts the server in its stricter mode (invite-only sign-up,
    /// the server's AI key for its admin alone).</param>
    /// <param name="strict">Start in that stricter mode without an internet address, when an earlier internet link may
    /// still be forwarding to this port.</param>
    public void Start(LauncherSettings settings, string? internetUrl = null, bool strict = false)
    {
        lock (gate)
        {
            if (State is ServerState.Starting or ServerState.Running or ServerState.Stopping) return;
            Problem = null;
            startupProblem = null;
            NewVersion = null; // the server says so again, unless its admin closed the notice
            stopRequested = false;
        }

        if (CheckInstall() is { } missing)
        {
            Fail(missing);
            return;
        }

        try
        {
            OpenLog();
            var host = LauncherPaths.DotnetHost(serverDir);
            var info = new ProcessStartInfo(host)
            {
                WorkingDirectory = serverDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.ArgumentList.Add(Path.Combine(serverDir, "Codex.Web.dll"));
            if (host != "dotnet") info.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(host)!;
            info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            // Players on the network get HTTPS with a certificate made here; without one (or with HTTPS turned off in
            // launcher.json) the server serves plain HTTP as it always did.
            settings.TlsActive = false;
            if (settings.AllowLan && settings.Https)
            {
                var names = LocalCertificate.Names(LanAddress.All().Concat(LanAddress.Tailnet() is { } tn ? new[] { tn } : Array.Empty<string>()));
                if (LocalCertificate.Ensure(LauncherPaths.CertificateFile(dataHome), names, note: Note) is { } pfx)
                {
                    settings.TlsActive = true;
                    info.Environment["Kestrel__Certificates__Default__Path"] = pfx;
                    // Loopback stays plain HTTP, so the DM's browser never meets the redirect or a warning.
                    info.Environment["Codex__HttpsRedirect"] = "false";
                }
            }

            info.Environment["ASPNETCORE_URLS"] = settings.BindUrl;
            info.Environment["Codex__DataDirectory"] = LauncherPaths.RavenData(dataHome);
            info.Environment["Codex__StopOnStdinClose"] = "true";
            if (LauncherPaths.FromStore) info.Environment["Codex__StoreCopy"] = "true"; // the Store updates it (UpdateService)
            info.Environment["Codex__DefaultCulture"] = Effective(settings.Language);
            Directory.CreateDirectory(LauncherPaths.MyContent(dataHome));
            info.Environment["Codex__ContentDirectories__0"] = LauncherPaths.MyContent(dataHome);
            // Invite links must carry an address players can reach, not the DM's own "localhost".
            var (lan, tailnet) = (LanAddress.Best(), LanAddress.Tailnet());
            if (internetUrl != null)
            {
                // The one address that works for everybody, wherever they are.
                info.Environment["Codex__PublicUrl"] = internetUrl;
                info.Environment["Codex__PublicExposure"] = "true";
            }
            else
            {
                if (settings.PlayerUrl(lan, tailnet) is { } playerUrl) info.Environment["Codex__PublicUrl"] = playerUrl;
                if (settings.RemoteUrl(lan, tailnet) is { } remoteUrl) info.Environment["Codex__RemoteUrl"] = remoteUrl;
                if (strict) info.Environment["Codex__PublicExposure"] = "true";
            }

            Directory.CreateDirectory(LauncherPaths.RavenData(dataHome));
            var child = new Process { StartInfo = info, EnableRaisingEvents = true };
            child.OutputDataReceived += (_, e) => Log(e.Data);
            child.ErrorDataReceived += (_, e) => Log(e.Data);
            child.Exited += (_, _) => OnExited(child);
            Log($"--- starting {host} Codex.Web.dll on {settings.BindUrl} ---");
            child.Start();
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            process = child;
            SetState(ServerState.Starting);
            _ = Task.Run(() => WaitUntilReadyAsync(child, settings.LocalUrl));
        }
        catch (Exception ex)
        {
            Fail(L["Launcher.Server.StartFailed", ex.Message]);
        }
    }

    /// <summary>Asks the server to stop by closing its stdin, then ends the whole process tree (the
    /// embedded database is a child of the server) if it has not gone within the timeout.</summary>
    public Task StopAsync()
    {
        Process? child;
        lock (gate)
        {
            child = process;
            if (child == null || State is ServerState.Stopped or ServerState.Failed or ServerState.Stopping) return Task.CompletedTask;
            stopRequested = true;
        }

        SetState(ServerState.Stopping);
        return Task.Run(() => End(child));
    }

    // Whatever State says: returns once the child is gone, asked first and then made to.
    private void End(Process child)
    {
        try
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(StopTimeout))
            {
                Log("--- did not stop in time, ending the process tree ---");
                child.Kill(entireProcessTree: true);
                child.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // Already gone.
        }
    }

    /// <summary>The accounts whose password can be reset, admins first; null when the server did not answer.</summary>
    public async Task<IReadOnlyList<LauncherAccount>?> ListAccountsAsync()
    {
        if (await AskAsync(ListAccountsCommand) is not { } answer) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<List<LauncherAccount>>(answer); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The local path of a new one-time link that sets the account's password; null when it cannot have one.</summary>
    public async Task<string?> RequestPasswordResetAsync(string accountId) =>
        await AskAsync($"{ResetPasswordCommand} {accountId}") is { } path && path.StartsWith("/reset-password?", StringComparison.Ordinal) ? path : null;

    /// <summary>How many tables are running, or null when the server did not answer.</summary>
    public async Task<int?> LiveTablesAsync() => int.TryParse(await AskAsync(LiveTablesCommand), out var tables) ? tables : null;

    /// <summary>Has the server write a backup now. False when it did not write a whole one, or did not answer.</summary>
    public async Task<bool> BackUpAsync() => await AskAsync(BackUpCommand, BackUpTimeout) == "done";

    private async Task<string?> AskAsync(string request, TimeSpan? timeout = null)
    {
        // The number matches an answer to its request, so one that comes after its time is up is not taken for the next.
        var number = Interlocked.Increment(ref lastRequest);
        var answer = asked[number] = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            lock (gate)
            {
                if (State != ServerState.Running || process == null) return null;
                process.StandardInput.WriteLine($"{number} {request}");
                process.StandardInput.Flush();
            }

            return await answer.Task.WaitAsync(timeout ?? AnswerTimeout);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            Note("the server did not answer: " + ex.Message);
            return null;
        }
        finally
        {
            asked.TryRemove(number, out _);
        }
    }

    // An answer never goes in the log: a reset link lets whoever reads it take the account, and people send the log to whoever helps them.
    private bool TakeAnswer(string line)
    {
        if (!line.StartsWith(AnswerPrefix, StringComparison.Ordinal)) return false;
        var parts = line[AnswerPrefix.Length..].Split(' ', 2);
        if (int.TryParse(parts[0], out var number) && asked.TryGetValue(number, out var waiting)) waiting.TrySetResult(parts.Length > 1 ? parts[1] : "");
        return true;
    }

    private async Task WaitUntilReadyAsync(Process child, string localUrl)
    {
        var deadline = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!ReferenceEquals(process, child) || HasExited(child)) return;
            try
            {
                using var response = await http.GetAsync(localUrl + "/login");
                if (response.IsSuccessStatusCode)
                {
                    lock (gate)
                    {
                        if (!ReferenceEquals(process, child) || State != ServerState.Starting) return;
                    }

                    SetState(ServerState.Running);
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            await Task.Delay(500);
        }

        if (HasExited(child)) return;
        lock (gate)
        {
            if (!ReferenceEquals(process, child) || State != ServerState.Starting) return;
            stopRequested = true;
            timedOutChild = child;
        }

        // Stopping until it has gone, so another server cannot be started beside this one.
        Note(L["Launcher.Server.NoAnswer"]);
        SetState(ServerState.Stopping);
        End(child);
        Fail(L["Launcher.Server.NoAnswer"]);
    }

    private void OnExited(Process child)
    {
        bool unexpected, timedOut;
        lock (gate)
        {
            if (!ReferenceEquals(process, child)) return;
            unexpected = !stopRequested;
            timedOut = ReferenceEquals(timedOutChild, child);
            process = null;
        }

        // Exited can fire before the last output lines are read; the startup problem arrives in those.
        try { child.WaitForExit(); }
        catch (InvalidOperationException) { }

        Log($"--- server exited ({SafeExitCode(child)}) ---");
        lock (gate) logWriter?.Flush();
        if (unexpected && State != ServerState.Failed)
        {
            Fail(startupProblem is { } why ? L["Launcher.Server.StartupProblem", why] : L["Launcher.Server.Unexpected"]);
        }
        else if (State != ServerState.Failed && !timedOut)
        {
            SetState(ServerState.Stopped);
        }
    }

    private void Fail(string problem)
    {
        Problem = problem;
        Log(problem);
        SetState(ServerState.Failed);
    }

    private void SetState(ServerState state)
    {
        State = state;
        Changed?.Invoke();
    }

    private static bool HasExited(Process p)
    {
        try { return p.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private static string SafeExitCode(Process p)
    {
        try { return "code " + p.ExitCode; }
        catch (InvalidOperationException) { return "code unknown"; }
    }

    internal void OpenLog()
    {
        lock (gate)
        {
            RollLog();
            while (recentLines.TryDequeue(out _)) { }
        }
    }

    // Under the gate: the current log becomes server.log.1 and a new one starts.
    private void RollLog()
    {
        var previous = logWriter;
        logWriter = null;
        previous?.Dispose();
        var path = LogPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var mode = FileMode.Create;
        try
        {
            if (File.Exists(path)) File.Move(path, path + ".1", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by a viewer or antivirus: carry on in the same file and try again later.
            mode = FileMode.Append;
        }

        logWriter = new StreamWriter(new FileStream(path, mode, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
    }

    /// <summary>Adds a launcher line to the log beside the server's own output.</summary>
    public void Note(string line) => Log("[launcher] " + line);

    internal void Log(string? line)
    {
        if (line == null || TakeAnswer(line)) return;
        if (line.StartsWith(StartupProblemPrefix, StringComparison.Ordinal)) startupProblem = line[StartupProblemPrefix.Length..].Trim();
        // Read as numbers, so nothing else can end up in the link made from it.
        if (line.StartsWith(UpdatePrefix, StringComparison.Ordinal) && Version.TryParse(line[UpdatePrefix.Length..].Trim(), out var newer))
        {
            NewVersion = newer.ToString();
            Changed?.Invoke();
        }

        recentLines.Enqueue(line);
        while (recentLines.Count > LogLinesKept && recentLines.TryDequeue(out _)) { }
        lock (gate)
        {
            try
            {
                logWriter?.WriteLine(line);
                if (logWriter?.BaseStream.Length > MaxLogBytes) RollLog();
            }
            // Lines arrive on thread-pool threads: losing one is better than losing the launcher.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) { }
        }
    }

    public void Dispose()
    {
        try { StopAsync().Wait(StopTimeout + TimeSpan.FromSeconds(10)); }
        catch (AggregateException) { }
        // StopAsync leaves a stop already under way (or a failed start) to itself; quitting must not.
        Process? left;
        lock (gate)
        {
            left = process;
            stopRequested = true;
        }

        if (left != null) End(left);
        http.Dispose();
        lock (gate) { logWriter?.Dispose(); logWriter = null; }
    }
}
