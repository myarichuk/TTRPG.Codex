using System.IO.Compression;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Test classes that count what the whole process allocates (the code they measure is async, so no one thread's count will do). They run
/// with no other test beside them, whose allocations would be counted as theirs.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MeasuresAllocations
{
    public const string Name = "Measures allocations";
}

/// <summary>
/// A pack may be an archive, and every start reads each one under the content roots. A few kilobytes of deflated zeros stand for gigabytes, so what is
/// read of an archive is limited as an uploaded system's is; and an uploaded system may not carry one at all, because the install check looks only into folders.
/// </summary>
[Collection(MeasuresAllocations.Name)]
public sealed class ContentPackArchiveLimitsTests : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("codex-pack-limits-").FullName;

    public void Dispose() => Directory.Delete(_scratch, recursive: true);

    private const string Manifest = "id: bomb\nname: Bomb\nversion: 1.0.0\nsystemId: t\n";

    private string Zip(Action<ZipArchive> fill, string file = "bomb.zip")
    {
        var path = Path.Combine(_scratch, file);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        fill(archive);
        return path;
    }

    private static void Text(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    private static void Zeros(ZipArchive archive, string name, long bytes)
    {
        using var stream = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
        var block = new byte[1024 * 1024];
        for (long written = 0; written < bytes; written += block.Length) stream.Write(block, 0, (int)Math.Min(block.Length, bytes - written));
    }

    [Theory]
    [InlineData("packs/inner.zip")]
    [InlineData("packs/inner.CDX")]
    [InlineData("inner.cdx")]
    [InlineData("inner.zip.")]
    public async Task AnUploadedSystemWithAPackArchive_IsRefused_SayingAPackIsAFolder(string entry)
    {
        var path = Zip(z =>
        {
            Text(z, "system.yaml", "id: street\nname: Street\nversion: 1.0.0\n");
            Text(z, entry, "x");
        });

        using var stream = File.OpenRead(path);
        var check = await SystemArchive.CheckAsync(stream, Path.Combine(_scratch, "staging"), scriptsAllowed: true);

        Assert.False(check.CanInstall);
        Assert.Contains(check.Errors, e => e.Contains("a pack inside a system is a folder, not an archive"));
    }

    [Fact]
    public async Task WritingASystemsArchive_RefusesWhatTheInstallWould()
    {
        var folder = Path.Combine(_scratch, "street");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "system.yaml"), "id: street\nname: Street\nversion: 1.0.0\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "inner.cdx"), "x");

        Assert.Contains("inner.cdx", Assert.Single(SystemArchive.Write(folder, new MemoryStream())));
    }

    [Fact]
    public async Task AnEntryThatUnpacksTooBig_RefusesThePack_WithoutUnpackingItWhole()
    {
        var size = 20 * SystemArchive.MaxEntryBytes;
        var path = Zip(z =>
        {
            Text(z, "manifest.yaml", Manifest);
            Text(z, "charms/a.yaml", "- { id: a, name: A }\n");
            Zeros(z, "charms/b.yaml", size);
        });
        Assert.True(new FileInfo(path).Length < size / 50, "The file itself is small.");
        var registry = new ContentRegistry();
        var before = GC.GetTotalAllocatedBytes();

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => new YamlContentPackLoader(registry).LoadPackAsync(path));

        Assert.Contains("charms/b.yaml", refused.Message);
        Assert.Contains("16 MB", refused.Message);
        // Read whole, it would have been a string of two bytes a character.
        Assert.True(GC.GetTotalAllocatedBytes() - before < 2 * size, "It did not stop at the limit.");
        Assert.Empty(registry.GetPacks());
        Assert.Null(registry.GetEntry("t", "charms", "a"));
    }

    [Fact]
    public async Task EntriesThatUnpackTooBigTogether_RefuseThePack()
    {
        var each = SystemArchive.MaxEntryBytes - 1;
        var path = Zip(z =>
        {
            Text(z, "manifest.yaml", Manifest);
            for (var i = 0; i <= SystemArchive.MaxBytes / each; i++) Zeros(z, $"charms/{i}.yaml", each);
        });

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => new YamlContentPackLoader(new ContentRegistry()).LoadPackAsync(path));

        Assert.Contains("64 MB", refused.Message);
    }

    [Theory]
    [InlineData("manifest.yaml")]
    [InlineData("manifest.json")]
    public async Task AManifestThatUnpacksTooBig_RefusesThePack(string manifest)
    {
        var path = Zip(z => Zeros(z, manifest, 4 * SystemArchive.MaxEntryBytes));

        var refused = await Assert.ThrowsAsync<InvalidDataException>(() => new YamlContentPackLoader(new ContentRegistry()).ReadManifestAsync(path));

        Assert.Contains("16 MB", refused.Message);
    }

    [Fact]
    public async Task ARefusedPackArchive_IsALoadProblem_AndTheRestLoads()
    {
        var root = Directory.CreateDirectory(Path.Combine(_scratch, "root")).FullName;
        File.Move(Zip(z =>
        {
            Text(z, "manifest.yaml", Manifest);
            Zeros(z, "charms/b.yaml", 2 * SystemArchive.MaxEntryBytes);
        }), Path.Combine(root, "bomb.zip"));
        File.Move(Zip(z =>
        {
            Text(z, "manifest.yaml", Manifest.Replace("bomb", "good", StringComparison.Ordinal));
            Text(z, "charms/a.yaml", "- { id: a, name: A }\n");
        }, "good.zip"), Path.Combine(root, "good.zip"));
        var registry = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(registry));

        await loader.LoadContentPacksAsync(root, new HashSet<string> { "t" });

        Assert.Contains(loader.LoadProblems, p => p.Source == LoadProblemSource.Pack && p.Subject == "bomb" && p.Message.Contains("16 MB"));
        Assert.NotNull(registry.GetEntry("t", "charms", "a"));
    }
}
