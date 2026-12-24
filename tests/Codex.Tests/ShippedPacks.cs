using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A pack loader for <see cref="TestPaths.ContentRoot"/> that reads the shipped packs from disk once for the whole test run. Reading them takes
/// over a second, and xUnit makes a new class instance, so a new load, for every test. The system definitions are still read for each
/// <see cref="PluginLoader"/>, so a test may change its own.
/// <para>The registry it fills shares its entries with every other test: only for tests that read them. A test that registers entries into a
/// loaded registry, changes a loaded entry, or is about loading packs uses <see cref="YamlContentPackLoader"/>.</para>
/// </summary>
internal sealed class ShippedPacks(ContentRegistry registry) : IContentPackLoader
{
    private static readonly Lazy<Task<(ContentRegistry Registry, ILookup<string, string> Problems)>> Shared = new(ReadAsync);
    private static readonly YamlContentPackLoader Manifests = new(new ContentRegistry());

    private readonly List<string> _problems = new();

    private static async Task<(ContentRegistry, ILookup<string, string>)> ReadAsync()
    {
        var shared = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(shared));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return (shared, loader.LoadProblems.Where(p => p is { Source: LoadProblemSource.Pack, Path: not null }).ToLookup(p => p.Path!, p => p.Message));
    }

    public Task<PackManifest> ReadManifestAsync(string packPath) => Manifests.ReadManifestAsync(packPath);

    public async Task LoadPackAsync(string packPath, SystemDefinition? system = null)
    {
        if (!Path.GetFullPath(packPath).StartsWith(TestPaths.ContentRoot, StringComparison.Ordinal))
            throw new InvalidOperationException($"{nameof(ShippedPacks)} only knows the packs under {TestPaths.ContentRoot}; load '{packPath}' with {nameof(YamlContentPackLoader)}.");
        var (_, problems) = await Shared.Value;
        _problems.AddRange(problems[packPath]);
    }

    public IReadOnlyList<string> TakeProblems()
    {
        var taken = _problems.ToList();
        _problems.Clear();
        return taken;
    }

    // Copies the lookup tables, not the entries in them. PluginLoader calls this after every pack was "loaded", so the shared read is done.
    public void Commit() => registry.ReplaceWith(Shared.Value.GetAwaiter().GetResult().Registry);
}
