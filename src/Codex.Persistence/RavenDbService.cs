using Raven.Client.Documents;
using Raven.Embedded;
using Raven.Client.Documents.Indexes;
using Raven.Client.Documents.Operations.Backups;
using Raven.Client.Documents.Operations.OngoingTasks;
using System;
using Microsoft.Extensions.Logging;
using Codex.Runtime;

namespace Codex.Persistence;

public class RavenDbService : IDisposable
{
    private readonly Lazy<IDocumentStore> _store;
    private readonly ILogger<RavenDbService>? _logger;

    public IDocumentStore Store => _store.Value;

    /// <summary>Behind <see cref="IRegionRepository.PlacesChanged"/>: every stored region and map raises it from the one hook below, whoever saves
    /// it. A delete has no such hook in the client, so the repositories raise it themselves.</summary>
    internal Codex.Localization.ReaderEvent<Action<string>> PlacesChanged { get; } = new();

    internal void RaisePlacesChanged(string campaignId) => PlacesChanged.Raise(handler => handler(campaignId));

    /// <summary>Behind <see cref="IActorRepository.RequestsChanged"/>.</summary>
    internal Codex.Localization.ReaderEvent<Action<string>> RequestsChanged { get; } = new();

    /// <summary>The accounts being made right now, by id, and since when (<see cref="RavenUserRepository"/>): what they claimed is taken, though their account
    /// is not stored yet. Lost with the process, as they are.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> SigningUp { get; } = new(StringComparer.Ordinal);

    public RavenDbService(string dataDirectory, string databaseName = "Campaigns", bool runInMemory = false, ILogger<RavenDbService>? logger = null)
    {
        _logger = logger;
        _store = new Lazy<IDocumentStore>(() =>
        {
            var options = new ServerOptions
            {
                DataDirectory = dataDirectory,
                ServerUrl = "http://127.0.0.1:0",
                FrameworkVersion = null,
                DotNetPath = ResolveDotNetHost()
            };
            options.CommandLineArgs.Add("--Setup.Mode=None");
            // Raven would ask api.ravendb.net for a newer build twice a day. Nobody here could install one, and the privacy policy says we don't call home.
            options.CommandLineArgs.Add("--Updates.BackgroundChecks.Disable=true");
            if (!runInMemory)
            {
                // Raven resolves these against the folder holding Raven.Server.dll, which for an installed
                // app is read-only (/Applications, Program Files). Keep everything it writes beside the data.
                var serverFiles = Path.Combine(Path.GetFullPath(dataDirectory), "..", "RavenServer");
                options.LogsPath = Path.GetFullPath(Path.Combine(serverFiles, "Logs"));
                var packages = Path.GetFullPath(Path.Combine(serverFiles, "Packages", "NuGet"));
                // Raven joins these into one command line without quoting, and the installed data folder
                // can contain spaces ("Application Support"), so quote the paths ourselves.
                options.CommandLineArgs.Add($"--Logs.NuGet.PackagesPath=\"{Path.Combine(packages, "Logging")}\"");
                options.CommandLineArgs.Add($"--Indexing.NuGetPackagesPath=\"{Path.Combine(packages, "Indexing")}\"");
            }
            if (runInMemory)
            {
                options.CommandLineArgs.Add("--RunInMemory=True");
            }

            try
            {
                EmbeddedServer.Instance.StartServer(options);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("The server was already started"))
            {
                logger?.LogDebug(ex, "RavenDB server was already started.");
            }

            // EmbeddedServer.GetDocumentStore initializes the store with these conventions; they cannot be changed afterwards.
            var databaseOptions = new DatabaseOptions(databaseName) { Conventions = RavenConventions.Create() };
            var store = EmbeddedServer.Instance.GetDocumentStore(databaseOptions);
            store.Initialize();
            store.OnAfterSaveChanges += (_, saved) =>
            {
                if (saved.Entity is RegionDocument region) RaisePlacesChanged(region.CampaignId);
                else if (saved.Entity is MapDocument map) RaisePlacesChanged(map.CampaignId);
            };

            // Create indexes
            new KnowledgeIndex().Execute(store);
            new ActorsByCampaignIndex().Execute(store);
            new NotesByTargetIndex().Execute(store);
            new SessionsByCampaignIndex().Execute(store);
            new RegionsByCampaignIndex().Execute(store);
            new MapsByRegionIndex().Execute(store);
            new FactsByCampaignIndex().Execute(store);
            new EncountersByCampaignIndex().Execute(store);
            new PreparedEncountersByCampaignIndex().Execute(store);
            new HomebrewByCampaignIndex().Execute(store);
            new WikiByCampaignIndex().Execute(store);
            new JournalByCampaignIndex().Execute(store);
            new WorldChatsByOwnerIndex().Execute(store);
            new CharacterRequestsByCampaignIndex().Execute(store);
            new StorageByCampaignIndex().Execute(store);

            return store;
        });
    }

    /// <summary>
    /// The embedded server runs as <c>dotnet Raven.Server.dll</c>, so it needs a host with the shared
    /// .NET and ASP.NET Core runtimes. A release ships one in <c>runtime/</c> and starts the app with
    /// it, so use (in order): <c>CODEX_DOTNET</c>, the host running this process, <c>DOTNET_ROOT</c>,
    /// a <c>runtime/</c> folder beside the app, and finally whatever <c>dotnet</c> is on the PATH.
    /// </summary>
    public static string ResolveDotNetHost()
    {
        var exe = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("CODEX_DOTNET"),
            Environment.ProcessPath is { } process && Path.GetFileName(process).Equals(exe, StringComparison.OrdinalIgnoreCase) ? process : null,
            Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root ? Path.Combine(root, exe) : null,
            Path.Combine(AppContext.BaseDirectory, "runtime", exe)
        };

        return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && File.Exists(c)) ?? "dotnet";
    }

    /// <summary>
    /// Checks up front that every folder the embedded server writes to (the data and its own logs and
    /// packages, see the constructor) can be created and written, and returns a plain-language problem
    /// for the first one that can't - so an install into a read-only place fails at startup with the
    /// folder named, not on the first request with a RavenDB stack trace. Null when all is well.
    /// </summary>
    public static string? CheckWritable(string dataDirectory, params string[] alsoFolders)
    {
        var data = Path.GetFullPath(dataDirectory);
        foreach (var folder in new[] { data, Path.GetFullPath(Path.Combine(data, "..", "RavenServer")) }.Concat(alsoFolders.Select(Path.GetFullPath)))
        {
            try
            {
                Directory.CreateDirectory(folder);
                var probe = Path.Combine(folder, $".write-test-{Environment.ProcessId}");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"TTRPG.Codex cannot write to '{folder}' ({ex.Message}). Choose a folder you own with the " +
                       "Codex__DataDirectory setting (or CODEX_DATA_HOME for the launcher), or fix its permissions.";
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_store.IsValueCreated)
        {
            _store.Value.Dispose();
        }
    }

    /// <summary>
    /// Registers (or updates, idempotently by task name) a daily full logical backup of this
    /// database into <paramref name="backupDirectory"/> (4.4). Logical <see cref="BackupType.Backup"/>
    /// rather than a snapshot so the file restores across RavenDB versions. Returns the server's
    /// backup task id. Safe to call on every startup - a second call updates the same task.
    /// </summary>
    public async Task<long> EnsureScheduledBackupAsync(string backupDirectory)
    {
        // RavenDB does not enforce licence limits for its first minutes after starting, so asking straight away can be accepted
        // on a licence that refuses it later. Read the licence first so the answer does not depend on when the server started.
        if (await LicenceAllowsPeriodicBackupAsync() == false)
        {
            throw new BackupNotLicensedException();
        }

        var fullPath = Path.GetFullPath(backupDirectory);
        Directory.CreateDirectory(fullPath);

        var existing = await Store.Maintenance.SendAsync(new GetOngoingTaskInfoOperation("codex-daily", OngoingTaskType.Backup));

        var config = new PeriodicBackupConfiguration
        {
            TaskId = existing?.TaskId ?? 0,
            Name = "codex-daily",
            BackupType = BackupType.Backup,
            FullBackupFrequency = "0 3 * * *",
            LocalSettings = new LocalSettings { FolderPath = fullPath }
        };
        var result = await Store.Maintenance.SendAsync(new UpdatePeriodicBackupOperation(config));
        _logger?.LogInformation("Scheduled daily RavenDB backup to {BackupDirectory} (task {TaskId}).", fullPath, result.TaskId);
        return result.TaskId;
    }

    /// <summary>Whether the server's licence includes periodic backups, from its licence status; null when the status
    /// can't be read or doesn't say, so the backup request itself decides.</summary>
    public async Task<bool?> LicenceAllowsPeriodicBackupAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var stream = await http.GetStreamAsync(Store.Urls[0].TrimEnd('/') + "/license/status");
            using var json = await System.Text.Json.JsonDocument.ParseAsync(stream);
            return json.RootElement.TryGetProperty("HasPeriodicBackup", out var flag)
                   && flag.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False
                ? flag.GetBoolean()
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger?.LogDebug(ex, "Could not read the RavenDB licence status.");
            return null;
        }
    }

    /// <summary>
    /// Triggers a full backup on <paramref name="taskId"/> now and waits (up to
    /// <paramref name="timeout"/>) for a backup file to land in <paramref name="backupDirectory"/>.
    /// Used by the startup smoke check and the backup test - not by the daily schedule itself.
    /// </summary>
    public async Task BackupNowAsync(long taskId, string backupDirectory, TimeSpan timeout)
    {
        await Store.Maintenance.SendAsync(new StartBackupOperation(true, taskId));

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (Directory.Exists(backupDirectory)
                && Directory.EnumerateFiles(backupDirectory, "*", SearchOption.AllDirectories).Any())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No backup file appeared in {backupDirectory} within {timeout}.");
    }
}

/// <summary>The server's licence does not include periodic backups, so none was scheduled.</summary>
public sealed class BackupNotLicensedException() : Exception("The RavenDB licence does not include periodic backups.");
