using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using NSubstitute;
using Xunit.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The YAML of a system or a pack is anyone's. One nested deep enough overflowed the stack of whatever read it (which ends the server), and a few
/// hundred bytes of aliases to aliases took gigabytes. Both are now refused as a malformed file is: a problem with the file's name, and the rest loads.
/// </summary>
[Collection(MeasuresAllocations.Name)]
public sealed class YamlLimitsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("codex-yaml-limits-").FullName;

    public void Dispose() => Directory.Delete(_scratch, recursive: true);

    private static string Deep(int levels) => new string('[', levels) + new string(']', levels);

    /// <summary>Seven levels of ten aliases each, 10^7 nodes, as properties of an entry.</summary>
    private static string AliasBomb(string indent, int levels = 7)
    {
        var text = new StringBuilder($"{indent}l0: &l0 [x]\n");
        for (var i = 1; i <= levels; i++) text.Append($"{indent}l{i}: &l{i} [{string.Join(",", Enumerable.Repeat("*l" + (i - 1), 10))}]\n");
        return text.ToString();
    }

    /// <summary>Never deeper than three as written, and each line one level deeper than the last with its alias written out.</summary>
    private static string AliasLadder(string indent, int levels)
    {
        var text = new StringBuilder($"{indent}l0: &l0 [x]\n");
        for (var i = 1; i <= levels; i++) text.Append($"{indent}l{i}: &l{i} [*l{i - 1}]\n");
        return text.ToString();
    }

    private const string SystemHead = "id: t\nname: T\nversion: 1.0.0\n";
    private const string Good = "- { id: good, name: Good }\n";

    private string Pack(string folder, string yaml, string manifest = "id: p\nsystemId: t\nname: P\nversion: 1\n")
    {
        var pack = Path.Combine(_scratch, "pack");
        Directory.CreateDirectory(Path.Combine(pack, folder));
        File.WriteAllText(Path.Combine(pack, "manifest.yaml"), manifest);
        File.WriteAllText(Path.Combine(pack, folder, "bad.yaml"), yaml);
        File.WriteAllText(Path.Combine(pack, folder, "good.yaml"), Good);
        return pack;
    }

    private static async Task<(ContentRegistry Registry, IReadOnlyList<string> Problems)> LoadAsync(string pack)
    {
        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(pack);
        return (registry, loader.TakeProblems());
    }

    private static string Entry(string properties) => "- id: bad\n  name: Bad\n  properties:\n" + properties;

    [Theory]
    [InlineData(1_000)]
    [InlineData(100_000)]
    public void ASystemNestedTooDeeply_DoesNotLoad_AndSaysWhy(int levels)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse($"{SystemHead}events:\n  x: {Deep(levels)}\n"));

        var error = Assert.Single(SystemDefinitionLoader.ErrorsOf(ex));
        Assert.Contains("nested too deeply", error);
        Assert.Contains("line 5", error);
    }

    [Fact]
    public async Task ASystemZipNestedTooDeeply_FailsItsCheck()
    {
        using var zip = Zip(("system.yaml", $"{SystemHead}events:\n  x: {Deep(1_000)}\n"));

        var check = await SystemArchive.CheckAsync(zip, Path.Combine(_scratch, "system"), scriptsAllowed: true);

        Assert.Contains("nested too deeply", Assert.Single(check.Errors));
    }

    /// <summary>A translation that cannot be read is skipped, as a malformed one is.</summary>
    [Fact]
    public void ASystemTranslationNestedTooDeeply_IsSkipped()
    {
        File.WriteAllText(Path.Combine(_scratch, "system.yaml"), SystemHead);
        File.WriteAllText(Path.Combine(_scratch, "system.ru.yaml"), $"name: T\nunknown: {Deep(20_000)}\n");

        Assert.Empty(SystemDefinitionLoader.Load(Path.Combine(_scratch, "system.yaml")).Translations);
    }

    [Theory]
    [InlineData("things")]
    [InlineData("actors")]
    [InlineData("flavor/things")]
    public async Task APackFileNestedTooDeeply_IsAProblem_AndTheOthersLoad(string folder)
    {
        var (registry, problems) = await LoadAsync(Pack(folder, Entry($"    x: {Deep(20_000)}\n")));

        var problem = Assert.Single(problems);
        Assert.Contains("bad.yaml", problem);
        Assert.Contains("nested too deeply", problem);
        if (folder == "things") Assert.NotNull(registry.GetEntry("t", "things", "good"));
    }

    [Fact]
    public async Task ATranslationPackFileNestedTooDeeply_IsAProblem()
    {
        var (_, problems) = await LoadAsync(Pack("things", Entry($"    x: {Deep(20_000)}\n"),
            "id: p-ru\nsystemId: t\nname: P\nversion: 1\nlocale: ru\ntranslationOf: p\n"));

        Assert.Contains("nested too deeply", Assert.Single(problems));
    }

    [Fact]
    public async Task AManifestNestedTooDeeply_FailsThePack()
    {
        var pack = Pack("things", Good, $"id: p\nsystemId: t\nname: P\nunknown: {Deep(20_000)}\n");

        Assert.Contains("nested too deeply", (await Assert.ThrowsAsync<YamlLimitException>(() => LoadAsync(pack))).Message);
    }

    [Fact]
    public async Task AZippedPackFileNestedTooDeeply_IsAProblem_AndTheOthersLoad()
    {
        var file = Path.Combine(_scratch, "pack.zip");
        await using (var stream = File.Create(file))
        {
            await Zip(("manifest.yaml", "id: p\nsystemId: t\nname: P\nversion: 1\n"), ("things/bad.yaml", Entry($"    x: {Deep(20_000)}\n")), ("things/good.yaml", Good)).CopyToAsync(stream);
        }

        var (registry, problems) = await LoadAsync(file);

        Assert.Contains("nested too deeply", Assert.Single(problems));
        Assert.NotNull(registry.GetEntry("t", "things", "good"));
    }

    /// <summary>"Import pack" leaves out a file it cannot read and takes the rest.</summary>
    [Fact]
    public async Task AnImportedHomebrewFileNestedTooDeeply_OrOfAliasesToAliases_IsLeftOut()
    {
        var saved = new List<string>();
        var repository = Substitute.For<IHomebrewRepository>();
        repository.TrySaveAsync(Arg.Do<HomebrewEntryDocument>(d => saved.Add(d.EntryId)), Arg.Any<CampaignAccess>()).Returns(true);
        var service = new HomebrewImportService(repository, Substitute.For<ICampaignRepository>(), Substitute.For<ICampaignAccessResolver>());
        using var zip = Zip(("manifest.yaml", "id: p\nsystemId: t\nname: P\n"), ("things/a.yaml", Entry($"    x: {Deep(20_000)}\n")),
            ("things/b.yaml", Entry(AliasBomb("    "))), ("things/good.yaml", Good));

        var result = await service.ImportPackAsync(zip, new CampaignDocument { Id = "c1", SystemId = "t" }, new CampaignAccess("c1", "u1", CampaignRole.DM));

        Assert.Null(result.Error);
        Assert.Equal(new[] { "good" }, saved);
    }

    [Fact]
    public async Task AliasesToAliases_AreRefusedQuickly_WithoutBuildingThem()
    {
        await LoadAsync(Pack("things", Good)); // the loader's own first-time cost is not what is measured
        var pack = Pack("things", Entry(AliasBomb("    ")));

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        var (registry, problems) = await LoadAsync(pack);
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Contains("aliases", Assert.Single(problems));
        Assert.NotNull(registry.GetEntry("t", "things", "good"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        // The bomb took some 850 MB.
        Assert.True(allocated < 400_000_000, $"allocated {allocated:N0} bytes");
    }

    /// <summary>However many levels, the sum never wraps round: it stops at the first alias past the limit.</summary>
    [Fact]
    public void AVeryLargeAliasBomb_IsRefused() => Assert.Throws<YamlLimitException>(() => YamlLimits.Measure(AliasBomb("", 200)));

    [Fact]
    public async Task AliasesThatEachAddALevel_CountAsNested()
    {
        var (_, problems) = await LoadAsync(Pack("things", Entry(AliasLadder("    ", 20_000))));

        Assert.Contains("nested too deeply", Assert.Single(problems));
    }

    [Fact]
    public async Task AnAliasInsideWhatItStandsFor_IsRefused()
    {
        var (_, problems) = await LoadAsync(Pack("things", Entry("    x: &x [1, *x]\n")));

        Assert.Contains("*x is inside", Assert.Single(problems));
    }

    [Fact]
    public async Task AnchorsAndAliases_StillLoad()
    {
        var (registry, problems) = await LoadAsync(Pack("things",
            Entry("    first: &rows [{ level: 1 }, { level: 2 }]\n    second: *rows\n    word: &word hello\n    again: *word\n")));

        Assert.Empty(problems);
        var entry = registry.GetEntry("t", "things", "bad")!;
        Assert.Equal(2, Assert.IsType<List<object>>(entry.Properties["second"]).Count);
        Assert.Equal("hello", entry.Properties["again"]);

        var system = SystemDefinitionLoader.Parse(SystemHead + "progressions:\n  a: &same \"level * 2\"\n  b: *same\n");
        Assert.Equal("level * 2", system.Progressions["b"]);
    }

    /// <summary>The limit is on what is inside what, not on how much there is; a file right at the limit passes.</summary>
    [Fact]
    public void TheLimits_AreWhereTheySay()
    {
        Assert.Equal(YamlLimits.MaxDepth, YamlLimits.Measure(Deep(YamlLimits.MaxDepth)).Depth);
        Assert.Throws<YamlLimitException>(() => YamlLimits.Measure(Deep(YamlLimits.MaxDepth + 1)));
        // The map, its two keys, and twice a list of two.
        Assert.Equal(new YamlLimits.Shape(Depth: 2, Nodes: 9, AliasedNodes: 3), YamlLimits.Measure("a: &a [x, y]\nb: *a\n"));
        Assert.Equal(1, YamlLimits.Measure(string.Concat(Enumerable.Repeat("- x\n", 200_000))).Depth);
    }

    /// <summary>A malformed file keeps the parser's own words.</summary>
    [Fact]
    public async Task AMalformedFile_IsStillReportedByTheReader()
    {
        var (_, problems) = await LoadAsync(Pack("things", "- id: [a\n  name: }\n"));

        Assert.Contains("Could not parse", Assert.Single(problems));
    }

    /// <summary>Everything shipped passes with room to spare.</summary>
    [Fact]
    public void EverythingShipped_IsFarFromTheLimits()
    {
        var files = Directory.GetFiles(TestPaths.ContentRoot, "*.yaml", SearchOption.AllDirectories).Select(f => (File: f, Text: File.ReadAllText(f))).ToList();
        var watch = Stopwatch.StartNew();
        var shapes = files.Select(f => (f.File, Shape: YamlLimits.Measure(f.Text))).ToList();
        output.WriteLine($"{files.Count} files, {files.Sum(f => (long)f.Text.Length):N0} characters, scanned in {watch.ElapsedMilliseconds} ms");

        var deepest = shapes.MaxBy(s => s.Shape.Depth);
        var largest = shapes.MaxBy(s => s.Shape.Nodes);
        var shared = shapes.MaxBy(s => s.Shape.AliasedNodes);
        output.WriteLine($"deepest: {deepest}");
        output.WriteLine($"most nodes: {largest}");
        output.WriteLine($"most through aliases: {shared}");

        Assert.NotEmpty(files);
        Assert.True(deepest.Shape.Depth <= YamlLimits.MaxDepth / 2, $"{deepest}");
        Assert.True(shared.Shape.AliasedNodes <= YamlLimits.MaxAliasedNodes / 10, $"{shared}");
    }

    private static MemoryStream Zip(params (string Name, string Text)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        stream.Position = 0;
        return stream;
    }
}
