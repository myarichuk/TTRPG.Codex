using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Codex.Launcher;

/// <summary>
/// Downloads a release's installer and runs it, for the copies an installer made: the Windows setup program and the macOS package. A portable
/// copy, Linux and a copy from the Microsoft Store have no package here (<see cref="PackageFor"/> is null) and keep the link to the download page.
/// <para>The checksum comes from the same release as the installer, over https. It catches a broken or incomplete download; it is not a signature.</para>
/// </summary>
internal sealed class AppUpdate(string dataHome, HttpMessageHandler? handler = null)
{
    private const string MacFolder = "/Applications/TTRPG.Codex";
    private const string Releases = "https://github.com/myarichuk/TTRPG.Codex/releases/download/";

    private string Folder => Path.Combine(dataHome, "updates");
    private string LogFile => Path.Combine(dataHome, "logs", "update.log");

    /// <summary>The file of a release that updates the copy in <paramref name="serverDir"/>, or null when this copy can't update itself.</summary>
    public static string? PackageFor(string version, string serverDir) =>
        PackageFor(version, serverDir, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.ProcessArchitecture, LauncherPaths.FromStore);

    internal static string? PackageFor(string version, string serverDir, bool windows, bool mac, Architecture architecture, bool fromStore) =>
        fromStore ? null
        // Only the setup program leaves its uninstaller beside the app; an unpacked zip has none.
        : windows && architecture == Architecture.X64 && File.Exists(Path.Combine(serverDir, "unins000.exe")) ? $"TTRPG.Codex-{version}-win-x64-setup.exe"
        : mac && architecture == Architecture.Arm64 && serverDir == MacFolder ? $"TTRPG.Codex-{version}-osx-arm64.pkg"
        : null;

    /// <summary>Downloads a file of the release and checks it against the release's SHA256SUMS.txt. Returns where it is.</summary>
    /// <param name="progress">Percent done, each number once.</param>
    /// <exception cref="InvalidDataException">The file is not the one the release lists.</exception>
    public async Task<string> DownloadAsync(string version, string package, Action<int> progress, CancellationToken ct)
    {
        CleanUp();
        Directory.CreateDirectory(Folder);
        // No time limit of its own: the installer is about 200 MB, and whoever waits can cancel.
        using var http = new HttpClient(handler ?? new HttpClientHandler(), disposeHandler: handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        var release = $"{Releases}v{version}/";
        var sums = await http.GetStringAsync(release + "SHA256SUMS.txt", ct);
        var expected = sums.Split('\n').Select(l => l.Trim().Split("  ", 2)).FirstOrDefault(l => l.Length == 2 && l[1] == package)?[0]
            ?? throw new InvalidDataException($"{package} is not in the release's list of checksums");

        var path = Path.Combine(Folder, package);
        using var response = await http.GetAsync(release + package, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var size = response.Content.Headers.ContentLength;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await response.Content.ReadAsStreamAsync(ct))
        await using (var to = File.Create(path))
        {
            var buffer = new byte[128 * 1024];
            var (done, told) = (0L, -1);
            while (await from.ReadAsync(buffer, ct) is > 0 and var read)
            {
                hash.AppendData(buffer, 0, read);
                await to.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (size is > 0 && (int)(done * 100 / size) is var percent && percent != told) progress(told = percent);
            }
        }

        if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException($"{package} does not match its checksum");
        }

        return path;
    }

    /// <summary>Starts the installer. The launcher has to quit right after: the installer replaces its files, and starts the new one.</summary>
    /// <param name="prompt">What macOS says when it asks for the password.</param>
    public void Install(string package, string prompt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
        using var started = Process.Start(OperatingSystem.IsWindows() ? WindowsInstall(package) : MacInstall(package, prompt));
    }

    private ProcessStartInfo WindowsInstall(string package)
    {
        // It installs where and for whom it was installed before, and shows only its progress. RESTARTAPP is ours (TTRPG.Codex.iss).
        var info = new ProcessStartInfo(package) { UseShellExecute = false };
        foreach (var argument in new[] { "/SILENT", "/NORESTART", "/FORCECLOSEAPPLICATIONS", "/RESTARTAPP=1", "/LOG=" + LogFile }) info.ArgumentList.Add(argument);
        return info;
    }

    // The package's own first step ends every process with /Applications/TTRPG.Codex/ in its command line, so that path must not be an argument.
    // The app is opened again whatever happened: after a refused password the old one is still there.
    internal const string MacScript = """
        #!/bin/sh
        # install.sh <package> <launcher's process number> <prompt> <log file>
        exec > "$4" 2>&1
        while kill -0 "$2" 2>/dev/null; do sleep 0.2; done
        osascript - "$1" "$3" <<'END'
        on run argv
            do shell script "/usr/sbin/installer -pkg " & quoted form of item 1 of argv & " -target /" with prompt (item 2 of argv) with administrator privileges
        end run
        END
        open /Applications/TTRPG.Codex/TTRPG.Codex.app
        """;

    private ProcessStartInfo MacInstall(string package, string prompt)
    {
        var script = Path.Combine(Folder, "install.sh");
        File.WriteAllText(script, MacScript + "\n");
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = "/" };
        foreach (var argument in new[] { script, package, Environment.ProcessId.ToString(), prompt, LogFile }) info.ArgumentList.Add(argument);
        return info;
    }

    /// <summary>Removes what an earlier update left. An installer that is still finishing keeps its file until the next time.</summary>
    public void CleanUp()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
