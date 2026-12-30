using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.TranslationCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>What the English book says, the Russian and Hebrew ones say too: no entry, text or row is left out of the shipped translations.</summary>
public class TranslationGapTests : IAsyncLifetime
{
    private readonly ContentRegistry _registry = new();

    public async Task InitializeAsync() =>
        await new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_registry)).LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    private static string Folder(string system) => Path.Combine(TestPaths.ContentRoot, "systems", system);

    private static SystemDefinition Definition(string system) => SystemDefinitionLoader.Load(Path.Combine(Folder(system), "system.yaml"));

    public static TheoryData<string, string> Packs()
    {
        var packs = new TheoryData<string, string>();
        foreach (var system in Directory.GetDirectories(Path.Combine(TestPaths.ContentRoot, "systems")))
            if (Directory.Exists(Path.Combine(system, "packs")))
                foreach (var pack in Directory.GetDirectories(Path.Combine(system, "packs")).Where(p => p.EndsWith("-ru") || p.EndsWith("-he")))
                    packs.Add(Path.GetFileName(system), Path.GetFileName(pack));
        return packs;
    }

    /// <summary>The numbers, dice, tables, headings and lists of each text, by the same check the translators run (tools/Codex.TranslationCheck).</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void ATranslationPack_LosesNoNumberDiceTableOrHeading(string system, string pack)
    {
        var (items, findings) = TranslationChecker.CheckPack(_registry, Definition(system), system, pack[^2..], Path.Combine(Folder(system), "packs", pack));

        Assert.True(items > 0);
        Assert.Empty(findings.Where(f => f.Severity == Severity.Error).Select(f => $"{f.Entry} [{f.Code}] {f.Message}"));
    }

    /// <summary>Every entry of the SRD, every sentence in it and every word its cards show, has a translation.</summary>
    [Theory]
    [InlineData("ru")]
    [InlineData("he")]
    public void EveryEntryOfTheSrd_IsTranslated_WithEveryTextItHas(string culture)
    {
        var system = Definition("srd5e").Localize(culture);
        List<string> gaps = [];
        var entries = 0;
        foreach (var type in system.EntityTypes)
            foreach (var entry in _registry.GetEntries("srd5e", type.Type).Where(e => e.PackId == "srd-5.2.1"))
            {
                entries++;
                var shown = _registry.Localize(entry, culture);
                Look("name", entry.Name, shown.Name, 1);
                Look("description", entry.Description, shown.Description, 1);
                if (Regex.Match($"{shown.Name}\n{shown.Description}", "[A-Za-z]{3,}") is { Success: true } word) gaps.Add($"{type.Type}:{entry.Id}: {word.Value}");
                foreach (var field in type.Fields)
                {
                    if (!entry.Properties.TryGetValue(field.Key, out var english)) continue;
                    // A translated stat block has its rows in its text: EntryChangesTests.EveryCreature_KeepsItsTranslatedTraitsAndActions compares those.
                    if (shown.Properties.GetValueOrDefault(field.Key) is not { } translated) continue;
                    if (field.Type is FieldType.Collection) Look(field.Key, english, translated, 5);
                    // An entry of another type is shown by its own name.
                    else if (field.Type is not FieldType.EntityReference)
                        foreach (var value in translated is IEnumerable<object> list ? list : [translated]) Look(field.Key, value, value is string text ? field.Display(text) : value, 1);
                }

                // The same text in both, long enough in a row to be a sentence and not a key or a name the rules read.
                void Look(string at, object? english, object? translated, int words)
                {
                    if (english is string text)
                    {
                        if (text.Split(' ').Length >= words && Regex.IsMatch(translated as string ?? text, "[a-z]{2}") && !Formula(text) && Equals(text, translated)) gaps.Add($"{type.Type}:{entry.Id} {at}: {text[..Math.Min(80, text.Length)]}");
                    }
                    else if (english is IDictionary<string, object> map)
                        foreach (var (key, value) in map) Look($"{at}.{key}", value, (translated as IDictionary<string, object>)?[key], words);
                    else if (english is IEnumerable<object> list)
                        foreach (var (ours, theirs) in list.Zip((translated as IEnumerable<object>) ?? [])) Look(at, ours, theirs, words);
                }
            }

        // "classLevel >= 6 ? 3 : 2", "10 + mod(dex)": read by the rules, not by people.
        static bool Formula(string text) => text.Contains("classLevel") || text.Contains("mod(");

        Assert.True(entries > 1400, $"{entries} entries");
        Assert.True(gaps.Count == 0, $"{gaps.Count}\n" + string.Join("\n", gaps));
    }
}
