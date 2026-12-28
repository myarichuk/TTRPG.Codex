using System.Text.RegularExpressions;
using Codex.Persistence;
using Codex.Rules.Systems;

namespace Codex.Web.Services;

/// <summary>What there is to say about updates. Each part is empty when there is nothing, or its notice was closed.</summary>
/// <param name="NewVersion">A later release of the app than this one.</param>
/// <param name="FailedAt">When the server last tried to ask for one and gave up.</param>
public sealed record UpdateNews(string? NewVersion, DateTime? FailedAt);

/// <summary>
/// Knows when the app or an installed game system is behind. It only ever tells: nothing is downloaded or installed by itself.
/// <list type="bullet">
/// <item><b>The app.</b> Once a day it asks GitHub which release is the latest (<see cref="LatestUrl"/>: only the address it redirects to is
/// read). The request carries the app's name and version, and nothing about the server, its users or its campaigns. After
/// <see cref="GiveUpAfter"/> days with no answer it stops asking and says so once, for servers with no internet. The admin turns it off on the admin
/// page, or <c>Codex:Updates:Check</c> does. A build that is not a release never asks unless told to.</item>
/// <item><b>Systems.</b> The app's own list of systems (<see cref="SystemCatalog"/>, which a release carries with it) against the installed copies
/// (<see cref="SystemInstaller.StateOf"/>), so this needs no internet.</item>
/// </list>
/// </summary>
public sealed partial class UpdateService(IHttpClientFactory http, SystemCatalog catalog, SystemInstaller installer, IServerSettingsStore settings,
    IConfiguration configuration, ILogger<UpdateService> logger, TimeProvider? clock = null) : BackgroundService
{
    public const string CheckKey = "Codex:Updates:Check";

    /// <summary>Set by the launcher of a copy from the Microsoft Store: the Store updates the app, so this never looks for a newer one. Game
    /// systems are still updated here.</summary>
    public const string StoreKey = "Codex:StoreCopy";
    public const string LatestUrl = "https://github.com/myarichuk/TTRPG.Codex/releases/latest";
    public const int GiveUpAfter = 3;

    /// <summary>A line on standard output that tells the launcher of a newer release (its <c>ServerController</c> reads the same words).</summary>
    public const string LauncherPrefix = "CODEX_UPDATE: ";

    private static readonly TimeSpan Every = TimeSpan.FromDays(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>The end of the address the latest release is at: <c>/releases/tag/v2.9.0</c>.</summary>
    [GeneratedRegex(@"/releases/tag/v([0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseRule();

    public string AppVersion => catalog.AppVersion;

    /// <summary>Whether the server asks: the admin's choice when there is one, else the configuration, else only a released build.</summary>
    public static bool ChecksOn(IConfiguration configuration, ServerSettingsDocument settings) =>
        !IsStoreCopy(configuration) && (settings.CheckForUpdates ?? configuration.GetValue(CheckKey, SystemCatalog.IsReleaseBuild()));

    public static bool IsStoreCopy(IConfiguration configuration) => configuration.GetValue<bool>(StoreKey);

    public bool StoreCopy => IsStoreCopy(configuration);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), _clock, stoppingToken); // starting comes first
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await CheckIfDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Looking for a new version failed.");
                }

                await Task.Delay(TimeSpan.FromHours(1), _clock, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Asks if a day has passed, the server is set up, checks are on, and it has not given up.</summary>
    public async Task CheckIfDueAsync(CancellationToken ct = default)
    {
        var current = await settings.GetAsync();
        if (!current.SetupDone || !ChecksOn(configuration, current)) return;
        var state = current.Updates;
        if (state.Failures < GiveUpAfter && !(_clock.GetUtcNow().UtcDateTime - state.AskedAt < Every)) await CheckNowAsync(ct);
        else Tell(current);
    }

    /// <summary>Asks now, whatever happened before. Returns whether there was an answer.</summary>
    public async Task<bool> CheckNowAsync(CancellationToken ct = default)
    {
        var latest = await AskAsync(ct);
        var now = _clock.GetUtcNow().UtcDateTime;
        Tell(await settings.UpdateAsync(s =>
        {
            s.Updates.AskedAt = now;
            s.Updates.Failures = latest != null ? 0 : s.Updates.Failures + 1;
            s.Updates.FailureClosed = false;
            s.Updates.Latest = latest ?? s.Updates.Latest;
        }));
        return latest != null;
    }

    private async Task<string?> AskAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
            request.Headers.UserAgent.ParseAdd(catalog.UserAgent);
            // This client does not follow redirects, and where this one goes is the whole answer.
            using var response = await http.CreateClient(SystemCatalog.ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var match = ReleaseRule().Match(response.Headers.Location?.ToString() ?? "");
            if (match.Success) return match.Groups[1].Value;
            logger.LogInformation("The latest release could not be read: {Status}", response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or FormatException)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogInformation("The latest release could not be read: {Reason}", ex.Message);
        }

        return null;
    }

    /// <summary>What to tell the admin about the app itself.</summary>
    public async Task<UpdateNews> NewsAsync() => News(await settings.GetAsync());

    private UpdateNews News(ServerSettingsDocument current)
    {
        var state = current.Updates;
        if (!ChecksOn(configuration, current)) return new UpdateNews(null, null);
        return new UpdateNews(
            state.Latest is { } latest && latest != state.ClosedVersion && Versions.IsNewer(latest, AppVersion) ? latest : null,
            state.Failures >= GiveUpAfter && !state.FailureClosed ? state.AskedAt : null);
    }

    private string? _told;

    private void Tell(ServerSettingsDocument current)
    {
        if (!configuration.GetValue<bool>("Codex:StopOnStdinClose") || News(current).NewVersion is not { } version || version == _told) return;
        _told = version;
        Console.Out.WriteLine(LauncherPrefix + version);
    }

    public Task CloseVersionAsync(string version) => settings.UpdateAsync(s => s.Updates.ClosedVersion = version);

    public Task CloseFailureAsync() => settings.UpdateAsync(s => s.Updates.FailureClosed = true);

    /// <summary>The installed systems this release has another copy of, except those whose notice was closed.</summary>
    public async Task<IReadOnlyList<SystemCatalogEntry>> SystemsAsync()
    {
        var closed = (await settings.GetAsync()).Updates.ClosedSystems;
        return (await catalog.ListAsync())?.Systems.Where(e => installer.StateOf(e) == CatalogState.Update && closed.GetValueOrDefault(e.Id) != Mark(e)).ToList() ?? [];
    }

    public Task CloseSystemsAsync(IEnumerable<SystemCatalogEntry> entries) => settings.UpdateAsync(s =>
    {
        foreach (var entry in entries) s.Updates.ClosedSystems[entry.Id] = Mark(entry);
    });

    /// <summary>After somebody installed a system from a file: when that is not the copy this release has, it was their choice, and the campaigns
    /// page does not ask them to undo it.</summary>
    public async Task KeepChosenAsync(string systemId)
    {
        var offered = (await SystemsAsync()).Where(e => e.Id == systemId).ToList();
        if (offered.Count > 0) await CloseSystemsAsync(offered);
    }

    private static string Mark(SystemCatalogEntry entry) => entry.ContentHash ?? entry.Version;
}
