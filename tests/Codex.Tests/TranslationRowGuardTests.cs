using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A translation replaces a whole property, so one that restates rows must not change the numbers, ids or checks the rules read: the loader keeps the original's values,
/// takes only the words, and says so in a warning.</summary>
public class TranslationRowGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "translation-guard-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: trap
            label: Trap
            folder: traps
            fields:
              - { key: detect, label: Detect, type: Collection }
              - { key: trigger, label: Trigger, type: LongText }
        """);

    private sealed class Capture : ILogger<YamlContentPackLoader>
    {
        public List<string> Warnings { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private async Task<(ContentRegistry Registry, Capture Log)> LoadAsync(string translatedDetect)
    {
        Write("base/manifest.yaml", "id: base\nname: Base\nversion: 1.0.0\nsystemId: demo\n");
        Write("base/traps/pit.yaml", """
            id: pit
            type: trap
            name: Pit
            properties:
              trigger: A plate.
              detect:
                - { id: floor, name: Search the floor, check: perception, dc: 15 }
                - { id: plate, name: Study the plate, check: investigation, dc: 12, text: Look closely. }
            """);
        Write("ru/manifest.yaml", "id: base-ru\nname: Base (ru)\nversion: 1.0.0\nsystemId: demo\nkind: translation\nlocale: ru\ntranslationOf: base\ndependencies: [base]\npriority: 5\n");
        Write("ru/traps/pit.yaml", $"id: pit\nname: Яма\nproperties:\n  trigger: Плита.\n  detect:\n{translatedDetect}");

        var registry = new ContentRegistry();
        var log = new Capture();
        var loader = new YamlContentPackLoader(registry, log);
        await loader.LoadPackAsync(Path.Combine(_root, "base"), Demo);
        await loader.LoadPackAsync(Path.Combine(_root, "ru"), Demo);
        return (registry, log);
    }

    private static List<IDictionary<string, object>> Rows(ContentEntry entry) => ((IEnumerable<object>)entry.Properties["detect"]).Cast<IDictionary<string, object>>().ToList();

    [Fact]
    public async Task ARowThatChangesADcOrAnId_KeepsTheOriginalNumbers_StillTranslatesItsText_AndWarns()
    {
        var (registry, log) = await LoadAsync(
            "    - { id: renamed, name: Искать на полу, check: perception, dc: 5 }\n" +
            "    - { id: plate, name: Изучить плиту, check: investigation, dc: 12, text: Смотреть внимательно. }\n");

        var rows = Rows(registry.Localize(registry.GetEntry("demo", "trap", "pit")!, "ru"));

        Assert.Equal("Искать на полу", rows[0]["name"]);
        Assert.Equal("floor", rows[0]["id"]);
        Assert.Equal(15L, rows[0]["dc"]);
        Assert.Equal("perception", rows[0]["check"]);
        // The row that kept its numbers is the translation's own, in full.
        Assert.Equal("Смотреть внимательно.", rows[1]["text"]);
        var warning = Assert.Single(log.Warnings);
        Assert.Contains("base-ru", warning);
        Assert.Contains("pit", warning);
        Assert.Contains("detect", warning);
        Assert.Contains("dc", warning);
        Assert.Contains("id", warning);
    }

    [Fact]
    public async Task APropertyWithADifferentNumberOfRows_IsNotApplied_AndWarns_WhileTheRestOfTheTranslationStays()
    {
        var (registry, log) = await LoadAsync("    - { id: floor, name: Искать на полу, check: perception, dc: 15 }\n");

        var shown = registry.Localize(registry.GetEntry("demo", "trap", "pit")!, "ru");

        Assert.Equal("Яма", shown.Name);
        Assert.Equal("Плита.", shown.Properties["trigger"]);
        Assert.Equal(new[] { "Search the floor", "Study the plate" }, Rows(shown).Select(r => r["name"]).ToArray());
        Assert.Contains("detect", Assert.Single(log.Warnings));
    }

    [Fact]
    public async Task ARestatedPropertyThatOnlyChangesWords_LoadsWithoutAWarning()
    {
        var (registry, log) = await LoadAsync(
            "    - { id: floor, name: Искать на полу, check: perception, dc: 15 }\n" +
            "    - { id: plate, name: Изучить плиту, check: investigation, dc: 12, text: Смотреть внимательно. }\n");

        Assert.Equal("Искать на полу", Rows(registry.Localize(registry.GetEntry("demo", "trap", "pit")!, "ru"))[0]["name"]);
        Assert.Empty(log.Warnings);
    }

    [Fact]
    public async Task ARowKeyTheTranslationLeavesOut_IsStillInTheLocalizedEntry_AndIsNotWarnedAbout()
    {
        var (registry, log) = await LoadAsync(
            "    - { id: floor, name: Искать на полу, dc: '15' }\n" +
            "    - { name: Изучить плиту }\n");

        var rows = Rows(registry.Localize(registry.GetEntry("demo", "trap", "pit")!, "ru"));

        Assert.Equal("Искать на полу", rows[0]["name"]);
        // The omitted check and DC come from the original, and the "15" the translation typed does not replace the number.
        Assert.Equal("perception", rows[0]["check"]);
        Assert.Equal(15L, rows[0]["dc"]);
        Assert.Equal(12L, rows[1]["dc"]);
        Assert.Equal("plate", rows[1]["id"]);
        Assert.Equal("Look closely.", rows[1]["text"]);
        Assert.Empty(log.Warnings);
    }

    [Fact]
    public async Task TheShippedTranslationPacks_LoadWithoutAnyWarningAboutChangedRules()
    {
        var log = new Capture();
        var registry = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(registry, log));

        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

        // Not vacuous: the pack really was applied (the translated name, the original's DC and id), so a silent log means it passed the guard.
        var route = ((IEnumerable<object>)registry.Localize(registry.GetEntry("srd5e", "hazard", "homebrew-cursed-doorway")!, "ru").Properties["detect"]).Cast<IDictionary<string, object>>().First();
        Assert.Equal("Узор", route["name"]);
        Assert.Equal(15L, route["dc"]);
        Assert.Equal("arch", route["id"]);

        var guarded = log.Warnings.Where(w => w.Contains("restates") || w.Contains("changes ")).ToList();
        Assert.True(guarded.Count == 0, string.Join("\n", guarded.Select(w => w[(w.IndexOf("(pack", StringComparison.Ordinal))..])));
    }
}
