using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>Every field name and dropdown word of the Four Degrees library entries is said in Russian and Hebrew, so a filter or an entry's page never falls back to English.</summary>
public class FourDegreesTranslatedWordsTests
{
    [Theory]
    [InlineData("ru")]
    [InlineData("he")]
    public async Task EveryEntryFieldAndItsOptions_AreInTheReadersLanguage(string culture)
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(new ContentRegistry()));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var system = loader.GetDefinition("four-degrees")!.Localize(culture);
        static bool English(string text) => Regex.IsMatch(text, "[A-Za-z]{3,}");

        var left = system.EntityTypes.SelectMany(t => t.Fields.SelectMany(f =>
            (English(f.Label) ? new[] { $"{t.Type}.{f.Key}: {f.Label}" } : Array.Empty<string>())
                .Concat((f.Options ?? new()).Where(o => English(f.Display(o))).Select(o => $"{t.Type}.{f.Key} option: {o}")))).ToList();

        Assert.True(left.Count == 0, string.Join("\n", left));
    }
}
