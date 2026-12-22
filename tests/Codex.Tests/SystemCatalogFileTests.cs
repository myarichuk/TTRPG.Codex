using System.Security.Cryptography;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>The line a packed system gets in a release's systems.json, and reading the file back.</summary>
public sealed class SystemCatalogFileTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "codex-catalog-" + Guid.NewGuid().ToString("N")[..8]);

    public SystemCatalogFileTests() => Directory.CreateDirectory(_scratch);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void APackedSystem_GetsAnEntryWithItsFileSizeAndHash()
    {
        var folder = Path.Combine(_scratch, "street");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "system.yaml"),
            "id: street\nname: Street rules\nversion: 2.1.0\ncompatibility: Street compatible\ndescription: >-\n  Fast and dirty.\nlicense:\n  name: CC-BY-4.0\nentityTypes:\n  - { type: calling, label: Calling, folder: callings }\n");
        var archive = Path.Combine(_scratch, ".street.zip");
        using (var output = File.Create(archive)) Assert.Empty(SystemArchive.Write(folder, output));

        var definition = SystemDefinitionLoader.Load(Path.Combine(folder, "system.yaml"));
        var entry = SystemCatalogFile.EntryFor(definition, archive, scripts: false);

        Assert.Equal(("street", "Street rules", "2.1.0", "Fast and dirty.", "CC-BY-4.0", "Street compatible", false), (entry.Id, entry.Name, entry.Version, entry.Description, entry.License, entry.Compatibility, entry.Scripts));
        Assert.Equal("system-street-2.1.0.zip", entry.File);
        Assert.Equal(new FileInfo(archive).Length, entry.Size);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archive))).ToLowerInvariant(), entry.Sha256);
    }

    [Fact]
    public void TheCatalogEntryCommand_CarriesTheLicenceTheLanguagesAndTheEntryCounts()
    {
        var folder = Path.Combine(_scratch, "street");
        Directory.CreateDirectory(Path.Combine(folder, "packs", "core", "callings"));
        File.WriteAllText(Path.Combine(folder, "system.yaml"),
            "id: street\nname: Street rules\nversion: 2.1.0\nlicense:\n  name: CC-BY-4.0\n  url: https://example.org/legal\n  attribution: Written by someone.\nentityTypes:\n  - { type: calling, label: Calling, folder: callings }\n");
        File.WriteAllText(Path.Combine(folder, "system.ru.yaml"), "name: Улица\n");
        File.WriteAllText(Path.Combine(folder, "packs", "core", "manifest.yaml"), "id: core\nname: Core\nversion: 1.0.0\nsystemId: street\n");
        foreach (var id in new[] { "cook", "driver" })
        {
            File.WriteAllText(Path.Combine(folder, "packs", "core", "callings", id + ".yaml"), $"id: {id}\nname: {id}\n");
        }

        var line = Path.Combine(_scratch, "street.json");
        var (exit, output) = RunCheck(folder, "--pack", Path.Combine(_scratch, "street.zip"), "--catalog-entry", line);

        Assert.True(exit == 0, output);
        var entry = System.Text.Json.JsonSerializer.Deserialize<SystemCatalogEntry>(File.ReadAllText(line), SystemCatalogFile.Json)!;
        Assert.Equal(("https://example.org/legal", "Written by someone."), (entry.LicenseUrl, entry.Attribution));
        Assert.Equal(new[] { "en", "ru" }, entry.Languages);
        Assert.Equal(new Dictionary<string, int> { ["calling"] = 2 }, entry.Contents);
    }

    [Fact]
    public void TheCatalog_RoundTrips_AndNoSystemsIsAnEmptyList()
    {
        var entry = new SystemCatalogEntry("a", "A", "1.0.0", null, null, null, true, "system-a-1.0.0.zip", 10, new string('a', 64));

        var read = SystemCatalogFile.TryRead(SystemCatalogFile.Write(new[] { entry }));

        Assert.Equal(1, read!.Format);
        Assert.Equal(entry, Assert.Single(read.Systems));
        Assert.Empty(SystemCatalogFile.TryRead(SystemCatalogFile.Write(Array.Empty<SystemCatalogEntry>()))!.Systems);
    }

    [Theory]
    [InlineData("system-street-1.0.0.zip", true)]
    [InlineData("system-my_rules-1.0.0-beta.1+b2.zip", true)]
    [InlineData("../system-street-1.0.0.zip", false)]
    [InlineData("sub/system-street-1.0.0.zip", false)]
    [InlineData("system-Street-1.0.0.zip", false)]
    [InlineData("notes.zip", false)]
    public void TheArchiveNameRule_AllowsWhatAnIdAllows_AndNoSlash(string file, bool allowed) => Assert.Equal(allowed, SystemCatalogFile.IsArchiveName(file));

    private static (int Exit, string Output) RunCheck(params string[] args)
    {
        // The tool's own output folder, not the copy beside the tests: that copy lacks the assemblies the tests take from the web framework instead
        // (Microsoft.Extensions.Logging.Abstractions), and the tool run on its own does not have that framework.
        var beside = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var dll = Path.Combine(TestPaths.RepoRoot, "tools", "Codex.SystemCheck", "bin", beside.Parent!.Name, beside.Name, "Codex.SystemCheck.dll");
        var info = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(dll);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    [Fact]
    public void TheCatalogCommand_WithNoEntries_WritesAnEmptyList_AndMergesEntriesInIdOrder()
    {
        var empty = Path.Combine(_scratch, "empty.json");
        var (exit, output) = RunCheck("--catalog", empty);
        Assert.True(exit == 0, output);
        Assert.Empty(SystemCatalogFile.TryRead(File.ReadAllText(empty))!.Systems);

        string Entry(string id) => System.Text.Json.JsonSerializer.Serialize(
            new SystemCatalogEntry(id, id, "1.0.0", null, null, null, false, $"system-{id}-1.0.0.zip", 1, new string('a', 64)), SystemCatalogFile.Json);
        var b = Path.Combine(_scratch, "b.json");
        var a = Path.Combine(_scratch, "a.json");
        File.WriteAllText(b, Entry("beta"));
        File.WriteAllText(a, Entry("alpha"));
        var merged = Path.Combine(_scratch, "merged.json");

        (exit, output) = RunCheck("--catalog", merged, b, a);

        Assert.True(exit == 0, output);
        Assert.Equal(new[] { "alpha", "beta" }, SystemCatalogFile.TryRead(File.ReadAllText(merged))!.Systems.Select(s => s.Id));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":2,\"systems\":[]}")]
    [InlineData("{\"systems\":[]}")]
    [InlineData("[]")]
    public void ACatalogThisBuildCannotRead_IsNull(string json) => Assert.Null(SystemCatalogFile.TryRead(json));
}
