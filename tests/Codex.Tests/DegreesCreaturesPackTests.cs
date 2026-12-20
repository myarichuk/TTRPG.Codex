using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// Loads the real <c>content/</c> folder and checks the generated <c>rules-creatures</c> pack of the Four Degrees system (the monster book's glossary rows): its counts, its required fields, its
/// licence block and that no id names an entry of the same type in <c>rules-core</c>. The pack is the importer's output, so none of its text is pinned here.
/// </summary>
public class DegreesCreaturesPackTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";
    private const string PackId = "four-degrees-creatures";
    private const string RulesId = "four-degrees-rules";

    private readonly ContentRegistry _registry = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;

    public DegreesCreaturesPackTests()
    {
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private IEnumerable<ContentEntry> Entries(string type, params string[] packs) => _registry.GetEntries(SystemId, type, new HashSet<string>(packs));

    [Fact]
    public void LoadsWithoutWarnings()
    {
        Assert.Null(_loader.LoadException);
        Assert.Empty(_loader.LoadWarnings);
        Assert.NotNull(_registry.GetPack(PackId));
    }

    [Theory]
    [InlineData("rule", 11)]             // m1: 10 rules of the introduction (own paths and sections); m5: the languages section's own text (1)
    [InlineData("creature-ability", 39)] // m2: 39 definitions = 39 bold line starts at a block's edge in the ability glossary
    [InlineData("trait", 57)]            // m3: 114 definitions = 114 bold line starts; 52 are rules-core's (read once from there); 5 dropped by rows (a proper noun, 4 coined kind names)
    [InlineData("spell", 3)]             // m4: 3 rituals (header, trait line and level marker each); rules-core holds none of them
    [InlineData("language", 7)]          // m5: 16 uncommon languages in the section's table; 9 dropped (8 by the batch-3 rule, 1 a coined kind name)
    public void ThePackHasItsCounts_AndRequiredFields(string type, int expected)
    {
        var entries = Entries(type, PackId).ToList();

        Assert.Equal(expected, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Name), e.Id);
            Assert.False(string.IsNullOrWhiteSpace(e.Description), e.Id);
            Assert.StartsWith("mc > ", e.Source, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void NoIdNamesAnEntryOfTheSameTypeInRulesCore()
    {
        foreach (var type in _system.EntityTypes.Select(t => t.Type))
        {
            var core = Entries(type, RulesId).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            Assert.Empty(Entries(type, PackId).Select(e => e.Id).Where(core.Contains));
        }
    }

    [Fact]
    public void ThePackCarriesTheOrcLicenceBlock_WithTheMonsterBooksCredit_AndTheSystemNamesBothBooks()
    {
        var license = _registry.GetPack(PackId)!.License;
        var rules = _registry.GetPack(RulesId)!.License!;

        Assert.NotNull(license);
        Assert.Equal("ORC", license!.Name);
        Assert.True(license.Modified);
        const string Prefix = "This product is based on the following Licensed Material: ";
        Assert.StartsWith(Prefix, license.Attribution);
        Assert.NotEqual(rules.Attribution, license.Attribution);
        // The system's line opens with the player book's credit and goes on with this book's.
        Assert.StartsWith(rules.Attribution!, _system.License!.Attribution);
        Assert.EndsWith(license.Attribution![Prefix.Length..], _system.License.Attribution);
        foreach (var prefix in new[] { "ORC Notice:", "Expressly Designated Licensed Material:" })
        {
            Assert.Equal(_system.License.Notices.Single(n => n.StartsWith(prefix, StringComparison.Ordinal)), license.Notices.Single(n => n.StartsWith(prefix, StringComparison.Ordinal)));
        }

        Assert.Contains(license.Notices, n => n.StartsWith("Reserved Material:", StringComparison.Ordinal) && n.Contains("designates no Reserved Material of its own"));
    }
}
