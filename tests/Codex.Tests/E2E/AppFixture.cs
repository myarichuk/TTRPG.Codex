using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// Boots the real <c>Codex.Web</c> app as a child process, pointed at a throwaway RavenDB data
/// directory, and a headless Chromium instance to drive it (Phase 3 exit criterion: "an automated
/// Playwright end-to-end test"). The app owns its own embedded RavenDB server; this fixture
/// deliberately does NOT also open that data directory itself (two processes opening the same
/// embedded RavenDB directory would fight over its file lock) - instead it seeds through the
/// app's own opt-in <c>/test/seed/*</c> endpoints (see Program.cs), so seeding goes through the
/// same repositories, validation, and RavenDB session the app under test already uses.
/// </summary>
public sealed class AppFixture : IAsyncLifetime
{
    private Process? _process;
    private readonly StringBuilder _output = new();
    private readonly string _dataDir = Path.Combine(TestTempData.Root, TestTempData.OwnedName("E2E_RavenData_"));
    private IPlaywright? _playwright;

    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>The OpenRouter the app under test is pointed at.</summary>
    public FakeOpenRouter OpenRouter { get; } = new();
    public IBrowser Browser { get; private set; } = null!;

    private readonly Dictionary<string, IBrowser> _engines = new(StringComparer.Ordinal);

    /// <summary>The browser of another engine ("webkit", Safari's; "firefox"), started on first use; null when this machine does not have it
    /// (only Chromium is required: the others are installed with <c>playwright install webkit firefox</c>). "chromium" is <see cref="Browser"/>.</summary>
    public async Task<IBrowser?> EngineAsync(string engine)
    {
        if (engine == "chromium") return Browser;
        if (_engines.TryGetValue(engine, out var started)) return started;
        var type = engine switch { "webkit" => _playwright!.Webkit, "firefox" => _playwright!.Firefox, _ => throw new ArgumentOutOfRangeException(nameof(engine)) };
        if (!File.Exists(type.ExecutablePath)) return null;
        return _engines[engine] = await type.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }
    public HttpClient Http { get; } = new();

    public async Task InitializeAsync()
    {
        TestTempData.SweepStale(TestTempData.Root, "E2E_RavenData_*");
        TestTempData.SweepOrphans(TestTempData.Root, "E2E_RavenData_");

        var repoRoot = FindRepoRoot();

        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("--project");
        psi.ArgumentList.Add(Path.Combine(repoRoot, "src", "Codex.Web", "Codex.Web.csproj"));
        psi.ArgumentList.Add("--no-launch-profile");
        // The build this suite was compiled with, as it is. Left to itself, "run" compiles Debug again (CI builds Release), or anything a
        // commit made mid-run changed, inside the start-up wait below: on a slow runner the first test then failed.
        psi.ArgumentList.Add("--no-build");
        psi.ArgumentList.Add("--configuration");
        psi.ArgumentList.Add(typeof(AppFixture).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration);
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        // Port 0: the app takes a free port and says which. A port picked here can be taken before the app binds it, by the RavenDB of another test or of the app
        // itself, and that server then answers in the app's place (main's run 51905404833: every test of a class failed on its 400).
        psi.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        // A folder inside the owned one, so its Keys and RavenServer siblings are swept with it.
        psi.Environment["Codex__DataDirectory"] = Path.Combine(_dataDir, "RavenData");
        // The suite's own set of goblins/hidden-NPC/PCs is seeded through these endpoints (see
        // TestSeeding.cs) rather than a second process writing straight to RavenDB - see the type
        // doc comment above for why.
        psi.Environment["Codex__EnableTestSeedEndpoint"] = "true";
        // The settings page's model picker asks OpenRouter for its models; here that is a fake, so no test needs the internet.
        psi.Environment["Codex__OpenRouterModelsUrl"] = OpenRouter.Url;
        // On a CI runner Chromium cannot start its own sandbox (see BookPdfTests.NoSandbox), and the book's PDF route prints with it.
        if (BookPdfTests.NoSandbox == true) psi.Environment["Codex__Book__Pdf__NoSandbox"] = "true";

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var listening = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (_output) _output.AppendLine(e.Data);
            const string says = "Now listening on: ";
            if (e.Data.IndexOf(says, StringComparison.Ordinal) is var at and >= 0) listening.TrySetResult(e.Data[(at + says.Length)..].Trim());
        };
        _process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_output) _output.AppendLine(e.Data); };
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        await WaitUntilReadyAsync(listening.Task);
        // A server with no accounts opens on the first-time setup; the suites test a server that has been set up (the seed also
        // makes it permissive: anyone signs up and creates campaigns, as before approval and roles).
        (await SeedUserAsync("e2e-admin", "e2e_admin", "E2e-Admin-" + Guid.NewGuid().ToString("N")[..8], "Player", "GameMaster", "ServerAdmin")).EnsureSuccessStatusCode();

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(LaunchOptions());
        // Each E2E class boots its own app and browser, and they run beside the rest of the suite. On a CI runner that load
        // has made a page that draws in under a second locally miss the 5 s default (the book's page after a language switch).
        // A passing wait returns as soon as it holds, so only a failing one takes longer.
        Assertions.SetDefaultExpectTimeout(ExpectTimeoutMs);
    }

    /// <summary>The default wait of an <c>Expect(...)</c> in the E2E tests, in place of Playwright's 5 s.</summary>
    public const float ExpectTimeoutMs = 15_000;

    /// <summary>Headless Chromium, for every test that launches a browser of its own too.</summary>
    public static BrowserTypeLaunchOptions LaunchOptions()
    {
        var options = new BrowserTypeLaunchOptions { Headless = true };

        // This sandbox has Chromium pre-cached outside Playwright's normal revision-managed
        // browsers folder; point at it directly rather than triggering (or requiring) a
        // `playwright install` download. CI installs browsers the normal way (see ci.yml), so
        // there ExecutablePath is left unset and the default resolution applies.
        const string sandboxChromium = "/opt/pw-browsers/chromium";
        if (File.Exists(sandboxChromium))
        {
            options.ExecutablePath = sandboxChromium;
        }

        return options;
    }

    /// <summary>Seeds a user directly through the app's own repository - same password-hashing
    /// path <c>Register.razor</c> uses, so the real <c>/login</c> form works against it.</summary>
    public Task<HttpResponseMessage> SeedUserAsync(string id, string username, string password, params string[] roles) =>
        Http.PostAsJsonAsync("/test/seed/users", new[]
        {
            new Codex.Web.TestSeedUser { Id = id, Username = username, Password = password, Roles = roles.ToList() }
        });

    public Task SeedActorsAsync(IEnumerable<Codex.Web.TestSeedActor> actors) =>
        Http.PostAsJsonAsync("/test/seed/actors", actors.ToList());

    /// <summary>Waits for the app to name the address it listens on, which it does once it is started and takes requests.</summary>
    private async Task WaitUntilReadyAsync(Task<string> listening)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (!listening.IsCompleted)
        {
            if (_process!.HasExited) throw new InvalidOperationException($"Codex.Web exited early (code {_process.ExitCode}) before becoming ready:\n{Output()}");
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Codex.Web never said it was listening.\nProcess output:\n{Output()}");
            await Task.WhenAny(listening, Task.Delay(500));
        }

        BaseUrl = await listening;
        Http.BaseAddress = new Uri(BaseUrl);
    }

    private string Output()
    {
        lock (_output) return _output.ToString();
    }

    /// <summary>Walks up from the test assembly's output directory to find the checkout root
    /// (marked by the .sln) - robust to Debug/Release and whatever TFM segment names, unlike
    /// hardcoding a fixed number of "..".</summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.GetFiles("TTRPG.Codex.sln").Any())
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not locate the repository root (TTRPG.Codex.sln) above " + AppContext.BaseDirectory);
    }

    /// <summary>Where the app's console output is written on dispose, for post-mortems of a failed scenario.</summary>
    /// <summary>What the app process has written so far, for a failing test to show alongside what the browser saw.</summary>
    public string ServerOutput
    {
        get
        {
            lock (_output) return _output.Length <= 6000 ? _output.ToString() : "…" + _output.ToString(_output.Length - 6000, 6000);
        }
    }

    public string LogPath { get; } = Path.Combine(Path.GetTempPath(), $"codex-e2e-{Environment.ProcessId}-{Guid.NewGuid():N}.log");

    public async Task DisposeAsync()
    {
        try
        {
            lock (_output) File.WriteAllText(LogPath, _output.ToString());
            Console.WriteLine($"Codex.Web output written to {LogPath}");
        }
        catch
        {
            // Best-effort diagnostics only.
        }

        if (Browser != null)
        {
            await Browser.CloseAsync();
        }

        foreach (var engine in _engines.Values)
        {
            // An engine that stopped answering doesn't answer this either; disposing Playwright below ends its process.
            try { await engine.CloseAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
            catch (TimeoutException) { }
        }

        await OpenRouter.DisposeAsync();

        _playwright?.Dispose();
        Http.Dispose();

        if (_process is { HasExited: false })
        {
            try
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync();
            }
            catch
            {
                // Best-effort - the process is going away with the test host regardless.
            }
        }

        _process?.Dispose();

        // The app has exited, so its embedded RavenDB has released the files.
        TestTempData.DeleteDirectory(_dataDir);
    }
}
