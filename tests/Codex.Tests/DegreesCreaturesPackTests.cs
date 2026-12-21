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
    [InlineData("rule", 22)]             // m1: 10 rules of the introduction (own paths and sections); m5: the languages section's own text (1); m7: 5 template or ability-list sections of E to N; m8: 7 of O to Z less 1 drop-entry row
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

    /// <summary>
    /// m6, letters A to D: 160 stat blocks; 4 dropped as the family named after an organization (question 3) and 3 whose name a player book row reserves (with the batch's other drop rows, 1 of them a name derived from a real deity's).
    /// m7, letters E to N: 147 stat blocks; 16 dropped (names of a people, of a setting's group or place, coined kind names, and one whose name word a player book row reserves).
    /// m8, letters O to Z: 138 stat blocks; 6 dropped (the same reasons, and one whose trait no glossary defines, pinned as unknownTraitsDropped). A creature may have no description
    /// (the description rule takes a paragraph that is mostly setting text off), so only its stat block is required: a level, an AC, Hit Points and the six attribute modifiers.
    /// </summary>
    [Fact]
    public void EveryCreatureHasItsStatBlock_AndTheCountIsPinned()
    {
        var creatures = Entries("creature", PackId).ToList();

        Assert.Equal(410, creatures.Count); // A to D: 160 stat blocks less 13 drop-entry rows (the 13th: a name derived from a real deity's); E to N: 147 less 16; O to Z: 138 less 6
        Assert.All(creatures, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Name), c.Id);
            Assert.StartsWith("mc > ", c.Source, StringComparison.Ordinal);
            foreach (var key in new[] { "level", "armorClass", "hitPoints", "str", "dex", "con", "int", "wis", "cha" })
            {
                Assert.True(c.Properties.TryGetValue(key, out var value) && value != null && int.TryParse(value.ToString(), out _), $"{c.Id}: {key}");
            }
        });
    }

    /// <summary>Every trait, language, spell and universal ability a creature names is an entry of the system's packs (this one or rules-core).</summary>
    [Fact]
    public void EveryLinkOfACreatureResolves()
    {
        HashSet<string> Ids(string type) => Entries(type, PackId, RulesId).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var traits = Ids("trait");
        var languages = Ids("language");
        var spells = Ids("spell");
        var abilities = Ids("creature-ability");
        var missing = new List<string>();
        var linkedAbilities = 0;
        foreach (var c in Entries("creature", PackId))
        {
            missing.AddRange(Items(c.Properties.GetValueOrDefault("traits")).Select(t => t.ToString()!).Where(t => !traits.Contains(t)).Select(t => $"{c.Id}: trait {t}"));
            missing.AddRange(Items(c.Properties.GetValueOrDefault("languages")).Select(l => l.ToString()!).Where(l => !languages.Contains(l)).Select(l => $"{c.Id}: language {l}"));
            missing.AddRange(Values(c.Properties.GetValueOrDefault("spellcasting"), "spell").Where(s => !spells.Contains(s)).Select(s => $"{c.Id}: spell {s}"));
            foreach (var ability in Items(c.Properties.GetValueOrDefault("abilities")).Select(a => Cell(a, "ability")).OfType<string>())
            {
                linkedAbilities++;
                if (!abilities.Contains(ability))
                {
                    missing.Add($"{c.Id}: ability {ability}");
                }
            }
        }

        Assert.Empty(missing);
        Assert.Equal(215, linkedAbilities); // A to D: 58 (70 linked before the rows; the 13 dropped creatures held the other 12); E to N: 79; O to Z: 78
    }

    /// <summary>No value of a creature says where in the book something is: a page pointer ("page 12", "see page 12") or a sidebar pointer is taken out of every text.</summary>
    [Fact]
    public void NoCreatureTextPointsAtABookPage()
    {
        var pointer = new System.Text.RegularExpressions.Regex(@"\bpage \d+|\bsidebar\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var hits = new List<string>();
        foreach (var c in Entries("creature", PackId))
        {
            hits.AddRange(Strings(c.Description).Concat(Strings(c.Properties)).Where(s => pointer.IsMatch(s)).Select(_ => c.Id));
        }

        Assert.Empty(hits);
    }

    /// <summary>Every string anywhere under the value.</summary>
    private static IEnumerable<string> Strings(object? value)
    {
        switch (value)
        {
            case string s:
                yield return s;
                break;
            case System.Collections.IDictionary d:
                foreach (System.Collections.DictionaryEntry kv in d)
                {
                    foreach (var inner in Strings(kv.Value))
                    {
                        yield return inner;
                    }
                }

                break;
            case System.Collections.IEnumerable list:
                foreach (var item in list)
                {
                    foreach (var inner in Strings(item))
                    {
                        yield return inner;
                    }
                }

                break;
        }
    }

    private static IEnumerable<object> Items(object? value) => value is System.Collections.IEnumerable list and not string ? list.Cast<object>() : Enumerable.Empty<object>();

    private static string? Cell(object row, string key) => row is System.Collections.IDictionary d && d.Contains(key) ? d[key]?.ToString() : null;

    /// <summary>Every value of the key anywhere under the value (a spellcasting entry nests its spells by rank).</summary>
    private static IEnumerable<string> Values(object? value, string key)
    {
        if (value is System.Collections.IDictionary d)
        {
            foreach (System.Collections.DictionaryEntry kv in d)
            {
                if (kv.Key.ToString() == key && kv.Value is string s)
                {
                    yield return s;
                }
                else
                {
                    foreach (var inner in Values(kv.Value, key))
                    {
                        yield return inner;
                    }
                }
            }
        }
        else if (value is System.Collections.IEnumerable list and not string)
        {
            foreach (var item in list)
            {
                foreach (var inner in Values(item, key))
                {
                    yield return inner;
                }
            }
        }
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
