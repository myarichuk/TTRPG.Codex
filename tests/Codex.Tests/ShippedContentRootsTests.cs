using Codex.Web.Services;
using Microsoft.Extensions.Configuration;

namespace Codex.Tests;

/// <summary>Every DLL in a content root is loaded as a plugin, so a release must never look outside its own folder:
/// installed in C:\Program Files\TTRPG.Codex, <c>../../plugins</c> is C:\plugins, which any local user may create.</summary>
public sealed class ShippedContentRootsTests : IDisposable
{
    private readonly string disk = Path.Combine(Path.GetTempPath(), "codex-roots-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(disk, "Program Files", "TTRPG.Codex");

    public ShippedContentRootsTests()
    {
        Directory.CreateDirectory(App);
        Directory.CreateDirectory(Path.Combine(disk, "content"));
        Directory.CreateDirectory(Path.Combine(disk, "plugins"));
    }

    public void Dispose() => Directory.Delete(disk, recursive: true);

    private IReadOnlyList<string> Resolve(string? environment)
    {
        var web = Path.Combine(TestPaths.RepoRoot, "src", "Codex.Web");
        var configuration = new ConfigurationBuilder().AddJsonFile(Path.Combine(web, "appsettings.json"));
        if (environment != null) configuration.AddJsonFile(Path.Combine(web, $"appsettings.{environment}.json"), optional: true);
        return ContentRoots.Resolve(configuration.Build(), App);
    }

    [Fact]
    public void A_release_looks_nowhere_outside_its_own_folder()
    {
        Assert.DoesNotContain(Resolve(environment: null), root => root.StartsWith(disk, StringComparison.Ordinal) && !root.StartsWith(App, StringComparison.Ordinal));
    }

    [Fact]
    public void Development_still_loads_the_repository_content_and_plugins()
    {
        var roots = Resolve("Development");

        Assert.Contains(Path.Combine(disk, "content"), roots);
        Assert.Contains(Path.Combine(disk, "plugins"), roots);
    }
}
