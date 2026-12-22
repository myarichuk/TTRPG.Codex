using System.IO.Compression;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>
/// Windows drops a file name's trailing dots and spaces as it writes it, so an entry called <c>Evil.dll.</c>, whose extension reads as none, landed as
/// <c>Evil.dll</c> and was loaded by the check itself. These run on any system, so they look at what the archive is refused for, not at the file.
/// </summary>
public sealed class SystemArchiveCompiledCodeTests : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("codex-archive-code-").FullName;

    public void Dispose() => Directory.Delete(_scratch, recursive: true);

    private const string System = "id: street\nname: Street\nversion: 1.0.0\n";

    private Task<SystemArchiveCheck> Check(params string[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in entries.Prepend("system.yaml"))
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(name == "system.yaml" ? System : "x");
            }
        }

        stream.Position = 0;
        return SystemArchive.CheckAsync(stream, Path.Combine(_scratch, Guid.NewGuid().ToString("N")), scriptsAllowed: true);
    }

    [Theory]
    [InlineData("Evil.dll.")]
    [InlineData("Evil.dll ")]
    [InlineData("evil.DLL..")]
    [InlineData("Evil.dll. .")]
    [InlineData("lib/x.dll.")]
    [InlineData("lib\\x.dll ")]
    public async Task CompiledCode_WithADotOrSpaceAfterItsName_RefusesTheArchive(string entry)
    {
        var check = await Check(entry);

        Assert.False(check.CanInstall);
        Assert.Contains(check.Errors, e => e.Contains("compiled code"));
        Assert.False(File.Exists(Path.Combine(check.Folder, "system.yaml")), "It is refused before anything is unpacked.");
    }

    [Theory]
    [InlineData("notes.yaml.")]
    [InlineData("packs /core/notes.yaml")]
    [InlineData("packs./core/notes.yaml")]
    [InlineData("packs/.../notes.yaml")]
    public async Task ANameWindowsWouldWriteAsAnother_RefusesTheArchive(string entry)
    {
        var check = await Check(entry);

        Assert.False(check.CanInstall);
        Assert.Contains(check.Errors, e => e.Contains("ends in a dot or a space"));
    }

    [Theory]
    [InlineData("Evil.dll::$DATA")]
    [InlineData("notes.yaml:Evil.dll")]
    public async Task AnAlternateDataStream_RefusesTheArchive(string entry) => Assert.False((await Check(entry)).CanInstall);

    [Theory]
    [InlineData("./notes.yaml")]
    [InlineData("LICENSE")]
    [InlineData("notes.v1.2.md")]
    [InlineData("a name with spaces.md")]
    [InlineData(".editorconfig")]
    public async Task AnOrdinaryName_IsTaken(string entry)
    {
        var check = await Check(entry);

        Assert.True(check.CanInstall, string.Join(" ", check.Errors));
    }

    [Theory]
    [InlineData("Evil.dll", true)]
    [InlineData("Evil.dll.", true)]
    [InlineData("Evil.dll ", true)]
    [InlineData("evil.DLL..", true)]
    [InlineData("lib/x.dll. ", true)]
    [InlineData("run.sh.", true)]
    [InlineData("dll.", false)]
    [InlineData("x.dll.yaml", false)]
    public void IsCompiled_ReadsTheNameAsWindowsWouldWriteIt(string name, bool compiled) => Assert.Equal(compiled, SystemArchive.IsCompiled(name));

    [Theory]
    [InlineData("a/b.yaml", false)]
    [InlineData("./a/b.yaml", false)]
    [InlineData("a/", false)]
    [InlineData("a./b.yaml", true)]
    [InlineData("a /", true)]
    [InlineData("a/b.yaml ", true)]
    public void IsRenamedByWindows_LooksAtEveryPartOfTheName(string name, bool renamed) => Assert.Equal(renamed, SystemArchive.IsRenamedByWindows(name));

    /// <summary>The second look, at the files as they are on the disk. No archive reaches it here, where a name is written as it is.</summary>
    [Fact]
    public void CompiledIn_FindsWhatLandedAsCode_InAnyFolder()
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "a", ".b"));
        foreach (var file in new[] { "system.yaml", "a/x.dll", "a/.b/y.so" }) File.WriteAllText(Path.Combine(_scratch, file), "x");

        Assert.Equal(new[] { "a/.b/y.so", "a/x.dll" }, SystemArchive.CompiledIn(_scratch));
    }
}
