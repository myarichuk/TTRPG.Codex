using System.IO.Compression;
using System.Text;
using Codex.Core;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules.Models;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using NSubstitute;

namespace Codex.Tests;

/// <summary>
/// An entry's type and id become a folder and a file name in an exported pack, and both can come from a file somebody else wrote.
/// Nothing about them may make the export write outside its own directory, and an import does not keep a type that could.
/// </summary>
public sealed class HomebrewExportPathTests : IDisposable
{
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "codex-export-path-test-" + Guid.NewGuid());

    // Two levels down, so that a "../.." that gets through still lands inside the sandbox.
    private string ExportDir => Path.Combine(_sandbox, "a", "b", "export");

    public HomebrewExportPathTests() => Directory.CreateDirectory(_sandbox);

    public void Dispose()
    {
        if (Directory.Exists(_sandbox)) Directory.Delete(_sandbox, true);
    }

    private static readonly PackManifest Manifest = new() { Id = "hb", Name = "Homebrew", Version = "1.0.0", SystemId = "demo", Kind = "homebrew" };

    private static ContentEntry Entry(string type, string id) => new() { Id = id, Type = type, Name = "Name of " + id };

    private Task ExportAsync(SystemDefinition? system, params ContentEntry[] entries) =>
        new ContentPackExporter().ExportToDirectoryAsync(Manifest, Array.Empty<AbilityDefinition>(), Array.Empty<ActorDefinition>(), Array.Empty<LocationDefinition>(), ExportDir, entries, system);

    private IEnumerable<string> FilesOutsideExport() =>
        Directory.EnumerateFiles(_sandbox, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(ExportDir + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    private static void AssertConfined(IEnumerable<string> entryNames) => Assert.All(entryNames, name =>
    {
        Assert.DoesNotContain('\\', name);
        Assert.False(name.StartsWith('/'), name);
        Assert.DoesNotContain("..", name.Split('/'));
        Assert.DoesNotContain(".", name.Split('/'));
    });

    [Fact]
    public async Task AnAbsolutePathAsAType_WritesNothingThere()
    {
        var outside = Path.Combine(_sandbox, "outside");

        await ExportAsync(null, Entry(outside, "system"));

        Assert.False(Directory.Exists(outside), "the export created the directory the type names");
        Assert.Empty(FilesOutsideExport());
        Assert.Single(Directory.GetFiles(ExportDir, "system.yaml", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../../escaped")]
    [InlineData("spell/../../../escaped")]
    public async Task DotDotInAType_StaysInTheExportDirectory(string type)
    {
        await ExportAsync(null, Entry(type, "system"));

        Assert.Empty(FilesOutsideExport());
        Assert.Single(Directory.GetFiles(ExportDir, "system.yaml", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ADotAsAType_DoesNotOverwriteTheManifest()
    {
        await ExportAsync(null, Entry(".", "manifest"));

        Assert.Contains("id: hb", File.ReadAllText(Path.Combine(ExportDir, "manifest.yaml")));
    }

    [Fact]
    public async Task ADeclaredFolderThatLeadsOut_StaysInTheExportDirectory()
    {
        var system = new SystemDefinition { Id = "demo", EntityTypes = { new ContentTypeDefinition { Type = "spell", Folder = "../../escaped" } } };

        await ExportAsync(system, Entry("spell", "system"));

        Assert.Empty(FilesOutsideExport());
        Assert.Single(Directory.GetFiles(ExportDir, "system.yaml", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task TheZip_HasOnlyConfinedEntryNames()
    {
        var outside = Path.Combine(_sandbox, "outside");
        var entries = new[]
        {
            Entry(outside, "system"),
            Entry("..\\..\\x", "windows"),
            Entry("spell", ".."),
            Entry("spell", "a\\..\\b")
        };

        var bytes = await new ContentPackExporter().ExportToZipBytesAsync(Manifest, entries);

        Assert.False(Directory.Exists(outside), "the export created the directory the type names");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Equal(5, names.Count); // the manifest and every entry
        AssertConfined(names);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a\\b")]
    public void AFileNameIsNeverADotSegmentOrHoldsASeparator(string id)
    {
        var name = ContentPackExporter.SafeFileName(id);

        Assert.NotEqual(".", name);
        Assert.NotEqual("..", name);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain('\\', name);
    }

    private static readonly CampaignDocument Campaign = new() { Id = "c1", SystemId = "demo" };
    private static readonly CampaignAccess Dm = new("c1", "u1", CampaignRole.DM);

    private static (HomebrewImportService Service, List<HomebrewEntryDocument> Saved) Importer()
    {
        var saved = new List<HomebrewEntryDocument>();
        var repo = Substitute.For<IHomebrewRepository>();
        repo.GetAllForCampaignAsync("c1").Returns(_ => Task.FromResult<IEnumerable<HomebrewEntryDocument>>(saved.ToList()));
        repo.TrySaveAsync(Arg.Any<HomebrewEntryDocument>(), Arg.Any<CampaignAccess>()).Returns(call =>
        {
            saved.Add(call.Arg<HomebrewEntryDocument>());
            return Task.FromResult(true);
        });
        return (new HomebrewImportService(repo, Substitute.For<ICampaignRepository>(), Substitute.For<ICampaignAccessResolver>()), saved);
    }

    private static MemoryStream HandWrittenPack(params (string Path, string Yaml)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, yaml) in files.Prepend(("manifest.yaml", "id: hb\nname: Homebrew\nsystemId: demo\n")))
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(yaml);
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Theory]
    [InlineData("/var/tmp/x")]
    [InlineData("../../x")]
    [InlineData("..\\..\\x")]
    [InlineData("..")]
    [InlineData("C:x")]
    public async Task ImportingAnEntryWhoseTypeIsAPath_SkipsIt(string type)
    {
        var (service, saved) = Importer();
        var pack = HandWrittenPack(
            ("spell/bad.yaml", $"id: system\nname: Bad\ntype: '{type}'\n"),
            ("spell/good.yaml", "id: good\nname: Good\n"));

        var result = await service.ImportPackAsync(pack, Campaign, Dm);

        Assert.Null(result.Error);
        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.Skipped);
        Assert.Equal("good", Assert.Single(saved).EntryId);
    }

    [Fact]
    public async Task APackOfASystemsOwnTypes_StillRoundTrips()
    {
        // A type of the system's own, in a nested folder it declares, and one the system does not declare at all.
        var system = SystemDefinitionLoader.Parse("id: demo\nname: Demo\nentityTypes:\n  - { type: star_chart-2, label: Chart, folder: lore/charts }\n");
        var entries = new[] { Entry("star_chart-2", "north"), Entry("omen", "comet") };
        var bytes = await new ContentPackExporter().ExportToZipBytesAsync(Manifest, entries, system);

        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            Assert.NotNull(zip.GetEntry("lore/charts/north.yaml"));
            Assert.NotNull(zip.GetEntry("omen/comet.yaml"));
        }

        var (service, saved) = Importer();
        var result = await service.ImportPackAsync(new MemoryStream(bytes), Campaign, Dm);

        Assert.Equal(2, result.Imported);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(new[] { "omen:comet", "star_chart-2:north" }, saved.Select(d => $"{d.Type}:{d.EntryId}").Order(StringComparer.Ordinal));
    }
}
